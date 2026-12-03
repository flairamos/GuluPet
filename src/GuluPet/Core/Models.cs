using System;
using System.Collections.Generic;

namespace GuluPet.Core
{
    // =====================================================================
    // 设置
    // =====================================================================
    public class AppSettings
    {
        public int SchemaVersion { get; set; } = 1;
        public string SkinId { get; set; } = "cat";
        /// <summary>当前戴着的配饰 id（空 = 不戴）。</summary>
        public string EquippedAccessory { get; set; } = "";
        public string PetName { get; set; } = "咕噜";
        public double PetScale { get; set; } = 1.0;

        public bool AlwaysOnTop { get; set; } = true;
        public bool ClickThrough { get; set; }
        public bool WorkMode { get; set; }
        public bool LaunchOnStartup { get; set; }
        public bool ShowBubbles { get; set; } = true;
        public bool AutoHideFullscreen { get; set; } = true;
        public bool LocalStats { get; set; }

        /// <summary>
        /// 使用硬件加速渲染。默认关闭：在无独显/虚拟显卡/远程桌面上，WPF 硬件路径会一次性
        /// 吃掉数百 MB 内存；本程序画面简单，软件渲染的 CPU 开销可以忽略。
        /// </summary>
        public bool HardwareRendering { get; set; }

        public int PosX { get; set; } = -1;
        public int PosY { get; set; } = -1;
        public bool HasSavedPos { get; set; }
        public bool FirstRunDone { get; set; }
        public bool MinimizedToTray { get; set; }

        // 提醒
        public int SnoozeMinutes { get; set; } = 5;
        public bool AlarmSound { get; set; }
        public bool SleepWake { get; set; }
        public bool SedentaryEnabled { get; set; } = true;
        public int SedentaryMinutes { get; set; } = 45;
        public bool MissedAlarmTips { get; set; } = true;

        // 整理
        public string TidyRoot { get; set; } = "";
        /// <summary>文件箱存放位置（空 = %AppData%\GuluPet\stash）。</summary>
        public string StashDir { get; set; } = "";
        public bool PreviewBeforeOrganize { get; set; } = true;

        // 行为
        /// <summary>松手后是否落回桌面。默认 false = 拖到哪里就固定在哪里。</summary>
        public bool DropToGround { get; set; }
        /// <summary>拖到屏幕左右边缘时自动贴边。</summary>
        public bool EdgeSnap { get; set; } = true;
        /// <summary>双击宠物打开档案。</summary>
        public bool DoubleClickProfile { get; set; } = true;

        // 健康提醒
        public bool WaterEnabled { get; set; } = true;
        public int WaterMinutes { get; set; } = 60;
        public bool EyeEnabled { get; set; } = true;
        public int EyeMinutes { get; set; } = 20;
        /// <summary>勿扰时段：这段时间内不主动说话、不弹健康提醒（闹钟与番茄钟照常）。</summary>
        public bool DndEnabled { get; set; }
        public string DndStart { get; set; } = "22:30";
        public string DndEnd { get; set; } = "08:00";

        // 扩展：语音 / 白噪音 / 剪贴板 / 节日彩蛋
        /// <summary>界面语言：zh（中文）/ en（English）。</summary>
        public string Lang { get; set; } = "zh";
        public bool ToastEnabled { get; set; } = true;
        /// <summary>动画帧率上限（10-30）。调低可省电，动画时长不变。</summary>
        public int AnimFpsCap { get; set; } = 30;
        /// <summary>离开电脑一段时间后自动整理桌面。</summary>
        public bool AutoOrganizeIdle { get; set; }
        public int AutoOrganizeIdleMinutes { get; set; } = 30;

        public bool VoiceEnabled { get; set; }
        public int VoiceRate { get; set; }
        public bool WhiteNoiseInFocus { get; set; }
        public int WhiteNoiseVolume { get; set; } = 35;
        public bool ClipboardHistoryEnabled { get; set; }
        public bool FestivalEnabled { get; set; } = true;

        // 全局快捷键
        public bool HotKeysEnabled { get; set; } = true;
        public string HotKeyCapture { get; set; } = "F1";
        public string HotKeyPin { get; set; } = "F3";
        public string HotKeySummon { get; set; } = "Ctrl+Alt+G";
        public string HotKeyPomodoro { get; set; } = "Ctrl+Alt+T";
        public string HotKeyTodo { get; set; } = "Ctrl+Alt+J";

        // 番茄钟
        public int FocusMinutes { get; set; } = 25;
        public int ShortBreakMinutes { get; set; } = 5;
        public int LongBreakMinutes { get; set; } = 15;
        public int LongBreakEvery { get; set; } = 4;
        public bool AutoStartNextPhase { get; set; } = true;
        public bool FocusSound { get; set; }

        // AI 对话
        /// <summary>auto | skill | api</summary>
        public string ChatBackend { get; set; } = "auto";
        public string ApiBaseUrl { get; set; } = "";
        /// <summary>DPAPI 加密后的 Base64（见 Core/SecretStore）。</summary>
        public string ApiKey { get; set; } = "";
        public string ApiModel { get; set; } = "gpt-4o-mini";
        public int ApiMaxTokens { get; set; } = 160;
        /// <summary>自定义人设提示词，留空使用内置的"短回复"人设。</summary>
        public string ChatSystemPrompt { get; set; } = "";
        /// <summary>气泡里只显示精简版回复（完整内容在聊天窗口里）。</summary>
        public bool ChatBubbleShort { get; set; } = true;

        /// <summary>当前是否处于勿扰时段（支持跨零点，如 22:30 → 08:00）。</summary>
        public bool IsDndNow(DateTime now)
        {
            if (!DndEnabled) return false;
            TimeSpan start, end;
            if (!TryParseTime(DndStart, out start) || !TryParseTime(DndEnd, out end)) return false;
            var t = now.TimeOfDay;
            if (start == end) return false;
            if (start < end) return t >= start && t < end;
            // 跨零点
            return t >= start || t < end;
        }

        public static bool TryParseTime(string text, out TimeSpan value)
        {
            value = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Trim().Replace("：", ":").Split(':');
            int h, m = 0;
            if (!int.TryParse(parts[0], out h)) return false;
            if (parts.Length > 1 && !int.TryParse(parts[1], out m)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            value = new TimeSpan(h, m, 0);
            return true;
        }

        public string DndStartText
        {
            get { TimeSpan t; return TryParseTime(DndStart, out t) ? t.ToString(@"hh\:mm") : "22:30"; }
        }

        public string DndEndText
        {
            get { TimeSpan t; return TryParseTime(DndEnd, out t) ? t.ToString(@"hh\:mm") : "08:00"; }
        }
        public List<string> ExcludeExtensions { get; set; } = new List<string> { ".lnk", ".url", ".ini" };
        public List<string> ExcludeNames { get; set; } = new List<string>();

        public string EffectiveTidyRoot
        {
            get { return string.IsNullOrWhiteSpace(TidyRoot) ? AppPaths.DefaultTidyRoot : TidyRoot; }
        }
    }

    // =====================================================================
    // 养成数据（与形象解耦，切换形象不丢）
    // =====================================================================
    public class PetState
    {
        public int SchemaVersion { get; set; } = 1;
        public double Affection { get; set; }
        public double Satiety { get; set; } = 70;
        public double Mood { get; set; } = 70;
        public DateTime FirstMetUtc { get; set; } = DateTime.UtcNow;
        public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
        public DateTime LastDecayUtc { get; set; } = DateTime.UtcNow;
        public DateTime? LastFeedUtc { get; set; }

        public int TotalTouches { get; set; }
        public int TotalFeeds { get; set; }
        public int TotalAlarmsAcked { get; set; }
        public int TotalSnoozes { get; set; }
        public int TotalOrganizeRuns { get; set; }
        public int TotalFilesOrganized { get; set; }
        public int TotalStashed { get; set; }
        public DateTime? LastOrganizeUtc { get; set; }

        public int Level
        {
            get
            {
                var lv = 1 + (int)(Affection / 50.0);
                return Math.Max(1, Math.Min(20, lv));
            }
        }

        public double AffectionIntoLevel { get { return Affection - (Level - 1) * 50.0; } }
        public double AffectionToNextLevel { get { return Level >= 20 ? 50 : 50; } }
        public double LevelProgress
        {
            get
            {
                if (Level >= 20) return 1;
                return Math.Max(0, Math.Min(1, AffectionIntoLevel / 50.0));
            }
        }

        public int SharedDays
        {
            get
            {
                var days = (DateTime.UtcNow.Date - FirstMetUtc.ToLocalTime().Date).Days;
                return Math.Max(1, days + 1);
            }
        }

        public Emotion Emotion
        {
            get
            {
                if (Mood >= 72) return Emotion.Happy;
                if (Mood >= 42) return Emotion.Calm;
                return Emotion.Sad;
            }
        }
    }

    public enum Emotion { Sad, Calm, Happy }

    // =====================================================================
    // 闹钟
    // =====================================================================
    public enum AlarmKind { Once, Weekly }

    public class Alarm
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Label { get; set; } = "闹钟";
        public AlarmKind Kind { get; set; } = AlarmKind.Once;
        /// <summary>单次闹钟的本地触发时刻。</summary>
        public DateTime OnceAtLocal { get; set; } = DateTime.Now.AddMinutes(10);
        /// <summary>重复闹钟：周几（1=周一 … 7=周日）。</summary>
        public List<int> Days { get; set; } = new List<int>();
        public int Hour { get; set; }
        public int Minute { get; set; }
        public bool Enabled { get; set; } = true;
        public bool Vibrate { get; set; }
        /// <summary>创建时刻（UTC）。仅用于判断"错过"是否发生在闹钟存在之后；
        /// 老数据/手工写的配置里没有这个字段时保持 MinValue，表示"很久以前就在了"。</summary>
        public DateTime CreatedUtc { get; set; }
        public DateTime? LastFiredUtc { get; set; }
        public DateTime? SnoozeUntilLocal { get; set; }
        public DateTime? SnoozeSetUtc { get; set; }
        public DateTime? LastMissedNotifiedLocal { get; set; }
        public int SnoozeCount { get; set; }

        /// <summary>下一次（本地时间）应触发时刻；无则返回 null。</summary>
        public DateTime? NextOccurrence(DateTime nowLocal)
        {
            if (!Enabled) return null;
            if (SnoozeUntilLocal.HasValue && SnoozeUntilLocal.Value > nowLocal)
                return SnoozeUntilLocal.Value;

            if (Kind == AlarmKind.Once)
            {
                if (OnceAtLocal > nowLocal) return OnceAtLocal;
                return null;
            }

            if (Days == null || Days.Count == 0) return null;
            var today = nowLocal.Date;
            for (int i = 0; i < 8; i++)
            {
                var day = today.AddDays(i);
                int dow = ((int)day.DayOfWeek + 6) % 7 + 1; // 1=周一
                if (!Days.Contains(dow)) continue;
                var candidate = day.AddHours(Hour).AddMinutes(Minute);
                if (candidate > nowLocal) return candidate;
            }
            return null;
        }

        public string DescribeSchedule()
        {
            if (Kind == AlarmKind.Once)
                return I18n.FormatDate(OnceAtLocal, "M月d日 HH:mm") + " 单次";
            var names = new[] { "一", "二", "三", "四", "五", "六", "日" };
            if (Days == null || Days.Count == 0) return "未选择重复日";
            if (Days.Count == 7) return "每天 " + Hour.ToString("00") + ":" + Minute.ToString("00");
            var sb = new System.Text.StringBuilder("每周");
            for (int i = 0; i < Days.Count; i++)
            {
                int d = Days[i];
                if (d >= 1 && d <= 7) sb.Append(" " + names[d - 1]);
            }
            sb.Append(" " + Hour.ToString("00") + ":" + Minute.ToString("00"));
            return sb.ToString();
        }
    }

    // =====================================================================
    // 暂存箱
    // =====================================================================
    public class StashEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string DisplayName { get; set; }
        public string OriginalPath { get; set; }
        public string StoredName { get; set; }
        public long SizeBytes { get; set; }
        public DateTime AddedUtc { get; set; } = DateTime.UtcNow;

        public int AgeDays
        {
            get { return Math.Max(0, (int)(DateTime.UtcNow - AddedUtc).TotalDays); }
        }
        public bool IsExpired { get { return AgeDays >= 7; } }
        public string SizeText
        {
            get
            {
                double b = SizeBytes;
                if (b < 1024) return b.ToString("0") + " B";
                if (b < 1024 * 1024) return (b / 1024).ToString("0.#") + " KB";
                if (b < 1024L * 1024 * 1024) return (b / 1024.0 / 1024).ToString("0.#") + " MB";
                return (b / 1024.0 / 1024 / 1024).ToString("0.##") + " GB";
            }
        }
    }

    // =====================================================================
    // 桌面整理操作日志（用于撤销）
    // =====================================================================
    public class OrganizeMove
    {
        public string From { get; set; }
        public string To { get; set; }
        public string Category { get; set; }
    }

    public class OrganizeBatch
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public DateTime AtLocal { get; set; } = DateTime.Now;
        public List<OrganizeMove> Moves { get; set; } = new List<OrganizeMove>();
        public List<string> CreatedDirs { get; set; } = new List<string>();
        public bool Undone { get; set; }
        public string Summary { get; set; }
    }

    public class OrganizeJournal
    {
        public List<OrganizeBatch> Batches { get; set; } = new List<OrganizeBatch>();
        public int TotalFiles { get; set; }
        public DateTime? LastRunLocal { get; set; }
    }

    // =====================================================================
    // 快捷目录
    // =====================================================================
    public class QuickFolder
    {
        public string Name { get; set; }
        public string Path { get; set; }
    }

    // =====================================================================
    // 语录
    // =====================================================================
    public class QuoteBank
    {
        public Dictionary<string, List<string>> Lines { get; set; } = new Dictionary<string, List<string>>();
    }
}
