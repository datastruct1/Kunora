using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class RunCommandTool : IAgentTool
    {
        public string Name => "run_command";

        public string Description => "在本地 Windows 环境下执行命令行指令（通过 cmd.exe），并返回退出码与标准输出/错误。适用于编译项目、运行测试或检查工具版本。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.Dangerous;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["command"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要执行的命令行内容，例如 dotnet build"
                },
                ["working_directory"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "命令执行的工作目录（支持相对工作区路径；不填默认当前工作区根目录）"
                },
                ["timeout_seconds"] = new JObject
                {
                    ["type"] = "integer",
                    ["description"] = "超时秒数，默认 30，最大允许 120"
                },
            },
            ["required"] = new JArray("command"),

        };

        public async Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default)
        {
            var command = (string)arguments?["command"];
            if (string.IsNullOrWhiteSpace(command))
            {
                return "错误：命令不能为空";
            }
            var rawWorkDir = ((string)arguments?["working_directory"])?.Trim();
            string workingDir;
            if (string.IsNullOrWhiteSpace(rawWorkDir))
            {
                var ws = WorkspacePathResolver.GetCurrentWorkspace();
                workingDir = (!string.IsNullOrWhiteSpace(ws) && Directory.Exists(ws))
                    ? ws
                    : Environment.CurrentDirectory;
            }
            else
            {
                if (!WorkspacePathResolver.TryResolvePath(rawWorkDir, out workingDir, out var pathError))
                    return pathError;
                if (!Directory.Exists(workingDir))
                    return $"错误：工作目录不存在：{workingDir}";
            }

            var timeoutSeconds = Math.Max(1, Math.Min(120, arguments?["timeout_seconds"]?.Value<int>() ?? 30));
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/d /s /c \"chcp 65001 >nul & " + command + "\"",
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            var liveCallback = ToolExecutionContext.Current?.OnToolOutputDelta;
            try
            {
                return await Task.Run(async () =>
                {
                    using (var process = new Process { StartInfo = psi })
                    {
                        var syncLock = new object();
                        var stdoutSb = new StringBuilder();
                        var stderrSb = new StringBuilder();
                        var stdoutDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        var stderrDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        var liveStreamedChars = 0;
                        const int maxLiveChars = 12000;

                        Action<string, bool> emitLive = (line, isErr) =>
                        {
                            if (liveCallback == null || line == null)
                                return;

                            var formatted = (isErr ? "[err] " : string.Empty) + line + "\n";
                            lock (syncLock)
                            {
                                if (liveStreamedChars >= maxLiveChars)
                                    return;
                                if (liveStreamedChars + formatted.Length > maxLiveChars)
                                {
                                    var remaining = maxLiveChars - liveStreamedChars;
                                    formatted = formatted.Substring(0, remaining) + "\n...[实时输出过长，余下内容省略]";
                                    liveStreamedChars = maxLiveChars;
                                }
                                else
                                {
                                    liveStreamedChars += formatted.Length;
                                }
                            }
                            liveCallback(formatted);
                        };

                        process.OutputDataReceived += (s, e) =>
                        {
                            if (e.Data == null)
                            {
                                stdoutDone.TrySetResult(true);
                                return;
                            }
                            lock (syncLock)
                            {
                                stdoutSb.AppendLine(e.Data);
                            }
                            emitLive(e.Data, false);
                        };

                        process.ErrorDataReceived += (s, e) =>
                        {
                            if (e.Data == null)
                            {
                                stderrDone.TrySetResult(true);
                                return;
                            }
                            lock (syncLock)
                            {
                                stderrSb.AppendLine(e.Data);
                            }
                            emitLive(e.Data, true);
                        };

                        process.Start();
                        process.BeginOutputReadLine();
                        process.BeginErrorReadLine();

                        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                        {
                            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                            using (timeoutCts.Token.Register(() =>
                            {
                                try { if (!process.HasExited) process.Kill(); } catch { }
                            }))
                            {
                                await Task.Run(() => process.WaitForExit()).ConfigureAwait(false);
                            }

                            // 等待异步行读取 EOF（超时保护避免子进程继承句柄卡死）
                            await Task.WhenAny(
                                Task.WhenAll(stdoutDone.Task, stderrDone.Task),
                                Task.Delay(1500)).ConfigureAwait(false);

                            if (cancellationToken.IsCancellationRequested)
                                throw new OperationCanceledException(cancellationToken);

                            var sb = new StringBuilder();
                            if (timeoutCts.IsCancellationRequested)
                                sb.AppendLine($"[命令执行超时（>{timeoutSeconds}s），已强制终止]");
                            else
                                sb.AppendLine($"ExitCode: {process.ExitCode}");

                            string stdout;
                            string stderr;
                            lock (syncLock)
                            {
                                stdout = stdoutSb.ToString();
                                stderr = stderrSb.ToString();
                            }

                            if (!string.IsNullOrWhiteSpace(stdout))
                                sb.AppendLine("STDOUT:\n" + stdout.TrimEnd());
                            if (!string.IsNullOrWhiteSpace(stderr))
                                sb.AppendLine("STDERR:\n" + stderr.TrimEnd());

                            var result = sb.ToString();
                            const int maxChars = 4000;
                            return result.Length > maxChars
                                ? result.Substring(0, maxChars) + "\n...[输出过长，已截断]"
                                : result;
                        }
                    }
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return $"错误：执行命令失败：{ex.Message}";
            }
        }
    }
}
