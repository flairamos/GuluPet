using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GuluPet.Core
{
    /// <summary>
    /// 界面文案（i18n）。
    ///
    /// 两种机制：
    ///  1) T(key)：代码里主动取词（菜单、托盘、通知等非 WPF 文本）。
    ///  2) Translate/Apply：把窗口里出现的**任何**中文按词表换成英文——
    ///     XAML 静态文案与运行时拼接的文案都覆盖，不需要逐处改造界面。
    ///
    /// 词表在 assets/i18n.en.json（438 条），由 tools/build_i18n.py 生成。
    /// </summary>
    public static class I18n
    {
        public static bool IsEnglish
        {
            get
            {
                return App.Settings != null &&
                       string.Equals(App.Settings.Current.Lang, "en", StringComparison.OrdinalIgnoreCase);
            }
        }

        // ---------------- 机制 1：主动取词 ----------------
        private static readonly Dictionary<string, string[]> Keys = new Dictionary<string, string[]>
        {
            { "menu.chat",          new[] { "和我聊聊…",     "Chat with me…" } },
            { "menu.todo",          new[] { "待办…",         "To-dos…" } },
            { "menu.clipboard",     new[] { "剪贴板…",       "Clipboard…" } },


            { "menu.noise_play",    new[] { "播放白噪音",    "Play white noise" } },
            { "menu.noise_stop",    new[] { "停止白噪音",    "Stop white noise" } },
            { "menu.alarm",         new[] { "闹钟…",         "Alarms…" } },
            { "menu.focus",         new[] { "番茄钟…",       "Pomodoro…" } },
            { "menu.profile",       new[] { "我的档案…",     "My profile…" } },
            { "menu.profile2",      new[] { "宠物档案",      "Profile" } },
            { "menu.settings",      new[] { "设置…",         "Settings…" } },
            { "menu.stash",         new[] { "文件箱…",       "Stash…" } },
            { "menu.organize",      new[] { "桌面整理",      "Tidy up" } },
            { "menu.organize_now",  new[] { "立即整理桌面…", "Tidy desktop now…" } },
            { "menu.organize_undo", new[] { "撤销上次整理",  "Undo last tidy" } },
            { "menu.organize_rule", new[] { "整理规则设置…", "Tidy rules…" } },
            { "menu.interact",      new[] { "互动",          "Interact" } },
            { "menu.pat",           new[] { "摸摸头",        "Pat head" } },
            { "menu.feed",          new[] { "喂食",          "Feed" } },
            { "menu.skins",         new[] { "装扮",          "Outfits" } },
            { "menu.skin_manage",   new[] { "形象管理…",     "Manage skins…" } },
            { "menu.quick",         new[] { "快捷目录",      "Quick folders" } },
            { "menu.quick_empty",   new[] { "（还没有收藏）", "(nothing yet)" } },
            { "menu.quick_manage",  new[] { "管理快捷目录…", "Manage quick folders…" } },
            { "menu.workmode",      new[] { "工作模式",      "Work mode" } },
            { "menu.hide_pet",      new[] { "让咕噜躲起来",  "Hide Gulu" } },
            { "menu.show_pet",      new[] { "叫咕噜出来",    "Show Gulu" } },
            { "menu.in_tray",       new[] { "托盘找回",      "in tray" } },
            { "menu.not_set",       new[] { "未设置",        "none" } },
            { "menu.clickthrough_off", new[] { "关闭鼠标穿透", "Disable click-through" } },
            { "menu.quit",          new[] { "退出",          "Quit" } },
            { "unit.min",           new[] { " 分钟",         " min" } },
            { "unit.open_tasks",    new[] { " 条未完成",     " open" } },
            { "unit.items",         new[] { " 项",           "" } },
            { "tray.tip",           new[] { "咕噜桌宠",      "Gulu Desktop Pet" } },
            { "status.showing",     new[] { "显示中",        "Shown" } },
            { "status.working",     new[] { "播放中",        "Playing" } },
            { "status.open",        new[] { "未开启",        "Off" } },
            { "status.using",       new[] { "使用中",        "In use" } },
        };

        public static string T(string key, string fallback = null)
        {
            string[] pair;
            if (!Keys.TryGetValue(key, out pair) || pair == null || pair.Length < 2)
                return fallback ?? key;
            return IsEnglish ? pair[1] : pair[0];
        }

        /// <summary>英文下把默认名「咕噜」显示成 Gulu（用户自己起的名字保持原样）。</summary>
        public static string PetName(string name)
        {
            if (!IsEnglish) return string.IsNullOrWhiteSpace(name) ? "咕噜" : name;
            if (string.IsNullOrWhiteSpace(name)) return "Gulu";
            return name == "咕噜" ? "Gulu" : name;
        }

        /// <summary>日期格式按语言切换（中文的「M月d日」在英文下换成「MMM d」）。</summary>
        public static string DateFmt(string zhFormat)
        {
            if (!IsEnglish) return zhFormat ?? "";
            switch (zhFormat)
            {
                case "M月d日 HH:mm": return "MMM d HH:mm";
                case "M月d日": return "MMM d";
                case "yyyy年M月d日": return "MMM d, yyyy";
                case "yyyy年M月d日 HH:mm": return "MMM d, yyyy HH:mm";
                default: return zhFormat ?? "";
            }
        }

        /// <summary>按语言格式化日期：英文走 InvariantCulture，避免中文区域把 MMM 渲染成「12月」。</summary>
        public static string FormatDate(DateTime d, string zhFormat)
        {
            var fmt = DateFmt(zhFormat);
            return d.ToString(fmt, IsEnglish
                ? System.Globalization.CultureInfo.InvariantCulture
                : System.Globalization.CultureInfo.CurrentCulture);
        }

        /// <summary>同上，可空时间。</summary>
        public static string FormatDate(DateTime? d, string zhFormat)
        {
            return d.HasValue ? FormatDate(d.Value, zhFormat) : "";
        }

        // ---------------- 机制 2：整界面替换 ----------------
        private static Dictionary<string, string> _phrase;
        private static Dictionary<char, List<KeyValuePair<string, string>>> _byFirstChar;
        private static readonly Dictionary<string, string> Memo = new Dictionary<string, string>(StringComparer.Ordinal);
        private static bool _loadFailed;

        private static readonly char[] CjkProbe = { '的', '了', '在', '是', '我', '你' };

        /// <summary>是否含有中文（用于快速跳过）。</summary>
        public static bool HasChinese(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (var ch in s)
                if (ch >= 0x4E00 && ch <= 0x9FFF) return true;
            return false;
        }

        private static void EnsurePhrases()
        {
            if (_phrase != null || _loadFailed) return;
            try
            {
                var json = Pet.SkinLibrary.ReadResourceText("assets/i18n.en.json");
                if (string.IsNullOrEmpty(json)) { _loadFailed = true; return; }
                var doc = Json.LoadFromText<PhraseFile>(json);
                if (doc == null || doc.Phrases == null) { _loadFailed = true; return; }

                _phrase = new Dictionary<string, string>(doc.Phrases, StringComparer.Ordinal);

                // 按首字符分组，组内按长度从长到短：每段只需比对少量候选
                _byFirstChar = new Dictionary<char, List<KeyValuePair<string, string>>>();
                foreach (var kv in _phrase)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    List<KeyValuePair<string, string>> list;
                    if (!_byFirstChar.TryGetValue(kv.Key[0], out list))
                    {
                        list = new List<KeyValuePair<string, string>>();
                        _byFirstChar[kv.Key[0]] = list;
                    }
                    list.Add(kv);
                }
                foreach (var list in _byFirstChar.Values)
                    list.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));
            }
            catch (Exception ex)
            {
                Log.Warn("英文词表加载失败: " + ex.Message);
                _loadFailed = true;
            }
        }

        private class PhraseFile { public Dictionary<string, string> Phrases { get; set; } }

        /// <summary>
        /// 整串翻译：先精确匹配；不中则按"最长匹配"逐段替换，
        /// 这样运行时拼接出来的「共 3 条未完成。」也能变成「Total 3 still open.」。
        /// </summary>
        public static string Translate(string text)
        {
            if (!IsEnglish || string.IsNullOrEmpty(text)) return text;
            if (!HasChinese(text)) return text;
            EnsurePhrases();
            if (_phrase == null) return text;

            string memo;
            if (Memo.TryGetValue(text, out memo)) return memo;

            string exact;
            if (_phrase.TryGetValue(text, out exact)) { Memo[text] = exact; return exact; }

            var sb = new StringBuilder(text.Length + 16);
            int i = 0;
            while (i < text.Length)
            {
                List<KeyValuePair<string, string>> cands;
                bool matched = false;
                if (_byFirstChar.TryGetValue(text[i], out cands))
                {
                    foreach (var kv in cands)
                    {
                        int len = kv.Key.Length;
                        if (len > text.Length - i) continue;
                        if (string.CompareOrdinal(text, i, kv.Key, 0, len) != 0) continue;
                        sb.Append(kv.Value);
                        i += len;
                        matched = true;
                        break;
                    }
                }
                if (!matched) { sb.Append(text[i]); i++; }
            }

            var result = sb.ToString();
            if (Memo.Count < 4000) Memo[text] = result;
            return result;
        }

        /// <summary>把一棵界面树里所有中文换成英文（幂等，可反复调用）。</summary>
        public static void Apply(DependencyObject root)
        {
            if (!IsEnglish || root == null) return;
            try
            {
                // 视觉树与逻辑树会重叠，必须去重，否则同一节点被反复展开、指数级变慢
                var seen = new HashSet<DependencyObject>();
                Walk(root, 0, seen);
            }
            catch (Exception ex) { Log.Warn("界面翻译失败: " + ex.Message); }
        }

        private static void Walk(DependencyObject node, int depth, HashSet<DependencyObject> seen)
        {
            if (node == null || depth > 60) return;
            if (seen.Count > 4000) return;
            if (!seen.Add(node)) return;

            var fe = node as FrameworkElement;
            if (fe != null)
            {
                var orig = OrigTable.GetOrCreateValue(node);

                var win = node as Window;
                if (win != null && HasChinese(win.Title))
                {
                    if (orig.Title == null) orig.Title = win.Title;
                    win.Title = Translate(win.Title);
                }

                var tb = node as TextBlock;
                if (tb != null && HasChinese(tb.Text))
                {
                    if (orig.Text == null) orig.Text = tb.Text;
                    tb.Text = Translate(tb.Text);
                }

                var cc = node as ContentControl;
                if (cc != null)
                {
                    var content = cc.Content as string;
                    if (content != null && HasChinese(content))
                    {
                        if (orig.Content == null) orig.Content = content;
                        cc.Content = Translate(content);
                    }
                }

                var hcc = node as HeaderedContentControl;
                if (hcc != null)
                {
                    var header = hcc.Header as string;
                    if (header != null && HasChinese(header))
                    {
                        if (orig.Header == null) orig.Header = header;
                        hcc.Header = Translate(header);
                    }
                }

                var hcc2 = node as HeaderedItemsControl;
                if (hcc2 != null)
                {
                    var header = hcc2.Header as string;
                    if (header != null && HasChinese(header))
                    {
                        if (orig.Header == null) orig.Header = header;
                        hcc2.Header = Translate(header);
                    }
                }

                var tip = fe.ToolTip as string;
                if (tip != null && HasChinese(tip))
                {
                    if (orig.ToolTip == null) orig.ToolTip = tip;
                    fe.ToolTip = Translate(tip);
                }
            }

            int count = 0;
            try { count = VisualTreeHelper.GetChildrenCount(node); }
            catch { count = 0; }
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = null;
                try { child = VisualTreeHelper.GetChild(node, i); } catch { }
                if (child != null) Walk(child, depth + 1, seen);
            }

            // 逻辑子节点（ContentPresenter 的字符串内容、Popup 里的内容等）
            try
            {
                foreach (var child in LogicalTreeHelper.GetChildren(node))
                {
                    var dep = child as DependencyObject;
                    if (dep != null) Walk(dep, depth + 1, seen);
                }
            }
            catch { }
        }

        // ---------------- 挂载：一次注册，所有窗口/菜单自动翻译 ----------------
        private static bool _hooked;
        private static int _lastWalkTick;
        private static readonly HashSet<DependencyObject> Swept = new HashSet<DependencyObject>();

        /// <summary>翻译前的中文原文，切回中文时用来还原。</summary>
        private sealed class Orig
        {
            public string Text;
            public string Content;
            public string Header;
            public string ToolTip;
            public string Title;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DependencyObject, Orig> OrigTable
            = new System.Runtime.CompilerServices.ConditionalWeakTable<DependencyObject, Orig>();

        /// <summary>启动时调用一次：之后任何窗口或菜单加载完都会自动翻译。</summary>
        public static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnElementLoaded), true);
        }

        private static void OnElementLoaded(object sender, RoutedEventArgs e)
        {
            if (!IsEnglish) return;
            try
            {
                var fe = e.OriginalSource as FrameworkElement ?? sender as FrameworkElement;
                if (fe == null) return;
                var top = TopOf(fe) ?? fe;
                Apply(top);
                fe.Dispatcher.BeginInvoke(new Action(() => Apply(top)),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
            catch { }
        }

        /// <summary>把整棵树还原成中文原文（切回中文时用）。</summary>
        public static void Restore(DependencyObject root)
        {
            if (root == null) return;
            try
            {
                var seen = new HashSet<DependencyObject>();
                WalkRestore(root, 0, seen);
            }
            catch (Exception ex) { Log.Warn("界面还原失败: " + ex.Message); }
        }

        private static void WalkRestore(DependencyObject node, int depth, HashSet<DependencyObject> seen)
        {
            if (node == null || depth > 60 || seen.Count > 4000) return;
            if (!seen.Add(node)) return;

            Orig orig;
            if (OrigTable.TryGetValue(node, out orig))
            {
                var win = node as Window;
                if (win != null && orig.Title != null) win.Title = orig.Title;

                var tb = node as TextBlock;
                if (tb != null && orig.Text != null) tb.Text = orig.Text;

                var cc = node as ContentControl;
                if (cc != null && orig.Content != null) cc.Content = orig.Content;

                var hcc = node as HeaderedContentControl;
                if (hcc != null && orig.Header != null) hcc.Header = orig.Header;

                var hcc2 = node as HeaderedItemsControl;
                if (hcc2 == null && orig.Header != null) { }
                if (hcc2 != null && orig.Header != null) hcc2.Header = orig.Header;

                var fe = node as FrameworkElement;
                if (fe != null && orig.ToolTip != null) fe.ToolTip = orig.ToolTip;
            }

            int count = 0;
            try { count = VisualTreeHelper.GetChildrenCount(node); } catch { }
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = null;
                try { child = VisualTreeHelper.GetChild(node, i); } catch { }
                if (child != null) WalkRestore(child, depth + 1, seen);
            }
            try
            {
                foreach (var child in LogicalTreeHelper.GetChildren(node))
                {
                    var dep = child as DependencyObject;
                    if (dep != null) WalkRestore(dep, depth + 1, seen);
                }
            }
            catch { }
        }

        /// <summary>语言切换：英文→立即翻译所有窗口；中文→还原所有窗口。</summary>
        public static void ApplyLanguage()
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;
                foreach (Window w in app.Windows)
                {
                    if (w == null) continue;
                    if (IsEnglish) Apply(w);
                    else Restore(w);
                }
            }
            catch (Exception ex) { Log.Warn("切换语言失败: " + ex.Message); }
        }

        /// <summary>往上找最外层容器（Window / ContextMenu 等）。</summary>
        private static DependencyObject TopOf(DependencyObject node)
        {
            var cur = node;
            for (int i = 0; i < 80 && cur != null; i++)
            {
                DependencyObject parent = null;
                try { parent = VisualTreeHelper.GetParent(cur); } catch { }
                if (parent == null)
                {
                    try { parent = LogicalTreeHelper.GetParent(cur); } catch { }
                }
                if (parent == null) return cur;
                cur = parent;
            }
            return cur;
        }

        /// <summary>
        /// 面板在运行中改写文字时调用（Render/刷新方法末尾）。
        /// 不用 LayoutUpdated 全局扫描：那会在每次布局里反复翻译，实测能把 CPU 打满。
        /// </summary>
        public static void Refresh(FrameworkElement root)
        {
            if (!IsEnglish || root == null) return;
            Apply(root);
        }
    }
}
