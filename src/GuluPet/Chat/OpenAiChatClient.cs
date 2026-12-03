using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GuluPet.Core;

namespace GuluPet.Chat
{
    /// <summary>
    /// OpenAI 兼容的 Chat Completions 客户端（/v1/chat/completions）。
    /// 只做"按用户自己配置的地址与 Key 发一个请求"这一件事，不内置任何服务端、不上报遥测。
    /// 兼容 OpenAI / DeepSeek / Moonshot / 本地网关等一切符合该协议的实现。
    /// </summary>
    public class OpenAiChatClient
    {
        private static readonly HttpClient Http = CreateClient();

        private readonly string _endpoint;
        private readonly string _apiKey;
        private readonly string _model;
        private readonly int _maxTokens;

        public string Model { get { return _model; } }

        private static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GuluPet/1.0");
            return c;
        }

        public OpenAiChatClient(string baseUrl, string apiKey, string model, int maxTokens)
        {
            _endpoint = NormalizeEndpoint(baseUrl);
            _apiKey = apiKey ?? "";
            _model = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model.Trim();
            _maxTokens = Math.Max(32, Math.Min(512, maxTokens));
        }

        /// <summary>把用户填的地址补全成完整的 chat/completions 端点。</summary>
        public static string NormalizeEndpoint(string baseUrl)
        {
            var url = (baseUrl ?? "").Trim();
            if (url.Length == 0) return "";
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
            url = url.TrimEnd('/');
            if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return url;
            if (url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) return url + "/chat/completions";
            return url + "/v1/chat/completions";
        }

        public async Task<string> CompleteAsync(string systemPrompt, IReadOnlyList<ChatMessage> history,
            CancellationToken token)
        {
            if (string.IsNullOrEmpty(_endpoint)) throw new ChatApiException("还没有填写接口地址");

            var messages = new List<object>();
            if (!string.IsNullOrWhiteSpace(systemPrompt))
                messages.Add(new { role = "system", content = systemPrompt });
            foreach (var m in history)
            {
                var role = m.IsUser ? "user" : "assistant";
                messages.Add(new { role = role, content = m.Text ?? "" });
            }

            var payload = new
            {
                model = _model,
                messages = messages,
                max_tokens = _maxTokens,
                temperature = 0.7,
                stream = false
            };

            using (var req = new HttpRequestMessage(HttpMethod.Post, _endpoint))
            {
                if (!string.IsNullOrEmpty(_apiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
                req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                HttpResponseMessage resp;
                try
                {
                    resp = await Http.SendAsync(req, token).ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                    throw new ChatApiException("请求超时了，检查一下网络或接口地址");
                }
                catch (Exception ex)
                {
                    throw new ChatApiException("连不上接口：" + ex.Message);
                }

                using (resp)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        var brief = body.Length > 160 ? body.Substring(0, 160) : body;
                        throw new ChatApiException("接口返回 " + (int)resp.StatusCode + "：" + brief);
                    }
                    return ParseContent(body);
                }
            }
        }

        private static string ParseContent(string body)
        {
            try
            {
                using (var doc = JsonDocument.Parse(body))
                {
                    var root = doc.RootElement;
                    if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array &&
                        choices.GetArrayLength() > 0)
                    {
                        var first = choices[0];
                        if (first.TryGetProperty("message", out var message) &&
                            message.TryGetProperty("content", out var content) &&
                            content.ValueKind == JsonValueKind.String)
                        {
                            var text = content.GetString();
                            if (string.IsNullOrWhiteSpace(text)) throw new ChatApiException("接口返回了空回复");
                            return text.Trim();
                        }
                    }
                    // 有些网关把错误放在 200 里
                    if (root.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg))
                        throw new ChatApiException("接口报错：" + msg.GetString());
                }
            }
            catch (ChatApiException) { throw; }
            catch (Exception ex)
            {
                Log.Warn("解析对话响应失败: " + ex.Message);
            }
            throw new ChatApiException("看不懂接口返回的内容");
        }
    }

    public class ChatApiException : Exception
    {
        public ChatApiException(string message) : base(message) { }
    }
}
