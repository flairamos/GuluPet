using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using GuluPet.Core;

namespace GuluPet.Reminder
{
    /// <summary>
    /// 闹钟引擎：单次 / 按周重复 / 贪睡 / 错过补齐。
    /// 本地计时（5 秒轮询）足以满足到达率要求，且几乎不耗电。
    /// 设计要点：任何"到点但没能演出"的情况都进入 missed 队列而不是被静默丢弃。
    /// </summary>
    public class AlarmService
    {
        /// <summary>到点后仍然补响的宽限窗口（分钟）。</summary>
        private const int GraceMinutes = 10;

        private List<Alarm> _alarms = new List<Alarm>();
        private DispatcherTimer _timer;
        private DateTime _sessionStartLocal = DateTime.Now;
        private readonly List<Alarm> _pendingMissed = new List<Alarm>();

        public IReadOnlyList<Alarm> Alarms { get { return _alarms; } }
        public event Action<Alarm> Triggered;

        /// <summary>出现"应该响但没能响"的闹钟（睡眠恢复、程序刚启动、贪睡过期等）。</summary>
        public event Action<Alarm> MissedDetected;

        public void Load()
        {
            var loaded = Json.Load(AppPaths.AlarmsFile, new AlarmList());
            _alarms = (loaded == null || loaded.Items == null) ? new List<Alarm>() : loaded.Items;
            foreach (var a in _alarms)
            {
                if (a.Days == null) a.Days = new List<int>();
                if (string.IsNullOrEmpty(a.Label)) a.Label = "闹钟";
                // 缺失/非法的创建时间一律视为"早就存在"，避免把历史漏响误判掉
                if (a.CreatedUtc.Year < 2000) a.CreatedUtc = DateTime.MinValue;
            }
            _sessionStartLocal = DateTime.Now;
            Log.Info("闹钟加载完成，共 " + _alarms.Count + " 条");
        }

        public void Save()
        {
            Json.Save(AppPaths.AlarmsFile, new AlarmList { Items = _alarms });
        }

        public void Start()
        {
            if (_timer == null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background);
                _timer.Interval = TimeSpan.FromSeconds(5);
                _timer.Tick += (s, e) => CheckDue();
            }
            if (!_timer.IsEnabled) _timer.Start();
        }

        public void Stop()
        {
            if (_timer != null && _timer.IsEnabled) _timer.Stop();
        }

        public IReadOnlyList<Alarm> PendingMissed { get { return _pendingMissed; } }

        public void ClearPendingMissed()
        {
            _pendingMissed.Clear();
        }

        // ------------------------------------------------------------------
        // 增删改
        // ------------------------------------------------------------------
        public Alarm Add(Alarm a)
        {
            if (a == null) return null;
            if (string.IsNullOrEmpty(a.Id)) a.Id = Guid.NewGuid().ToString("N");
            a.CreatedUtc = DateTime.UtcNow;
            _alarms.Add(a);
            Save();
            return a;
        }

        public void Delete(Alarm a)
        {
            if (a == null) return;
            _alarms.RemoveAll(x => x.Id == a.Id);
            _pendingMissed.RemoveAll(x => x.Id == a.Id);
            Save();
        }

        public void Toggle(Alarm a)
        {
            if (a == null) return;
            a.Enabled = !a.Enabled;
            if (!a.Enabled) { a.SnoozeUntilLocal = null; a.SnoozeSetUtc = null; }
            Save();
        }

        public void MarkChanged() { Save(); }

        // ------------------------------------------------------------------
        // 触发判定
        // ------------------------------------------------------------------
        private void CheckDue()
        {
            var now = DateTime.Now;
            List<Alarm> due = new List<Alarm>();
            List<Alarm> missed = new List<Alarm>();

            foreach (var a in _alarms.ToArray())
            {
                if (!a.Enabled) continue;

                // 1) 贪睡到点（超过宽限窗口的陈旧贪睡降级为"错过"，不补响）
                if (a.SnoozeUntilLocal.HasValue)
                {
                    var snoozeAt = a.SnoozeUntilLocal.Value;
                    if (now >= snoozeAt)
                    {
                        a.SnoozeUntilLocal = null;
                        a.SnoozeSetUtc = null;
                        if ((now - snoozeAt).TotalMinutes <= GraceMinutes)
                        {
                            a.SnoozeCount++;
                            a.LastFiredUtc = now.ToUniversalTime();
                            due.Add(a);
                        }
                        else
                        {
                            a.LastMissedNotifiedLocal = snoozeAt;
                            missed.Add(a);
                        }
                        Save();
                    }
                    continue;
                }

                // 2) 正常到点
                var occ = MostRecentOccurrence(a, now);
                if (!occ.HasValue) continue;
                var lastFired = a.LastFiredUtc.HasValue ? a.LastFiredUtc.Value.ToLocalTime() : DateTime.MinValue;
                if (occ.Value <= lastFired) continue;

                if ((now - occ.Value).TotalMinutes > GraceMinutes)
                {
                    // 例如睡眠/休眠期间到点：不能静默丢弃，进错过队列（同一次只提示一次）
                    if (!a.LastMissedNotifiedLocal.HasValue || a.LastMissedNotifiedLocal.Value < occ.Value)
                    {
                        a.LastMissedNotifiedLocal = occ.Value;
                        missed.Add(a);
                        Save();
                    }
                    continue;
                }

                a.LastFiredUtc = now.ToUniversalTime();
                due.Add(a);
                Save();
            }

            if (missed.Count > 0)
            {
                foreach (var a in missed)
                {
                    if (!_pendingMissed.Any(x => x.Id == a.Id)) _pendingMissed.Add(a);
                }
                var mh = MissedDetected;
                if (mh != null) foreach (var a in missed) mh(a);
            }

            foreach (var a in due)
            {
                var h = Triggered;
                if (h != null) h(a);
            }
        }

        /// <summary>最近一次 ≤ now 的应响时刻。</summary>
        public static DateTime? MostRecentOccurrence(Alarm a, DateTime now)
        {
            if (a.Kind == AlarmKind.Once)
            {
                return a.OnceAtLocal <= now ? a.OnceAtLocal : (DateTime?)null;
            }
            if (a.Days == null || a.Days.Count == 0) return null;
            for (int i = 0; i < 8; i++)
            {
                var day = now.Date.AddDays(-i);
                int dow = ((int)day.DayOfWeek + 6) % 7 + 1;
                if (!a.Days.Contains(dow)) continue;
                var t = day.AddHours(a.Hour).AddMinutes(a.Minute);
                if (t <= now) return t;
            }
            return null;
        }

        /// <summary>列出自上次运行以来错过（未响过）的闹钟。</summary>
        public List<Alarm> CollectMissed()
        {
            var missed = new List<Alarm>();
            if (!App.Settings.Current.MissedAlarmTips) return missed;
            var since = _sessionStartLocal.AddDays(-7);
            foreach (var a in _alarms)
            {
                if (!a.Enabled) continue;
                var occ = MostRecentOccurrence(a, _sessionStartLocal);
                if (!occ.HasValue) continue;
                if (occ.Value < since) continue;
                if (occ.Value > _sessionStartLocal.AddSeconds(-60)) continue;   // 刚到点的交给正常触发
                if (occ.Value < a.CreatedUtc.ToLocalTime()) continue;           // 闹钟当时还不存在
                if (a.LastMissedNotifiedLocal.HasValue && a.LastMissedNotifiedLocal.Value >= occ.Value) continue;

                var lastFired = a.LastFiredUtc.HasValue ? a.LastFiredUtc.Value.ToLocalTime() : DateTime.MinValue;
                if (occ.Value > lastFired) missed.Add(a);
            }
            return missed;
        }

        /// <summary>标记为已读（不改用户设置）。</summary>
        public void AckMissed(Alarm a, bool ignoreOnly)
        {
            if (a == null) return;
            var occ = MostRecentOccurrence(a, DateTime.Now);
            if (occ.HasValue) a.LastMissedNotifiedLocal = occ.Value;
            if (!ignoreOnly && a.Kind == AlarmKind.Once) a.Enabled = false;
            _pendingMissed.RemoveAll(x => x.Id == a.Id);
            Save();
        }

        public void Acknowledge(Alarm a)
        {
            if (a == null) return;
            a.SnoozeUntilLocal = null;
            a.SnoozeSetUtc = null;
            if (a.Kind == AlarmKind.Once) a.Enabled = false;
            _pendingMissed.RemoveAll(x => x.Id == a.Id);
            Save();
        }

        public bool Snooze(Alarm a, int minutes)
        {
            if (a == null) return false;
            a.SnoozeUntilLocal = DateTime.Now.AddMinutes(Math.Max(1, Math.Min(30, minutes)));
            a.SnoozeSetUtc = DateTime.UtcNow;
            a.Enabled = true;
            _pendingMissed.RemoveAll(x => x.Id == a.Id);
            Save();
            return true;
        }

        /// <summary>下一个即将到点的闹钟时刻（用于睡眠唤醒计划任务）。</summary>
        public DateTime? NextUpcoming()
        {
            var now = DateTime.Now;
            DateTime? best = null;
            foreach (var a in _alarms)
            {
                if (!a.Enabled) continue;
                var next = a.NextOccurrence(now);
                if (!next.HasValue) continue;
                if (!best.HasValue || next.Value < best.Value) best = next;
            }
            return best;
        }

        public int EnabledCount { get { return _alarms.Count(x => x.Enabled); } }

        private class AlarmList
        {
            public List<Alarm> Items { get; set; } = new List<Alarm>();
        }
    }
}
