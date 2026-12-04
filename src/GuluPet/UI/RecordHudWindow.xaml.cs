using System;
using System.Windows;
using System.Windows.Input;
using GuluPet.Interop;

namespace GuluPet.UI
{
    /// <summary>
    /// 录制/滚动截图时的悬浮提示条：不抢焦点（用户还要在别的窗口里滚轮），但按钮可点。
    /// 位置必须跟着**选区所在的那块屏**走；跨屏时用物理像素摆，不能在 DIP 里算
    /// （混屏是 200% + 100%，DIP 换算会把提示条拉回主屏）。
    /// </summary>
    public partial class RecordHudWindow : Window
    {
        public event Action Done;
        public event Action Cancelled;

        private int _regionX, _regionY, _regionRight, _regionBottom;
        private bool _hasTarget;

        public RecordHudWindow()
        {
            InitializeComponent();
            SourceInitialized += (s, e) => MakeNoActivate();
            Loaded += (s, e) => ApplyPosition();
            // SizeToContent 的窗口在 Loaded 时尺寸可能还没定，尺寸一变就重新摆一次
            SizeChanged += (s, e) => ApplyPosition();
            ContentRendered += (s, e) => ApplyPosition();
        }

        private void MakeNoActivate()
        {
            try
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                ex |= NativeMethods.WS_EX_TOOLWINDOW | 0x08000000L /*WS_EX_NOACTIVATE*/;
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
            }
            catch { }
        }

        public void SetText(string title, string sub)
        {
            TitleText.Text = title;
            SubText.Text = sub;
        }

        public void SetDoneText(string text)
        {
            DoneBtn.Content = text;
        }

        /// <summary>记住选区（物理像素）；窗口上屏后再按物理像素精确摆放。</summary>
        public void PlaceAt(int xPx, int yPx, int regionRight, int regionBottom, double scale = 0)
        {
            _regionX = xPx;
            _regionY = yPx;
            _regionRight = regionRight;
            _regionBottom = regionBottom;
            _hasTarget = true;
            ApplyPosition();
        }

        /// <summary>按选区所在显示器的物理工作区摆位，默认贴选区右下角外侧。</summary>
        private void ApplyPosition()
        {
            if (!_hasTarget) return;
            try
            {
                UpdateLayout();

                int w, h;
                var wr = new RECT();
                WindowFx.GetWindowRectPx(this, out wr);
                w = wr.Width;
                h = wr.Height;
                if (w <= 0 || h <= 0)
                {
                    // 还没上屏时用 DIP 尺寸乘缩放兜底
                    double s = 1;
                    try { var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this); if (dpi.DpiScaleX > 0) s = dpi.DpiScaleX; } catch { }
                    w = (int)((ActualWidth > 0 ? ActualWidth : 270) * s);
                    h = (int)((ActualHeight > 0 ? ActualHeight : 90) * s);
                }

                // 选区中点所在显示器的物理工作区，用来夹边界
                var scr = WindowFx.GetScreenForPoint((_regionX + _regionRight) / 2, (_regionY + _regionBottom) / 2);
                var wa = scr.Work;
                if (wa.Width <= 0 || wa.Height <= 0) wa = scr.Monitor;

                int x = _regionRight - w - 24;
                int y = _regionBottom + 24;

                if (y + h > wa.Bottom) y = _regionY - h - 24;      // 下面放不下就放选区上方
                if (y < wa.Top + 8) y = wa.Top + 8;
                if (x < wa.Left + 8) x = wa.Left + 8;
                if (x + w > wa.Right - 8) x = wa.Right - w - 8;

                WindowFx.SetRectPixels(this, x, y, w, h);
            }
            catch (Exception ex) { Core.Log.Warn("HUD 定位失败: " + ex.Message); }
        }

        private void Done_Click(object sender, RoutedEventArgs e)
        {
            var h = Done;
            if (h != null) h();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            var h = Cancelled;
            if (h != null) h();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // HUD 不抢焦点，这里一般收不到键；保留给鼠标点击后用
            base.OnKeyDown(e);
            if (e.Key == Key.Escape) { var h = Cancelled; if (h != null) h(); }
        }
    }
}
