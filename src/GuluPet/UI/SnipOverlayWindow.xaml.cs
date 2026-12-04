using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GuluPet.Capture;
using GuluPet.Core;
using GuluPet.Interop;

namespace GuluPet.UI
{
    public enum SnipAction { Copy, Pin, Save, Scroll, Gif, Cancel }

    public class SnipResult
    {
        public BitmapSource Image;       // 裁好的选区（物理像素）
        public Int32Rect Rect;           // 相对显示器的物理像素区域
        public SnipAction Action;
    }

    /// <summary>
    /// 截图浮层：先冻结整屏，再在上面拖选。所有坐标都是**物理像素**（画布做过 1/scale 变换）。
    /// </summary>
    public partial class SnipOverlayWindow : Window
    {
        private readonly BitmapSource _frozen;
        private readonly int _originX, _originY, _pxW, _pxH;
        private double _scale;

        private bool _dragging;
        private bool _hasSelection;
        private Point _start;
        private Int32Rect _sel;

        public event Action<SnipResult> Finished;

        /// <param name="rectPx">要覆盖的屏幕物理矩形；跨屏截图时就是整个虚拟桌面。</param>
        public SnipOverlayWindow(Interop.RECT rectPx, BitmapSource frozen, double dpiScale)
        {
            InitializeComponent();
            _frozen = frozen;
            _originX = rectPx.Left;
            _originY = rectPx.Top;
            _pxW = rectPx.Width;
            _pxH = rectPx.Height;
            _scale = dpiScale <= 0 ? 1.0 : dpiScale;

            ApplyLayout();

            // 跨屏时窗口会横跨两种 DPI，WPF 的 DIP 换算会有舍入误差：
            // 上屏后再用物理像素精确摆一次，保证覆盖范围和截图区域一像素不差
            SourceInitialized += (s, e) =>
            {
                try { Interop.WindowFx.SetRectPixels(this, _originX, _originY, _pxW, _pxH); }
                catch (Exception ex) { Core.Log.Warn("截图浮层定位失败: " + ex.Message); }
            };

            Loaded += (s, e) =>
            {
                // 窗口真正上屏后，它拿到的 DPI 才是准的（宿主进程的 DPI 上下文可能和主屏不同），
                // 这里按实际 DPI 再摆一次，避免浮层只覆盖半个桌面
                try
                {
                    var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
                    double actual = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                    if (Math.Abs(actual - _scale) > 0.01)
                    {
                        Core.Log.Info("截图浮层 DPI 修正: " + _scale + " -> " + actual);
                        _scale = actual;
                        ApplyLayout();
                        Interop.WindowFx.SetRectPixels(this, _originX, _originY, _pxW, _pxH);
                    }
                }
                catch (Exception ex) { Core.Log.Warn("截图浮层 DPI 修正失败: " + ex.Message); }

                Stage.Width = _pxW;
                Stage.Height = _pxH;
                Backdrop.Source = _frozen;
                Backdrop.Width = _pxW;
                Backdrop.Height = _pxH;
                Dim.Width = _pxW;
                Dim.Height = _pxH;
                PlaceTopTip();
                Activate();
                Focus();
                Keyboard.Focus(this);
            };
        }

        /// <summary>
        /// 光标在画布里的位置（画布坐标 = 物理像素，原点 = 虚拟桌面左上角）。
        /// 不用 WPF 的 e.GetPosition(Stage)：窗口横跨两种 DPI 时，它会在屏幕交界处按各自缩放换算，
        /// 导致跨屏框选的起点跑到边界上。直接读物理光标位置最稳。
        /// </summary>
        private Point CursorInStage()
        {
            try
            {
                Interop.POINT pt;
                if (Interop.NativeMethods.GetCursorPos(out pt))
                    return new Point(pt.X - _originX, pt.Y - _originY);
            }
            catch { }
            return new Point(0, 0);
        }

        /// <summary>窗口尺寸、位置、画布缩放都按当前 _scale 重新算一遍。</summary>
        private void ApplyLayout()
        {
            double s = _scale <= 0 ? 1.0 : _scale;
            Width = _pxW / s;
            Height = _pxH / s;
            Left = _originX / s;
            Top = _originY / s;

            // 画布用物理像素当坐标（跨屏、抓取都方便），所以整块会被缩小 1/s 显示。
            // 但工具条、提示文字这些是"界面"，必须保持正常大小，否则 200% 屏上只有一半大、看不清。
            StageScale.ScaleX = 1.0 / s;
            StageScale.ScaleY = 1.0 / s;
            CounterScaleChrome();
        }

        /// <summary>把界面元素反向放大，抵消画布的 1/s 缩小，让字号保持正常。</summary>
        private void CounterScaleChrome()
        {
            double s = _scale <= 0 ? 1.0 : _scale;
            foreach (var el in new FrameworkElement[] { Toolbar, SizeTip, Magnifier, ScrollHint, TopTip })
            {
                if (el == null) continue;
                el.LayoutTransform = new System.Windows.Media.ScaleTransform(s, s);
            }
        }

        /// <summary>顶部提示条贴在**光标所在那块屏**的上方，而不是整个桌面的中间。</summary>
        private void PlaceTopTip()
        {
            try
            {
                TopTip.UpdateLayout();
                double s = _scale <= 0 ? 1.0 : _scale;
                double tipW = (TopTip.ActualWidth > 0 ? TopTip.ActualWidth : 420) * s;
                double tipH = (TopTip.ActualHeight > 0 ? TopTip.ActualHeight : 34) * s;

                Interop.POINT pt;
                int cx = _originX + _pxW / 2, cy = _originY + 18;
                if (Interop.NativeMethods.GetCursorPos(out pt)) { cx = pt.X; cy = pt.Y; }

                var scr = Interop.WindowFx.GetScreenForPoint(cx, cy);
                double monLeft = scr.Monitor.Left - _originX;
                double monTop = scr.Monitor.Top - _originY;
                double monW = scr.Monitor.Width;

                double left = monLeft + (monW - tipW) / 2;
                Canvas.SetLeft(TopTip, Math.Max(8, Math.Min(left, _pxW - tipW - 8)));
                Canvas.SetTop(TopTip, Math.Max(8, monTop + 18));
            }
            catch (Exception ex) { Core.Log.Warn("顶部提示定位失败: " + ex.Message); }
        }

        // ------------------------------------------------------------------
        // 鼠标
        // ------------------------------------------------------------------
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            var p = CursorInStage();
            _dragging = true;
            _hasSelection = false;
            _start = p;
            _sel = new Int32Rect((int)p.X, (int)p.Y, 0, 0);
            Toolbar.Visibility = Visibility.Collapsed;
            ScrollHint.Visibility = Visibility.Collapsed;
            CaptureMouse();
            UpdateSelection();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = CursorInStage();
            if (_dragging)
            {
                UpdateSelection(p);
            }
            else
            {
                UpdateMagnifier(p);
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            var p = CursorInStage();
            UpdateSelection(p);

            if (_sel.Width < 3 || _sel.Height < 3)
            {
                // 单击而不拖动：取消
                Finish(SnipAction.Cancel);
                return;
            }
            _hasSelection = true;
            Magnifier.Visibility = Visibility.Collapsed;
            GuideH.Visibility = Visibility.Collapsed;
            GuideV.Visibility = Visibility.Collapsed;
            ShowToolbar();
            e.Handled = true;
        }

        private void UpdateSelection(Point? current = null)
        {
            var p = current ?? _start;
            int x = (int)Math.Min(_start.X, p.X);
            int y = (int)Math.Min(_start.Y, p.Y);
            int w = (int)Math.Abs(p.X - _start.X);
            int h = (int)Math.Abs(p.Y - _start.Y);

            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                int side = Math.Max(w, h);
                w = side;
                h = side;
                if (p.X < _start.X) x = (int)_start.X - side;
                if (p.Y < _start.Y) y = (int)_start.Y - side;
            }

            x = Math.Max(0, Math.Min(x, _pxW - 1));
            y = Math.Max(0, Math.Min(y, _pxH - 1));
            w = Math.Max(0, Math.Min(w, _pxW - x));
            h = Math.Max(0, Math.Min(h, _pxH - y));

            _sel = new Int32Rect(x, y, w, h);
            if (w < 1 || h < 1)
            {
                SelRect.Visibility = Visibility.Collapsed;
                SelBorder.Visibility = Visibility.Collapsed;
                SizeTip.Visibility = Visibility.Collapsed;
                return;
            }

            SelRect.Visibility = Visibility.Visible;
            SelBorder.Visibility = Visibility.Visible;
            SizeTip.Visibility = Visibility.Visible;

            SelRect.Width = w;
            SelRect.Height = h;
            Canvas.SetLeft(SelRect, x);
            Canvas.SetTop(SelRect, y);
            SelRect.Fill = new ImageBrush(_frozen)
            {
                Viewbox = new Rect(x, y, w, h),
                ViewboxUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.Fill
            };

            SelBorder.Width = w;
            SelBorder.Height = h;
            Canvas.SetLeft(SelBorder, x);
            Canvas.SetTop(SelBorder, y);

            SizeText.Text = w + " × " + h;
            double tx = x;
            double ty = y - 30;
            if (ty < 4) ty = y + 4;
            Canvas.SetLeft(SizeTip, Math.Max(4, Math.Min(tx, _pxW - 110)));
            Canvas.SetTop(SizeTip, ty);
        }

        private void UpdateMagnifier(Point p)
        {
            Magnifier.Visibility = Visibility.Visible;
            GuideH.Visibility = Visibility.Visible;
            GuideV.Visibility = Visibility.Visible;

            GuideH.X1 = 0; GuideH.X2 = _pxW; GuideH.Y1 = GuideH.Y2 = p.Y;
            GuideV.Y1 = 0; GuideV.Y2 = _pxH; GuideV.X1 = GuideV.X2 = p.X;

            int zoomW = 26, zoomH = 20;
            int cx = (int)Math.Max(0, Math.Min(p.X - zoomW / 2, _pxW - zoomW));
            int cy = (int)Math.Max(0, Math.Min(p.Y - zoomH / 2, _pxH - zoomH));
            MagImage.Fill = new ImageBrush(_frozen)
            {
                Viewbox = new Rect(cx, cy, zoomW, zoomH),
                ViewboxUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.Fill
            };

            double mx = p.X + 18;
            double my = p.Y + 18;
            if (mx + 160 > _pxW) mx = p.X - 168;
            if (my + 130 > _pxH) my = p.Y - 138;
            Canvas.SetLeft(Magnifier, Math.Max(0, mx));
            Canvas.SetTop(Magnifier, Math.Max(0, my));
        }

        private void ShowToolbar()
        {
            Toolbar.Visibility = Visibility.Visible;
            Toolbar.UpdateLayout();
            double tw = Toolbar.ActualWidth > 0 ? Toolbar.ActualWidth : 330;
            double th = Toolbar.ActualHeight > 0 ? Toolbar.ActualHeight : 40;
            double tx = _sel.X + _sel.Width - tw;
            double ty = _sel.Y + _sel.Height + 10;
            if (ty + th > _pxH) ty = _sel.Y - th - 10;
            if (ty < 4) ty = _sel.Y + 4;
            tx = Math.Max(4, Math.Min(tx, _pxW - tw - 4));
            Canvas.SetLeft(Toolbar, tx);
            Canvas.SetTop(Toolbar, ty);
            Activate();
            Focus();
        }

        // ------------------------------------------------------------------
        // 键盘
        // ------------------------------------------------------------------
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_scrollMode) { HandleScrollKey(e); return; }

            switch (e.Key)
            {
                case Key.Escape:
                    Finish(SnipAction.Cancel);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    if (_hasSelection) { Finish(SnipAction.Copy); e.Handled = true; }
                    break;
                case Key.C when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                    if (_hasSelection) { Finish(SnipAction.Copy); e.Handled = true; }
                    break;
                case Key.S when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                    if (_hasSelection) { Finish(SnipAction.Save); e.Handled = true; }
                    break;
                case Key.L when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                    if (_hasSelection) { Finish(SnipAction.Scroll); e.Handled = true; }
                    break;
                case Key.G when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                    if (_hasSelection) { Finish(SnipAction.Gif); e.Handled = true; }
                    break;
                case Key.A when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                    _sel = new Int32Rect(0, 0, _pxW, _pxH);
                    _hasSelection = true;
                    _start = new Point(0, 0);
                    UpdateSelection(new Point(_pxW, _pxH));
                    ShowToolbar();
                    e.Handled = true;
                    break;
                case Key.Left: case Key.Right: case Key.Up: case Key.Down:
                    if (_hasSelection) { Nudge(e.Key); e.Handled = true; }
                    break;
            }
        }

        private void Nudge(Key key)
        {
            int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
            int dx = key == Key.Left ? -step : key == Key.Right ? step : 0;
            int dy = key == Key.Up ? -step : key == Key.Down ? step : 0;
            int x = Math.Max(0, Math.Min(_sel.X + dx, _pxW - _sel.Width));
            int y = Math.Max(0, Math.Min(_sel.Y + dy, _pxH - _sel.Height));
            _start = new Point(x, y);
            UpdateSelection(new Point(x + _sel.Width, y + _sel.Height));
            ShowToolbar();
        }

        // ------------------------------------------------------------------
        // 工具条动作
        // ------------------------------------------------------------------
        private void Copy_Click(object sender, RoutedEventArgs e) { Finish(SnipAction.Copy); }
        private void Pin_Click(object sender, RoutedEventArgs e) { Finish(SnipAction.Pin); }
        private void Save_Click(object sender, RoutedEventArgs e) { Finish(SnipAction.Save); }
        private void Scroll_Click(object sender, RoutedEventArgs e) { Finish(SnipAction.Scroll); }
        private void Gif_Click(object sender, RoutedEventArgs e) { Finish(SnipAction.Gif); }
        private void Cancel_Click(object sender, RoutedEventArgs e) { Finish(SnipAction.Cancel); }

        private void Finish(SnipAction action)
        {
            var image = action == SnipAction.Cancel ? null : ScreenCapture.Crop(_frozen, _sel.X, _sel.Y, _sel.Width, _sel.Height);
            Log.Info("截图选区(px) " + _sel.X + "," + _sel.Y + " " + _sel.Width + "x" + _sel.Height +
                     " 显示器 " + _pxW + "x" + _pxH + " scale=" + _scale + " 动作=" + action);
            var handler = Finished;
            Close();
            if (handler != null)
            {
                handler(new SnipResult
                {
                    Image = image,
                    Rect = new Int32Rect(_originX + _sel.X, _originY + _sel.Y, _sel.Width, _sel.Height),
                    Action = action
                });
            }
        }

        // ------------------------------------------------------------------
        // 滚动采集态（具体拼接交给 CaptureService）
        // ------------------------------------------------------------------
        private bool _scrollMode;

        private void BeginScrollMode()
        {
            if (!_hasSelection) return;
            _scrollMode = true;
            Toolbar.Visibility = Visibility.Collapsed;
            TopTip.Visibility = Visibility.Collapsed;
            SizeTip.Visibility = Visibility.Collapsed;
            ScrollHint.Visibility = Visibility.Visible;
            ScrollHint.UpdateLayout();
            double ss = _scale <= 0 ? 1.0 : _scale;
            double shW = (ScrollHint.ActualWidth > 0 ? ScrollHint.ActualWidth : 420) * ss;
            double hintLeft = (_sel.X + _sel.Width / 2.0) - shW / 2;
            Canvas.SetLeft(ScrollHint, Math.Max(8, Math.Min(hintLeft, _pxW - shW - 8)));
            Canvas.SetTop(ScrollHint, Math.Max(8, _sel.Y + 16));
            ScrollTitle.Text = "滚动截图 · 区域 " + _sel.Width + " × " + _sel.Height;
            ScrollSub.Text = "在区域里滚动鼠标滚轮，滚到底后按回车结束，Esc 取消";

            if (ScrollStarted != null) ScrollStarted(new Int32Rect(_originX + _sel.X, _originY + _sel.Y, _sel.Width, _sel.Height));
        }

        /// <summary>进入滚动态时把区域交给外部（外部负责抓帧与拼接）。</summary>
        public event Action<Int32Rect> ScrollStarted;
        /// <summary>滚动帧：每滚一下回调一次（外部已抓好整块区域）。</summary>
        public event Action ScrollTick;
        /// <summary>滚动态结束（回车=完成，Esc=取消）。</summary>
        public event Action<bool> ScrollEnded;

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            base.OnPreviewMouseWheel(e);
            if (!_scrollMode) return;
            e.Handled = true;
            if (ScrollTick != null) ScrollTick();
        }

        private void HandleScrollKey(KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _scrollMode = false;
                ScrollHint.Visibility = Visibility.Collapsed;
                if (ScrollEnded != null) ScrollEnded(true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                _scrollMode = false;
                if (ScrollEnded != null) ScrollEnded(false);
                Close();
                e.Handled = true;
            }
        }

        /// <summary>滚动态结束后由外部调用，关闭浮层。</summary>
        public void CloseAfterScroll()
        {
            Close();
        }

        public void SetScrollTitle(string title, string sub)
        {
            ScrollTitle.Text = title;
            ScrollSub.Text = sub;
        }
    }
}
