using System;
using System.Collections.Generic;
using GuluPet.Core;

namespace GuluPet.Chat
{
    /// <summary>
    /// 内置"技能"回复：不依赖任何模型与网络，按关键词命中本地能力（时间/闹钟/番茄钟/文件箱…）。
    /// 所有回复都刻意压短（≤ 30 字），保证能完整显示在宠物气泡里。
    /// </summary>
    public class SkillEngine
    {
        private readonly Random _rnd = new Random();

        private class Skill
        {
            public string[] Keywords;
            public Func<string> Reply;
            /// <summary>命中优先级：能力类（时间/闹钟/番茄钟/文件箱/帮助）高于寒暄。</summary>
            public int Priority = 5;
        }

        private List<Skill> _skills;

        public SkillEngine()
        {
            _skills = new List<Skill>
            {
                new Skill { Priority = 5, Keywords = new[] { "你好", "您好", "嗨", "在吗", "hello", "hi", "哈喽" },
                    Reply = () => Pick("在的在的，我一直都在。", "嗨，今天也要一起加油。", "你来啦，我刚还在发呆。") },

                new Skill { Priority = 10, Keywords = new[] { "几点", "时间", "现在多少点" },
                    Reply = () => "现在是 " + DateTime.Now.ToString("HH:mm") + "。" },

                new Skill { Priority = 10, Keywords = new[] { "几号", "日期", "星期", "礼拜", "周几", "今天" },
                    Reply = () => "今天是 " + Core.I18n.FormatDate(DateTime.Now, "M月d日") + "，" + WeekName(DateTime.Now.DayOfWeek) + "。" },

                new Skill { Priority = 10, Keywords = new[] { "闹钟", "提醒", "叫我", "起床" },
                    Reply = AlarmReply },

                new Skill { Priority = 10, Keywords = new[] { "番茄", "专注", "集中", "计时" },
                    Reply = FocusReply },

                new Skill { Priority = 10, Keywords = new[] { "文件", "暂存", "整理", "桌面" },
                    Reply = StashReply },

                new Skill { Priority = 8, Keywords = new[] { "饿", "吃", "喂", "零食", "点心" },
                    Reply = () => "右键我，点「互动 → 喂食」就好啦。" },

                new Skill { Priority = 8, Keywords = new[] { "累", "困", "难受", "难过", "烦", "压力", "emo", "焦虑" },
                    Reply = () => Pick("辛苦了，先喝口水吧。", "那我们一起歇五分钟。", "抱一下，我就在这儿。") },

                new Skill { Priority = 10, Keywords = new[] { "帮助", "怎么用", "功能", "菜单", "会什么" },
                    Reply = () => Pick("右键我能开菜单；把文件拖到我身上会收进文件箱。", "我可以当闹钟、整理桌面、陪你专注。") },

                new Skill { Priority = 8, Keywords = new[] { "你是谁", "名字", "叫什么", "自我" },
                    Reply = () => "我是" + Name + "，住在你屏幕角落。" },

                new Skill { Priority = 6, Keywords = new[] { "天气", "下雨", "冷", "热", "晴" },
                    Reply = () => "我看不到窗外，你那边天气怎么样？" },

                new Skill { Priority = 4, Keywords = new[] { "笑话", "逗我", "无聊", "讲个" },
                    Reply = () => Pick("我昨天想数星星，数着数着就睡着了。", "鼠标为什么累？因为它一直在被拖来拖去。") },

                new Skill { Priority = 4, Keywords = new[] { "喜欢", "爱你", "可爱", "好看", "萌" },
                    Reply = () => Pick("嘿嘿，被你夸得有点晕。", "那你要多摸摸我。") },

                new Skill { Priority = 4, Keywords = new[] { "谢谢", "感谢", "多谢" },
                    Reply = () => "不客气，这是我该做的。" },

                new Skill { Priority = 4, Keywords = new[] { "再见", "晚安", "拜拜", "走了" },
                    Reply = () => Pick("晚安，我在这儿守着。", "去吧，我等你回来。") },

                new Skill { Priority = 3, Keywords = new[] { "喂", "在不在", "理我" },
                    Reply = () => Pick("在呢，你说。", "嗯？我在听。") }
            };
        }

        private static string Name
        {
            get { return App.Settings == null ? "咕噜" : App.Settings.Current.PetName; }
        }

        private string Pick(params string[] options)
        {
            return options[_rnd.Next(options.Length)];
        }

        public string Reply(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "你想说点什么呀？";
            var t = text.Trim().ToLowerInvariant();

            // 先按优先级挑：能力类问题优先于寒暄（"你好，现在几点了" 应该报时间）
            Skill best = null;
            int bestScore = -1;
            foreach (var s in _skills)
            {
                foreach (var k in s.Keywords)
                {
                    if (t.IndexOf(k, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    int score = s.Priority * 100 + k.Length;
                    if (score > bestScore) { bestScore = score; best = s; }
                }
            }
            if (best != null)
            {
                try { return Clip(best.Reply()); }
                catch { }
            }
            return Clip(Fallback(text));
        }

        private string Fallback(string text)
        {
            if (text.Length > 24) return Pick("这段我还听不太懂，可以短一点吗？", "嗯……再说简单一点？");
            return Pick(
                "我还没学会这句，先记下了。",
                "这个我不太懂，但我听着呢。",
                "要不要问问我的闹钟或者番茄钟？");
        }

        private string AlarmReply()
        {
            if (App.Alarms == null) return "闹钟还没准备好呢。";
            var next = App.Alarms.NextUpcoming();
            if (App.Alarms.EnabledCount == 0) return "现在没有闹钟，右键我能新建。";
            if (!next.HasValue) return "有 " + App.Alarms.EnabledCount + " 个闹钟开着。";
            string when = next.Value.Date == DateTime.Today
                ? next.Value.ToString("HH:mm")
                : Core.I18n.FormatDate(next.Value, "M月d日 HH:mm");
            return "下一个闹钟是 " + when + "。";
        }

        private string FocusReply()
        {
            var focus = App.Focus;
            if (focus == null) return "番茄钟还没打开。";
            switch (focus.Phase)
            {
                case Focus.PomodoroPhase.Focus:
                    return focus.IsPaused ? "番茄钟暂停中，还剩 " + Fmt(focus.Remaining) + "。"
                                          : "专注中，还剩 " + Fmt(focus.Remaining) + "，我陪着你。";
                case Focus.PomodoroPhase.ShortBreak:
                case Focus.PomodoroPhase.LongBreak:
                    return "休息中，还剩 " + Fmt(focus.Remaining) + "。";
                default:
                    return "今天已经完成 " + focus.CompletedToday + " 个番茄，要开始吗？";
            }
        }

        private string StashReply()
        {
            if (App.Stash == null) return "文件箱还没准备好。";
            int n = App.Stash.Count;
            if (n == 0) return "文件箱是空的，把文件拖到我身上试试。";
            return "文件箱里有 " + n + " 个文件，右键我就能打开。";
        }

        private static string Fmt(TimeSpan t)
        {
            return ((int)t.TotalMinutes) + " 分 " + t.Seconds + " 秒";
        }

        private static string WeekName(DayOfWeek d)
        {
            switch (d)
            {
                case DayOfWeek.Monday: return "周一";
                case DayOfWeek.Tuesday: return "周二";
                case DayOfWeek.Wednesday: return "周三";
                case DayOfWeek.Thursday: return "周四";
                case DayOfWeek.Friday: return "周五";
                case DayOfWeek.Saturday: return "周六";
                default: return "周日";
            }
        }

        /// <summary>再兜一层：任何回复都不超过 30 字，避免气泡放不下。</summary>
        public static string Clip(string s, int max = 30)
        {
            if (string.IsNullOrEmpty(s)) return "……";
            s = s.Replace("\r", "").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }
    }
}
