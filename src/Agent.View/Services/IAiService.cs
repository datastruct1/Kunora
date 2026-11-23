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
                    var content = (string)root["choices"]?[0]?["message"]["content"];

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
                                if (data == "[DONE]")
                                    return;
                                var json = JObject.Parse(data);
                                // 常见格式：
                                // choices[0].delta.content
                                var content = (string)json["choices"]?[0]?["delta"]?["content"];

                                if (!string.IsNullOrEmpty(content))
                                {
                                    progress.Report(content);
                                }
                            }

                            // 正常读取结束前若恰好发生取消，仍按取消处理。
                            timeout.Token.ThrowIfCancellationRequested();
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
