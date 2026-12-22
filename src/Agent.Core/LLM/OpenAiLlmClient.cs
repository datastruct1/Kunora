using Agent.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.LLM
{
    public class OpenAiLlmClient : ILlmClient, IDisposable
    {
        private readonly HttpClient _client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        public async Task<string[]> GetModelsAsync(
            LlmOptions options,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ValidateBaseOptions(options);

            var endpoint = BuildEndpoint(options.BaseUrl, "models");
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var httpRequest = new HttpRequestMessage(HttpMethod.Get, endpoint))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
                httpRequest.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", options.ApiKey.Trim());

                using (var response = await _client
                    .SendAsync(httpRequest, timeout.Token)
                    .ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new HttpRequestException(
                            $"获取模型失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
                    }

                    var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var root = JObject.Parse(json);
                    var data = root["data"] as JArray;
                    if (data == null)
                        throw new InvalidOperationException("服务返回格式异常：缺少 data 数组。");

                    return data.OfType<JObject>()
                        .Select(item => (string)item["id"])
                        .Where(id => !string.IsNullOrWhiteSpace(id))
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(id => id, StringComparer.Ordinal)
                        .ToArray();
                }
            }
        }

        public async Task StreamChatAsync(
            LlmOptions options,
            LlmRequest request,
            IProgress<LlmStreamEvent> progress,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ValidateBaseOptions(options);
            if (string.IsNullOrWhiteSpace(options.ModelId))
                throw new ArgumentException("请先在设置中选择模型。");
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (progress == null)
                throw new ArgumentNullException(nameof(progress));

            var endpoint = BuildEndpoint(options.BaseUrl, "chat/completions");
            var payload = BuildPayload(options.ModelId, request, options.ReasoningEffort,options.IncludeUsage);
            var idleTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                timeout.CancelAfter(idleTimeout);
                httpRequest.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", options.ApiKey.Trim());
                httpRequest.Headers.Accept.Add(
                    new MediaTypeWithQualityHeaderValue("text/event-stream"));
                httpRequest.Content = new StringContent(
                    payload.ToString(Formatting.None),
                    Encoding.UTF8,
                    "application/json");

                using (var response = await _client.SendAsync(
                    httpRequest,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        var errorBody = await response.Content
                            .ReadAsStringAsync()
                            .ConfigureAwait(false);
                        throw new HttpRequestException(
                            $"对话请求失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}\n{errorBody}");
                    }

                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    using (timeout.Token.Register(() => stream.Dispose()))
                    {
                        var receivedFinishReason = false;
                        try
                        {
                            string line;
                            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                            {
                                timeout.Token.ThrowIfCancellationRequested();
                                timeout.CancelAfter(idleTimeout);

                                if (!line.StartsWith("data:", StringComparison.Ordinal))
                                    continue;

                                var data = line.Substring("data:".Length).Trim();
                                if (string.IsNullOrEmpty(data))
                                    continue;

                                if (string.Equals(data, "[DONE]", StringComparison.OrdinalIgnoreCase))
                                    return;

                                if (!data.StartsWith("{", StringComparison.Ordinal))
                                    continue;

                                var json = JObject.Parse(data);
                                ThrowIfStreamError(json);

                                var choices = json["choices"] as JArray;
                                var usageObj = json["usage"] as JObject;
                                if (usageObj != null && usageObj.HasValues)
                                {
                                    var promptTokens = usageObj["prompt_tokens"]?.Value<int>() ?? 0;
                                    var completionTokens = usageObj["completion_tokens"]?.Value<int>() ?? 0;
                                    var totalTokens = usageObj["total_tokens"]?.Value<int>() ?? (promptTokens + completionTokens);
                                    progress.Report(LlmStreamEvent.FromUsage(promptTokens, completionTokens, totalTokens));
                                }
                                if (choices == null || choices.Count == 0)
                                    continue;

                                var firstChoice = choices[0] as JObject;
                                if (firstChoice == null)
                                    continue;

                                // 1. 解析思考过程、文本与工具调用增量
                                var delta = firstChoice["delta"] as JObject;
                                if (delta != null)
                                {
                                    var reasoningToken = delta["reasoning_content"] ?? delta["reasoning"];
                                    if (reasoningToken != null && reasoningToken.Type == JTokenType.String)
                                    {
                                        var reasoning = (string)reasoningToken;
                                        if (!string.IsNullOrEmpty(reasoning))
                                            progress.Report(LlmStreamEvent.FromReasoning(reasoning));
                                    }

                                    var contentToken = delta["content"];
                                    if (contentToken != null && contentToken.Type == JTokenType.String)
                                    {
                                        var text = (string)contentToken;
                                        if (!string.IsNullOrEmpty(text))
                                            progress.Report(LlmStreamEvent.FromText(text));
                                    }

                                    var toolCallsArray = delta["tool_calls"] as JArray;
                                    if (toolCallsArray != null)
                                    {
                                        ReportToolCallDeltas(toolCallsArray, progress);
                                    }
                                }

                                // 2. 解析结束原因（如 "stop" 或 "tool_calls"）
                                var finishToken = firstChoice["finish_reason"];
                                if (finishToken != null && finishToken.Type == JTokenType.String)
                                {
                                    var reason = (string)finishToken;
                                    if (!string.IsNullOrEmpty(reason))
                                    {
                                        receivedFinishReason = true;
                                        progress.Report(LlmStreamEvent.FromFinished(reason));
                                    }
                                }
                            }

                            timeout.Token.ThrowIfCancellationRequested();
                        }
                        catch (IOException) when (receivedFinishReason && !timeout.IsCancellationRequested)
                        {
                            // 已收到 finish_reason 后对端提前断开连接，视为正常结束
                            return;
                        }
                        catch (Exception) when (timeout.IsCancellationRequested)
                        {
                            // 区分“用户主动取消”和“超时取消”，直接把 cancellationToken 传给外层判断
                            throw new OperationCanceledException(
                                cancellationToken.IsCancellationRequested ? "已停止生成。" : "请求超时，请检查网络或重试。",
                                cancellationToken.IsCancellationRequested ? cancellationToken : timeout.Token);
                        }
                    }
                }
            }
        }

        private static JObject BuildPayload(string modelId, LlmRequest request, string reasoningEffort, bool includeUsage)
        {
            var messagesArray = new JArray();

            // 1. 注入系统提示词（放在 messages 第一条）
            if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            {
                messagesArray.Add(new JObject
                {
                    ["role"] = "system",
                    ["content"] = request.SystemPrompt
                });
            }

            // 2. 注入完整多轮历史消息
            if (request.Messages != null)
            {
                foreach (var msg in request.Messages)
                {
                    messagesArray.Add(SerializeMessage(msg));
                }
            }

            var payload = new JObject
            {
                ["model"] = modelId,
                ["messages"] = messagesArray,
                ["stream"] = true
            };

            if (includeUsage)
            {
                payload["stream_options"] = new JObject
                {
                    ["include_usage"] = true
                };
            }

            if (!string.IsNullOrWhiteSpace(reasoningEffort))
            {
                payload["reasoning_effort"] = reasoningEffort.Trim().ToLowerInvariant();
            }

            // 3. 如有工具定义，才附加 tools 字段（避免传 "tools": null 导致部分服务报错）
            if (request.Tools != null && request.Tools.Count > 0)
            {
                var toolsArray = new JArray();
                foreach (var tool in request.Tools)
                {
                    toolsArray.Add(new JObject
                    {
                        ["type"] = "function",
                        ["function"] = new JObject
                        {
                            ["name"] = tool.Name,
                            ["description"] = tool.Description,
                            ["parameters"] = tool.ParametersSchema ?? new JObject
                            {
                                ["type"] = "object",
                                ["properties"] = new JObject()
                            }
                        }
                    });
                }
                payload["tools"] = toolsArray;
            }

            return payload;
        }

        private static JObject SerializeMessage(AgentMessage msg)
        {
            var obj = new JObject
            {
                ["role"] = ToProtocolRole(msg.Role)
            };

            if (msg.Role == AgentRole.Assistant && msg.ToolCalls != null && msg.ToolCalls.Count > 0)
            {
                obj["content"] = string.IsNullOrEmpty(msg.Content) ? null : msg.Content;
                var tcArray = new JArray();
                foreach (var tc in msg.ToolCalls)
                {
                    tcArray.Add(new JObject
                    {
                        ["id"] = tc.Id,
                        ["type"] = "function",
                        ["function"] = new JObject
                        {
                            ["name"] = tc.Name,
                            ["arguments"] = tc.ArgumentsJson ?? "{}"
                        }
                    });
                }
                obj["tool_calls"] = tcArray;
            }
            else if (msg.Role == AgentRole.Tool)
            {
                obj["tool_call_id"] = msg.ToolCallId ?? string.Empty;
                obj["content"] = msg.Content ?? string.Empty;
            }
            else
            {
                obj["content"] = msg.Content ?? string.Empty;
            }

            return obj;
        }

        private static string ToProtocolRole(AgentRole role)
        {
            switch (role)
            {
                case AgentRole.System: return "system";
                case AgentRole.User: return "user";
                case AgentRole.Assistant: return "assistant";
                case AgentRole.Tool: return "tool";
                default: return "user";
            }
        }

        private static void ReportToolCallDeltas(JArray toolCallsArray, IProgress<LlmStreamEvent> progress)
        {
            foreach (var item in toolCallsArray.OfType<JObject>())
            {
                var index = item["index"]?.Value<int>() ?? 0;
                var id = item["id"]?.Type == JTokenType.String ? (string)item["id"] : null;
                var fn = item["function"] as JObject;
                var name = fn?["name"]?.Type == JTokenType.String ? (string)fn["name"] : null;
                var args = fn?["arguments"]?.Type == JTokenType.String ? (string)fn["arguments"] : null;

                progress.Report(LlmStreamEvent.FromToolCallDelta(index, id, name, args));
            }
        }

        private static void ThrowIfStreamError(JObject json)
        {
            var errorToken = json["error"];
            if (errorToken == null || errorToken.Type == JTokenType.Null)
                return;

            var errMsg = errorToken is JObject errObj
                ? (string)errObj["message"] ?? errObj.ToString(Formatting.None)
                : errorToken.ToString();
            throw new InvalidOperationException("模型服务返回错误：" + errMsg);
        }

        private static void ValidateBaseOptions(LlmOptions options)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            if (string.IsNullOrWhiteSpace(options.ApiKey))
                throw new ArgumentException("请先填写 API Key。");
            if (options.TimeoutSeconds <= 0)
                throw new ArgumentException("超时时间必须大于 0。");
        }

        public static Uri BuildEndpoint(string baseUrl, string endpoint)
        {
            if (!Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException("请填写有效的 HTTP 或 HTTPS API 地址。");
            }

            var path = uri.AbsoluteUri.TrimEnd('/');
            return new Uri(path + "/" + endpoint);
        }

        public void Dispose()
        {
            _client.Dispose();
        }
    }
}