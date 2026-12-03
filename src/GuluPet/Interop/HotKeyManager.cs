using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using GuluPet.Core;

namespace GuluPet.Interop
{
    /// <summary>
    /// 全局快捷键：用 RegisterHotKey 注册，消息走自己的隐藏窗口。
    /// 注册失败（被别的程序占用 / 非法组合）会记录下来并通过 Errors 暴露给设置页，
    /// 绝不静默失败——用户至少能看到"这个键没生效，换一个"。
    /// </summary>
    public static class HotKeyManager
    {
        private const int WM_HOTKEY = 0x0312;
        private const int IdBase = 0x5A00;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [Flags]
        private enum Mod : uint
        {
            Alt = 0x0001,
            Control = 0x0002,
            Shift = 0x0004,
            Win = 0x0008,
            NoRepeat = 0x4000
        }

        public class Binding
        {
            public string Action;
            public string Label;
            public string Gesture;
            public int Id;
            public bool Registered;
            public string Error;
        }

        private static readonly List<Binding> _bindings = new List<Binding>();
        private static HwndSource _source;
        private static int _nextId = IdBase + 1;

        /// <summary>某个动作被按下（参数是动作 id：summon / pomodoro / todo / capture / pin）。</summary>
        public static event Action<string> Pressed;

        public static IReadOnlyList<Binding> Bindings { get { return _bindings; } }

        public static void Init()
        {
            if (_source != null) return;
            try
            {
                var p = new HwndSourceParameters("GuluPet.HotKeySink")
                {
                    Width = 0,
                    Height = 0,
                    PositionX = -32000,
                    PositionY = -32000,
                    WindowStyle = 0,
                    ExtendedWindowStyle = 0x00000080 // WS_EX_TOOLWINDOW
                };
                _source = new HwndSource(p);
                _source.AddHook(WndProc);
            }
            catch (Exception ex)
            {
                Log.Warn("创建快捷键消息窗口失败: " + ex.Message);
            }
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                foreach (var b in _bindings)
                {
                    if (b.Id == id)
                    {
                        handled = true;
                        try { if (Pressed != null) Pressed(b.Action); }
                        catch (Exception ex) { Log.Warn("快捷键处理失败: " + ex.Message); }
                        return IntPtr.Zero;
                    }
                }
            }
            return IntPtr.Zero;
        }

        /// <summary>按设置重新注册全部热键（先全部注销）。</summary>
        public static void Apply(AppSettings settings)
        {
            UnregisterAll();
            _bindings.Clear();
            if (settings == null || !settings.HotKeysEnabled) return;
            if (_source == null) Init();
            if (_source == null) return;

            Register("capture", Core.I18n.Translate("截图"), settings.HotKeyCapture);
            Register("pin", Core.I18n.Translate("贴图"), settings.HotKeyPin);
            Register("summon", Core.I18n.Translate("召唤 / 收起宠物"), settings.HotKeySummon);
            Register("pomodoro", Core.I18n.Translate("打开番茄钟"), settings.HotKeyPomodoro);
            Register("todo", Core.I18n.Translate("打开待办"), settings.HotKeyTodo);
        }

        private static void Register(string action, string label, string gesture)
        {
            var b = new Binding { Action = action, Label = label, Gesture = gesture };
            _bindings.Add(b);
            if (string.IsNullOrWhiteSpace(gesture)) { b.Error = Core.I18n.Translate("未设置"); return; }

            uint mods, vk;
            string why;
            if (!TryParse(gesture, out mods, out vk, out why))
            {
                b.Error = why;
                Log.Warn("快捷键 " + action + " 无法解析：" + gesture + " (" + why + ")");
                return;
            }

            b.Id = _nextId++;
            try
            {
                if (RegisterHotKey(_source.Handle, b.Id, mods | (uint)Mod.NoRepeat, vk))
                {
                    b.Registered = true;
                }
                else
                {
                    int err = Marshal.GetLastWin32Error();
                    b.Error = err == 1409
                    ? (Core.I18n.IsEnglish ? "taken by another app" : "已被其他程序占用")
                    : (Core.I18n.IsEnglish ? "register failed, code " + err : "注册失败，错误码 " + err);
                    Log.Warn("注册快捷键失败 " + gesture + " : " + b.Error);
                }
            }
            catch (Exception ex)
            {
                b.Error = ex.Message;
            }
        }

        public static void UnregisterAll()
        {
            if (_source == null) return;
            foreach (var b in _bindings)
            {
                if (b.Registered)
                {
                    try { UnregisterHotKey(_source.Handle, b.Id); } catch { }
                }
            }
            _bindings.Clear();
        }

        /// <summary>把 "Ctrl+Alt+G" 这类描述解析成 win32 的 modifier + virtual key。</summary>
        public static bool TryParse(string gesture, out uint modifiers, out uint vk, out string error)
        {
            modifiers = 0;
            vk = 0;
            error = null;
            if (string.IsNullOrWhiteSpace(gesture)) { error = Core.I18n.IsEnglish ? "empty" : "为空"; return false; }

            var parts = gesture.Replace("＋", "+").Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) { error = Core.I18n.IsEnglish ? "empty" : "为空"; return false; }

            for (int i = 0; i < parts.Length; i++)
            {
                var token = parts[i].Trim();
                if (token.Length == 0) continue;
                bool last = i == parts.Length - 1;

                if (!last)
                {
                    switch (token.ToLowerInvariant())
                    {
                        case "ctrl": case "control": modifiers |= (uint)Mod.Control; break;
                        case "alt": modifiers |= (uint)Mod.Alt; break;
                        case "shift": modifiers |= (uint)Mod.Shift; break;
                        case "win": case "windows": modifiers |= (uint)Mod.Win; break;
                        default: error = (Core.I18n.IsEnglish ? "unknown modifier " : "无法识别的修饰键 ") + token; return false;
                    }
                    continue;
                }

                var key = NormalizeKeyName(token);
                Key parsed;
                if (!Enum.TryParse(key, true, out parsed))
                {
                    error = (Core.I18n.IsEnglish ? "unknown key " : "无法识别的按键 ") + token;
                    return false;
                }
                int code = KeyInterop.VirtualKeyFromKey(parsed);
                if (code <= 0) { error = (Core.I18n.IsEnglish ? "unknown key " : "无法识别的按键 ") + token; return false; }
                vk = (uint)code;
            }

            if (vk == 0) { error = Core.I18n.IsEnglish ? "missing main key" : "缺少主键"; return false; }
            return true;
        }

        /// <summary>常用键名别名 → WPF Key 名称。</summary>
        public static string NormalizeKeyName(string name)
        {
            switch ((name ?? "").Trim().ToUpperInvariant())
            {
                case "PRINTSCREEN": case "PRTSC": case "SNAPSHOT": return "Snapshot";
                case "ESC": return "Escape";
                case "DEL": return "Delete";
                case "INS": return "Insert";
                case "RETURN": return "Enter";
                case "SPACE": return "Space";
                case "PGUP": return "PageUp";
                case "PGDN": return "PageDown";
                default:
                    var n = name.Trim();
                    if (n.Length == 1 && char.IsLetter(n[0])) return n.ToUpperInvariant();
                    return n;
            }
        }

        /// <summary>把按键文本规范化成 "Ctrl+Alt+G" 形式，便于显示与保存。</summary>
        public static string Normalize(string gesture)
        {
            uint mods, vk;
            string why;
            if (!TryParse(gesture, out mods, out vk, out why)) return (gesture ?? "").Trim();
            var sb = new System.Text.StringBuilder();
            if ((mods & (uint)Mod.Control) != 0) sb.Append("Ctrl+");
            if ((mods & (uint)Mod.Alt) != 0) sb.Append("Alt+");
            if ((mods & (uint)Mod.Shift) != 0) sb.Append("Shift+");
            if ((mods & (uint)Mod.Win) != 0) sb.Append("Win+");
            var key = KeyInterop.KeyFromVirtualKey((int)vk);
            sb.Append(key.ToString());
            return sb.ToString();
        }

        /// <summary>给设置页用的一行摘要。</summary>
        public static string Describe()
        {
            bool en = Core.I18n.IsEnglish;
            if (_bindings.Count == 0) return en ? "Disabled" : "未启用";
            int ok = 0;
            var bad = new List<string>();
            foreach (var b in _bindings)
            {
                if (b.Registered) ok++;
                else bad.Add(en
                    ? b.Label + " (" + (b.Error ?? "not active") + ")"
                    : b.Label + "（" + (b.Error ?? "未生效") + "）");
            }
            if (bad.Count == 0)
                return en ? ok + " hotkeys active" : "已启用 " + ok + " 个";
            return en
                ? ok + " active, " + bad.Count + " failed: " + string.Join("; ", bad.ToArray())
                : "已启用 " + ok + " 个，" + bad.Count + " 个失败：" + string.Join("；", bad.ToArray());
        }
    }
}
