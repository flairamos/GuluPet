using System;
using System.Windows.Threading;
using GuluPet.Core;
using GuluPet.Interop;

namespace GuluPet.Health
{
    /// <summary>
    /// 健康提醒：喝水 + 护眼 20-20-20。
    /// 与久坐提醒同一套判定：只在用户真的在电脑前活动时累计，离开超过 2.5 分钟就重新计时；
    /// 勿扰时段与"暂停全部演出"的工作模式下静默。
    /// </summary>
    public class HealthService
    {
        private DispatcherTimer _timer;
        private DateTime _lastTick = DateTime.UtcNow;
        private double _waterSeconds;
        private double _eyeSeconds;
        private readonly Random _rnd = new Random();

        /// <summary>提醒事件：参数是 "water" 或 "eyes"。</summary>
        public event Action<string> Reminded;

        public void Start()
        {
            if (_timer == null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background);
                _timer.Interval = TimeSpan.FromSeconds(15);
                _timer.Tick += (s, e) => Tick();
            }
            _lastTick = DateTime.UtcNow;
            if (!_timer.IsEnabled) _timer.Start();
        }

        public void Stop()
        {
            if (_timer != null && _timer.IsEnabled) _timer.Stop();
        }

        public void ResetWater() { _waterSeconds = 0; }
        public void ResetEyes() { _eyeSeconds = 0; }

        /// <summary>距离下次喝水还有多少分钟（面板/诊断用）。</summary>
        public int MinutesToWater
        {
            get
            {
                var cfg = App.Settings.Current;
                return Math.Max(0, (int)Math.Ceiling((cfg.WaterMinutes * 60.0 - _waterSeconds) / 60.0));
            }
        }

        private void Tick()
        {
            var now = DateTime.UtcNow;
            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            if (dt <= 0 || dt > 300) return;

            var cfg = App.Settings.Current;

            // 勿扰或用户离开：不累计（离开等于休息过，直接重置）
            double idle = WindowFx.IdleSeconds();
            if (idle > 150 || cfg.IsDndNow(DateTime.Now))
            {
                _waterSeconds = 0;
                _eyeSeconds = 0;
                return;
            }

            if (cfg.WaterEnabled)
            {
                _waterSeconds += dt;
                double target = Math.Max(15, Math.Min(240, cfg.WaterMinutes)) * 60.0;
                if (_waterSeconds >= target)
                {
                    _waterSeconds = 0;
                    Fire("water");
                }
            }
            else _waterSeconds = 0;

            if (cfg.EyeEnabled)
            {
                _eyeSeconds += dt;
                double target = Math.Max(5, Math.Min(120, cfg.EyeMinutes)) * 60.0;
                if (_eyeSeconds >= target)
                {
                    _eyeSeconds = 0;
                    Fire("eyes");
                }
            }
            else _eyeSeconds = 0;
        }

        private void Fire(string kind)
        {
            var h = Reminded;
            if (h != null) h(kind);
        }

        public string WaterLine()
        {
            return Pick("该喝水啦，杯子端起来。", "喝口水吧，我等你这几秒。", "水杯空了吧？去接一点。");
        }

        public string EyeLine()
        {
            return Pick("看远处 20 秒，让眼睛歇一下。", "起来看看窗外，20 秒就够。", "眼睛酸了吧，望望远。");
        }

        private string Pick(params string[] options)
        {
            return options[_rnd.Next(options.Length)];
        }
    }
}
