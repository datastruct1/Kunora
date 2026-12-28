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

        public string McpAssetName { get; set; } = string.Empty;
        public string McpDownloadUrl { get; set; } = string.Empty;
        public long McpAssetSize { get; set; }

        public Version CurrentKAgentVersion { get; set; }
        public Version CurrentMcpVersion { get; set; }

        public bool IsMcpInstalled => CurrentMcpVersion != null;

        public bool HasKAgentUpdate =>
            Success &&
            LatestVersion != null &&
            CurrentKAgentVersion != null &&
            !string.IsNullOrWhiteSpace(KAgentDownloadUrl) &&
            LatestVersion > CurrentKAgentVersion;

        public bool HasMcpUpdate =>
            Success &&
            LatestVersion != null &&
            !string.IsNullOrWhiteSpace(McpDownloadUrl) &&
            (CurrentMcpVersion == null || LatestVersion > CurrentMcpVersion);

        public bool HasAnyUpdate => HasKAgentUpdate || (IsMcpInstalled && HasMcpUpdate);
    }

    public sealed class McpHotUpdateOutcome
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int ToolCount { get; set; }
    }

    /// <summary>
    /// 基于 GitHub Releases 的应用内热更新服务：
    /// 1) 支持 Siemens.McpServer 免重启热替换；
    /// 2) 支持 KAgent（可连带 MCP）一键下载解压并自动重启覆盖更新。
    /// </summary>
    public sealed class AppUpdateService
    {
        public const string RepoOwner = "datastruct1";
        public const string RepoName = "PortalAgent";
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/datastruct1/PortalAgent/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/datastruct1/PortalAgent/releases";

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
            client.DefaultRequestHeaders.UserAgent.ParseAdd("KAgent-Updater/1.0");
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

        public Version GetCurrentMcpVersion(string mcpExePath = null)
        {
            var path = string.IsNullOrWhiteSpace(mcpExePath)
                ? App.FindSiemensMcpServerExe()
                : mcpExePath;

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(path);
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

        public string GetCurrentMcpVersionText(string mcpExePath = null)
        {
            var v = GetCurrentMcpVersion(mcpExePath);
            return v == null ? "未安装" : FormatVersion(v);
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var result = new UpdateCheckResult
            {
                CurrentKAgentVersion = GetCurrentKAgentVersion(),
                CurrentMcpVersion = GetCurrentMcpVersion()
            };

            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl))
                using (var resp = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false))
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        result.Success = false;
                        result.ErrorMessage = $"检查更新失败（HTTP {(int)resp.StatusCode}）：{TrimShort(body, 160)}";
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
                    result.ReleaseUrl = (string)json["html_url"] ?? ReleasesPageUrl;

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

                            if (name.StartsWith("KAgent-", StringComparison.OrdinalIgnoreCase) &&
                                name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            {
                                result.KAgentAssetName = name;
                                result.KAgentDownloadUrl = url;
                                result.KAgentAssetSize = size;
                            }
                            else if (name.StartsWith("Siemens.McpServer-", StringComparison.OrdinalIgnoreCase) &&
                                     name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                            {
                                result.McpAssetName = name;
                                result.McpDownloadUrl = url;
                                result.McpAssetSize = size;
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
                result.ErrorMessage = "无法连接 GitHub 检查更新：" + ex.Message;
                return result;
            }
        }

        /// <summary>
        /// 免重启热更新（或首次在线安装）Siemens.McpServer，并立刻重新挂载 MCP 工具。
        /// </summary>
        public async Task<McpHotUpdateOutcome> HotUpdateMcpAsync(
            UpdateCheckResult release,
            string mirrorPrefix = null,
            IProgress<UpdateProgress> progress = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (release == null || string.IsNullOrWhiteSpace(release.McpDownloadUrl))
            {
                return new McpHotUpdateOutcome
                {
                    Success = false,
                    Message = "最新 Release 中未找到 Siemens.McpServer 安装包。"
                };
            }

            var workRoot = Path.Combine(Path.GetTempPath(), "KAgentUpdate", "mcp_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(workRoot);

            try
            {
                var zipPath = Path.Combine(workRoot, "siemens_mcp.zip");
                var extractDir = Path.Combine(workRoot, "extract");

                await DownloadFileAsync(
                    release.McpDownloadUrl,
                    zipPath,
                    mirrorPrefix,
                    release.McpAssetName,
                    release.McpAssetSize,
                    0,
                    70,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                progress?.Report(new UpdateProgress { Percent = 75, Message = "正在解压 Siemens.McpServer..." });
                ZipFile.ExtractToDirectory(zipPath, extractDir);

                var payloadDir = FindPayloadDirectory(extractDir, "Siemens.McpServer.exe");
                if (string.IsNullOrEmpty(payloadDir))
                {
                    return new McpHotUpdateOutcome
                    {
                        Success = false,
                        Message = "压缩包内未找到 Siemens.McpServer.exe。"
                    };
                }

                var existingExe = App.FindSiemensMcpServerExe();
                var targetDir = !string.IsNullOrWhiteSpace(existingExe) && File.Exists(existingExe)
                    ? Path.GetDirectoryName(existingExe)
                    : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mcp");

                progress?.Report(new UpdateProgress { Percent = 82, Message = "正在停止旧版 MCP 服务..." });
                var app = App.CurrentApp;
                if (app != null)
                {
                    app.StopSiemensMcp();
                }

                await Task.Delay(350, cancellationToken).ConfigureAwait(false);

                progress?.Report(new UpdateProgress { Percent = 88, Message = "正在热替换 MCP 程序文件..." });
                CopyDirectoryWithRetry(payloadDir, targetDir, skipLockedSharedDlls: true);

                progress?.Report(new UpdateProgress { Percent = 94, Message = "正在重新启动并挂载 MCP 工具..." });
                var toolCount = 0;
                if (app != null)
                {
                    toolCount = await app.ReloadSiemensMcpAsync().ConfigureAwait(false);
                }

                progress?.Report(new UpdateProgress { Percent = 100, Message = "Siemens.McpServer 热更新完成" });
                return new McpHotUpdateOutcome
                {
                    Success = true,
                    ToolCount = toolCount,
                    Message = toolCount > 0
                        ? $"Siemens.McpServer 已热更新至 {release.LatestTag}（免重启，已重新挂载 {toolCount} 个工具）。"
                        : $"Siemens.McpServer 已更新至 {release.LatestTag}（已写入 {targetDir}）。"
                };
            }
            catch (OperationCanceledException)
            {
                return new McpHotUpdateOutcome { Success = false, Message = "已取消热更新。" };
            }
            catch (Exception ex)
            {
                return new McpHotUpdateOutcome
                {
                    Success = false,
                    Message = "Siemens.McpServer 热更新失败：" + ex.Message
                };
            }
            finally
            {
                TryDeleteDirectory(workRoot);
            }
        }

        /// <summary>
        /// 下载 KAgent（以及可选的 Siemens.McpServer）最新版，启动外部覆盖脚本并重启应用。
        /// </summary>
        public async Task<Tuple<bool, string>> ApplyKAgentUpdateAndRestartAsync(
            UpdateCheckResult release,
            bool alsoUpdateMcp,
            string mirrorPrefix = null,
            IProgress<UpdateProgress> progress = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (release == null || string.IsNullOrWhiteSpace(release.KAgentDownloadUrl))
            {
                return Tuple.Create(false, "最新 Release 中未找到 KAgent 更新包。");
            }

            var updateRoot = Path.Combine(Path.GetTempPath(), "KAgentUpdate", "app_" + DateTime.Now.ToString("yyyyMMddHHmmss"));
            var stageDir = Path.Combine(updateRoot, "stage");
            Directory.CreateDirectory(stageDir);

            try
            {
                var kagentZip = Path.Combine(updateRoot, "kagent.zip");
                var kagentExtract = Path.Combine(updateRoot, "kagent_extract");
                var kagentMaxPct = alsoUpdateMcp && !string.IsNullOrWhiteSpace(release.McpDownloadUrl) ? 65.0 : 85.0;

                await DownloadFileAsync(
                    release.KAgentDownloadUrl,
                    kagentZip,
                    mirrorPrefix,
                    release.KAgentAssetName,
                    release.KAgentAssetSize,
                    0,
                    kagentMaxPct,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                progress?.Report(new UpdateProgress { Percent = kagentMaxPct + 3, Message = "正在解压 KAgent 更新包..." });
                ZipFile.ExtractToDirectory(kagentZip, kagentExtract);

                var kagentPayload = FindPayloadDirectory(kagentExtract, "Agent.View.exe");
                if (string.IsNullOrEmpty(kagentPayload))
                {
                    return Tuple.Create(false, "更新包内未找到 Agent.View.exe。");
                }

                CopyDirectoryWithRetry(kagentPayload, stageDir);

                if (alsoUpdateMcp && !string.IsNullOrWhiteSpace(release.McpDownloadUrl))
                {
                    var mcpZip = Path.Combine(updateRoot, "mcp.zip");
                    var mcpExtract = Path.Combine(updateRoot, "mcp_extract");

                    await DownloadFileAsync(
                        release.McpDownloadUrl,
                        mcpZip,
                        mirrorPrefix,
                        release.McpAssetName,
                        release.McpAssetSize,
                        kagentMaxPct + 5,
                        92,
                        progress,
                        cancellationToken).ConfigureAwait(false);

                    progress?.Report(new UpdateProgress { Percent = 94, Message = "正在合并 Siemens.McpServer..." });
                    ZipFile.ExtractToDirectory(mcpZip, mcpExtract);

                    var mcpPayload = FindPayloadDirectory(mcpExtract, "Siemens.McpServer.exe");
                    if (!string.IsNullOrEmpty(mcpPayload))
                    {
                        CopyDirectoryWithRetry(mcpPayload, stageDir);
                    }
                }

                progress?.Report(new UpdateProgress { Percent = 97, Message = "准备重启并应用更新..." });

                var targetDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
                var exeName = Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName);
                var scriptPath = Path.Combine(updateRoot, "apply_update.ps1");
                var currentPid = Process.GetCurrentProcess().Id;

                WriteUpdaterScript(scriptPath);

                // 先停止 MCP 子进程，避免覆盖时文件被锁
                try { App.CurrentApp?.StopSiemensMcp(); } catch { }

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

                progress?.Report(new UpdateProgress { Percent = 100, Message = "正在重启 KAgent 完成更新..." });

                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher != null)
                {
                    var _ = dispatcher.BeginInvoke(new Action(() =>
                    {
                        Application.Current?.Shutdown();
                    }));
                }

                return Tuple.Create(true, "已启动更新程序，正在重启 KAgent...");
            }
            catch (OperationCanceledException)
            {
                TryDeleteDirectory(updateRoot);
                return Tuple.Create(false, "已取消下载更新。");
            }
            catch (Exception ex)
            {
                TryDeleteDirectory(updateRoot);
                return Tuple.Create(false, "更新失败：" + ex.Message);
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

                // 目标文件已存在且内容完全一致时直接跳过，避免覆盖 KAgent 正在占用的公共 DLL（如 Newtonsoft.Json.dll）
                if (File.Exists(dest) && FilesAreIdentical(file, dest))
                {
                    continue;
                }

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

# 等待主进程退出（最多 20 秒）
for ($i = 0; $i -lt 40; $i++) {
    $proc = Get-Process -Id $AppPid -ErrorAction SilentlyContinue
    if (-not $proc) { break }
    Start-Sleep -Milliseconds 500
}

# 额外给 WebView2 与子进程一点释放文件锁的时间
Start-Sleep -Milliseconds 700

# 增量覆盖复制（保留目标目录中 WebView2 缓存等无关文件）
$copied = $false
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
    if ($allOk) {
        $copied = $true
        break
    }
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
            // 使用 UTF-8 with BOM，确保 Windows PowerShell 5.1 正确解析中文路径与注释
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

            var major = Math.Max(0, v.Major);
            var minor = Math.Max(0, v.Minor);
            var build = Math.Max(0, v.Build);
            return new Version(major, minor, build);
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
