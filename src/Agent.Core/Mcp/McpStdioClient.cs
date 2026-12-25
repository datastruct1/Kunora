using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Mcp
{
    public sealed class McpToolInfo
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public JObject InputSchema { get; set; } = new JObject();
    }

    /// <summary>
    /// 轻量 stdio JSON-RPC 2.0 MCP 客户端。
    /// </summary>
    public sealed class McpStdioClient : IDisposable
    {
        private readonly McpServerConfig _config;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JObject>> _pending =
            new ConcurrentDictionary<int, TaskCompletionSource<JObject>>();
        private readonly SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1);

        private Process _process;
        private StreamWriter _stdin;
        private CancellationTokenSource _readCts;
        private int _nextId;
        private bool _disposed;

        public McpStdioClient(McpServerConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public string ServerName => _config.Name;

        public bool IsRunning
        {
            get
            {
                try
                {
                    return _process != null && !_process.HasExited;
                }
                catch
                {
                    return false;
                }
            }
        }

        public async Task StartAsync(CancellationToken ct = default(CancellationToken))
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(McpStdioClient));
            if (IsRunning)
                return;
            if (string.IsNullOrWhiteSpace(_config.Command))
                throw new ArgumentException("MCP 服务器 Command 不能为空。", nameof(_config));

            var psi = new ProcessStartInfo
            {
                FileName = _config.Command,
                Arguments = _config.Arguments ?? string.Empty,
                WorkingDirectory = !string.IsNullOrWhiteSpace(_config.WorkingDir)
                    ? _config.WorkingDir
                    : (Path.GetDirectoryName(_config.Command) ?? Environment.CurrentDirectory),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            if (_config.Env != null)
            {
                foreach (var kv in _config.Env)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key))
                    {
                        psi.EnvironmentVariables[kv.Key] = kv.Value ?? string.Empty;
                    }
                }
            }

            _process = Process.Start(psi);
            if (_process == null)
                throw new InvalidOperationException("启动 MCP 服务进程失败：" + _config.Command);

            _stdin = new StreamWriter(_process.StandardInput.BaseStream, new UTF8Encoding(false))
            {
                AutoFlush = false
            };

            _readCts = new CancellationTokenSource();
            var loopToken = _readCts.Token;
            var _ = Task.Run(() => ReadLoopAsync(_process.StandardOutput, loopToken));
            var __ = Task.Run(() => ErrorLoopAsync(_process.StandardError, loopToken));

            var initParams = new JObject
            {
                ["protocolVersion"] = "2024-11-05",
                ["capabilities"] = new JObject(),
                ["clientInfo"] = new JObject
                {
                    ["name"] = "KAgent",
                    ["version"] = "1.0.0"
                }
            };

            var initResp = await SendRequestAsync("initialize", initParams, ct).ConfigureAwait(false);
            if (initResp["error"] != null)
            {
                var errMsg = (string)initResp["error"]?["message"] ?? initResp["error"].ToString(Formatting.None);
                throw new InvalidOperationException("MCP initialize 失败：" + errMsg);
            }

            var initializedNotification = new JObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "notifications/initialized"
            };
            await WriteLineAsync(initializedNotification.ToString(Formatting.None), ct).ConfigureAwait(false);
        }

        public async Task<List<McpToolInfo>> ListToolsAsync(CancellationToken ct = default(CancellationToken))
        {
            var resp = await SendRequestAsync("tools/list", new JObject(), ct).ConfigureAwait(false);
            if (resp["error"] != null)
            {
                var errMsg = (string)resp["error"]?["message"] ?? resp["error"].ToString(Formatting.None);
                throw new InvalidOperationException("MCP tools/list 失败：" + errMsg);
            }

            var list = new List<McpToolInfo>();
            var toolsArray = resp["result"]?["tools"] as JArray;
            if (toolsArray == null)
                return list;

            foreach (var token in toolsArray)
            {
                var obj = token as JObject;
                if (obj == null)
                    continue;

                var name = (string)obj["name"];
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                list.Add(new McpToolInfo
                {
                    Name = name,
                    Description = (string)obj["description"] ?? string.Empty,
                    InputSchema = obj["inputSchema"] as JObject ?? new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject()
                    }
                });
            }

            return list;
        }

        public async Task<string> CallToolAsync(
            string name,
            JObject arguments,
            CancellationToken ct = default(CancellationToken))
        {
            var callParams = new JObject
            {
                ["name"] = name,
                ["arguments"] = arguments ?? new JObject()
            };

            var resp = await SendRequestAsync("tools/call", callParams, ct).ConfigureAwait(false);
            if (resp["error"] != null)
            {
                var errMsg = (string)resp["error"]?["message"] ?? resp["error"].ToString(Formatting.None);
                return "错误：" + errMsg;
            }

            var result = resp["result"] as JObject;
            if (result == null)
                return string.Empty;

            var sb = new StringBuilder();
            var contentArray = result["content"] as JArray;
            if (contentArray != null)
            {
                foreach (var item in contentArray)
                {
                    var part = item as JObject;
                    if (part == null)
                        continue;

                    if (string.Equals((string)part["type"], "text", StringComparison.OrdinalIgnoreCase))
                    {
                        var text = (string)part["text"];
                        if (!string.IsNullOrEmpty(text))
                        {
                            if (sb.Length > 0)
                                sb.AppendLine();
                            sb.Append(text);
                        }
                    }
                }
            }

            var output = sb.ToString();
            var isError = result["isError"]?.Value<bool>() == true;
            if (isError && !output.StartsWith("错误", StringComparison.Ordinal))
            {
                return "错误：" + output;
            }
            return output;
        }

        private async Task<JObject> SendRequestAsync(string method, JObject @params, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref _nextId);
            var tcs = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;

            var payload = new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = @params ?? new JObject()
            };

            try
            {
                await WriteLineAsync(payload.ToString(Formatting.None), ct).ConfigureAwait(false);
                using (ct.Register(() => tcs.TrySetCanceled(ct)))
                {
                    return await tcs.Task.ConfigureAwait(false);
                }
            }
            finally
            {
                _pending.TryRemove(id, out _);
            }
        }

        private async Task WriteLineAsync(string line, CancellationToken ct)
        {
            if (_stdin == null)
                throw new InvalidOperationException("MCP 服务尚未启动。");

            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await _stdin.WriteLineAsync(line).ConfigureAwait(false);
                await _stdin.FlushAsync().ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private async Task ReadLoopAsync(StreamReader reader, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                        break;
                    if (!line.StartsWith("{", StringComparison.Ordinal))
                        continue;

                    JObject obj;
                    try
                    {
                        obj = JObject.Parse(line);
                    }
                    catch
                    {
                        continue;
                    }

                    var idToken = obj["id"];
                    if (idToken == null || idToken.Type != JTokenType.Integer)
                        continue;

                    if (_pending.TryRemove(idToken.Value<int>(), out var tcs))
                    {
                        tcs.TrySetResult(obj);
                    }
                }
            }
            catch (Exception ex)
            {
                FailAllPending(ex);
            }
            finally
            {
                FailAllPending(new IOException("MCP 服务连接已关闭。"));
            }
        }

        private async Task ErrorLoopAsync(StreamReader reader, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                        break;
                    Debug.WriteLine($"[MCP:{_config.Name}] {line}");
                }
            }
            catch
            {
                // 忽略进程退出时的 stderr 读取异常
            }
        }

        private void FailAllPending(Exception ex)
        {
            foreach (var key in _pending.Keys)
            {
                if (_pending.TryRemove(key, out var tcs))
                {
                    tcs.TrySetException(ex);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try { _readCts?.Cancel(); } catch { }
            try { _stdin?.Close(); } catch { }
            try
            {
                if (_process != null && !_process.HasExited)
                {
                    _process.Kill();
                }
            }
            catch
            {
                // 忽略进程已退出时的竞态异常
            }

            FailAllPending(new ObjectDisposedException(nameof(McpStdioClient)));

            _readCts?.Dispose();
            _process?.Dispose();
            _writeLock.Dispose();
        }
    }
}
