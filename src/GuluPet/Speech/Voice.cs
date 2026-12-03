using System;
using System.Reflection;
using GuluPet.Core;

namespace GuluPet.Speech
{
    /// <summary>
    /// 语音朗读：走 Windows 自带的 SAPI（COM 晚绑定），不需要任何 NuGet 包、不联网。
    /// SAPI 不可用（精简系统/未装语音包）时静默失败，功能开关保持可用。
    /// </summary>
    public static class Voice
    {
        private static object _voice;
        private static Type _type;
        private static bool _failed;

        public static bool Available
        {
            get
            {
                EnsureCreated();
                return _voice != null;
            }
        }

        private static void EnsureCreated()
        {
            if (_voice != null || _failed) return;
            try
            {
                _type = Type.GetTypeFromProgID("SAPI.SpVoice");
                if (_type == null) { _failed = true; return; }
                _voice = Activator.CreateInstance(_type);
                if (_voice == null) _failed = true;
            }
            catch (Exception ex)
            {
                Log.Warn("初始化语音失败: " + ex.Message);
                _failed = true;
            }
        }

        /// <summary>朗读一句短话（异步入队，不阻塞界面）。</summary>
        public static void Speak(string text, int rate = 0)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            EnsureCreated();
            if (_voice == null) return;
            try
            {
                // 1 = SVSFlagsAsync，避免阻塞 UI 线程
                _type.InvokeMember("Speak", BindingFlags.InvokeMethod, null, _voice,
                    new object[] { text, 1 });
                if (rate != 0)
                {
                    try
                    {
                        _type.InvokeMember("Rate", BindingFlags.SetProperty, null, _voice, new object[] { rate });
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("朗读失败: " + ex.Message);
                _failed = true;
            }
        }

        public static void Stop()
        {
            if (_voice == null) return;
            try
            {
                // 2 = SVSFPurgeBeforeSpeak
                _type.InvokeMember("Speak", BindingFlags.InvokeMethod, null, _voice, new object[] { "", 3 });
            }
            catch { }
        }

        /// <summary>朗读前把气泡/语录里的表情符号与括号说明清掉，念起来自然些。</summary>
        public static string CleanForSpeech(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new System.Text.StringBuilder(text.Length);
            bool inBracket = false;
            foreach (var ch in text)
            {
                if (ch == '（' || ch == '(') { inBracket = true; continue; }
                if (ch == '）' || ch == ')') { inBracket = false; continue; }
                if (inBracket) continue;

                bool isPunct = ch == '…' || ch == '.' || ch == '·' || ch == '~' || ch == '～' ||
                               ch == '，' || ch == ',' || ch == '、';
                if (isPunct)
                {
                    // 连续标点只留一个逗号，避免念出"逗号逗号"
                    if (sb.Length > 0 && sb[sb.Length - 1] != '，' && sb[sb.Length - 1] != '。') sb.Append('，');
                    continue;
                }
                sb.Append(ch);
            }
            // 去掉首尾多余的逗号
            var s = sb.ToString().Trim('，', ' ', '\t');
            return s;
        }
    }
}
