using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Agent.View.Services
{
    public sealed class UpdateProgress
    {
        public double Percent { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// KAgent 本体软件更新检查结果（独立于 MCP 通道）。
    /// </summary>
    public sealed class UpdateCheckResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;

        public string LatestTag { get; set; } = string.Empty;
        public Version LatestVersion { get; set; }
        public string ReleaseTitle { get; set; } = string.Empty;
        public string ReleaseNotes { get; set; } = string.Empty;
        public string ReleaseUrl { get; set; } = string.Empty;
        public DateTime? PublishedAt { get; set; }

        public string KAgentAssetName { get; set; } = string.Empty;
        public string KAgentDownloadUrl { get; set; } = string.Empty;
        public long KAgentAssetSize { get; set; }

        public string SetupInstallerName { get; set; } = string.Empty;
        public string SetupInstallerUrl { get; set; } = string.Empty;
        public long SetupInstallerSize { get; set; }

        public Version CurrentKAgentVersion { get; set; }

        public bool HasKAgentUpdate =>
            Success &&
            LatestVersion != null &&
            CurrentKAgentVersion != null &&
            (!string.IsNullOrWhiteSpace(KAgentDownloadUrl) || !string.IsNullOrWhiteSpace(SetupInstallerUrl)) &&
            LatestVersion > CurrentKAgentVersion;
    }

    /// <summary>
    /// 单个 MCP 服务的独立 GitHub Release 通道检查结果。
    /// </summary>
    public sealed class McpRepoUpdateCheckResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public string Repo { get; set; } = string.Empty;
        public string LatestTag { get; set; } = string.Empty;
        public Version LatestVersion { get; set; }
        public Version CurrentVersion { get; set; }
        public string AssetName { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public long AssetSize { get; set; }
        public string ReleaseNotes { get; set; } = string.Empty;
        public string ReleaseUrl { get; set; } = string.Empty;
        public DateTime? PublishedAt { get; set; }

        public bool IsInstalled => CurrentVersion != null;

        public bool HasUpdate =>
            Success &&
            LatestVersion != null &&
            !string.IsNullOrWhiteSpace(DownloadUrl) &&
            (CurrentVersion == null || LatestVersion > CurrentVersion);
    }

    /// <summary>
    /// 双通道分离更新服务：
    /// - KAgent 软件更新通道：仅跟踪 datastruct1/PortalAgent 的 KAgent-*.zip；
    /// - MCP 服务更新通道：按每个 MCP 服务自身的 GitHub 仓库独立检查与免重启热替换。
    /// </summary>
    public sealed class AppUpdateService
    {
        public const string KAgentRepo = "datastruct1/Kunora";
        public const string KAgentLatestReleaseApiUrl = "https://api.github.com/repos/datastruct1/Kunora/releases/latest";
        public const string KAgentReleasesPageUrl = "https://github.com/datastruct1/Kunora/releases";

        private static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |=
                    SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            }
            catch
            {
                // 忽略旧环境不支持部分协议位的情况
            }

            var client = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(10)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Kunora-Updater/1.2");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public Version GetCurrentKAgentVersion()
        {
            var asm = Assembly.GetExecutingAssembly();
            var raw = asm.GetName().Version ?? new Version(1, 0, 0);
            return NormalizeVersion(raw);
        }

        public string GetCurrentKAgentVersionText()
        {
            return FormatVersion(GetCurrentKAgentVersion());
        }

        public Version GetExecutableVersion(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return null;

            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(exePath);
                var raw = !string.IsNullOrWhiteSpace(fvi.FileVersion)
                    ? fvi.FileVersion
                    : fvi.ProductVersion;
                return ParseVersion(raw) ?? new Version(1, 0, 0);
            }
            catch
            {
                return new Version(1, 0, 0);
            }
        }

        /// <summary>
        /// 仅检查 KAgent 本体更新通道（datastruct1/PortalAgent）。
        /// </summary>
        public async Task<UpdateCheckResult> CheckForUpdatesAsync(
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = new UpdateCheckResult
            {
                CurrentKAgentVersion = GetCurrentKAgentVersion()
            };

            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, KAgentLatestReleaseApiUrl))
                using (var resp = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false))
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        result.Success = false;
                        result.ErrorMessage = $"检查 Kunora 更新失败（HTTP {(int)resp.StatusCode}）：{TrimShort(body, 160)}";
                        return result;
                    }

                    var json = JObject.Parse(body);
                    var tag = (string)json["tag_name"] ?? string.Empty;
                    var parsedVersion = ParseVersion(tag);
                    if (parsedVersion == null)
                    {
                        result.Success = false;
                        result.ErrorMessage = $"无法解析最新版本号：{tag}";
                        return result;
                    }

                    result.LatestTag = tag;
                    result.LatestVersion = parsedVersion;
                    result.ReleaseTitle = (string)json["name"] ?? tag;
                    result.ReleaseNotes = ((string)json["body"] ?? string.Empty).Trim();
                    result.ReleaseUrl = (string)json["html_url"] ?? KAgentReleasesPageUrl;

                    var publishedRaw = (string)json["published_at"];
                    DateTime publishedDt;
                    if (!string.IsNullOrWhiteSpace(publishedRaw) &&
                        DateTime.TryParse(publishedRaw, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out publishedDt))
                    {
                        result.PublishedAt = publishedDt.ToLocalTime();
                    }

                    var assets = json["assets"] as JArray;
                    if (assets != null)
                    {
                        foreach (var token in assets.OfType<JObject>())
                        {
                            var name = (string)token["name"] ?? string.Empty;
                            var url = (string)token["browser_download_url"] ?? string.Empty;
                            var size = token["size"]?.Value<long>() ?? 0L;

                            if ((name.StartsWith("Kunora-", StringComparison.OrdinalIgnoreCase) ||
                                 name.StartsWith("KAgent-", StringComparison.OrdinalIgnoreCase)) &&
                                name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            {
                                result.KAgentAssetName = name;
                                result.KAgentDownloadUrl = url;
                                result.KAgentAssetSize = size;
                            }
                            else if ((name.StartsWith("Kunora-Setup-", StringComparison.OrdinalIgnoreCase) ||
                                      name.StartsWith("KAgent-Setup-", StringComparison.OrdinalIgnoreCase)) &&
                                     name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                result.SetupInstallerName = name;
                                result.SetupInstallerUrl = url;
                                result.SetupInstallerSize = size;
                            }
                        }
                    }

                    result.Success = true;
                    return result;
                }
            }
            catch (OperationCanceledException)
            {
                result.Success = false;
                result.ErrorMessage = "已取消检查更新。";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = "无法连接 GitHub 检查 Kunora 更新：" + ex.Message;
                return result;
            }
        }

        /// <summary>
        /// 仅更新 KAgent 本体并自动重启（不耦合任何 MCP 服务）。
        /// </summary>
        public async Task<Tuple<bool, string>> ApplyKAgentUpdateAndRestartAsync(
            UpdateCheckResult release,
            string mirrorPrefix = null,
            IProgress<UpdateProgress> progress = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (release == null || (string.IsNullOrWhiteSpace(release.KAgentDownloadUrl) && string.IsNullOrWhiteSpace(release.SetupInstallerUrl)))
            {
                return Tuple.Create(false, "最新 Release 中未找到可下载的更新包或安装程序。");
            }

            // 仅提供了 Setup.exe 安装程序时，走静默安装升级模式
            if (string.IsNullOrWhiteSpace(release.KAgentDownloadUrl) && !string.IsNullOrWhiteSpace(release.SetupInstallerUrl))
            {
                return await RunSilentInstallerUpdateAsync(release, mirrorPrefix, progress, cancellationToken).ConfigureAwait(false);
            }

            var updateRoot = Path.Combine(Path.GetTempPath(), "KAgentUpdate", "app_" + DateTime.Now.ToString("yyyyMMddHHmmss"));
            var stageDir = Path.Combine(updateRoot, "stage");
            Directory.CreateDirectory(stageDir);

            try
            {
                var kagentZip = Path.Combine(updateRoot, "kagent.zip");
                var kagentExtract = Path.Combine(updateRoot, "kagent_extract");

                await DownloadFileAsync(
                    release.KAgentDownloadUrl,
                    kagentZip,
                    mirrorPrefix,
                    release.KAgentAssetName,
                    release.KAgentAssetSize,
                    0,
                    82,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                progress?.Report(new UpdateProgress { Percent = 88, Message = "正在解压 Kunora 更新包..." });
                ZipFile.ExtractToDirectory(kagentZip, kagentExtract);

                var kagentPayload = FindPayloadDirectory(kagentExtract, "Agent.View.exe");
                if (string.IsNullOrEmpty(kagentPayload))
                {
                    return Tuple.Create(false, "更新包内未找到 Agent.View.exe。");
                }

                CopyDirectoryWithRetry(kagentPayload, stageDir);

                progress?.Report(new UpdateProgress { Percent = 96, Message = "准备重启并应用 Kunora 更新..." });

                var targetDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
                var exeName = Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName);
                var scriptPath = Path.Combine(updateRoot, "apply_update.ps1");
                var currentPid = Process.GetCurrentProcess().Id;

                WriteUpdaterScript(scriptPath);

                // 优雅关闭全部 MCP 子进程，防止覆盖时产生句柄占用
                try { App.CurrentApp?.StopAllMcpServers(); } catch { }

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = string.Format(
                        CultureInfo.InvariantCulture,
                        "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{0}\" -AppPid {1} -SourceDir \"{2}\" -TargetDir \"{3}\" -ExeName \"{4}\" -CleanupDir \"{5}\"",
                        scriptPath,
                        currentPid,
                        stageDir,
                        targetDir,
                        exeName,
                        updateRoot),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetTempPath()
                };

                Process.Start(psi);

                progress?.Report(new UpdateProgress { Percent = 100, Message = "正在重启 Kunora 完成更新..." });

                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher != null)
                {
                    var _ = dispatcher.BeginInvoke(new Action(() =>
                    {
                        Application.Current?.Shutdown();
                    }));
                }

                return Tuple.Create(true, "已启动更新程序，正在重启 Kunora...");
            }
            catch (OperationCanceledException)
            {
                TryDeleteDirectory(updateRoot);
                return Tuple.Create(false, "已取消下载更新。");
            }
            catch (Exception ex)
            {
                TryDeleteDirectory(updateRoot);
                return Tuple.Create(false, "Kunora 更新失败：" + ex.Message);
            }
        }

        /// <summary>
        /// MCP 独立通道：按指定 GitHub 仓库（owner/repo）检查最新 Release。
        /// </summary>
        public async Task<McpRepoUpdateCheckResult> CheckMcpRepoUpdateAsync(
            string repo,
            string assetPrefix,
            string currentExePath,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var cleanedRepo = (repo ?? string.Empty).Trim().Trim('/');
            var result = new McpRepoUpdateCheckResult
            {
                Repo = cleanedRepo,
                CurrentVersion = GetExecutableVersion(currentExePath)
            };

            if (string.IsNullOrWhiteSpace(cleanedRepo) || !cleanedRepo.Contains("/"))
            {
                result.Success = false;
                result.ErrorMessage = "未配置有效的 GitHub 更新仓库（格式应为 owner/repo）。";
                return result;
            }

            var apiUrl = $"https://api.github.com/repos/{cleanedRepo}/releases/latest";
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, apiUrl))
                using (var resp = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false))
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        result.Success = false;
                        result.ErrorMessage = $"检查 {cleanedRepo} 更新失败（HTTP {(int)resp.StatusCode}）：{TrimShort(body, 140)}";
                        return result;
                    }

                    var json = JObject.Parse(body);
                    var tag = (string)json["tag_name"] ?? string.Empty;
                    var parsedVersion = ParseVersion(tag);
                    if (parsedVersion == null)
                    {
                        result.Success = false;
                        result.ErrorMessage = $"无法解析版本号：{tag}";
                        return result;
                    }

                    result.LatestTag = tag;
                    result.LatestVersion = parsedVersion;
                    result.ReleaseNotes = ((string)json["body"] ?? string.Empty).Trim();
                    result.ReleaseUrl = (string)json["html_url"] ?? $"https://github.com/{cleanedRepo}/releases";

                    var publishedRaw = (string)json["published_at"];
                    DateTime publishedDt;
                    if (!string.IsNullOrWhiteSpace(publishedRaw) &&
                        DateTime.TryParse(publishedRaw, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out publishedDt))
                    {
                        result.PublishedAt = publishedDt.ToLocalTime();
                    }

                    var assets = (json["assets"] as JArray)?.OfType<JObject>().ToList() ?? new System.Collections.Generic.List<JObject>();
                    JObject matched = null;

                    if (!string.IsNullOrWhiteSpace(assetPrefix))
                    {
                        matched = assets.FirstOrDefault(a =>
                        {
                            var n = (string)a["name"] ?? string.Empty;
                            return n.StartsWith(assetPrefix.Trim(), StringComparison.OrdinalIgnoreCase) &&
                                   n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                        });
                    }
                    if (matched == null)
                    {
                        matched = assets.FirstOrDefault(a =>
                            ((string)a["name"] ?? string.Empty).EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
                    }

                    if (matched != null)
                    {
                        result.AssetName = (string)matched["name"] ?? string.Empty;
                        result.DownloadUrl = (string)matched["browser_download_url"] ?? string.Empty;
                        result.AssetSize = matched["size"]?.Value<long>() ?? 0L;
                    }

                    result.Success = true;
                    return result;
                }
            }
            catch (OperationCanceledException)
            {
                result.Success = false;
                result.ErrorMessage = "已取消检查 MCP 更新。";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = $"无法连接 {cleanedRepo} 检查更新：{ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// 下载并解压 MCP 压缩包到目标目录（自动跳过内容一致的公共 DLL，避免主程序句柄冲突）。
        /// </summary>
        public async Task<Tuple<bool, string, string>> DownloadAndExtractMcpPackageAsync(
            McpRepoUpdateCheckResult release,
            string targetDir,
            string executableName,
            string mirrorPrefix = null,
            IProgress<UpdateProgress> progress = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (release == null || string.IsNullOrWhiteSpace(release.DownloadUrl))
                return Tuple.Create(false, "Release 中未找到可下载的 .zip 安装包。", string.Empty);

            var workRoot = Path.Combine(Path.GetTempPath(), "KAgentUpdate", "mcp_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(workRoot);

            try
            {
                var zipPath = Path.Combine(workRoot, "mcp_pkg.zip");
                var extractDir = Path.Combine(workRoot, "extract");

                await DownloadFileAsync(
                    release.DownloadUrl,
                    zipPath,
                    mirrorPrefix,
                    release.AssetName,
                    release.AssetSize,
                    0,
                    75,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                progress?.Report(new UpdateProgress { Percent = 80, Message = "正在解压 MCP 服务包..." });
                ZipFile.ExtractToDirectory(zipPath, extractDir);

                var payloadDir = !string.IsNullOrWhiteSpace(executableName)
                    ? FindPayloadDirectory(extractDir, executableName)
                    : null;
                if (string.IsNullOrEmpty(payloadDir))
                {
                    var anyExe = Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
                    payloadDir = !string.IsNullOrEmpty(anyExe) ? Path.GetDirectoryName(anyExe) : extractDir;
                    if (string.IsNullOrWhiteSpace(executableName) && !string.IsNullOrEmpty(anyExe))
                        executableName = Path.GetFileName(anyExe);
                }

                progress?.Report(new UpdateProgress { Percent = 90, Message = "正在写入 MCP 文件..." });
                CopyDirectoryWithRetry(payloadDir, targetDir, skipLockedSharedDlls: true);

                var resolvedExe = !string.IsNullOrWhiteSpace(executableName)
                    ? Path.Combine(targetDir, executableName)
                    : Directory.GetFiles(targetDir, "*.exe", SearchOption.TopDirectoryOnly).FirstOrDefault() ?? string.Empty;

                progress?.Report(new UpdateProgress { Percent = 100, Message = "MCP 文件更新完成" });
                return Tuple.Create(true, $"已安装 {release.LatestTag}", resolvedExe);
            }
            catch (OperationCanceledException)
            {
                return Tuple.Create(false, "已取消下载。", string.Empty);
            }
            catch (Exception ex)
            {
                return Tuple.Create(false, "下载或解压 MCP 安装包失败：" + ex.Message, string.Empty);
            }
            finally
            {
                TryDeleteDirectory(workRoot);
            }
        }

        private async Task<Tuple<bool, string>> RunSilentInstallerUpdateAsync(
            UpdateCheckResult release,
            string mirrorPrefix,
            IProgress<UpdateProgress> progress,
            CancellationToken cancellationToken)
        {
            var updateRoot = Path.Combine(Path.GetTempPath(), "KAgentUpdate", "setup_" + DateTime.Now.ToString("yyyyMMddHHmmss"));
            Directory.CreateDirectory(updateRoot);
            try
            {
                var setupPath = Path.Combine(updateRoot, string.IsNullOrWhiteSpace(release.SetupInstallerName) ? "Kunora-Setup.exe" : release.SetupInstallerName);
                await DownloadFileAsync(
                    release.SetupInstallerUrl,
                    setupPath,
                    mirrorPrefix,
                    release.SetupInstallerName,
                    release.SetupInstallerSize,
                    0,
                    92,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                progress?.Report(new UpdateProgress { Percent = 96, Message = "正在启动静默安装升级..." });
                try { App.CurrentApp?.StopAllMcpServers(); } catch { }

                var targetDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
                Process.Start(new ProcessStartInfo
                {
                    FileName = setupPath,
                    Arguments = $"/VERYSILENT /NORESTART /CLOSEAPPLICATIONS /SUPPRESSMSGBOXES /SP- /DIR=\"{targetDir}\"",
                    UseShellExecute = true
                });

                progress?.Report(new UpdateProgress { Percent = 100, Message = "安装程序已启动，即将自动重启..." });
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher != null)
                {
                    var _ = dispatcher.BeginInvoke(new Action(() => Application.Current?.Shutdown()));
                }
                return Tuple.Create(true, "已启动静默安装程序，即将完成升级...");
            }
            catch (Exception ex)
            {
                TryDeleteDirectory(updateRoot);
                return Tuple.Create(false, "下载或启动安装程序失败：" + ex.Message);
            }
        }

        private static async Task DownloadFileAsync(
            string rawUrl,
            string destinationPath,
            string mirrorPrefix,
            string displayName,
            long knownTotalBytes,
            double startPercent,
            double endPercent,
            IProgress<UpdateProgress> progress,
            CancellationToken cancellationToken)
        {
            var finalUrl = BuildDownloadUrl(rawUrl, mirrorPrefix);
            var label = string.IsNullOrWhiteSpace(displayName) ? "更新包" : displayName;

            progress?.Report(new UpdateProgress
            {
                Percent = startPercent,
                Message = $"正在连接下载 {label}..."
            });

            using (var req = new HttpRequestMessage(HttpMethod.Get, finalUrl))
            using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();

                var totalBytes = resp.Content.Headers.ContentLength ?? knownTotalBytes;
                using (var input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                {
                    var buffer = new byte[65536];
                    long received = 0;
                    var lastReport = DateTime.MinValue;
                    int read;

                    while ((read = await input.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await output.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                        received += read;

                        var now = DateTime.UtcNow;
                        if ((now - lastReport).TotalMilliseconds >= 120 || (totalBytes > 0 && received >= totalBytes))
                        {
                            lastReport = now;
                            var frac = totalBytes > 0 ? Math.Min(1.0, (double)received / totalBytes) : 0.5;
                            var pct = startPercent + (endPercent - startPercent) * frac;
                            var sizeInfo = totalBytes > 0
                                ? $"{FormatBytes(received)} / {FormatBytes(totalBytes)}"
                                : FormatBytes(received);

                            progress?.Report(new UpdateProgress
                            {
                                Percent = pct,
                                Message = $"正在下载 {label} ({sizeInfo})..."
                            });
                        }
                    }
                }
            }
        }

        private static string BuildDownloadUrl(string rawUrl, string mirrorPrefix)
        {
            if (string.IsNullOrWhiteSpace(mirrorPrefix))
                return rawUrl;

            var prefix = mirrorPrefix.Trim();
            if (!prefix.EndsWith("/", StringComparison.Ordinal))
                prefix += "/";

            return prefix + rawUrl;
        }

        private static string FindPayloadDirectory(string extractRoot, string markerFileName)
        {
            if (File.Exists(Path.Combine(extractRoot, markerFileName)))
                return extractRoot;

            var found = Directory.GetFiles(extractRoot, markerFileName, SearchOption.AllDirectories)
                .FirstOrDefault();
            return string.IsNullOrEmpty(found) ? null : Path.GetDirectoryName(found);
        }

        private static void CopyDirectoryWithRetry(string sourceDir, string targetDir, bool skipLockedSharedDlls = false)
        {
            Directory.CreateDirectory(targetDir);

            foreach (var dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
            {
                var rel = GetRelativeSubPath(sourceDir, dir);
                Directory.CreateDirectory(Path.Combine(targetDir, rel));
            }

            foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                var rel = GetRelativeSubPath(sourceDir, file);
                var dest = Path.Combine(targetDir, rel);
                var destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destDir))
                    Directory.CreateDirectory(destDir);

                if (File.Exists(dest) && FilesAreIdentical(file, dest))
                    continue;

                Exception lastErr = null;
                var copied = false;
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        File.Copy(file, dest, overwrite: true);
                        copied = true;
                        break;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        lastErr = ex;
                        Thread.Sleep(220);
                    }
                }

                if (!copied && lastErr != null)
                {
                    var fileName = Path.GetFileName(dest) ?? string.Empty;
                    var isSharedDependencyDll = skipLockedSharedDlls &&
                                                File.Exists(dest) &&
                                                fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                                                !fileName.StartsWith("Siemens.", StringComparison.OrdinalIgnoreCase);
                    if (isSharedDependencyDll)
                    {
                        Debug.WriteLine($"[Updater] 跳过被主程序占用的公共依赖 DLL：{dest}");
                        continue;
                    }

                    throw new IOException($"无法写入文件 {dest}：{lastErr.Message}", lastErr);
                }
            }
        }

        private static bool FilesAreIdentical(string pathA, string pathB)
        {
            try
            {
                var infoA = new FileInfo(pathA);
                var infoB = new FileInfo(pathB);
                if (!infoA.Exists || !infoB.Exists || infoA.Length != infoB.Length)
                    return false;

                const int bufSize = 16384;
                var bufA = new byte[bufSize];
                var bufB = new byte[bufSize];
                using (var fsA = new FileStream(pathA, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var fsB = new FileStream(pathB, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    while (true)
                    {
                        var readA = fsA.Read(bufA, 0, bufSize);
                        var readB = fsB.Read(bufB, 0, bufSize);
                        if (readA != readB)
                            return false;
                        if (readA == 0)
                            return true;
                        for (var i = 0; i < readA; i++)
                        {
                            if (bufA[i] != bufB[i])
                                return false;
                        }
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        private static string GetRelativeSubPath(string rootDir, string fullPath)
        {
            var normalizedRoot = rootDir.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                return fullPath.Substring(normalizedRoot.Length);
            return Path.GetFileName(fullPath);
        }

        private static void WriteUpdaterScript(string scriptPath)
        {
            const string script = @"param(
    [int]$AppPid,
    [string]$SourceDir,
    [string]$TargetDir,
    [string]$ExeName,
    [string]$CleanupDir
)

$ErrorActionPreference = 'SilentlyContinue'

for ($i = 0; $i -lt 40; $i++) {
    $proc = Get-Process -Id $AppPid -ErrorAction SilentlyContinue
    if (-not $proc) { break }
    Start-Sleep -Milliseconds 500
}

Start-Sleep -Milliseconds 700

for ($attempt = 0; $attempt -lt 15; $attempt++) {
    $allOk = $true
    $files = Get-ChildItem -LiteralPath $SourceDir -Recurse -File
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($SourceDir.TrimEnd('\','/').Length).TrimStart('\','/')
        $dest = Join-Path $TargetDir $rel
        $destParent = Split-Path -Parent $dest
        if (-not (Test-Path -LiteralPath $destParent)) {
            New-Item -ItemType Directory -Path $destParent -Force | Out-Null
        }
        try {
            Copy-Item -LiteralPath $f.FullName -Destination $dest -Force -ErrorAction Stop
        } catch {
            $allOk = $false
        }
    }
    if ($allOk) { break }
    Start-Sleep -Milliseconds 500
}

$exePath = Join-Path $TargetDir $ExeName
if (Test-Path -LiteralPath $exePath) {
    Start-Process -FilePath $exePath -WorkingDirectory $TargetDir
}

Start-Sleep -Seconds 2
if ($CleanupDir -and (Test-Path -LiteralPath $CleanupDir)) {
    Remove-Item -LiteralPath $CleanupDir -Recurse -Force -ErrorAction SilentlyContinue
}
";
            File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        private static void TryDeleteDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return;
            try { Directory.Delete(path, true); } catch { }
        }

        public static Version ParseVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var cleaned = raw.Trim().TrimStart('v', 'V');
            var dashIdx = cleaned.IndexOf('-');
            if (dashIdx >= 0)
                cleaned = cleaned.Substring(0, dashIdx);

            Version parsed;
            if (!Version.TryParse(cleaned, out parsed))
                return null;

            return NormalizeVersion(parsed);
        }

        public static Version NormalizeVersion(Version v)
        {
            if (v == null)
                return new Version(0, 0, 0);

            return new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
        }

        public static string FormatVersion(Version v)
        {
            if (v == null)
                return "v0.0.0";
            var n = NormalizeVersion(v);
            return $"v{n.Major}.{n.Minor}.{n.Build}";
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024)
                return bytes + " B";
            if (bytes < 1024 * 1024)
                return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
        }

        private static string TrimShort(string text, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            var single = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return single.Length <= maxLen ? single : single.Substring(0, maxLen) + "...";
        }
    }
}
