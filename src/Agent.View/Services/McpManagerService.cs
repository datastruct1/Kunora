using Agent.Core.Mcp;
using Agent.Core.Tools;
using Agent.View.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.View.Services
{
    public sealed class McpServerRuntimeSnapshot
    {
        public McpServerProfile Profile { get; set; }
        public bool IsRunning { get; set; }
        public int ToolCount { get; set; }
        public string StatusText { get; set; } = "未启动";
        public string InstalledVersionText { get; set; } = string.Empty;
        public List<string> ToolNames { get; set; } = new List<string>();
    }

    /// <summary>
    /// 通用多 MCP 服务管理器：
    /// 负责持久化 mcp-servers.json、独立启停/热重载任意 stdio MCP 服务，
    /// 以及按各 MCP 服务的独立 GitHub 仓库通道进行免重启在线安装与热更新。
    /// </summary>
    public sealed class McpManagerService : IDisposable
    {
        public const string DefaultSiemensTiaRepo = "datastruct1/Siemens.Tia.McpServer";

        private sealed class ActiveClientEntry
        {
            public McpStdioClient Client { get; set; }
            public string SourceKey { get; set; }
            public List<string> ToolNames { get; set; } = new List<string>();
        }

        private readonly object _sync = new object();
        private readonly ToolRegistry _toolRegistry;
        private readonly AppUpdateService _updateService;
        private readonly string _configPath;
        private readonly string _managedMcpRootDir;
        private readonly List<McpServerProfile> _profiles = new List<McpServerProfile>();
        private readonly Dictionary<string, ActiveClientEntry> _active =
            new Dictionary<string, ActiveClientEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _statusMessages =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public McpManagerService(ToolRegistry toolRegistry, AppUpdateService updateService)
        {
            _toolRegistry = toolRegistry ?? throw new ArgumentNullException(nameof(toolRegistry));
            _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));

            var appDataRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PortalAgent");
            Directory.CreateDirectory(appDataRoot);

            _configPath = Path.Combine(appDataRoot, "mcp-servers.json");
            _managedMcpRootDir = Path.Combine(appDataRoot, "mcp");
            Directory.CreateDirectory(_managedMcpRootDir);

            LoadProfiles();
        }

        public string ManagedMcpRootDirectory => _managedMcpRootDir;
        public string ConfigPath => _configPath;

        public event EventHandler StateChanged;

        public IReadOnlyList<McpServerRuntimeSnapshot> GetSnapshots()
        {
            lock (_sync)
            {
                return _profiles.Select(BuildSnapshotLocked).ToList();
            }
        }

        public McpServerProfile GetProfile(string id)
        {
            lock (_sync)
            {
                var found = _profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                return found == null ? null : CloneProfile(found);
            }
        }

        public void SaveProfile(McpServerProfile profile)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));

            var copy = CloneProfile(profile);
            if (string.IsNullOrWhiteSpace(copy.Id))
                copy.Id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(copy.Name))
                copy.Name = "mcp-" + copy.Id.Substring(0, 6);

            lock (_sync)
            {
                var idx = _profiles.FindIndex(p => string.Equals(p.Id, copy.Id, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                    _profiles[idx] = copy;
                else
                    _profiles.Add(copy);
                PersistProfilesLocked();
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void DeleteProfile(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return;

            StopServer(id);
            lock (_sync)
            {
                _profiles.RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                _statusMessages.Remove(id);
                PersistProfilesLocked();
            }
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public async Task StartAllEnabledAsync()
        {
            List<string> enabledIds;
            lock (_sync)
            {
                enabledIds = _profiles.Where(p => p.Enabled).Select(p => p.Id).ToList();
            }

            var tasks = enabledIds.Select(id => StartServerAsync(id));
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        public async Task<Tuple<bool, string, int>> StartServerAsync(string id)
        {
            var profile = GetProfile(id);
            if (profile == null)
                return Tuple.Create(false, "未找到该 MCP 服务配置。", 0);

            StopServer(id);

            var command = (profile.Command ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(command))
            {
                var msg = !string.IsNullOrWhiteSpace(profile.UpdateRepo)
                    ? "未设置本地可执行文件（可点击「热更新 / 在线安装」直接拉取）"
                    : "未配置启动命令";
                SetStatus(id, msg);
                return Tuple.Create(false, msg, 0);
            }

            // 如果是路径形式，先检查文件是否存在
            if ((command.Contains("\\") || command.Contains("/") || command.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) &&
                !File.Exists(command))
            {
                var msg = !string.IsNullOrWhiteSpace(profile.UpdateRepo)
                    ? $"本地未找到 {Path.GetFileName(command)}（可点击「独立通道更新/安装」在线拉取）"
                    : $"未找到可执行文件：{command}";
                SetStatus(id, msg);
                return Tuple.Create(false, msg, 0);
            }

            SetStatus(id, "正在启动...");
            var sourceKey = "MCP: " + profile.Name;

            try
            {
                var client = new McpStdioClient(new McpServerConfig
                {
                    Name = profile.Name,
                    Command = command,
                    Arguments = profile.Arguments,
                    WorkingDir = string.IsNullOrWhiteSpace(profile.WorkingDir) && File.Exists(command)
                        ? Path.GetDirectoryName(command)
                        : profile.WorkingDir,
                    Env = profile.Env
                });

                await client.StartAsync().ConfigureAwait(false);
                var tools = await client.ListToolsAsync().ConfigureAwait(false);

                var toolNames = new List<string>();
                foreach (var tool in tools)
                {
                    _toolRegistry.Register(new McpToolAdapter(client, tool, profile.Name), sourceKey, isMcp: true);
                    toolNames.Add(tool.Name);
                }

                lock (_sync)
                {
                    _active[id] = new ActiveClientEntry
                    {
                        Client = client,
                        SourceKey = sourceKey,
                        ToolNames = toolNames
                    };
                    _statusMessages[id] = $"运行中（已挂载 {toolNames.Count} 个工具）";
                }

                Debug.WriteLine($"[MCP] 已启动 {profile.Name}，挂载 {toolNames.Count} 个工具。");
                StateChanged?.Invoke(this, EventArgs.Empty);
                return Tuple.Create(true, $"已挂载 {toolNames.Count} 个工具", toolNames.Count);
            }
            catch (Exception ex)
            {
                var err = "启动失败：" + ex.Message;
                SetStatus(id, err);
                Debug.WriteLine($"[MCP] 启动 {profile.Name} 失败：{ex.Message}");
                return Tuple.Create(false, err, 0);
            }
        }

        public void StopServer(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return;

            ActiveClientEntry entry = null;
            lock (_sync)
            {
                if (_active.TryGetValue(id, out entry))
                {
                    _active.Remove(id);
                }
                _statusMessages[id] = "已停止";
            }

            if (entry != null)
            {
                _toolRegistry.UnregisterBySource(entry.SourceKey);
                foreach (var name in entry.ToolNames)
                {
                    _toolRegistry.Unregister(name);
                }
                try { entry.Client?.Dispose(); } catch { }
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void StopAll()
        {
            List<string> ids;
            lock (_sync)
            {
                ids = _active.Keys.ToList();
            }
            foreach (var id in ids)
            {
                StopServer(id);
            }
        }

        /// <summary>
        /// 单个 MCP 服务的独立更新通道（检查 → 下载 → 仅停当前 MCP → 热替换 → 仅重启当前 MCP，KAgent 全程免重启）。
        /// </summary>
        public async Task<Tuple<bool, string>> UpdateServerFromChannelAsync(
            string id,
            string mirrorPrefix = null,
            IProgress<UpdateProgress> progress = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var profile = GetProfile(id);
            if (profile == null)
                return Tuple.Create(false, "未找到该 MCP 服务配置。");

            if (string.IsNullOrWhiteSpace(profile.UpdateRepo))
                return Tuple.Create(false, $"MCP 服务「{profile.Name}」未配置独立 GitHub 更新仓库（UpdateRepo）。");

            progress?.Report(new UpdateProgress { Percent = 5, Message = $"正在检查 {profile.UpdateRepo} 最新版本..." });
            var check = await _updateService.CheckMcpRepoUpdateAsync(
                profile.UpdateRepo,
                profile.AssetPrefix,
                profile.Command,
                cancellationToken).ConfigureAwait(false);

            if (!check.Success)
                return Tuple.Create(false, check.ErrorMessage);

            if (string.IsNullOrWhiteSpace(check.DownloadUrl))
                return Tuple.Create(false, $"仓库 {profile.UpdateRepo} 的最新 Release（{check.LatestTag}）中未找到可下载的 .zip 安装包。");

            if (check.IsInstalled && !check.HasUpdate)
            {
                return Tuple.Create(true, $"「{profile.Name}」已是最新版本（{check.LatestTag}）。");
            }

            // 目标目录：优先使用当前可执行文件所在目录（若存在且可写），否则安装到独立隔离目录 %LocalAppData%\PortalAgent\mcp\<name>\
            string targetDir;
            if (!string.IsNullOrWhiteSpace(profile.Command) && File.Exists(profile.Command))
            {
                targetDir = Path.GetDirectoryName(profile.Command);
            }
            else
            {
                var folderName = MakeSafeFolderName(profile.Name);
                targetDir = Path.Combine(_managedMcpRootDir, folderName);
            }

            progress?.Report(new UpdateProgress { Percent = 12, Message = $"正在停止 {profile.Name}..." });
            StopServer(id);
            await Task.Delay(300, cancellationToken).ConfigureAwait(false);

            var extractOutcome = await _updateService.DownloadAndExtractMcpPackageAsync(
                check,
                targetDir,
                profile.ExecutableName,
                mirrorPrefix,
                progress,
                cancellationToken).ConfigureAwait(false);

            if (!extractOutcome.Item1)
                return Tuple.Create(false, extractOutcome.Item2);

            if (!string.IsNullOrWhiteSpace(extractOutcome.Item3) && File.Exists(extractOutcome.Item3))
            {
                profile.Command = extractOutcome.Item3;
                profile.WorkingDir = Path.GetDirectoryName(extractOutcome.Item3);
                profile.Enabled = true;
                SaveProfile(profile);
            }

            progress?.Report(new UpdateProgress { Percent = 96, Message = $"正在热重启 {profile.Name}..." });
            var startOutcome = await StartServerAsync(id).ConfigureAwait(false);
            if (!startOutcome.Item1)
                return Tuple.Create(false, $"已下载至 {check.LatestTag}，但启动失败：{startOutcome.Item2}");

            return Tuple.Create(true, $"「{profile.Name}」已通过独立通道热更新至 {check.LatestTag}（免重启，已挂载 {startOutcome.Item3} 个工具）。");
        }

        public static McpServerProfile CreateSiemensTiaPreset(string detectedExePath = null)
        {
            var exePath = detectedExePath ?? DetectLocalSiemensMcpExe() ?? string.Empty;
            return new McpServerProfile
            {
                Id = "siemens-tia",
                Name = "siemens-tia",
                Description = "西门子 TIA Portal (V20~V16) Openness 64 位 MCP 服务：支持设备/块查询、SIMATIC SD(.s7dcl) 梯形图读写、SCL 纯源码生成块与编译诊断。",
                Enabled = true,
                Command = exePath,
                WorkingDir = !string.IsNullOrWhiteSpace(exePath) ? Path.GetDirectoryName(exePath) : string.Empty,
                UpdateRepo = DefaultSiemensTiaRepo,
                AssetPrefix = "Siemens.McpServer-",
                ExecutableName = "Siemens.McpServer.exe"
            };
        }

        public static string DetectLocalSiemensMcpExe()
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var appDataMcp = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PortalAgent",
                "mcp",
                "siemens-tia",
                "Siemens.McpServer.exe");

            string[] candidates =
            {
                appDataMcp,
                Path.Combine(baseDir, "mcp", "Siemens.McpServer.exe"),
                Path.Combine(baseDir, "Siemens.McpServer.exe"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\Siemens.McpServer\bin\Release\Siemens.McpServer.exe")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\Siemens.McpServer\bin\Debug\Siemens.McpServer.exe")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Siemens.McpServer\bin\Release\Siemens.McpServer.exe")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Siemens.McpServer\bin\Debug\Siemens.McpServer.exe"))
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            return null;
        }

        private void LoadProfiles()
        {
            List<McpServerProfile> loaded = null;
            if (File.Exists(_configPath))
            {
                try
                {
                    var json = File.ReadAllText(_configPath);
                    loaded = JsonConvert.DeserializeObject<List<McpServerProfile>>(json);
                }
                catch
                {
                    loaded = null;
                }
            }

            lock (_sync)
            {
                _profiles.Clear();
                if (loaded != null)
                {
                    foreach (var p in loaded)
                    {
                        if (p == null)
                            continue;
                        if (string.IsNullOrWhiteSpace(p.Id))
                            p.Id = Guid.NewGuid().ToString("N");
                        if (p.Env == null)
                            p.Env = new Dictionary<string, string>(StringComparer.Ordinal);
                        _profiles.Add(p);
                    }
                }
                else
                {
                    // 首次从旧版迁移：若本机已放有 Siemens.McpServer.exe，自动为其建立独立配置项
                    var detected = DetectLocalSiemensMcpExe();
                    if (!string.IsNullOrWhiteSpace(detected))
                    {
                        _profiles.Add(CreateSiemensTiaPreset(detected));
                        PersistProfilesLocked();
                    }
                }
            }
        }

        private void PersistProfilesLocked()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_configPath));
                var json = JsonConvert.SerializeObject(_profiles, Formatting.Indented);
                File.WriteAllText(_configPath, json);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[MCP] 保存 mcp-servers.json 失败：" + ex.Message);
            }
        }

        private McpServerRuntimeSnapshot BuildSnapshotLocked(McpServerProfile profile)
        {
            ActiveClientEntry active;
            var isRunning = _active.TryGetValue(profile.Id, out active);
            string status;
            if (!_statusMessages.TryGetValue(profile.Id, out status) || string.IsNullOrWhiteSpace(status))
            {
                status = isRunning
                    ? $"运行中（已挂载 {active.ToolNames.Count} 个工具）"
                    : (profile.Enabled ? "待启动" : "已禁用");
            }

            var ver = _updateService.GetExecutableVersion(profile.Command);
            return new McpServerRuntimeSnapshot
            {
                Profile = CloneProfile(profile),
                IsRunning = isRunning,
                ToolCount = isRunning ? active.ToolNames.Count : 0,
                StatusText = status,
                InstalledVersionText = ver != null ? AppUpdateService.FormatVersion(ver) : (File.Exists(profile.Command ?? string.Empty) ? "本地程序" : "未安装/外部命令"),
                ToolNames = isRunning ? new List<string>(active.ToolNames) : new List<string>()
            };
        }

        private void SetStatus(string id, string message)
        {
            lock (_sync)
            {
                _statusMessages[id] = message ?? string.Empty;
            }
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private static string MakeSafeFolderName(string raw)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = (raw ?? "mcp").Trim().Select(c => Array.IndexOf(invalid, c) >= 0 || c == ' ' ? '_' : c).ToArray();
            var s = new string(chars).Trim('_');
            return string.IsNullOrWhiteSpace(s) ? "mcp_server" : s;
        }

        private static McpServerProfile CloneProfile(McpServerProfile p)
        {
            return new McpServerProfile
            {
                Id = p.Id,
                Name = p.Name,
                Description = p.Description,
                Enabled = p.Enabled,
                Command = p.Command,
                Arguments = p.Arguments,
                WorkingDir = p.WorkingDir,
                UpdateRepo = p.UpdateRepo,
                AssetPrefix = p.AssetPrefix,
                ExecutableName = p.ExecutableName,
                Env = p.Env != null
                    ? new Dictionary<string, string>(p.Env, StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal)
            };
        }

        public void Dispose()
        {
            StopAll();
        }
    }
}
