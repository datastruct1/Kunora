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
            var infos = await GetModelInfosAsync(options, cancellationToken).ConfigureAwait(false);
            return infos.Select(m => m.Id).ToArray();
        }

        public async Task<LlmModelInfo[]> GetModelInfosAsync(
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

                    var map = new System.Collections.Generic.Dictionary<string, LlmModelInfo>(StringComparer.Ordinal);
                    foreach (var item in data.OfType<JObject>())
                    {
                        var id = (string)item["id"];
                        if (string.IsNullOrWhiteSpace(id))
                            continue;

                        var ctx = TryExtractContextLength(item);
                        var maxOut = TryExtractPositiveInt(item["max_output_tokens"])
                            ?? TryExtractPositiveInt(item["top_provider"]?["max_completion_tokens"])
                            ?? 0;

                        if (!map.TryGetValue(id, out var existing))
                        {
                            map[id] = new LlmModelInfo
                            {
                                Id = id,
                                ContextLength = ctx,
                                MaxOutputTokens = maxOut
                            };
                        }
                        else
                        {
                            if (ctx > existing.ContextLength)
                                existing.ContextLength = ctx;
                            if (maxOut > existing.MaxOutputTokens)
                                existing.MaxOutputTokens = maxOut;
                        }
                    }

                    return map.Values
                        .OrderBy(m => m.Id, StringComparer.Ordinal)
                        .ToArray();
                }
            }
        }

        private static int TryExtractContextLength(JObject item)
        {
            if (item == null)
                return 0;

            string[] keys =
            {
                "context_length",
                "context_window",
                "max_context_length",
                "max_model_len",
                "input_token_limit",
                "max_input_tokens"
            };

            foreach (var key in keys)
            {
                var found = TryExtractPositiveInt(item[key]);
                if (found.HasValue)
                    return found.Value;
            }

            var nested = TryExtractPositiveInt(item["top_provider"]?["context_length"])
                ?? TryExtractPositiveInt(item["limits"]?["context"])
                ?? TryExtractPositiveInt(item["limits"]?["max_input_tokens"]);
            if (nested.HasValue)
                return nested.Value;

            var maxTokens = TryExtractPositiveInt(item["max_tokens"]);
            if (maxTokens.HasValue && maxTokens.Value >= 16384)
                return maxTokens.Value;

            return 0;
        }

        private static int? TryExtractPositiveInt(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return null;

            int value;
            if (token.Type == JTokenType.Integer)
            {
                value = token.Value<int>();
                return value > 0 ? (int?)value : null;
            }

            if (token.Type == JTokenType.String && int.TryParse((string)token, out value) && value > 0)
            {
                return value;
            }

            return null;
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
            var payloadJson = payload.ToString(Formatting.None);
            var idleTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(idleTimeout);

                using (var response = await SendWithRetryAsync(
                    endpoint,
                    options.ApiKey,
                    payloadJson,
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
                                    var cacheReadTokens =
                                        TryExtractPositiveInt(usageObj["prompt_tokens_details"]?["cached_tokens"]) ??
                                        TryExtractPositiveInt(usageObj["cache_read_input_tokens"]) ??
                                        TryExtractPositiveInt(usageObj["prompt_cache_hit_tokens"]) ??
                                        0;
                                    var cacheWriteTokens =
                                        TryExtractPositiveInt(usageObj["cache_creation_input_tokens"]) ??
                                        TryExtractPositiveInt(usageObj["prompt_tokens_details"]?["cache_creation_tokens"]) ??
                                        0;
                                    var reasoningTokens =
                                        TryExtractPositiveInt(usageObj["completion_tokens_details"]?["reasoning_tokens"]) ??
                                        TryExtractPositiveInt(usageObj["reasoning_tokens"]) ??
                                        0;
                                    progress.Report(LlmStreamEvent.FromUsage(
                                        promptTokens,
                                        completionTokens,
                                        totalTokens,
                                        cacheReadTokens,
                                        cacheWriteTokens,
                                        reasoningTokens));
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

        private async Task<HttpResponseMessage> SendWithRetryAsync(
            Uri endpoint,
            string apiKey,
            string payloadJson,
            CancellationToken cancellationToken)
        {
            const int maxRetries = 2;
            var attempt = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint);
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                httpRequest.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

                try
                {
                    var response = await _client.SendAsync(
                        httpRequest,
                        HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken).ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                        return response;

                    if (attempt >= maxRetries || !IsTransientStatusCode((int)response.StatusCode))
                        return response;

                    var delay = GetRetryDelay(response, attempt);
                    response.Dispose();
                    httpRequest.Dispose();
                    attempt++;
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException) when (attempt < maxRetries && !cancellationToken.IsCancellationRequested)
                {
                    httpRequest.Dispose();
                    var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt));
                    attempt++;
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    httpRequest.Dispose();
                    throw;
                }
            }
        }

        private static bool IsTransientStatusCode(int statusCode)
        {
            return statusCode == 429 || statusCode == 502 || statusCode == 503 || statusCode == 504;
        }

        private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
        {
            var retryAfter = response.Headers.RetryAfter;
            if (retryAfter != null && retryAfter.Delta.HasValue)
            {
                var seconds = Math.Max(1.0, Math.Min(10.0, retryAfter.Delta.Value.TotalSeconds));
                return TimeSpan.FromSeconds(seconds);
            }
            return TimeSpan.FromSeconds(Math.Pow(2, attempt));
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
            else if (msg.Role == AgentRole.User && msg.Images != null && msg.Images.Count > 0)
            {
                var parts = new JArray();
                if (!string.IsNullOrEmpty(msg.Content))
                {
                    parts.Add(new JObject
                    {
                        ["type"] = "text",
                        ["text"] = msg.Content
                    });
                }

                foreach (var img in msg.Images)
                {
                    if (img == null || string.IsNullOrWhiteSpace(img.Base64Data))
                        continue;

                    parts.Add(new JObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JObject
                        {
                            ["url"] = img.ToDataUrl()
                        }
                    });
                }

                obj["content"] = parts.Count > 0 ? (JToken)parts : (msg.Content ?? string.Empty);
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