using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GuluPet.Core;

namespace GuluPet.Capture
{
    /// <summary>
    /// 屏幕与窗口抓取（纯 GDI，零依赖）。
    /// 注意：本进程是 PerMonitorV2 DPI 感知的，所以这里的坐标一律是**物理像素**。
    /// </summary>
    public static class ScreenCapture
    {
        private const int SRCCOPY = 0x00CC0020;
        private const int CAPTUREBLT = 0x40000000;
        private const int DIB_RGB_COLORS = 0;
        private const int BI_RGB = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h,
            IntPtr hdcSrc, int xSrc, int ySrc, int rop);
        [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines,
            [Out] byte[] bits, ref BITMAPINFOHEADER info, uint usage);

        /// <summary>抓一块屏幕区域，返回自顶向下的 BGRA 字节（stride = w*4）。</summary>
        public static byte[] CaptureBgra(int x, int y, int w, int h)
        {
            if (w <= 0 || h <= 0) throw new ArgumentException("抓取区域为空");
            IntPtr screenDc = IntPtr.Zero, memDc = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                screenDc = GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) throw new InvalidOperationException("GetDC 失败");
                memDc = CreateCompatibleDC(screenDc);
                bmp = CreateCompatibleBitmap(screenDc, w, h);
                if (bmp == IntPtr.Zero) throw new InvalidOperationException("创建位图失败");
                old = SelectObject(memDc, bmp);

                if (!BitBlt(memDc, 0, 0, w, h, screenDc, x, y, SRCCOPY | CAPTUREBLT))
                    throw new InvalidOperationException("BitBlt 失败");

                var info = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                    biWidth = w,
                    biHeight = -h,          // 负数 = 自顶向下
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB
                };
                var buffer = new byte[w * h * 4];
                int lines = GetDIBits(memDc, bmp, 0, (uint)h, buffer, ref info, DIB_RGB_COLORS);
                if (lines == 0) throw new InvalidOperationException("GetDIBits 失败");
                return buffer;
            }
            finally
            {
                if (memDc != IntPtr.Zero && old != IntPtr.Zero) SelectObject(memDc, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                if (memDc != IntPtr.Zero) DeleteDC(memDc);
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        /// <summary>把 BGRA 字节转成可冻结的位图（WPF 显示/裁剪用）。</summary>
        public static BitmapSource FromBgra(byte[] bgra, int w, int h, int stride = 0)
        {
            if (stride <= 0) stride = w * 4;
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, stride);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>抓整个显示器（物理像素）。</summary>
        public static BitmapSource CaptureMonitor(Interop.RECT monitor)
        {
            return CaptureRegion(monitor);
        }

        /// <summary>抓任意物理矩形；跨屏截图时传虚拟桌面矩形，一次抓全所有显示器。</summary>
        public static BitmapSource CaptureRegion(Interop.RECT rect)
        {
            // BitBlt 也受线程 DPI 虚拟化影响：切到 PerMonitorV2 才和显示器矩形处于同一套物理坐标
            IntPtr prev = IntPtr.Zero;
            try { prev = Interop.NativeMethods.SetThreadDpiAwarenessContext(Interop.NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); }
            catch { }
            try
            {
                var data = CaptureBgra(rect.Left, rect.Top, rect.Width, rect.Height);
                return FromBgra(data, rect.Width, rect.Height);
            }
            finally
            {
                if (prev != IntPtr.Zero)
                {
                    try { Interop.NativeMethods.SetThreadDpiAwarenessContext(prev); } catch { }
                }
            }
        }

        /// <summary>从一张大图里裁一块（用于确认选区后取图）。</summary>
        public static BitmapSource Crop(BitmapSource source, int x, int y, int w, int h)
        {
            if (source == null) return null;
            x = Math.Max(0, Math.Min(x, source.PixelWidth - 1));
            y = Math.Max(0, Math.Min(y, source.PixelHeight - 1));
            w = Math.Max(1, Math.Min(w, source.PixelWidth - x));
            h = Math.Max(1, Math.Min(h, source.PixelHeight - y));
            var crop = new CroppedBitmap(source, new System.Windows.Int32Rect(x, y, w, h));
            crop.Freeze();
            return crop;
        }

        public static void SavePng(BitmapSource image, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var fs = File.Create(path)) encoder.Save(fs);
        }

        /// <summary>默认保存目录：图片\咕噜截图。</summary>
        public static string DefaultSaveDir()
        {
            try
            {
                var pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (string.IsNullOrEmpty(pics)) pics = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var dir = Path.Combine(pics, "咕噜截图");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
            catch
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
        }

        public static string NewImagePath(string prefix)
        {
            var name = prefix + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png";
            return Path.Combine(DefaultSaveDir(), name);
        }
    }
}
