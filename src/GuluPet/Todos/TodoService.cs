using System;
using System.Collections.Generic;
using System.Windows.Threading;
using GuluPet.Core;

namespace GuluPet.Todos
{
    public class TodoItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Text { get; set; } = "";
        public bool Done { get; set; }
        /// <summary>提醒时间（本地时间）；为空表示纯清单项。</summary>
        public DateTime? DueLocal { get; set; }
        public bool Notified { get; set; }
        public DateTime CreatedLocal { get; set; } = DateTime.Now;

        public string DueText
        {
            get
            {
                if (!DueLocal.HasValue) return "";
                var d = DueLocal.Value;
                if (d.Date == DateTime.Today) return d.ToString("HH:mm");
                if (d.Date == DateTime.Today.AddDays(1)) return "明天 " + d.ToString("HH:mm");
                return Core.I18n.FormatDate(d, "M月d日 HH:mm");
            }
        }

        public bool IsOverdue
        {
            get { return !Done && DueLocal.HasValue && DueLocal.Value <= DateTime.Now; }
        }
    }

    public class TodoFile
    {
        public List<TodoItem> Items { get; set; } = new List<TodoItem>();
    }

    /// <summary>
    /// 待办清单：本地 JSON 存储，到点由宠物提醒一次（不重复轰炸）。
    /// 与闹钟分开：闹钟是"叫醒/日程"，待办是"事情还没做"。
    /// </summary>
    public class TodoService
    {
        private readonly object _gate = new object();
        private List<TodoItem> _items = new List<TodoItem>();
        private DispatcherTimer _timer;

        /// <summary>某条待办到点了。</summary>
        public event Action<TodoItem> Due;
        /// <summary>清单有变化（增删改），供面板刷新。</summary>
        public event Action Changed;

        public IReadOnlyList<TodoItem> Items
        {
            get { lock (_gate) { return new List<TodoItem>(_items); } }
        }

        public int OpenCount
        {
            get { lock (_gate) { return _items.FindAll(x => !x.Done).Count; } }
        }

        public void Load()
        {
            var data = Json.Load(AppPaths.TodoFile, new TodoFile());
            lock (_gate)
            {
                _items = (data == null || data.Items == null) ? new List<TodoItem>() : data.Items;
                foreach (var it in _items)
                {
                    if (it.Id == null) it.Id = Guid.NewGuid().ToString("N");
                    if (it.Text == null) it.Text = "";
                }
            }
        }

        public void Save()
        {
            try
            {
                List<TodoItem> copy;
                lock (_gate) { copy = new List<TodoItem>(_items); }
                Json.Save(AppPaths.TodoFile, new TodoFile { Items = copy });
            }
            catch (Exception ex) { Log.Warn("保存待办失败: " + ex.Message); }
        }

        public TodoItem Add(string text, DateTime? due)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            var item = new TodoItem { Text = text, DueLocal = due, CreatedLocal = DateTime.Now };
            lock (_gate) { _items.Insert(0, item); }
            Save();
            RaiseChanged();
            return item;
        }

        public void Toggle(string id)
        {
            lock (_gate)
            {
                var it = _items.Find(x => x.Id == id);
                if (it == null) return;
                it.Done = !it.Done;
                if (!it.Done) it.Notified = false;   // 重新打开后，到点还要再提醒
            }
            Save();
            RaiseChanged();
        }

        public void UpdateText(string id, string text)
        {
            lock (_gate)
            {
                var it = _items.Find(x => x.Id == id);
                if (it == null) return;
                it.Text = (text ?? "").Trim();
            }
            Save();
            RaiseChanged();
        }

        public void SetDue(string id, DateTime? due)
        {
            lock (_gate)
            {
                var it = _items.Find(x => x.Id == id);
                if (it == null) return;
                it.DueLocal = due;
                it.Notified = false;
            }
            Save();
            RaiseChanged();
        }

        public void Remove(string id)
        {
            lock (_gate) { _items.RemoveAll(x => x.Id == id); }
            Save();
            RaiseChanged();
        }

        public void ClearDone()
        {
            lock (_gate) { _items.RemoveAll(x => x.Done); }
            Save();
            RaiseChanged();
        }

        public void Start()
        {
            if (_timer == null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background);
                _timer.Interval = TimeSpan.FromSeconds(20);
                _timer.Tick += (s, e) => CheckDue();
            }
            if (!_timer.IsEnabled) _timer.Start();
            CheckDue();
        }

        public void Stop()
        {
            if (_timer != null && _timer.IsEnabled) _timer.Stop();
        }

        /// <summary>检查到点项；每条只提醒一次。</summary>
        public void CheckDue()
        {
            var now = DateTime.Now;
            var due = new List<TodoItem>();
            lock (_gate)
            {
                foreach (var it in _items)
                {
                    if (it.Done || it.Notified || !it.DueLocal.HasValue) continue;
                    if (it.DueLocal.Value <= now)
                    {
                        it.Notified = true;
                        due.Add(it);
                    }
                }
            }
            if (due.Count == 0) return;
            Save();
            foreach (var it in due)
            {
                var h = Due;
                if (h != null)
                {
                    try { h(it); } catch (Exception ex) { Log.Warn("待办提醒失败: " + ex.Message); }
                }
            }
        }

        private void RaiseChanged()
        {
            var h = Changed;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }
    }
}
