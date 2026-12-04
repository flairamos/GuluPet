using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using GuluPet.Core;

namespace GuluPet.Interop
{
    /// <summary>系统托盘图标（纯 Win32 Shell_NotifyIcon 实现，不引入 WinForms，内存更省）。</summary>
    public class TrayIcon : IDisposable
    {
        private const uint CallbackMessage = 0x0400 + 0x101;
        private const uint IconId = 1;

        private HwndSource _source;
        private IntPtr _hIcon = IntPtr.Zero;
        private bool _added;
        private uint _taskbarCreatedMsg;
        private string _tooltip = "咕噜桌宠";   // 实际显示前会过一次 I18n

        public event Action LeftClick;
        public event Action DoubleClick;
        public event Action RightClick;

        public IntPtr SinkHandle { get { return _source == null ? IntPtr.Zero : _source.Handle; } }

        public void Install()
        {
            try
            {
                // 注意：托盘图标必须挂在一个"普通窗口"上，message-only 窗口在部分系统上
                // 会导致 Shell_NotifyIcon 静默失败，这里用隐藏的顶层工具窗口。
                var p = new HwndSourceParameters("GuluPet.TraySink")
                {
                    WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                    ExtendedWindowStyle = NativeMethods.WS_EX_TOOLWINDOW,
                    Width = 1,
                    Height = 1,
                    PositionX = -32000,
                    PositionY = -32000
                };
                _source = new HwndSource(p);
                _source.AddHook(WndProc);

                _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");
                _hIcon = LoadAppIcon();

                var data = BuildData();
                _added = NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref data);
                Log.Info("托盘：hIcon=" + _hIcon.ToInt64() + " hwnd=" + _source.Handle.ToInt64() + " 添加结果=" + _added);
                if (!_added) StartRetry();
                if (!_added) Log.Warn("托盘图标添加失败");
            }
            catch (Exception ex)
            {
                Log.Error("初始化托盘失败", ex);
            }
        }

        private IntPtr LoadAppIcon()
        {
            try
            {
                var exe = AppPaths.ExePath;
                var large = new IntPtr[1];
                var small = new IntPtr[1];
                var n = NativeMethods.ExtractIconEx(exe, 0, large, small, 1);
                Log.Info("托盘：从 " + exe + " 提取图标 count=" + n + " large=" + large[0].ToInt64() + " small=" + small[0].ToInt64());
                if (n > 0)
                {
                    // 两个句柄都拿到了，只用一个；另一个必须立刻销毁，否则每次启动漏一个图标句柄
                    IntPtr keep = IntPtr.Zero;
                    if (small[0] != IntPtr.Zero) keep = small[0];
                    else if (large[0] != IntPtr.Zero) keep = large[0];

                    if (keep != IntPtr.Zero)
                    {
                        if (large[0] != IntPtr.Zero && large[0] != keep) NativeMethods.DestroyIcon(large[0]);
                        if (small[0] != IntPtr.Zero && small[0] != keep) NativeMethods.DestroyIcon(small[0]);
                        return keep;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("提取托盘图标失败: " + ex.Message);
            }
            return NativeMethods.LoadIcon(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
        }

        private NOTIFYICONDATA BuildData()
        {
            var data = new NOTIFYICONDATA();
            data.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA));
            data.hWnd = _source.Handle;
            data.uID = IconId;
            data.uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP;
            data.uCallbackMessage = CallbackMessage;
            data.hIcon = _hIcon;
            data.szTip = Truncate(_tooltip, 120);
            return data;
        }

        private IntPtr _retryTimer;
        private int _retryCount;

        /// <summary>登录自启时任务栏可能还没准备好，这里退避重试直到挂上为止。</summary>
        private void StartRetry()
        {
            try
            {
                var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background);
                timer.Interval = TimeSpan.FromSeconds(5);
                timer.Tick += (s, e) =>
                {
                    if (_added || _source == null || ++_retryCount > 60) { timer.Stop(); return; }
                    var data = BuildData();
                    _added = NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref data);
                    if (_added) { Log.Info("托盘图标重试成功"); timer.Stop(); }
                };
                timer.Start();
            }
            catch { }
        }

        public void SetTooltip(string tip)
        {
            _tooltip = tip ?? "";
            if (!_added || _source == null) return;
            var data = BuildData();
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data);
        }

        /// <summary>
        /// 系统通知（托盘气泡）：不依赖 WinRT/快捷方式，零额外依赖。
        /// flags：0x01 信息 / 0x02 警告 / 0x03 错误。
        /// </summary>
        public void ShowBalloon(string title, string body, uint flags = 0x01)
        {
            try
            {
                if (!_added || _source == null) return;
                var data = BuildData();
                data.uFlags = NativeMethods.NIF_INFO;
                data.szInfoTitle = Truncate(title ?? "咕噜桌宠", 60);
                data.szInfo = Truncate(body ?? "", 250);
                data.dwInfoFlags = flags;
                NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data);
            }
            catch (Exception ex) { Log.Warn("弹出通知失败: " + ex.Message); }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == CallbackMessage)
            {
                int evt = lParam.ToInt32();
                if (evt == NativeMethods.WM_LBUTTONUP)
                {
                    var h = LeftClick; if (h != null) h();
                    handled = true;
                }
                else if (evt == NativeMethods.WM_LBUTTONDBLCLK)
                {
                    var h = DoubleClick; if (h != null) h();
                    handled = true;
                }
                else if (evt == NativeMethods.WM_RBUTTONUP || evt == 0x007B /* WM_CONTEXTMENU */)
                {
                    var h = RightClick; if (h != null) h();
                    handled = true;
                }
                return IntPtr.Zero;
            }

            if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
            {
                // 资源管理器重启后重新挂载托盘图标
                var data = BuildData();
                _added = NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref data);
                Log.Info("资源管理器重启，托盘图标已恢复");
                handled = true;
            }
            return IntPtr.Zero;
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max);
        }

        public void Dispose()
        {
            try
            {
                if (_added)
                {
                    var data = BuildData();
                    NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref data);
                    _added = false;
                }
                if (_source != null)
                {
                    _source.RemoveHook(WndProc);
                    _source.Dispose();
                    _source = null;
                }
                if (_hIcon != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(_hIcon);
                    _hIcon = IntPtr.Zero;
                }
            }
            catch { }
        }
    }
}
