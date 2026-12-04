using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GuluPet.Core;
using GuluPet.Interop;
using GuluPet.Pet;

namespace GuluPet.UI
{
    /// <summary>浮层面板的公共行为：置顶、避开 Alt+Tab、在宠物附近呼出、Esc 关闭。</summary>
    public static class Chrome
    {
        public static void SetupFloating(Window w)
        {
            w.Topmost = true;
            w.ShowInTaskbar = false;
            // 窗口句柄在构造期还不存在，工具窗口样式必须等句柄创建后再设置。
            // 若调用时窗口已初始化（IsInitialized==true），SourceInitialized 不会再触发，
            // 改用 Dispatcher 延迟一拍再取句柄，否则样式永远设不上（浮层会出现在 Alt+Tab 里）。
            if (w.IsInitialized)
            {
                w.Dispatcher.BeginInvoke(new Action(() => ApplyToolWindow(w)),
                    DispatcherPriority.Loaded);
            }
            else
            {
                w.SourceInitialized += (s, e) => ApplyToolWindow(w);
            }

            w.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) w.Close();
            };
        }

        private static void ApplyToolWindow(Window w)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                var ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                ex |= NativeMethods.WS_EX_TOOLWINDOW;
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
            }
            catch { }
        }

        public static void PlaceNearPet(Window w)
        {
            w.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var hwnd = new WindowInteropHelper(w).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    RECT rect;
                    NativeMethods.GetWindowRect(hwnd, out rect);
                    int wPx = rect.Width;
                    int hPx = rect.Height;

                    int petX = 0, petY = 0;
                    var pet = App.Pet;
                    if (pet != null && pet.IsVisible)
                    {
                        petX = pet.AnchorX;
                        petY = pet.AnchorY;
                    }
                    else
                    {
                        var scr0 = WindowFx.GetPrimaryScreen();
                        petX = scr0.Work.Right - 200;
                        petY = scr0.Work.Bottom;
                    }

                    var scr = WindowFx.GetScreenForPoint(petX, petY);
                    int gap = 10;
                    int x = petX + 96;
                    int y = petY - hPx;

                    if (x + wPx > scr.Work.Right - 8) x = petX - wPx - 96;
                    if (x < scr.Work.Left + 8) x = scr.Work.Left + 8;
                    if (y + hPx > scr.Work.Bottom - 8) y = scr.Work.Bottom - hPx - 8;
                    if (y < scr.Work.Top + 8) y = scr.Work.Top + 8;

                    WindowFx.MoveToPixels(w, x, y);
                }
                catch (Exception ex)
                {
                    Log.Warn("面板定位失败: " + ex.Message);
                }
            }), DispatcherPriority.Loaded);
        }

        public static void CenterOnPrimary(Window w)
        {
            w.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var hwnd = new WindowInteropHelper(w).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    RECT rect;
                    NativeMethods.GetWindowRect(hwnd, out rect);
                    var scr = WindowFx.GetPrimaryScreen();
                    int x = scr.Work.Left + Math.Max(0, (scr.Work.Width - rect.Width) / 2);
                    int y = scr.Work.Top + Math.Max(0, (scr.Work.Height - rect.Height) / 2);
                    WindowFx.MoveToPixels(w, x, y);
                }
                catch { }
            }), DispatcherPriority.Loaded);
        }

        /// <summary>
        /// 把小对话框（确认/输入）居中到宠物所在的那块屏，而不是主屏——
        /// 宠物在扩展屏时，居中到主屏会让人以为没反应。
        /// </summary>
        public static void CenterNearPet(Window w)
        {
            w.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var hwnd = new WindowInteropHelper(w).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    RECT rect;
                    NativeMethods.GetWindowRect(hwnd, out rect);

                    int cx = 0, cy = 0;
                    var pet = App.Pet;
                    if (pet != null && pet.IsVisible) { cx = pet.AnchorX + 120; cy = pet.AnchorY + 200; }
                    else
                    {
                        Interop.POINT pt;
                        if (Interop.NativeMethods.GetCursorPos(out pt)) { cx = pt.X; cy = pt.Y; }
                        else { var p = WindowFx.GetPrimaryScreen(); cx = p.Work.Right / 2; cy = p.Work.Bottom / 2; }
                    }

                    var scr = WindowFx.GetScreenForPoint(cx, cy);
                    int x = scr.Work.Left + Math.Max(0, (scr.Work.Width - rect.Width) / 2);
                    int y = scr.Work.Top + Math.Max(0, (scr.Work.Height - rect.Height) / 2);
                    WindowFx.MoveToPixels(w, x, y);
                }
                catch { }
            }), DispatcherPriority.Loaded);
        }

        public static BitmapSource FaceImage(int size)
        {
            try
            {
                var skin = SkinLibrary.Get(App.Settings.Current.SkinId);
                if (skin == null) return null;
                var state = skin.GetState("idle");
                if (state == null || state.Frames == null || state.Frames.Length == 0) return null;
                return SpriteCache.Get(skin, state.Frames[0]);
            }
            catch { return null; }
        }
    }
}
