using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using GuluPet.Core;

namespace GuluPet.Focus
{
    /// <summary>番茄钟阶段。</summary>
    public enum PomodoroPhase
    {
        Idle,
        Focus,
        ShortBreak,
        LongBreak
    }

    /// <summary>一条专注 / 休息记录。AtLocal 用本地时间，统计按自然日聚合。</summary>
    public class FocusRecord
    {
        public DateTime AtLocal { get; set; }
        public int Minutes { get; set; }
        public bool Completed { get; set; }

        /// <summary>"focus" / "break"</summary>
        public string Kind { get; set; }
    }

    /// <summary>
    /// 番茄钟引擎：默认 25 分钟专注 + 5 分钟短休，每完成 4 个专注进入一次长休。
    /// 只用 DispatcherTimer 做 1 秒节拍（不占后台线程），记录落盘为 focus.json。
    /// 公开方法约定只在 UI 线程调用，因此内部不加锁。
    /// </summary>
    public class PomodoroService
    {
        private const int RetentionDays = 60;
        private const int MaxRecentRecords = 10;
        private const string KindFocus = "focus";
        private const string KindBreak = "break";

        private readonly DispatcherTimer _timer;
        private readonly List<FocusRecord> _records = new List<FocusRecord>();

        /// <summary>专注结束后稍等一下再切到睡眠演出，让"跳一下"能被看见。</summary>
        private DispatcherTimer _sleepTimer;

        private PomodoroPhase _phase = PomodoroPhase.Idle;
        private bool _running;
        private bool _paused;
        private TimeSpan _remaining;
        private TimeSpan _phaseDuration;

        /// <summary>每秒 tick 与任何状态变化都会触发，UI 依赖它刷新。</summary>
        public event Action Changed;

        public PomodoroService()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => OnTick();
            _phaseDuration = DurationOf(PomodoroPhase.Focus);
            _remaining = _phaseDuration;
            Load();
        }

        // ==================================================================
        // 状态
        // ==================================================================
        public PomodoroPhase Phase { get { return _phase; } }
        public bool IsRunning { get { return _running; } }
        public bool IsPaused { get { return _paused; } }

        public TimeSpan Remaining
        {
            get
            {
                var value = _phase == PomodoroPhase.Idle ? DurationOf(PomodoroPhase.Focus) : _remaining;
                return value < TimeSpan.Zero ? TimeSpan.Zero : value;
            }
        }

        public TimeSpan PhaseDuration
        {
            get { return _phase == PomodoroPhase.Idle ? DurationOf(PomodoroPhase.Focus) : _phaseDuration; }
        }

        /// <summary>当前阶段已完成比例（0..1），用于画进度环。</summary>
        public double Progress
        {
            get
            {
                if (_phase == PomodoroPhase.Idle) return 0;
                double total = _phaseDuration.TotalSeconds;
                if (total <= 0) return 0;
                double done = 1.0 - Remaining.TotalSeconds / total;
                if (done < 0) return 0;
                if (done > 1) return 1;
                return done;
            }
        }

        // ==================================================================
        // 统计
        // ==================================================================
        public int CompletedToday
        {
            get
            {
                var today = DateTime.Now.Date;
                return _records.Count(r => r.Completed && IsFocus(r) && r.AtLocal.Date == today);
            }
        }

        public int FocusMinutesToday
        {
            get
            {
                var today = DateTime.Now.Date;
                int sum = 0;
                foreach (var r in _records)
                    if (r.Completed && IsFocus(r) && r.AtLocal.Date == today) sum += r.Minutes;
                return sum;
            }
        }

        /// <summary>最近 7 个自然日（含今天）的专注分钟数。</summary>
        public int FocusMinutesWeek
        {
            get
            {
                var from = DateTime.Now.Date.AddDays(-6);
                var to = from.AddDays(7);
                int sum = 0;
                foreach (var r in _records)
                {
                    if (!r.Completed || !IsFocus(r)) continue;
                    if (r.AtLocal < from || r.AtLocal >= to) continue;
                    sum += r.Minutes;
                }
                return sum;
            }
        }

        public int CompletedTotal
        {
            get { return _records.Count(r => r.Completed && IsFocus(r)); }
        }

        /// <summary>最近 10 条记录，新的在前。</summary>
        public IReadOnlyList<FocusRecord> RecentRecords
        {
            get
            {
                var list = new List<FocusRecord>(_records);
                list.Sort((a, b) => b.AtLocal.CompareTo(a.AtLocal));
                if (list.Count > MaxRecentRecords) list.RemoveRange(MaxRecentRecords, list.Count - MaxRecentRecords);
                return list;
            }
        }

        // ==================================================================
        // 控制
        // ==================================================================
        public void Start()
        {
            // 只在 Idle 状态下开新一轮；已经在专注/休息里则忽略
            if (_phase != PomodoroPhase.Idle) return;
            EnterPhase(PomodoroPhase.Focus, true);
            PlayPet("idle");
            RaiseChanged();
        }

        public void Pause()
        {
            if (_phase == PomodoroPhase.Idle) return;
            if (!_running || _paused) return;
            _paused = true;
            _running = false;
            _timer.Stop();
            RaiseChanged();
        }

        public void Resume()
        {
            if (_phase == PomodoroPhase.Idle) return;
            if (_running && !_paused) return;

            // 两种情况：暂停后继续；AutoStartNextPhase=false 时停在阶段起点等用户点开始
            bool wasPaused = _paused;
            _paused = false;
            _running = true;
            _timer.Start();
            if (!wasPaused) PlayPet(_phase == PomodoroPhase.Focus ? "idle" : "sleep");
            RaiseChanged();
        }

        /// <summary>结束当前阶段并进入下一阶段；被跳过的专注记为未完成。</summary>
        public void Skip()
        {
            if (_phase == PomodoroPhase.Idle) return;

            if (_phase == PomodoroPhase.Focus)
            {
                AddRecord(new FocusRecord
                {
                    AtLocal = DateTime.Now,
                    Minutes = ElapsedMinutes(),
                    Completed = false,
                    Kind = KindFocus
                });
                Save();
                // 跳过的专注不参与长休轮次，直接给一个短休
                EnterPhase(PomodoroPhase.ShortBreak, false);
                PlayPet("sleep");
            }
            else
            {
                AddRecord(new FocusRecord
                {
                    AtLocal = DateTime.Now,
                    Minutes = ElapsedMinutes(),
                    Completed = false,
                    Kind = KindBreak
                });
                Save();
                EnterPhase(PomodoroPhase.Focus, false);
                PlayPet("idle");
            }
            RaiseChanged();
        }

        /// <summary>回到 Idle；进行中的专注记为未完成记录。</summary>
        public void Stop()
        {
            int elapsed = ElapsedMinutes();
            bool inProgress = _running || _paused || elapsed > 0;
            if (_phase == PomodoroPhase.Focus && inProgress)
            {
                AddRecord(new FocusRecord
                {
                    AtLocal = DateTime.Now,
                    Minutes = elapsed,
                    Completed = false,
                    Kind = KindFocus
                });
                Save();
            }

            _timer.Stop();
            if (_sleepTimer != null) _sleepTimer.Stop();
            _running = false;
            _paused = false;
            _phase = PomodoroPhase.Idle;
            _phaseDuration = DurationOf(PomodoroPhase.Focus);
            _remaining = _phaseDuration;
            PlayPet("idle");
            RaiseChanged();
        }

        // ==================================================================
        // 节拍
        // ==================================================================
        private void OnTick()
        {
            if (!_running || _paused) return;

            _remaining -= TimeSpan.FromSeconds(1);
            if (_remaining <= TimeSpan.Zero)
            {
                _remaining = TimeSpan.Zero;
                FinishPhase();
                return;
            }
            RaiseChanged();
        }

        private void FinishPhase()
        {
            _timer.Stop();
            _running = false;
            _paused = false;

            if (_phase == PomodoroPhase.Focus) FinishFocus();
            else if (_phase == PomodoroPhase.ShortBreak || _phase == PomodoroPhase.LongBreak) FinishBreak();

            RaiseChanged();
        }

        private void FinishFocus()
        {
            AddRecord(new FocusRecord
            {
                AtLocal = DateTime.Now,
                Minutes = FocusMinutes,
                Completed = true,
                Kind = KindFocus
            });
            Save();

            PlayChime();
            PlayPet("jump");
            SayPet("这一轮完成啦，休息一下吧。", 4000);

            // 已完成专注数（含刚记下的这一条）满一轮就长休，否则短休
            int every = LongBreakEvery;
            bool longBreak = CompletedToday > 0 && CompletedToday % every == 0;
            EnterPhase(longBreak ? PomodoroPhase.LongBreak : PomodoroPhase.ShortBreak, false);
            SleepPetSoon();
        }

        private void FinishBreak()
        {
            AddRecord(new FocusRecord
            {
                AtLocal = DateTime.Now,
                Minutes = (int)Math.Round(_phaseDuration.TotalMinutes),
                Completed = true,
                Kind = KindBreak
            });
            Save();

            // AutoStartNextPhase 决定是立刻开始下一轮，还是停在专注起点等用户点开始
            PlayChime();
            EnterPhase(PomodoroPhase.Focus, false);
            PlayPet("idle");
        }

        private void EnterPhase(PomodoroPhase phase, bool forceRun)
        {
            _phase = phase;
            _phaseDuration = DurationOf(phase);
            _remaining = _phaseDuration;
            _paused = false;
            _running = forceRun || AutoStartNext;
            if (_running) _timer.Start();
            else _timer.Stop();
        }

        /// <summary>专注完成后延迟切换睡眠状态，避免"跳一下"被立刻覆盖。</summary>
        private void SleepPetSoon()
        {
            if (_sleepTimer == null)
            {
                _sleepTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                _sleepTimer.Tick += (s, e) =>
                {
                    _sleepTimer.Stop();
                    if (_phase == PomodoroPhase.ShortBreak || _phase == PomodoroPhase.LongBreak) PlayPet("sleep");
                };
            }
            _sleepTimer.Stop();
            _sleepTimer.Start();
        }

        // ==================================================================
        // 持久化
        // ==================================================================
        public void Load()
        {
            try
            {
                _records.Clear();
                bool dirty = false;
                var file = Json.Load(AppPaths.FocusFile, new FocusFile());
                if (file != null && file.Records != null)
                {
                    foreach (var record in file.Records)
                    {
                        if (record == null || record.AtLocal.Year < 2000) { dirty = true; continue; }
                        var kind = (record.Kind ?? "").Trim().ToLowerInvariant();
                        if (kind != KindFocus && kind != KindBreak) { dirty = true; continue; }
                        record.Kind = kind;
                        if (record.Minutes < 0) { record.Minutes = 0; dirty = true; }
                        if (record.Minutes > 24 * 60) { record.Minutes = 24 * 60; dirty = true; }
                        _records.Add(record);
                    }
                }
                if (Prune() > 0) dirty = true;
                _records.Sort((a, b) => b.AtLocal.CompareTo(a.AtLocal));
                Log.Info("专注记录加载完成，共 " + _records.Count + " 条");
                // 过滤掉的过期/损坏记录顺手落盘，保证文件里也只留最近 60 天
                if (dirty) Save();
            }
            catch (Exception ex)
            {
                Log.Warn("专注记录加载失败: " + ex.Message);
            }
            RaiseChanged();
        }

        public void Save()
        {
            try
            {
                Prune();
                Json.Save(AppPaths.FocusFile, new FocusFile { Records = _records.ToList() });
            }
            catch (Exception ex)
            {
                Log.Warn("专注记录写入失败: " + ex.Message);
            }
        }

        private void AddRecord(FocusRecord record)
        {
            if (record == null) return;
            _records.Add(record);
            Prune();
            _records.Sort((a, b) => b.AtLocal.CompareTo(a.AtLocal));
        }

        /// <summary>只保留最近 60 天（今天 + 之前 59 天），返回移除的条数。</summary>
        private int Prune()
        {
            var cutoff = DateTime.Now.Date.AddDays(-(RetentionDays - 1));
            return _records.RemoveAll(r => r == null || r.AtLocal.Date < cutoff);
        }

        private class FocusFile
        {
            public List<FocusRecord> Records { get; set; } = new List<FocusRecord>();
        }

        // ==================================================================
        // 设置 / 宠物 / 工具
        // ==================================================================
        private static AppSettings CurrentSettings
        {
            get
            {
                var service = App.Settings;
                return service == null ? null : service.Current;
            }
        }

        private static int FocusMinutes
        {
            get
            {
                var s = CurrentSettings;
                return Clamp(s == null ? 25 : s.FocusMinutes, 1, 180);
            }
        }

        private static int ShortBreakMinutes
        {
            get
            {
                var s = CurrentSettings;
                return Clamp(s == null ? 5 : s.ShortBreakMinutes, 1, 60);
            }
        }

        private static int LongBreakMinutes
        {
            get
            {
                var s = CurrentSettings;
                return Clamp(s == null ? 15 : s.LongBreakMinutes, 1, 120);
            }
        }

        private static int LongBreakEvery
        {
            get
            {
                var s = CurrentSettings;
                return Clamp(s == null ? 4 : s.LongBreakEvery, 1, 12);
            }
        }

        private static bool AutoStartNext
        {
            get
            {
                var s = CurrentSettings;
                return s == null || s.AutoStartNextPhase;
            }
        }

        private static bool FocusSoundEnabled
        {
            get
            {
                var s = CurrentSettings;
                return s != null && s.FocusSound;
            }
        }

        private static TimeSpan DurationOf(PomodoroPhase phase)
        {
            switch (phase)
            {
                case PomodoroPhase.ShortBreak: return TimeSpan.FromMinutes(ShortBreakMinutes);
                case PomodoroPhase.LongBreak: return TimeSpan.FromMinutes(LongBreakMinutes);
                default: return TimeSpan.FromMinutes(FocusMinutes);
            }
        }

        private int ElapsedMinutes()
        {
            double elapsed = (_phaseDuration - Remaining).TotalMinutes;
            if (elapsed <= 0) return 0;
            int minutes = (int)Math.Floor(elapsed);
            int total = (int)Math.Round(_phaseDuration.TotalMinutes);
            if (minutes > total) minutes = total;
            return minutes < 0 ? 0 : minutes;
        }

        private static bool IsFocus(FocusRecord record)
        {
            return record != null && string.Equals(record.Kind, KindFocus, StringComparison.OrdinalIgnoreCase);
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static void PlayChime()
        {
            if (!FocusSoundEnabled) return;
            Interop.WindowFx.PlaySystemSound("SystemAsterisk");
        }

        private static void PlayPet(string state)
        {
            var pet = App.Pet;
            if (pet == null) return;
            try { pet.PlayState(state, true); }
            catch (Exception ex) { Log.Warn("番茄钟联动宠物失败: " + ex.Message); }
        }

        private static void SayPet(string text, int durationMs)
        {
            var pet = App.Pet;
            if (pet == null) return;
            try { pet.Say(text, durationMs); }
            catch (Exception ex) { Log.Warn("番茄钟气泡失败: " + ex.Message); }
        }

        private void RaiseChanged()
        {
            var handler = Changed;
            if (handler != null) handler();
        }
    }
}
