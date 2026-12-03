using System;

namespace GuluPet.Core
{
    /// <summary>养成数据服务：好感度 / 饱食度 / 心情 / 等级，随时间自然衰减并持久化。</summary>
    public class PetStateService
    {
        private PetState _state = new PetState();
        private DateTime _lastSave = DateTime.MinValue;
        private bool _dirty;

        public PetState Current { get { return _state; } }

        public void Load()
        {
            _state = Json.Load(AppPaths.PetStateFile, new PetState()) ?? new PetState();
            if (_state.FirstMetUtc.Year < 2000) _state.FirstMetUtc = DateTime.UtcNow;
            _state.Satiety = Clamp(_state.Satiety, 0, 100);
            _state.Mood = Clamp(_state.Mood, 0, 100);
            ApplyDecay();
        }

        public void Save(bool force = false)
        {
            var now = DateTime.UtcNow;
            if (!force && !_dirty) return;
            if (!force && (now - _lastSave).TotalSeconds < 60) return;
            _state.LastSeenUtc = now;
            _state.LastDecayUtc = now;
            Json.Save(AppPaths.PetStateFile, _state);
            _lastSave = now;
            _dirty = false;
        }

        /// <summary>心跳：按真实流逝时间衰减饱食度与心情，返回情绪是否发生变化。</summary>
        public void Tick()
        {
            var before = _state.Emotion;
            double satietyBefore = _state.Satiety;
            double moodBefore = _state.Mood;
            ApplyDecay();
            if (_state.Emotion != before)
            {
                Bus.RaisePetStateChanged();
            }
            // 只有真的产生了可见变化才落盘，避免每 4 秒一次无意义写盘
            if (Math.Abs(_state.Satiety - satietyBefore) >= 0.5 || Math.Abs(_state.Mood - moodBefore) >= 0.5)
                _dirty = true;
            if (_dirty) Save();
        }

        private void ApplyDecay()
        {
            var now = DateTime.UtcNow;
            var hours = (now - _state.LastDecayUtc).TotalHours;
            if (hours <= 0) return;
            if (hours > 72) hours = 72; // 长时间关机只按 3 天算，避免回来就“饿死”
            _state.Satiety = Clamp(_state.Satiety - hours * 4.0, 0, 100);
            double moodRate = _state.Satiety < 25 ? 4.0 : 2.0;
            _state.Mood = Clamp(_state.Mood - hours * moodRate, 0, 100);
            _state.LastDecayUtc = now;
        }

        public void Touch()
        {
            _state.TotalTouches++;
            _state.Affection += 1.0;
            _state.Mood = Clamp(_state.Mood + 3.0, 0, 100);
            AfterInteraction();
        }

        public void PatHead(double amount)
        {
            _state.TotalTouches++;
            _state.Affection += amount;
            _state.Mood = Clamp(_state.Mood + amount * 2.2, 0, 100);
            AfterInteraction();
        }

        public void Feed(double satiety, double mood, double affection)
        {
            _state.TotalFeeds++;
            _state.Satiety = Clamp(_state.Satiety + satiety, 0, 100);
            _state.Mood = Clamp(_state.Mood + mood, 0, 100);
            _state.Affection += affection;
            _state.LastFeedUtc = DateTime.UtcNow;
            AfterInteraction();
        }

        public void AddAffection(double amount)
        {
            _state.Affection = Math.Max(0, _state.Affection + amount);
            AfterInteraction();
        }

        public void CountAlarmAck(bool snoozed)
        {
            _state.TotalAlarmsAcked++;
            if (snoozed) _state.TotalSnoozes++;
            _state.Affection += snoozed ? 0 : 2;
            AfterInteraction();
        }

        public void CountStash(int files)
        {
            _state.TotalStashed += files;
            _state.Affection += 1.5;
            AfterInteraction();
        }

        public void CountOrganize(int files)
        {
            _state.TotalOrganizeRuns++;
            _state.TotalFilesOrganized += files;
            _state.LastOrganizeUtc = DateTime.UtcNow;
            _state.Affection += 3;
            AfterInteraction();
        }

        public void ResetAll()
        {
            _state = new PetState();
            Save(true);
            Bus.RaisePetStateChanged();
        }

        private void AfterInteraction()
        {
            _dirty = true;
            Bus.RaisePetStateChanged();
            Save();
        }

        private static double Clamp(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
