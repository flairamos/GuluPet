using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using GuluPet.Core;

namespace GuluPet.ClipboardHistory
{
    public class ClipItem
    {
        public string Text { get; set; } = "";
        public DateTime AtLocal { get; set; } = DateTime.Now;

        public string Preview
        {
            get
            {
                var t = (Text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                return t.Length <= 90 ? t : t.Substring(0, 90) + "…";
            }
        }

        public string TimeText { get { return AtLocal.ToString("HH:mm"); } }
    }

    /// <summary>
    /// 剪贴板历史：默认关闭，开启后只保留**文本**、最多 50 条，且只存在内存里（退出即清空）。
    /// 用 AddClipboardFormatListener 监听，不做轮询，不占用 CPU。
    /// </summary>
    public class ClipboardService
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;
        private const int MaxItems = 50;

        private HwndSource _source;
        private readonly List<ClipItem> _items = new List<ClipItem>();
        private string _lastText = "";

        public event Action Changed;

        public bool IsListening { get { return _source != null; } }

        public IReadOnlyList<ClipItem> Items { get { return _items; } }

        public void Start()
        {
            if (_source != null) return;
            try
            {
                var p = new HwndSourceParameters("GuluPet.ClipboardSink")
                {
                    Width = 0,
                    Height = 0,
                    PositionX = -32000,
                    PositionY = -32000,
                    WindowStyle = 0,
                    ExtendedWindowStyle = 0x00000080
                };
                _source = new HwndSource(p);
                _source.AddHook(WndProc);
                AddClipboardFormatListener(_source.Handle);
                Log.Info("剪贴板监听已开启");
            }
            catch (Exception ex)
            {
                Log.Warn("开启剪贴板监听失败: " + ex.Message);
                Stop();
            }
        }

        public void Stop()
        {
            if (_source == null) return;
            try
            {
                RemoveClipboardFormatListener(_source.Handle);
                _source.RemoveHook(WndProc);
                _source.Dispose();
            }
            catch { }
            _source = null;
            Log.Info("剪贴板监听已关闭");
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_CLIPBOARDUPDATE)
            {
                try { Capture(); } catch { }
            }
            return IntPtr.Zero;
        }

        private void Capture()
        {
            if (App.Settings == null || !App.Settings.Current.ClipboardHistoryEnabled) return;
            string text = null;
            try
            {
                if (!System.Windows.Clipboard.ContainsText()) return;
                text = System.Windows.Clipboard.GetText();
            }
            catch { return; }

            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > 20000) return;
            if (text == _lastText) return;
            _lastText = text;

            foreach (var it in _items)
            {
                if (it.Text == text)
                {
                    _items.Remove(it);
                    _items.Insert(0, it);
                    it.AtLocal = DateTime.Now;
                    RaiseChanged();
                    return;
                }
            }

            _items.Insert(0, new ClipItem { Text = text });
            while (_items.Count > MaxItems) _items.RemoveAt(_items.Count - 1);
            RaiseChanged();
        }

        public void Clear()
        {
            _items.Clear();
            RaiseChanged();
        }

        public void Remove(ClipItem item)
        {
            if (item == null) return;
            _items.Remove(item);
            RaiseChanged();
        }

        private void RaiseChanged()
        {
            var h = Changed;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    }
}
