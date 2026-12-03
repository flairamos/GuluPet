using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using GuluPet.Core;

namespace GuluPet.Interop
{
    /// <summary>窗口 / 屏幕 / 系统状态相关的原生能力封装。</summary>
    public static class WindowFx
    {
        public static IntPtr Handle(Window w)
        {
            var helper = new WindowInteropHelper(w);
            return helper.Handle;
        }

        // ------------------------------------------------------------------
        // 扩展样式
        // ------------------------------------------------------------------
        public static void ApplyExtendedStyles(Window w)
        {
            var hwnd = Handle(w);
            if (hwnd == IntPtr.Zero) return;
            var ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            long want = ex | NativeMethods.WS_EX_TOOLWINDOW;
            if (want != ex)
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(want));
        }

        public static void SetClickThrough(Window w, bool enabled)
        {
            var hwnd = Handle(w);
            if (hwnd == IntPtr.Zero) return;
            var ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            long want = enabled
                ? (ex | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED)
                : (ex & ~(long)NativeMethods.WS_EX_TRANSPARENT);
            want |= NativeMethods.WS_EX_TOOLWINDOW;
            if (want != ex)
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(want));
        }

        public static void SetTopmost(Window w, bool topmost)
        {
            var hwnd = Handle(w);
            if (hwnd == IntPtr.Zero) return;
            NativeMethods.SetWindowPos(hwnd, topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
                0, 0, 0, 0, NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        public static void BringToFront(Window w)
        {
            var hwnd = Handle(w);
            if (hwnd == IntPtr.Zero) return;
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);
        }

        /// <summary>以物理像素移动窗口（跨屏 / 混合 DPI 下比 Window.Left 更可靠）。</summary>
        public static void MoveToPixels(Window w, int xPx, int yPx)
        {
            var hwnd = Handle(w);
            if (hwnd == IntPtr.Zero) return;
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, xPx, yPx, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }

        public static void GetWindowRectPx(Window w, out RECT rect)
        {
            rect = new RECT();
            var hwnd = Handle(w);
            if (hwnd == IntPtr.Zero) return;
            NativeMethods.GetWindowRect(hwnd, out rect);
        }

        // ------------------------------------------------------------------
        // 屏幕信息
        // ------------------------------------------------------------------
        public static ScreenInfo GetScreenForWindow(Window w)
        {
            var hwnd = Handle(w);
            if (hwnd != IntPtr.Zero) return GetScreenForWindow(hwnd);
            return GetPrimaryScreen();
        }

        public static ScreenInfo GetScreenForWindow(IntPtr hwnd)
        {
            var mon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            return FromMonitor(mon, hwnd);
        }

        public static ScreenInfo GetScreenForPoint(int xPx, int yPx)
        {
            var pt = new POINT(xPx, yPx);
            var mon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            return FromMonitor(mon, IntPtr.Zero);
        }

        public static ScreenInfo GetPrimaryScreen()
        {
            var mon = NativeMethods.MonitorFromPoint(new POINT(0, 0), NativeMethods.MONITOR_DEFAULTTOPRIMARY);
            return FromMonitor(mon, IntPtr.Zero);
        }

        private static ScreenInfo FromMonitor(IntPtr mon, IntPtr hwnd)
        {
            var info = new MONITORINFO();
            info.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO));
            var ok = NativeMethods.GetMonitorInfo(mon, ref info);
            double scale = 1.0;
            if (hwnd != IntPtr.Zero)
            {
                var dpi = NativeMethods.GetDpiForWindow(hwnd);
                if (dpi > 0) scale = dpi / 96.0;
            }
            if (!ok)
            {
                var wa = SystemParameters.WorkArea;
                return new ScreenInfo
                {
                    Work = new RECT { Left = (int)wa.Left, Top = (int)wa.Top, Right = (int)wa.Right, Bottom = (int)wa.Bottom },
                    Monitor = new RECT { Left = 0, Top = 0, Right = (int)SystemParameters.PrimaryScreenWidth, Bottom = (int)SystemParameters.PrimaryScreenHeight },
                    Scale = 1.0
                };
            }
            return new ScreenInfo { Work = info.rcWork, Monitor = info.rcMonitor, Scale = scale };
        }

        // ------------------------------------------------------------------
        // 系统状态
        // ------------------------------------------------------------------
        /// <summary>距用户最后一次输入经过的秒数。</summary>
        public static double IdleSeconds()
        {
            var info = new LASTINPUTINFO();
            info.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!NativeMethods.GetLastInputInfo(ref info)) return 0;
            uint tick = (uint)Environment.TickCount;
            return Math.Max(0, unchecked(tick - info.dwTime) / 1000.0);
        }

        /// <summary>前台窗口是否全屏（用于避让全屏游戏/视频）。</summary>
        public static bool IsForegroundFullscreen()
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            RECT r;
            if (!NativeMethods.GetWindowRect(hwnd, out r)) return false;
            if (r.Width < 100 || r.Height < 100) return false;
            var scr = GetScreenForWindow(hwnd);
            var mon = scr.Monitor;
            bool coverX = r.Left <= mon.Left + 2 && r.Right >= mon.Right - 2;
            bool coverY = r.Top <= mon.Top + 2 && r.Bottom >= mon.Bottom - 2;
            return coverX && coverY;
        }

        public static bool IsForegroundDesktopOrShell()
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return true;
            var cls = new System.Text.StringBuilder(256);
            GetClassName(hwnd, cls, 256);
            var name = cls.ToString();
            // 只排除真正的桌面/任务栏；UWP 全屏应用（ApplicationFrameWindow / CoreWindow）必须算作全屏
            return name == "Progman" || name == "WorkerW" || name == "Shell_TrayWnd" ||
                   string.Equals(name, "GuluPet.TraySink", StringComparison.OrdinalIgnoreCase);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        // ------------------------------------------------------------------
        // 文件夹选择 / 回收站
        // ------------------------------------------------------------------
        public static string PickFolder(Window owner, string title)
        {
            var bi = new BROWSEINFO();
            bi.hwndOwner = owner == null ? IntPtr.Zero : Handle(owner);
            bi.lpszTitle = title ?? "选择文件夹";
            bi.ulFlags = NativeMethods.BIF_RETURNONLYFSDIRS | NativeMethods.BIF_NEWDIALOGSTYLE;
            var pidl = NativeMethods.SHBrowseForFolder(ref bi);
            if (pidl == IntPtr.Zero) return null;
            try
            {
                var sb = new System.Text.StringBuilder(1024);
                if (NativeMethods.SHGetPathFromIDList(pidl, sb)) return sb.ToString();
                return null;
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FreeCoTaskMem(pidl);
            }
        }

        /// <summary>删除到回收站（可撤销，避免误删风险）。</summary>
        public static bool Recycle(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return false;
                var op = new SHFILEOPSTRUCT();
                op.wFunc = NativeMethods.FO_DELETE;
                op.pFrom = path + "\0\0";
                op.fFlags = (ushort)(NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMATION |
                                     NativeMethods.FOF_SILENT | NativeMethods.FOF_NOERRORUI);
                int rc = NativeMethods.SHFileOperation(ref op);
                return rc == 0;
            }
            catch (Exception ex)
            {
                Log.Warn("回收站删除失败: " + ex.Message);
                return false;
            }
        }

        public static void PlaySystemSound(string alias)
        {
            try { NativeMethods.PlaySound(alias, IntPtr.Zero, NativeMethods.SND_ALIAS | NativeMethods.SND_ASYNC); }
            catch { }
        }

        public static string HumanSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024).ToString("0.#") + " MB";
            return (bytes / 1024.0 / 1024 / 1024).ToString("0.##") + " GB";
        }

        public static bool IsDirectory(string path)
        {
            try { return Directory.Exists(path); } catch { return false; }
        }
    }

    public struct ScreenInfo
    {
        public RECT Work;
        public RECT Monitor;
        public double Scale;

        public int WorkWidth { get { return Work.Width; } }
        public int WorkHeight { get { return Work.Height; } }
    }
}
