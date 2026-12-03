using System;
using System.Windows;
using System.Windows.Input;
using GuluPet.Interop;

namespace GuluPet.UI
{
    /// <summary>
    /// 录制/滚动截图时的悬浮提示条：不抢焦点（用户还要在别的窗口里滚轮），但按钮可点。
    /// </summary>
    public partial class RecordHudWindow : Window
    {
        public event Action Done;
        public event Action Cancelled;

        public RecordHudWindow()
        {
            InitializeComponent();
            SourceInitialized += (s, e) => MakeNoActivate();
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

        /// <summary>放到区域右下角，尽量不出屏。</summary>
        public void PlaceAt(int xPx, int yPx, int regionRight, int regionBottom, double scale = 0)
        {
            try
            {
                UpdateLayout();
                if (scale <= 0) scale = 1;
                double w = ActualWidth > 0 ? ActualWidth : 270;
                double h = ActualHeight > 0 ? ActualHeight : 90;

                // 区域是物理像素，窗口坐标是 DIP：先统一换算，再夹到工作区内
                double rightDip = regionRight / scale;
                double bottomDip = regionBottom / scale;
                double left = rightDip - w - 12;
                double top = bottomDip + 12;

                var wa = SystemParameters.WorkArea;
                if (top + h > wa.Bottom) top = bottomDip - h - 24;   // 下面放不下就放上方
                if (top < wa.Top + 8) top = wa.Top + 8;
                if (left < wa.Left + 8) left = wa.Left + 8;
                if (left + w > wa.Right - 8) left = wa.Right - w - 8;

                Left = left;
                Top = top;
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
