using Agent.View.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.View.Services
{
    public interface IAiService
    {
        Task<string[]> GetModelsAsync(AiSetting setting);
        Task<string> SendMessageAsync(AiSetting setting, string userMessage, CancellationToken token = default(CancellationToken));
        Task SendMessageStreamAsync(AiSetting setting, string userMessage, IProgress<string> progress,
            CancellationToken token = default(CancellationToken));
    }
    public class AiService : IAiService, IDisposable
    {

        private readonly HttpClient client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        public async Task<string[]> GetModelsAsync(AiSetting setting)
        {
            if (setting == null)
                throw new ArgumentException(nameof(setting));
            if (!Uri.TryCreate(setting.BaseUrl?.Trim(), UriKind.Absolute, out var baseUri)
                || (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp))
            {
                throw new ArgumentException(
                       "请填写有效的 HTTP 或 HTTPS API 地址。");
            }
            if (string.IsNullOrWhiteSpace(setting.ApiKey))
                throw new ArgumentException("填写ApiKey");
            if (setting.TimeOutSeconds <= 0)
                throw new ArgumentException("超时时间大于0");
            var prefix = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/");
            var endpoint = BuildEndpoint(setting.BaseUrl, "models");
            using (var timeout = new CancellationTokenSource())
            using (var request = new HttpRequestMessage(HttpMethod.Get, endpoint))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(setting.TimeOutSeconds));
                request.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", setting.ApiKey.Trim());
                using (var response =
                    await client.SendAsync(request, timeout.Token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new HttpRequestException($"获取模型失败：HTTP{(int)response.StatusCode}" + response.ReasonPhrase);
                    }
                    var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var root = JObject.Parse(json);
                    var data = root["data"] as JArray;

                    if (data == null)
                    {
                        throw new InvalidOperationException("没有data数组");
                    }
                    return data.OfType<JObject>()
                          .Select(item => (string)item["id"])
                          .Where(id => !string.IsNullOrWhiteSpace(id))
                          .Distinct(StringComparer.Ordinal)
                          .OrderBy(id => id, StringComparer.Ordinal)
                          .ToArray();
                }
            }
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

        public async Task<string> SendMessageAsync(
                    AiSetting setting,
                    string userMessage,
             CancellationToken cancellationToken = default(CancellationToken))
        {
            if (setting == null)
                throw new ArgumentNullException(nameof(setting));
            if (string.IsNullOrWhiteSpace(userMessage))
                throw new ArgumentException("请输入消息。", nameof(userMessage));
            if (string.IsNullOrWhiteSpace(setting.ModelId))
                throw new ArgumentException("请先在设置中选择模型。");
            if (setting.TimeOutSeconds <= 0)
                throw new ArgumentException("超时时间必须大于 0。");
            var endpoint = BuildEndpoint(setting.BaseUrl, "chat/completions");
            var payload = new
            {
                model = setting.ModelId,
                messages = new[]
                {
                    new
                    {
                        role = "user",
                        content = userMessage
                    }
                },
                stream = false,
            };
            using (var timeout = CancellationTokenSource.
                CreateLinkedTokenSource(cancellationToken))
            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(setting.TimeOutSeconds));
                request.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", setting.ApiKey.Trim());
                request.Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
                using (var response = await client.
                    SendAsync(request, timeout.Token).ConfigureAwait(false))
                {
                    var responseText = await response.Content.
                        ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new HttpRequestException(
                            $"对话请求失败：HTTP {(int)response.StatusCode} " +
                            $"{response.ReasonPhrase}\n{responseText}");
                    }
                    var root = JObject.Parse(responseText);
                    var choices = root["choices"] as JArray;
                    var firstChoice = choices != null && choices.Count > 0 ? choices[0] as JObject : null;
                    var message = firstChoice?["message"] as JObject;
                    var contentToken = message?["content"];
                    var content = contentToken != null && contentToken.Type == JTokenType.String
                        ? (string)contentToken
                        : null;

                    if (string.IsNullOrWhiteSpace(content))
                        throw new InvalidOperationException("模型返回了空回复。");

                    return content;
                }

            }
        }
        public async Task SendMessageStreamAsync(AiSetting setting, string userMessage,
            IProgress<string> progress, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (setting == null)
                throw new ArgumentNullException(nameof(setting));

            if (progress == null)
                throw new ArgumentNullException(nameof(progress));

            if (string.IsNullOrWhiteSpace(userMessage))
                throw new ArgumentException("请输入消息。", nameof(userMessage));

            if (string.IsNullOrWhiteSpace(setting.ApiKey))
                throw new ArgumentException("请先填写 API Key。");

            if (string.IsNullOrWhiteSpace(setting.ModelId))
                throw new ArgumentException("请先选择模型。");

            if (setting.TimeOutSeconds <= 0)
                throw new ArgumentException("超时时间必须大于 0。");

            var endpoint = BuildEndpoint(setting.BaseUrl, "chat/completions");
            var payload = new
            {
                model = setting.ModelId,
                messages = new[]
                {
                    new
                    {
                        role = "user",
                        content = userMessage,
                    },
                },
                stream = true,
            };
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(setting.TimeOutSeconds));
                request.Headers.Authorization = new
                    AuthenticationHeaderValue("Bearer", setting.ApiKey.Trim());
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                request.Content = new StringContent(
                    JsonConvert.SerializeObject(payload), Encoding.UTF8,
                    "application/json");
                using (var response = await client.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        var errorBody = await response.Content
                            .ReadAsStringAsync()
                            .ConfigureAwait(false);

                        throw new HttpRequestException(
                            $"对话请求失败：HTTP {(int)response.StatusCode} " +
                            $"{response.ReasonPhrase}\n{errorBody}");
                    }
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    using (timeout.Token.Register(() => stream.Dispose()))
                    {
                        var receivedFinishReason = false;
                        try
                        {
                            string line;
                            while ((line = await reader.ReadLineAsync()
                                .ConfigureAwait(false)) != null)
                            {
                                timeout.Token.ThrowIfCancellationRequested();

                                // 忽略空行、注释及其他非 data 行
                                if (!line.StartsWith("data:", StringComparison.Ordinal))
                                    continue;
                                var data = line.Substring("data:".Length).Trim();
                                if (string.IsNullOrEmpty(data))
                                    continue;
                                // OpenAI 兼容接口常用的流结束标记
                                if (string.Equals(data, "[DONE]", StringComparison.OrdinalIgnoreCase))
                                    return;
                                // 忽略非 JSON 对象的心跳/扩展事件
                                if (!data.StartsWith("{", StringComparison.Ordinal))
                                    continue;

                                var json = JObject.Parse(data);

                                // 部分接口会在流中返回 error 对象
                                var errorToken = json["error"];
                                if (errorToken != null && errorToken.Type != JTokenType.Null)
                                {
                                    var errMsg = errorToken is JObject errObj
                                        ? (string)errObj["message"] ?? errObj.ToString(Formatting.None)
                                        : errorToken.ToString();
                                    throw new InvalidOperationException("模型服务返回错误：" + errMsg);
                                }

                                // 末尾 usage 统计帧常见 choices 为空数组 []，需安全跳过，避免索引越界
                                var choices = json["choices"] as JArray;
                                if (choices == null || choices.Count == 0)
                                    continue;

                                var firstChoice = choices[0] as JObject;
                                if (firstChoice == null)
                                    continue;

                                var finishToken = firstChoice["finish_reason"];
                                if (finishToken != null &&
                                    finishToken.Type == JTokenType.String &&
                                    !string.IsNullOrEmpty((string)finishToken))
                                {
                                    receivedFinishReason = true;
                                }

                                // 部分服务在结束帧会返回 "delta": null（JValue），不能直接按对象索引
                                var delta = firstChoice["delta"] as JObject;
                                if (delta == null)
                                    continue;

                                var contentToken = delta["content"];
                                if (contentToken != null && contentToken.Type == JTokenType.String)
                                {
                                    var content = (string)contentToken;
                                    if (!string.IsNullOrEmpty(content))
                                    {
                                        progress.Report(content);
                                    }
                                }
                            }

                            // 正常读取结束前若恰好发生取消，仍按取消处理。
                            timeout.Token.ThrowIfCancellationRequested();
                        }
                        catch (IOException) when (receivedFinishReason && !timeout.IsCancellationRequested)
                        {
                            // 已收到 finish_reason 后对端提前断开连接，视为正常完成
                            return;
                        }
                        catch (Exception) when (timeout.IsCancellationRequested)
                        {
                            throw new OperationCanceledException(
                                "流式请求已取消或超时。",
                                timeout.Token);
                        }
                    }
                }
            }


        }
        public void Dispose()
        {
            client.Dispose();
        }


    }
}
