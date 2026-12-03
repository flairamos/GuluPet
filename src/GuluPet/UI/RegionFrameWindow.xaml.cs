using System;
using System.Windows;
using System.Windows.Interop;
using GuluPet.Core;
using GuluPet.Interop;

namespace GuluPet.UI
{
    /// <summary>
    /// 长图 / 录制时标出抓取区域：**边框画在选区外侧**，选区内部不画任何东西，
    /// 否则边框会被自己截进长图里（GDI 抓屏会把置顶窗口一起拍下来）。
    /// 完全鼠标穿透、不抢焦点，不影响你在目标窗口里滚动。
    /// </summary>
    public partial class RegionFrameWindow : Window
    {
        /// <summary>外扩宽度（DIP），和边框粗细一致。</summary>
        private const double Inflate = 3;

        public RegionFrameWindow()
        {
            InitializeComponent();
            SourceInitialized += (s, e) =>
            {
                try
                {
                    var hwnd = new WindowInteropHelper(this).Handle;
                    long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                    ex |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW;
                    NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
                }
                catch (Exception ex) { Log.Warn("区域框穿透设置失败: " + ex.Message); }
            };
        }

        /// <summary>rect 是物理像素，窗口坐标是 DIP；窗口外扩 Inflate，边框不会盖住被抓内容。</summary>
        public void PlaceAt(int xPx, int yPx, int wPx, int hPx, double scale)
        {
            try
            {
                if (scale <= 0) scale = 1;
                Left = (xPx / scale) - Inflate;
                Top = (yPx / scale) - Inflate;
                Width = Math.Max(1, (wPx / scale) + Inflate * 2);
                Height = Math.Max(1, (hPx / scale) + Inflate * 2);
            }
            catch (Exception ex) { Log.Warn("区域框定位失败: " + ex.Message); }
        }
    }
}
