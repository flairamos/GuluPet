using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Threading;
using GuluPet.Core;
using GuluPet.Interop;

namespace GuluPet.Files
{
    /// <summary>快捷目录：收藏常用文件夹，从宠物菜单一键打开。</summary>
    public class QuickFolderService
    {
        private List<QuickFolder> _items = new List<QuickFolder>();

        public IReadOnlyList<QuickFolder> Items { get { return _items; } }

        public void Load()
        {
            var data = Json.Load(AppPaths.QuickFoldersFile, new FileData());
            _items = (data == null || data.Items == null) ? new List<QuickFolder>() : data.Items;
            if (_items.Count == 0)
            {
                Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "桌面", false);
                Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), "下载", false);
                Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "文档", false);
                Save();
            }
        }

        public void Save() { Json.Save(AppPaths.QuickFoldersFile, new FileData { Items = _items }); }

        public void Add(string path, string name = null, bool persist = true)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!Directory.Exists(path)) return;
            foreach (var it in _items)
                if (string.Equals(it.Path, path, StringComparison.OrdinalIgnoreCase)) return;
            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrWhiteSpace(name)) name = path;
            _items.Add(new QuickFolder { Name = name, Path = path });
            if (persist) Save();
        }

        public void Remove(QuickFolder f)
        {
            _items.Remove(f);
            Save();
        }

        public void Move(QuickFolder f, int delta)
        {
            int i = _items.IndexOf(f);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= _items.Count) return;
            var tmp = _items[i];
            _items[i] = _items[j];
            _items[j] = tmp;
            Save();
        }

        private class FileData { public List<QuickFolder> Items { get; set; } = new List<QuickFolder>(); }
    }

    /// <summary>久坐提醒：仅在用户确实在电脑前活动时累计，离开一段时间后重新计时。</summary>
    public class SedentaryService
    {
        private DispatcherTimer _timer;
        private double _accumulatedSeconds;
        private DateTime _lastTick = DateTime.UtcNow;
        private double _idleReset = 150;

        public void Start()
        {
            if (_timer == null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background);
                _timer.Interval = TimeSpan.FromSeconds(30);
                _timer.Tick += (s, e) => Tick();
            }
            _lastTick = DateTime.UtcNow;
            if (!_timer.IsEnabled) _timer.Start();
        }

        public void Stop()
        {
            if (_timer != null && _timer.IsEnabled) _timer.Stop();
        }

        public void ResetTimer() { _accumulatedSeconds = 0; }

        public event Action Fired;

        private void Tick()
        {
            var now = DateTime.UtcNow;
            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            if (dt <= 0 || dt > 300) return;

            var cfg = App.Settings.Current;
            if (!cfg.SedentaryEnabled) { _accumulatedSeconds = 0; return; }

            double idle = WindowFx.IdleSeconds();
            if (idle > _idleReset)
            {
                // 用户离开（且很可能已经休息过），重新计时
                _accumulatedSeconds = 0;
                return;
            }

            _accumulatedSeconds += dt;
            double target = Math.Max(15, cfg.SedentaryMinutes) * 60.0;
            if (_accumulatedSeconds >= target)
            {
                _accumulatedSeconds = 0;
                var h = Fired;
                if (h != null) h();
            }
        }
    }
}
