using System;

namespace GuluPet.Culture
{
    /// <summary>
    /// 节日与彩蛋：按日期/时刻给出一句额外的台词，或者允许一次"小动作"。
    /// 纯本地日期判断，不联网、不依赖农历库（春节等按公历近似日期配置，可再维护）。
    /// </summary>
    public static class Festival
    {
        private class Entry
        {
            public int Month;
            public int Day;
            public string Name;
            public string[] Lines;
        }

        private static readonly Entry[] Table =
        {
            new Entry { Month = 1, Day = 1, Name = "元旦", Lines = new[] { "新年第一天，今年也请多指教。", "元旦快乐，新日历可以翻开了。" } },
            new Entry { Month = 2, Day = 14, Name = "情人节", Lines = new[] { "今天路边都是花店的箱子。", "情人节快乐……有我的份吗？" } },
            new Entry { Month = 3, Day = 8, Name = "妇女节", Lines = new[] { "今天要对自己好一点。", "节日快乐，别加班太晚。" } },
            new Entry { Month = 5, Day = 1, Name = "劳动节", Lines = new[] { "劳动节，先把活放一放。", "今天适合睡到自然醒。" } },
            new Entry { Month = 6, Day = 1, Name = "儿童节", Lines = new[] { "儿童节快乐，大小孩也算。", "今天可以光明正大地玩。" } },
            new Entry { Month = 9, Day = 10, Name = "教师节", Lines = new[] { "今天记得给老师发条消息。" } },
            new Entry { Month = 10, Day = 1, Name = "国庆节", Lines = new[] { "国庆快乐，路上人多，慢点走。", "假期第一天，先歇一会儿。" } },
            new Entry { Month = 12, Day = 24, Name = "平安夜", Lines = new[] { "平安夜，愿你平平安安。", "今晚的苹果甜吗？" } },
            new Entry { Month = 12, Day = 25, Name = "圣诞节", Lines = new[] { "圣诞快乐！我把袜子挂好了。", "今天会有礼物吗？" } },
            new Entry { Month = 12, Day = 31, Name = "跨年夜", Lines = new[] { "今年最后一天啦，辛苦你了。", "明年也让我陪着你吧。" } }
        };

        /// <summary>今天如果是节日，返回一句台词；否则返回 null。</summary>
        public static string TodayLine(DateTime now, string petName)
        {
            var e = Find(now);
            if (e == null) return null;
            var rnd = new Random(now.DayOfYear * 31 + now.Year);
            return e.Lines[rnd.Next(e.Lines.Length)];
        }

        public static string TodayName(DateTime now)
        {
            var e = Find(now);
            return e == null ? null : e.Name;
        }

        private static Entry Find(DateTime now)
        {
            foreach (var e in Table)
                if (e.Month == now.Month && e.Day == now.Day) return e;
            return null;
        }

        /// <summary>低概率的随机小动作：只在"不打扰"的前提下偶尔触发。</summary>
        public static bool RollRareAction(DateTime now, double chancePerMinute = 0.02)
        {
            // 用时间片做种子，保证同一分钟内判定稳定
            var rnd = new Random(now.Minute * 7919 + now.Hour * 104729 + now.DayOfYear);
            return rnd.NextDouble() < chancePerMinute;
        }
    }
}
