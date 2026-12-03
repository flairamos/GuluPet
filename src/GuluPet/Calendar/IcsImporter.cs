using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GuluPet.Core;

namespace GuluPet.Calendar
{
    /// <summary>从 ICS 里解析出来的一条日程。</summary>
    public class IcsEvent
    {
        public string Summary = "";
        public DateTime StartLocal;
        public bool HasTime;          // false = 全天事件
        public string Recurrence = ""; // 空 / DAILY / WEEKLY
        public int Count;             // 重复次数（0 = 不限）
        public DateTime? UntilLocal;
        public List<DayOfWeek> Days = new List<DayOfWeek>();
    }

    /// <summary>
    /// 极简 ICS 解析器：只处理 VEVENT 的 DTSTART / SUMMARY / RRULE(FREQ=DAILY|WEEKLY)，
    /// 够用来把"每周例会""每天站会"这类日程导成咕噜的闹钟。
    /// 明确不支持：时区库换算（带 TZID 的一律按本地时间理解）、例外日、按月的复杂规则。
    /// </summary>
    public static class IcsImporter
    {
        public static List<IcsEvent> ParseFile(string path)
        {
            var text = File.ReadAllText(path, Encoding.UTF8);
            return Parse(text);
        }

        public static List<IcsEvent> Parse(string text)
        {
            var events = new List<IcsEvent>();
            if (string.IsNullOrEmpty(text)) return events;

            var lines = Unfold(text);
            IcsEvent cur = null;
            bool inEvent = false;

            foreach (var raw in lines)
            {
                var line = raw.TrimEnd();
                if (line.Length == 0) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var head = line.Substring(0, colon);
                var value = line.Substring(colon + 1);

                var name = head;
                var parms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                int semi = head.IndexOf(';');
                if (semi > 0)
                {
                    name = head.Substring(0, semi);
                    foreach (var p in head.Substring(semi + 1).Split(';'))
                    {
                        int eq = p.IndexOf('=');
                        if (eq > 0) parms[p.Substring(0, eq)] = p.Substring(eq + 1);
                    }
                }
                name = name.ToUpperInvariant();

                if (name == "BEGIN" && value.Trim().Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    cur = new IcsEvent();
                    inEvent = true;
                    continue;
                }
                if (name == "END" && value.Trim().Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (cur != null && cur.StartLocal != DateTime.MinValue) events.Add(cur);
                    cur = null;
                    inEvent = false;
                    continue;
                }
                if (!inEvent || cur == null) continue;

                switch (name)
                {
                    case "SUMMARY":
                        cur.Summary = Unescape(value);
                        break;
                    case "DTSTART":
                        {
                            DateTime dt;
                            bool hasTime;
                            if (TryParseDate(value.Trim(), parms, out dt, out hasTime))
                            {
                                cur.StartLocal = dt;
                                cur.HasTime = hasTime;
                            }
                            break;
                        }
                    case "RRULE":
                        ParseRRule(value, cur);
                        break;
                }
            }
            return events;
        }

        private static List<string> Unfold(string text)
        {
            var result = new List<string>();
            var sb = new StringBuilder();
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t'))
                    {
                        sb.Append(line.Substring(1));   // 折行续接
                    }
                    else
                    {
                        if (sb.Length > 0) result.Add(sb.ToString());
                        sb.Clear();
                        sb.Append(line);
                    }
                }
            }
            if (sb.Length > 0) result.Add(sb.ToString());
            return result;
        }

        private static string Unescape(string s)
        {
            return (s ?? "").Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");
        }

        private static bool TryParseDate(string value, Dictionary<string, string> parms, out DateTime dt, out bool hasTime)
        {
            dt = DateTime.MinValue;
            hasTime = false;
            var v = value.Trim();

            bool utc = v.EndsWith("Z", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(parms.ContainsKey("TZID") ? parms["TZID"] : "", "UTC", StringComparison.OrdinalIgnoreCase);
            if (v.EndsWith("Z", StringComparison.OrdinalIgnoreCase)) v = v.Substring(0, v.Length - 1);

            string[] formats = { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm", "yyyyMMdd" };
            foreach (var f in formats)
            {
                if (DateTime.TryParseExact(v, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                {
                    hasTime = f.Contains("HH");
                    if (utc) dt = dt.ToLocalTime();   // 简化：只把 Z 当 UTC
                    return true;
                }
            }
            return false;
        }

        private static void ParseRRule(string value, IcsEvent ev)
        {
            var freq = "";
            int count = 0;
            DateTime? until = null;
            var days = new List<DayOfWeek>();

            foreach (var part in (value ?? "").Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var k = part.Substring(0, eq).Trim().ToUpperInvariant();
                var v = part.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "FREQ": freq = v.ToUpperInvariant(); break;
                    case "COUNT": int.TryParse(v, out count); break;
                    case "UNTIL":
                        {
                            var t = v.TrimEnd('Z');
                            DateTime d;
                            if (DateTime.TryParseExact(t, new[] { "yyyyMMdd'T'HHmmss", "yyyyMMdd" },
                                    CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                                until = v.EndsWith("Z") ? d.ToLocalTime() : d;
                            break;
                        }
                    case "BYDAY":
                        foreach (var token in v.Split(','))
                        {
                            var code = token.Trim();
                            if (code.Length >= 2)
                            {
                                switch (code.Substring(code.Length - 2).ToUpperInvariant())
                                {
                                    case "MO": days.Add(DayOfWeek.Monday); break;
                                    case "TU": days.Add(DayOfWeek.Tuesday); break;
                                    case "WE": days.Add(DayOfWeek.Wednesday); break;
                                    case "TH": days.Add(DayOfWeek.Thursday); break;
                                    case "FR": days.Add(DayOfWeek.Friday); break;
                                    case "SA": days.Add(DayOfWeek.Saturday); break;
                                    case "SU": days.Add(DayOfWeek.Sunday); break;
                                }
                            }
                        }
                        break;
                }
            }

            if (freq == "DAILY" || freq == "WEEKLY")
            {
                ev.Recurrence = freq;
                ev.Count = count;
                ev.UntilLocal = until;
                ev.Days = days;
                if (freq == "WEEKLY" && days.Count == 0) ev.Days.Add(ev.StartLocal.DayOfWeek);
            }
        }

        /// <summary>把解析出的日程转成闹钟（一条日程可能变成多条闹钟）。</summary>
        public static List<Alarm> ToAlarms(List<IcsEvent> events, out int skipped)
        {
            skipped = 0;
            var alarms = new List<Alarm>();
            if (events == null) return alarms;

            foreach (var ev in events)
            {
                if (ev.StartLocal < DateTime.Now.AddMinutes(-5)) { skipped++; continue; }
                if (!ev.HasTime) { skipped++; continue; }       // 全天事件不导成闹钟

                var label = string.IsNullOrWhiteSpace(ev.Summary) ? "日程提醒" : ev.Summary.Trim();
                if (label.Length > 40) label = label.Substring(0, 40);

                if (string.IsNullOrEmpty(ev.Recurrence))
                {
                    alarms.Add(new Alarm
                    {
                        Label = label,
                        Kind = AlarmKind.Once,
                        OnceAtLocal = ev.StartLocal,
                        Enabled = true,
                        CreatedUtc = DateTime.UtcNow
                    });
                }
                else if (ev.Recurrence == "DAILY")
                {
                    alarms.Add(new Alarm
                    {
                        Label = label,
                        Kind = AlarmKind.Weekly,      // 每天 = 七天的周重复
                        Days = new List<int> { 1, 2, 3, 4, 5, 6, 7 },
                        Hour = ev.StartLocal.Hour,
                        Minute = ev.StartLocal.Minute,
                        Enabled = true,
                        CreatedUtc = DateTime.UtcNow
                    });
                }
                else
                {
                    var days = new List<int>();
                    foreach (var d in ev.Days) days.Add(DayIndex(d));
                    if (days.Count == 0) days.Add(DayIndex(ev.StartLocal.DayOfWeek));
                    alarms.Add(new Alarm
                    {
                        Label = label,
                        Kind = AlarmKind.Weekly,
                        Days = days,
                        Hour = ev.StartLocal.Hour,
                        Minute = ev.StartLocal.Minute,
                        Enabled = true,
                        CreatedUtc = DateTime.UtcNow
                    });
                }
            }
            return alarms;
        }

        private static int DayIndex(DayOfWeek d)
        {
            // Alarm.Days 约定：1=周一 … 7=周日
            int v = (int)d;      // DayOfWeek: Sunday=0
            return v == 0 ? 7 : v;
        }
    }
}
