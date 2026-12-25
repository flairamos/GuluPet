using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using GuluPet.Core;
using GuluPet.UI;

namespace GuluPet.Capture
{
    /// <summary>
    /// 截图套件的对外入口：截图 → 浮层选区 → 复制 / 贴图 / 保存 / 滚动长图 / GIF。
    /// 全部在本地完成，只有写文件与剪贴板两类副作用。
    /// </summary>
    public static class CaptureService
    {
        private static BitmapSource _lastImage;
        private static Int32Rect _lastRect;
        private static readonly List<PinWindow> _pins = new List<PinWindow>();
        private static SnipOverlayWindow _overlay;

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmon, int dpiType, out uint dpiX, out uint dpiY);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        /// <summary>抓当前鼠标所在显示器并进入选区。</summary>
        public static void StartCapture()
        {
            // 先把宠物和自己藏起来，等一帧让 DWM 真的把窗口撤下去，避免把宠物拍进截图
            try
            {
                if (App.Pet != null) App.Pet.HidePet(false);
                HideAllPins();
            }
            catch { }

            var delay = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
            delay.Tick += (s, e) =>
            {
                delay.Stop();
                DoCapture();
            };
            delay.Start();
        }

        private static void DoCapture()
        {
            try
            {
                POINT pt;
                GetCursorPos(out pt);

                // 覆盖整个虚拟桌面（所有显示器并集），鼠标可以跨到扩展屏继续框选
                var virtualPx = Interop.WindowFx.VirtualDesktopPx();

                // 跨越多个显示器时，窗口 DPI 由"占比最大的那块屏"决定；
                // 用虚拟桌面中心点取缩放，正好等于系统采用的 DPI，画布才能和物理像素 1:1 对上
                double scale = DpiScaleForPoint(virtualPx.Left + virtualPx.Width / 2,
                                                virtualPx.Top + virtualPx.Height / 2);

                var frozen = ScreenCapture.CaptureRegion(virtualPx);
                if (_overlay != null)
                {
                    try { _overlay.Close(); } catch { }
                    _overlay = null;
                }
                var overlay = new SnipOverlayWindow(virtualPx, frozen, scale);
                overlay.Finished += HandleResult;
                overlay.Closed += delegate { if (ReferenceEquals(_overlay, overlay)) _overlay = null; };
                _overlay = overlay;
                overlay.Show();
                overlay.Activate();
                Log.Info("截图：开始，虚拟桌面 (" + virtualPx.Left + "," + virtualPx.Top + ") " +
                         virtualPx.Width + "x" + virtualPx.Height + " @" + scale);
            }
            catch (Exception ex)
            {
                Log.Error("截图失败", ex);
                if (App.Pet != null)
                {
                    App.Pet.ShowPet();
                    App.Pet.Say("截图没成功，再看看日志。", 3000);
                }
            }
        }

        /// <summary>给定屏幕物理坐标所在显示器的缩放（外部调用）。</summary>
        public static double DpiScaleForPointStatic(int x, int y) { return DpiScaleForPoint(x, y); }

        private static double DpiScaleForPoint(int x, int y)
        {
            try
            {
                var pt = new POINT { X = x, Y = y };
                var mon = MonitorFromPoint(pt, 2 /*NEAREST*/);
                uint dx, dy;
                if (GetDpiForMonitor(mon, 0 /*EFFECTIVE*/, out dx, out dy) == 0 && dx > 0) return dx / 96.0;
            }
            catch { }
            return 1.0;
        }

        private static void HandleResult(SnipResult r)
        {
            if (r == null) return;
            RestorePins();
            if (App.Pet != null) App.Pet.ShowPet();

            switch (r.Action)
            {
                case SnipAction.Cancel:
                    return;

                case SnipAction.Copy:
                    CopyToClipboard(r.Image);
                    Say("已复制到剪贴板。");
                    Remember(r);
                    break;

                case SnipAction.Pin:
                    Remember(r);
                    PinImage(r.Image, r.Rect.X, r.Rect.Y);
                    break;

                case SnipAction.Save:
                    SaveImage(r.Image);
                    Remember(r);
                    break;

                case SnipAction.Gif:
                    Remember(r);
                    StartGifRecording(r.Rect);
                    break;

                case SnipAction.Scroll:
                    Remember(r);
                    StartScrollCapture(r.Rect);
                    break;
            }
        }

        public static void CopyToClipboard(BitmapSource image)
        {
            try
            {
                if (image != null) Clipboard.SetImage(image);
            }
            catch (Exception ex) { Log.Warn("复制到剪贴板失败: " + ex.Message); }
        }

        private static void Remember(SnipResult r)
        {
            _lastImage = r.Image;
            _lastRect = r.Rect;
        }

        /// <summary>F3：贴出最近一次截图；没有可贴的图时只提示，绝不触发截图。</summary>
        public static void PinLast()
        {
            var image = _lastImage;
            if (image == null)
            {
                Say("还没有可贴的截图：先按 F1 截一张，再按贴图键。", 3000);
                return;
            }
            PinImage(image, _lastRect.X + 24, _lastRect.Y + 24);
        }

        public static void PinImage(BitmapSource image, int screenX, int screenY)
        {
            try
            {
                if (image == null) return;
                double scale = DpiScaleForPoint(screenX, screenY);
                var pin = new PinWindow(image, new Point(screenX / scale + 8, screenY / scale + 8), scale);
                pin.Closed += delegate { _pins.Remove(pin); };
                _pins.Add(pin);
                pin.Show();
                Say("贴好了，拖我就能挪。", 2400);
            }
            catch (Exception ex) { Log.Warn("贴图失败: " + ex.Message); }
        }

        public static void CloseAllPins()
        {
            foreach (var p in new List<PinWindow>(_pins))
            {
                try { p.Close(); } catch { }
            }
            _pins.Clear();
        }

        /// <summary>截屏期间把贴图藏起来（不销毁），截完再恢复。</summary>
        private static void HideAllPins()
        {
            foreach (var p in _pins)
            {
                try { p.Visibility = Visibility.Collapsed; } catch { }
            }
        }

        private static void RestorePins()
        {
            foreach (var p in _pins)
            {
                try { p.Visibility = Visibility.Visible; } catch { }
            }
        }

        private static void SaveImage(BitmapSource image)
        {
            try
            {
                var path = ScreenCapture.NewImagePath("截图");
                ScreenCapture.SavePng(image, path);
                Say("已保存到 图片\\咕噜截图。", 3000);
                Log.Info("截图已保存: " + path);
            }
            catch (Exception ex)
            {
                Log.Warn("保存截图失败: " + ex.Message);
                Say("保存失败了，看看日志。", 3000);
            }
        }

        // ------------------------------------------------------------------
        // 滚动长图 / GIF（由 RecordService 实现）
        // ------------------------------------------------------------------
        public static void StartGifRecording(Int32Rect rect)
        {
            RecordService.BeginGif(rect);
        }

        public static void StartScrollCapture(Int32Rect rect)
        {
            RecordService.BeginScroll(rect);
        }

        private static void Say(string text, int ms = 2600)
        {
            try { if (App.Pet != null) App.Pet.Say(text, ms); } catch { }
        }
    }
}
