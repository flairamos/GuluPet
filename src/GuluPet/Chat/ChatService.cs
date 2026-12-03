using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GuluPet.Core;

namespace GuluPet.Chat
{
    /// <summary>
    /// 对话服务：决定用"内置技能"还是"用户配置的 OpenAI 兼容接口"来回复，
    /// 维护本地历史（仅存本机），并把回复拆成"气泡精简版"和"聊天窗口完整版"。
    /// </summary>
    public class ChatService
    {
        private const int MaxStored = 200;
        private const int MaxContext = 16;      // 发给接口的历史条数
        private const int BubbleMax = 34;       // 气泡里最多显示多少字

        private readonly SkillEngine _skills = new SkillEngine();
        private List<ChatMessage> _history = new List<ChatMessage>();

        public IReadOnlyList<ChatMessage> History { get { return _history; } }

        public bool ApiConfigured
        {
            get
            {
                var c = App.Settings.Current;
                return !string.IsNullOrWhiteSpace(c.ApiBaseUrl) && !string.IsNullOrWhiteSpace(c.ApiModel);
            }
        }

        /// <summary>当前实际使用的后端标签，显示在聊天窗口顶部。</summary>
        public string BackendLabel
        {
            get
            {
                var c = App.Settings.Current;
                if (c.ChatBackend == "skill") return "内置技能";
                if (c.ChatBackend == "api")
                    return ApiConfigured ? "接口 · " + c.ApiModel : "接口未配置";
                return ApiConfigured ? "接口 · " + c.ApiModel : "内置技能";
            }
        }

        public void Load()
        {
            try
            {
                var data = Json.Load(AppPaths.ChatHistoryFile, new ChatHistoryFile());
                _history = (data == null || data.Messages == null) ? new List<ChatMessage>() : data.Messages;
                if (_history.Count > MaxStored) _history.RemoveRange(0, _history.Count - MaxStored);
            }
            catch (Exception ex)
            {
                Log.Warn("读取对话历史失败: " + ex.Message);
                _history = new List<ChatMessage>();
            }
        }

        public void Save()
        {
            try { Json.Save(AppPaths.ChatHistoryFile, new ChatHistoryFile { Messages = _history }); }
            catch (Exception ex) { Log.Warn("保存对话历史失败: " + ex.Message); }
        }

        public void Clear()
        {
            _history.Clear();
            Save();
        }

        /// <summary>主人主动说话 → 返回回复（同时写入历史）。</summary>
        public async Task<ChatReply> SendAsync(string text, CancellationToken token)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return new ChatReply { Full = "嗯？", Short = "嗯？", Backend = "skill" };

            _history.Add(new ChatMessage { Role = "user", Text = text, AtLocal = DateTime.Now });
            Trim();

            var reply = await ReplyAsync(text, token).ConfigureAwait(false);

            _history.Add(new ChatMessage { Role = "assistant", Text = reply.Full, AtLocal = DateTime.Now });
            Trim();
            Save();
            return reply;
        }

        /// <summary>宠物主动说一句（不触发后端），用于问候/提醒。</summary>
        public void AddPetMessage(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            _history.Add(new ChatMessage { Role = "assistant", Text = text, AtLocal = DateTime.Now });
            Trim();
            Save();
        }

        private void Trim()
        {
            if (_history.Count > MaxStored) _history.RemoveRange(0, _history.Count - MaxStored);
        }

        private async Task<ChatReply> ReplyAsync(string text, CancellationToken token)
        {
            var c = App.Settings.Current;
            bool wantApi = c.ChatBackend == "api" || (c.ChatBackend == "auto" && ApiConfigured);

            if (!wantApi)
            {
                var s = _skills.Reply(text);
                return new ChatReply { Full = s, Short = MakeShort(s), Backend = "skill" };
            }

            if (!ApiConfigured)
            {
                return new ChatReply
                {
                    Full = "接口还没配置好，先去「设置 · 对话」里填地址和模型吧。",
                    Short = "接口还没配置好呢。",
                    Backend = "skill",
                    IsError = true
                };
            }

            try
            {
                var client = new OpenAiChatClient(c.ApiBaseUrl, SecretStore.Unprotect(c.ApiKey), c.ApiModel, c.ApiMaxTokens);
                string full = await client.CompleteAsync(BuildSystemPrompt(), BuildContext(), token).ConfigureAwait(false);
                full = Sanitize(full);
                return new ChatReply { Full = full, Short = MakeShort(full), Backend = "api" };
            }
            catch (ChatApiException ex)
            {
                Log.Warn("对话接口失败: " + ex.Message);
                var fallback = _skills.Reply(text);
                return new ChatReply
                {
                    Full = fallback + "\n\n（接口没接通：" + ex.Message + "）",
                    Short = MakeShort(fallback),
                    Backend = "skill",
                    IsError = true
                };
            }
            catch (Exception ex)
            {
                Log.Error("对话失败", ex);
                var fallback = _skills.Reply(text);
                return new ChatReply { Full = fallback, Short = MakeShort(fallback), Backend = "skill", IsError = true };
            }
        }

        private List<ChatMessage> BuildContext()
        {
            var list = new List<ChatMessage>();
            int start = Math.Max(0, _history.Count - 1 - MaxContext);   // 不含刚加入的这条
            for (int i = start; i < _history.Count - 1; i++) list.Add(_history[i]);
            list.Add(_history[_history.Count - 1]);
            return list;
        }

        private string BuildSystemPrompt()
        {
            var c = App.Settings.Current;
            if (!string.IsNullOrWhiteSpace(c.ChatSystemPrompt)) return c.ChatSystemPrompt.Trim();

            var name = string.IsNullOrWhiteSpace(c.PetName) ? "咕噜" : c.PetName;
            return "你是桌面宠物「" + name + "」，一只有点黏人、说话温柔的小家伙，住在用户的电脑屏幕角落。" +
                   "用中文口语回答，只说一到两句，总字数不超过 40 个字。" +
                   "不要用列表、不要用 markdown、不要提自己是 AI 或语言模型。" +
                   "不知道的事就坦白说不知道，并顺势把话题带回陪伴与关心。";
        }

        /// <summary>去掉 markdown 痕迹与多余换行，保证气泡与聊天窗口都干净。</summary>
        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("**", "").Replace("`", "").Replace("#", "");
            s = s.Replace("\r\n", "\n").Trim();
            if (s.Length > 400) s = s.Substring(0, 400);
            return s;
        }

        /// <summary>取第一条句子作为气泡内容，超长再截断。</summary>
        public static string MakeShort(string full)
        {
            if (string.IsNullOrEmpty(full)) return "……";
            var s = full.Replace("\r", "").Trim();
            foreach (var sep in new[] { "\n", "。", "！", "？", "!", "?" })
            {
                int idx = s.IndexOf(sep, StringComparison.Ordinal);
                if (idx > 6 && idx < 40) { s = s.Substring(0, idx + 1); break; }
            }
            if (!App.Settings.Current.ChatBubbleShort) return SkillEngine.Clip(s, 60);
            return SkillEngine.Clip(s, BubbleMax);
        }
    }
}
