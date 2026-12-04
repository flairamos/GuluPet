using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using GuluPet.Capture;
using GuluPet.Core;

namespace GuluPet.UI
{
    /// <summary>
    /// 贴图窗口：把截图钉在屏幕上（Snipaste 式）。拖动移动、滚轮缩放、Ctrl+滚轮透明度、
    /// 双击复原、右键菜单、Esc 关闭。
    /// </summary>
    public partial class PinWindow : Window
    {
        private readonly BitmapSource _source;
        private readonly double _baseW, _baseH;
        private double _zoom = 1.0;
        private Point _dragStart;
        private bool _dragging;
        private bool _resizing;
        private Point _resizeStart;
        private double _resizeStartW, _resizeStartH;

        public PinWindow(BitmapSource image, Point screenDip, double dpiScale = 0)
        {
            InitializeComponent();
            _source = image;
            Pic.Source = image;

            double scale = dpiScale > 0 ? dpiScale : VisualTreeHelperSafe.DpiScale(this);
            if (scale <= 0) scale = 1;
            _baseW = image.PixelWidth / scale;
            _baseH = image.PixelHeight / scale;
            Width = _baseW;
            Height = _baseH;
            Left = screenDip.X;
            Top = screenDip.Y;

            Loaded += (s, e) =>
            {
                Activate();
                Focus();
            };
        }

        private void ApplyZoom()
        {
            _zoom = Math.Max(0.1, Math.Min(4.0, _zoom));
            Width = _baseW * _zoom;
            Height = _baseH * _zoom;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (e.ClickCount == 2)
            {
                _zoom = 1.0;
                ApplyZoom();
                e.Handled = true;
                return;
            }
            _dragging = true;
            _dragStart = e.GetPosition(this);
            CaptureMouse();
            TriggerShowControls();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging) return;
            var p = e.GetPosition(this);
            Left += (p.X - _dragStart.X);
            Top += (p.Y - _dragStart.Y);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_dragging)
            {
                _dragging = false;
                ReleaseMouseCapture();
            }
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                // Ctrl+滚轮：透明度
                double delta = e.Delta > 0 ? 0.1 : -0.1;
                Opacity = Math.Max(0.2, Math.Min(1.0, Opacity + delta));
            }
            else
            {
                // 以鼠标位置为锚点缩放
                var p = e.GetPosition(this);
                double oldW = Width, oldH = Height;
                _zoom *= e.Delta > 0 ? 1.1 : 1 / 1.1;
                ApplyZoom();
                Left -= (p.X / oldW) * (Width - oldW);
                Top -= (p.Y / oldH) * (Height - oldH);
            }
            e.Handled = true;
        }

        private void TriggerShowControls()
        {
            Frame.BorderThickness = new Thickness(3);   // 悬停时加粗一点，提示可以拖动缩放
            Grip.Visibility = Visibility.Visible;
        }

        // ---- 右下角缩放 ----
        private void Grip_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _resizing = true;
            _resizeStart = e.GetPosition(this);
            _resizeStartW = Width;
            _resizeStartH = Height;
            Grip.CaptureMouse();
            e.Handled = true;
        }

        private void Grip_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_resizing) return;
            var p = e.GetPosition(this);
            double w = Math.Max(24, _resizeStartW + (p.X - _resizeStart.X));
            double h = Math.Max(24, _resizeStartH + (p.Y - _resizeStart.Y));
            Width = w;
            Height = h;
        }

        private void Grip_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_resizing) return;
            _resizing = false;
            Grip.ReleaseMouseCapture();
            _zoom = _baseW > 0 ? Width / _baseW : 1.0;
            e.Handled = true;
        }

        // ---- 键盘 ----
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Delete) { Close(); e.Handled = true; }
            else if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                try { Clipboard.SetImage(_source); } catch { }
                e.Handled = true;
            }
        }

        // ---- 右键菜单 ----
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            var menu = new ContextMenu();
            menu.Items.Add(MakeItem("复制", delegate { try { Clipboard.SetImage(_source); } catch { } }));
            menu.Items.Add(MakeItem("另存为…", delegate { SaveAs(); }));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeItem("原尺寸", delegate { _zoom = 1.0; ApplyZoom(); }));
            menu.Items.Add(MakeItem("放大 10%", delegate { _zoom *= 1.1; ApplyZoom(); }));
            menu.Items.Add(MakeItem("缩小 10%", delegate { _zoom /= 1.1; ApplyZoom(); }));
            menu.Items.Add(new Separator());
            var top = new MenuItem { Header = "置顶显示", IsCheckable = true, IsChecked = Topmost };
            top.Click += delegate { Topmost = top.IsChecked; };
            menu.Items.Add(top);
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeItem("关闭（Esc）", delegate { Close(); }));
            menu.PlacementTarget = this;
            menu.IsOpen = true;
            e.Handled = true;
        }

        private static MenuItem MakeItem(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += delegate { try { action(); } catch { } };
            return mi;
        }

        private void SaveAs()
        {
            try
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "PNG 图片 (*.png)|*.png",
                    FileName = "贴图-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png"
                };
                if (dlg.ShowDialog() == true) ScreenCapture.SavePng(_source, dlg.FileName);
            }
            catch (Exception ex) { Log.Warn("另存贴图失败: " + ex.Message); }
        }
    }

    /// <summary>避免在构造函数里拿不到 DPI：按窗口所在屏估算缩放。</summary>
    internal static class VisualTreeHelperSafe
    {
        public static double DpiScale(Window w)
        {
            try
            {
                var source = PresentationSource.FromVisual(w);
                if (source != null && source.CompositionTarget != null)
                    return source.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            return 1.0;
        }
    }
}
