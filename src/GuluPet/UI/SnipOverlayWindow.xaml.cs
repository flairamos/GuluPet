using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using GuluPet.Capture;
using GuluPet.Core;
using GuluPet.Interop;

namespace GuluPet.UI
{
    public enum SnipAction { Copy, Pin, Save, Scroll, Gif, Cancel }

    /// <summary>选区确认后的标注工具。</summary>
    public enum SnipTool { Select, Rect, Arrow, Text, Mosaic, Number }

    public class SnipResult
    {
        public BitmapSource Image;       // 裁好的选区（物理像素，已合成标注）
        public Int32Rect Rect;           // 相对显示器的物理像素区域
        public SnipAction Action;
    }

    /// <summary>
    /// 截图浮层：先冻结整屏，再在上面拖选。所有坐标都是**物理像素**（画布做过 1/scale 变换）。
    /// 选区确认后可在工具条里用矩形 / 箭头 / 文字做标注，标注会合成进复制 / 保存 / 贴图的结果。
    /// </summary>
    public partial class SnipOverlayWindow : Window
    {
        private enum AnnoKind { Rect, Arrow, Text, Mosaic, Number }

        private sealed class Annotation
        {
            public AnnoKind Kind;
            public Point Start;
            public Point End;          // 矩形 / 箭头用；文字只用 Start
            public Color Color;
            public double Thickness;   // 物理像素
            public double FontSize;    // 物理像素
            public string Text;
        }

        private static readonly Typeface TextTypeface =
            new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        private static readonly Typeface NumberTypeface =
            new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        /// <summary>马赛克色块边长（DIP）。按屏幕缩放换算成物理像素，保证不同 DPI 下观感一致。</summary>
        private const double MosaicBlockDip = 10.0;

        /// <summary>序号圆点直径（DIP）。</summary>
        private const double NumberBadgeDip = 22.0;

        private readonly BitmapSource _frozen;
        private readonly int _originX, _originY, _pxW, _pxH;
        private double _scale;

        private bool _dragging;
        private bool _draggingAnno;
        private bool _hasSelection;
        private Point _start;
        private Int32Rect _sel;

        // 重新框选时如果只是单击（没拖开），恢复原来的选区而不是退出截图
        private bool _hadSelectionBeforeDrag;
        private Int32Rect _selBeforeDrag;

        private readonly List<Annotation> _annos = new List<Annotation>();
        private readonly List<Annotation> _redo = new List<Annotation>();
        private Annotation _draft;
        private TextBox _textBox;
        private SnipTool _tool = SnipTool.Select;

        private Color _color = Color.FromRgb(0xF4, 0x43, 0x36);
        private bool _thick;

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

                UpdateToolButtons();
                UpdateColorButtons();
                UpdateUndoButtons();
                PlaceTopTip();

                // 全局热键唤起的浮层不一定会自动拿到前台键盘焦点，
                // 不抢的话用户按 R/A/T 或 Ctrl+Z 会落到别的窗口里
                try { Interop.WindowFx.ForceForeground(this); } catch { }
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
            if (AnnoLayer != null) { AnnoLayer.Width = _pxW; AnnoLayer.Height = _pxH; }
            if (TextEditLayer != null) { TextEditLayer.Width = _pxW; TextEditLayer.Height = _pxH; }
            CounterScaleChrome();
        }

        /// <summary>把界面元素反向放大，抵消画布的 1/s 缩小，让字号保持正常。</summary>
        private void CounterScaleChrome()
        {
            double s = _scale <= 0 ? 1.0 : _scale;
            foreach (var el in new FrameworkElement[] { Toolbar, SizeTip, ScrollHint, TopTip })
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

            // 点在工具条 / 提示条的留白上时不要误触重选
            if (Toolbar.IsMouseOver || ScrollHint.IsMouseOver || TopTip.IsMouseOver) return;

            // 点输入框以外的地方 = 结束文字输入，这一下不再画新东西
            if (_textBox != null)
            {
                CommitText();
                e.Handled = true;
                return;
            }

            if (_hasSelection && _tool != SnipTool.Select && InsideSelection(p))
            {
                BeginAnnotation(p);
                e.Handled = true;
                return;
            }

            BeginSelection(p);
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = CursorInStage();

            if (_draggingAnno && _draft != null)
            {
                _draft.End = ClampToSelection(p);
                RebuildAnnotations();
                return;
            }

            if (_dragging)
            {
                UpdateSelection(p);
            }
            else if (!_hasSelection)
            {
                UpdateGuides(p);
            }
            else
            {
                HideGuides();
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);

            if (_draggingAnno)
            {
                _draggingAnno = false;
                ReleaseMouseCapture();
                var a = _draft;
                _draft = null;
                if (a != null && (Math.Abs(a.End.X - a.Start.X) >= 3 || Math.Abs(a.End.Y - a.Start.Y) >= 3))
                {
                    _annos.Add(a);
                    _redo.Clear();
                }
                RebuildAnnotations();
                UpdateUndoButtons();
                e.Handled = true;
                return;
            }

            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            var p = CursorInStage();
            UpdateSelection(p);

            if (_sel.Width < 3 || _sel.Height < 3)
            {
                // 已有选区时只是点了一下：保留原选区，不退出截图；还没有选区才算取消
                if (_hadSelectionBeforeDrag)
                {
                    _sel = _selBeforeDrag;
                    _hasSelection = true;
                    ApplySelectionVisuals();
                    ShowToolbar();
                }
                else
                {
                    Finish(SnipAction.Cancel);
                }
                e.Handled = true;
                return;
            }
            _hasSelection = true;
            HideGuides();
            ClearAnnotations();
            UpdateAnnotationClip();
            ShowToolbar();
            e.Handled = true;
        }

        // ------------------------------------------------------------------
        // 选区
        // ------------------------------------------------------------------
        private void BeginSelection(Point p)
        {
            if (_textBox != null) CommitText();
            _hadSelectionBeforeDrag = _hasSelection;
            _selBeforeDrag = _sel;

            _dragging = true;
            _hasSelection = false;
            _start = p;
            _sel = new Int32Rect((int)p.X, (int)p.Y, 0, 0);
            Toolbar.Visibility = Visibility.Collapsed;
            ScrollHint.Visibility = Visibility.Collapsed;
            ClearAnnotations();
            UpdateAnnotationClip();
            CaptureMouse();
            UpdateSelection();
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
            ApplySelectionVisuals();
        }

        /// <summary>只按当前 _sel 刷新选区显示，不重新计算。</summary>
        private void ApplySelectionVisuals()
        {
            int x = _sel.X, y = _sel.Y, w = _sel.Width, h = _sel.Height;
            if (w < 1 || h < 1)
            {
                SelRect.Visibility = Visibility.Collapsed;
                SelBorder.Visibility = Visibility.Collapsed;
                SizeTip.Visibility = Visibility.Collapsed;
                UpdateAnnotationClip();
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
            double s = _scale <= 0 ? 1.0 : _scale;
            double tipW = 96 * s;
            double tx = x;
            double ty = y - 30 * s;
            if (ty < 4) ty = y + 4;
            Canvas.SetLeft(SizeTip, Math.Max(4, Math.Min(tx, _pxW - tipW - 4)));
            Canvas.SetTop(SizeTip, ty);

            UpdateAnnotationClip();
        }

        /// <summary>标注层只显示在选区里，别画到压暗的地方去。</summary>
        private void UpdateAnnotationClip()
        {
            RectangleGeometry clip = null;
            if (_hasSelection && _sel.Width > 0 && _sel.Height > 0)
                clip = new RectangleGeometry(new Rect(_sel.X, _sel.Y, _sel.Width, _sel.Height));
            AnnoLayer.Clip = clip;
            TextEditLayer.Clip = clip;
        }

        /// <summary>光标处只画两条细参考线，只在还没框选时出现。</summary>
        private void UpdateGuides(Point p)
        {
            GuideH.Visibility = Visibility.Visible;
            GuideV.Visibility = Visibility.Visible;

            GuideH.X1 = 0; GuideH.X2 = _pxW; GuideH.Y1 = GuideH.Y2 = p.Y;
            GuideV.Y1 = 0; GuideV.Y2 = _pxH; GuideV.X1 = GuideV.X2 = p.X;
        }

        private void HideGuides()
        {
            GuideH.Visibility = Visibility.Collapsed;
            GuideV.Visibility = Visibility.Collapsed;
        }

        private bool InsideSelection(Point p)
        {
            return _sel.Width > 0 && _sel.Height > 0 &&
                   p.X >= _sel.X && p.X <= _sel.X + _sel.Width &&
                   p.Y >= _sel.Y && p.Y <= _sel.Y + _sel.Height;
        }

        private Point ClampToSelection(Point p)
        {
            return new Point(
                Math.Max(_sel.X, Math.Min(p.X, _sel.X + _sel.Width)),
                Math.Max(_sel.Y, Math.Min(p.Y, _sel.Y + _sel.Height)));
        }

        private void ShowToolbar()
        {
            Toolbar.Visibility = Visibility.Visible;
            Toolbar.UpdateLayout();
            double s = _scale <= 0 ? 1.0 : _scale;
            double tw = (Toolbar.ActualWidth > 0 ? Toolbar.ActualWidth : 330) * s;
            double th = (Toolbar.ActualHeight > 0 ? Toolbar.ActualHeight : 40) * s;
            double tx = _sel.X + _sel.Width - tw;
            double ty = _sel.Y + _sel.Height + 10 * s;
            if (ty + th > _pxH) ty = _sel.Y - th - 10 * s;
            if (ty < 4) ty = _sel.Y + 4;
            tx = Math.Max(4, Math.Min(tx, _pxW - tw - 4));
            Canvas.SetLeft(Toolbar, tx);
            Canvas.SetTop(Toolbar, ty);
            Activate();
            Focus();
        }

        // ------------------------------------------------------------------
        // 标注
        // ------------------------------------------------------------------
        private double StrokeThickness()
        {
            double s = _scale <= 0 ? 1.0 : _scale;
            return (_thick ? 5.0 : 2.5) * s;
        }

        private void BeginAnnotation(Point p)
        {
            if (_tool == SnipTool.Text)
            {
                BeginText(p);
                return;
            }
            if (_tool == SnipTool.Number)
            {
                PlaceNumber(p);
                return;
            }

            AnnoKind kind;
            switch (_tool)
            {
                case SnipTool.Rect: kind = AnnoKind.Rect; break;
                case SnipTool.Mosaic: kind = AnnoKind.Mosaic; break;
                default: kind = AnnoKind.Arrow; break;
            }

            _draft = new Annotation
            {
                Kind = kind,
                Start = ClampToSelection(p),
                End = ClampToSelection(p),
                Color = _color,
                Thickness = StrokeThickness()
            };
            _draggingAnno = true;
            CaptureMouse();
            RebuildAnnotations();
        }

        private void ClearAnnotations()
        {
            CancelText();
            _annos.Clear();
            _redo.Clear();
            _draft = null;
            _draggingAnno = false;
            RebuildAnnotations();
            UpdateUndoButtons();
        }

        private void RebuildAnnotations()
        {
            AnnoLayer.Children.Clear();
            int number = 0;
            foreach (var a in _annos)
            {
                if (a.Kind == AnnoKind.Number) number++;
                AddAnnotationVisual(a, number);
            }
            if (_draft != null)
                AddAnnotationVisual(_draft, _draft.Kind == AnnoKind.Number ? number + 1 : 0);
        }

        private void AddAnnotationVisual(Annotation a, int number)
        {
            var brush = new SolidColorBrush(a.Color);
            switch (a.Kind)
            {
                case AnnoKind.Rect:
                    {
                        var r = new Rectangle
                        {
                            Width = Math.Abs(a.End.X - a.Start.X),
                            Height = Math.Abs(a.End.Y - a.Start.Y),
                            Stroke = brush,
                            StrokeThickness = a.Thickness,
                            StrokeLineJoin = PenLineJoin.Round,
                            IsHitTestVisible = false,
                            SnapsToDevicePixels = true
                        };
                        Canvas.SetLeft(r, Math.Min(a.Start.X, a.End.X));
                        Canvas.SetTop(r, Math.Min(a.Start.Y, a.End.Y));
                        AnnoLayer.Children.Add(r);
                        break;
                    }
                case AnnoKind.Arrow:
                    {
                        var path = new Path
                        {
                            Data = BuildArrowGeometry(a.Start, a.End, a.Thickness),
                            Stroke = brush,
                            Fill = brush,
                            StrokeThickness = a.Thickness,
                            StrokeStartLineCap = PenLineCap.Round,
                            StrokeEndLineCap = PenLineCap.Round,
                            StrokeLineJoin = PenLineJoin.Round,
                            IsHitTestVisible = false,
                            SnapsToDevicePixels = true
                        };
                        AnnoLayer.Children.Add(path);
                        break;
                    }
                case AnnoKind.Text:
                    {
                        var tb = new TextBlock
                        {
                            Text = a.Text ?? "",
                            Foreground = brush,
                            FontFamily = TextTypeface.FontFamily,
                            FontSize = a.FontSize,
                            IsHitTestVisible = false
                        };
                        Canvas.SetLeft(tb, a.Start.X);
                        Canvas.SetTop(tb, a.Start.Y);
                        AnnoLayer.Children.Add(tb);
                        break;
                    }
                case AnnoKind.Mosaic:
                    {
                        Rect dest;
                        var bmp = BuildMosaicBitmap(a, out dest);
                        if (bmp == null) break;
                        var img = new Image
                        {
                            Source = bmp,
                            Width = dest.Width,
                            Height = dest.Height,
                            Stretch = Stretch.Fill,
                            IsHitTestVisible = false,
                            SnapsToDevicePixels = true
                        };
                        Canvas.SetLeft(img, dest.X);
                        Canvas.SetTop(img, dest.Y);
                        AnnoLayer.Children.Add(img);
                        break;
                    }
                case AnnoKind.Number:
                    {
                        double d = NumberBadgeDip * Scale();
                        var badge = new Border
                        {
                            Width = d,
                            Height = d,
                            CornerRadius = new CornerRadius(d / 2),
                            Background = brush,
                            BorderBrush = Brushes.White,
                            BorderThickness = new Thickness(Math.Max(1.0, 1.2 * Scale())),
                            IsHitTestVisible = false
                        };
                        badge.Child = new TextBlock
                        {
                            Text = number.ToString(CultureInfo.InvariantCulture),
                            Foreground = Brushes.White,
                            FontFamily = NumberTypeface.FontFamily,
                            FontWeight = FontWeights.Bold,
                            FontSize = d * 0.55,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            TextAlignment = TextAlignment.Center
                        };
                        Canvas.SetLeft(badge, a.Start.X - d / 2);
                        Canvas.SetTop(badge, a.Start.Y - d / 2);
                        AnnoLayer.Children.Add(badge);
                        break;
                    }
            }
        }

        private double Scale()
        {
            return _scale <= 0 ? 1.0 : _scale;
        }

        /// <summary>在点击处放一个序号；编号按列表里「序号」标注的顺序自动递增（撤销后会自动重排）。</summary>
        private void PlaceNumber(Point p)
        {
            double s = Scale();
            double radius = NumberBadgeDip * s / 2;
            double innerW = _sel.Width - radius * 2;
            double innerH = _sel.Height - radius * 2;
            double x = innerW > 0 ? Math.Max(_sel.X + radius, Math.Min(p.X, _sel.X + radius + innerW)) : _sel.X + _sel.Width / 2.0;
            double y = innerH > 0 ? Math.Max(_sel.Y + radius, Math.Min(p.Y, _sel.Y + radius + innerH)) : _sel.Y + _sel.Height / 2.0;

            _annos.Add(new Annotation
            {
                Kind = AnnoKind.Number,
                Start = new Point(x, y),
                Color = _color
            });
            _redo.Clear();
            RebuildAnnotations();
            UpdateUndoButtons();
        }

        /// <summary>
        /// 从冻结的整屏截图里裁出标注区域，按色块取平均色，生成真正的马赛克位图。
        /// 不依赖 WPF 的位图缩放模式（在 RenderTargetBitmap 里不生效，会得到模糊而不是色块）。
        /// 屏幕预览和导出共用。
        /// </summary>
        private BitmapSource BuildMosaicBitmap(Annotation a, out Rect dest)
        {
            dest = Rect.Empty;
            double x1 = Math.Min(a.Start.X, a.End.X);
            double y1 = Math.Min(a.Start.Y, a.End.Y);
            double x2 = Math.Max(a.Start.X, a.End.X);
            double y2 = Math.Max(a.Start.Y, a.End.Y);

            int sx = (int)Math.Round(x1);
            int sy = (int)Math.Round(y1);
            int sw = (int)Math.Round(x2 - x1);
            int sh = (int)Math.Round(y2 - y1);

            sx = Math.Max(0, Math.Min(sx, _pxW - 1));
            sy = Math.Max(0, Math.Min(sy, _pxH - 1));
            sw = Math.Max(0, Math.Min(sw, _pxW - sx));
            sh = Math.Max(0, Math.Min(sh, _pxH - sy));
            if (sw < 1 || sh < 1) return null;

            // 冻结图可能比窗口覆盖范围小（理论不会，防御一下），再夹一次
            sx = Math.Min(sx, Math.Max(0, _frozen.PixelWidth - 1));
            sy = Math.Min(sy, Math.Max(0, _frozen.PixelHeight - 1));
            sw = Math.Min(sw, _frozen.PixelWidth - sx);
            sh = Math.Min(sh, _frozen.PixelHeight - sy);
            if (sw < 1 || sh < 1) return null;

            dest = new Rect(sx, sy, sw, sh);
            try
            {
                var src = _frozen;
                if (src.Format != PixelFormats.Bgra32)
                    src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

                int stride = sw * 4;
                var pixels = new byte[stride * sh];
                src.CopyPixels(new Int32Rect(sx, sy, sw, sh), pixels, stride, 0);

                var mosaic = new byte[stride * sh];
                int block = (int)Math.Max(2, Math.Round(MosaicBlockDip * Scale()));

                for (int by = 0; by < sh; by += block)
                {
                    int bh = Math.Min(block, sh - by);
                    for (int bx = 0; bx < sw; bx += block)
                    {
                        int bw = Math.Min(block, sw - bx);

                        // 取块内平均色，纯色块看起来比随机取一个像素更干净
                        long sa = 0, sr = 0, sg = 0, sb = 0;
                        int count = 0;
                        for (int yy = 0; yy < bh; yy++)
                        {
                            int si = (by + yy) * stride + bx * 4;
                            for (int xx = 0; xx < bw; xx++, si += 4)
                            {
                                sb += pixels[si];
                                sg += pixels[si + 1];
                                sr += pixels[si + 2];
                                sa += pixels[si + 3];
                                count++;
                            }
                        }
                        byte ab = (byte)(sa / count);
                        byte ar = (byte)(sr / count);
                        byte ag = (byte)(sg / count);
                        byte al = (byte)(sb / count);

                        for (int yy = 0; yy < bh; yy++)
                        {
                            int di = (by + yy) * stride + bx * 4;
                            for (int xx = 0; xx < bw; xx++, di += 4)
                            {
                                mosaic[di] = al;
                                mosaic[di + 1] = ag;
                                mosaic[di + 2] = ar;
                                mosaic[di + 3] = ab;
                            }
                        }
                    }
                }

                var bmp = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgra32, null, mosaic, stride);
                bmp.Freeze();
                return bmp;
            }
            catch (Exception ex)
            {
                Log.Warn("马赛克取样失败: " + ex.Message);
                return null;
            }
        }

        /// <summary>箭头 = 一条线 + 实心三角头，统一用一条 Geometry 表示（线是开口的，不会被填充）。</summary>
        private Geometry BuildArrowGeometry(Point s, Point e, double thickness)
        {
            double scl = _scale <= 0 ? 1.0 : _scale;
            double dx = e.X - s.X, dy = e.Y - s.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.01) return Geometry.Empty;

            double ux = dx / len, uy = dy / len;
            double head = Math.Max(12 * scl, thickness * 3.2);
            if (head > len * 0.8) head = len * 0.8;
            double halfW = Math.Max(2 * scl, head * 0.45);

            var baseP = new Point(e.X - ux * head, e.Y - uy * head);
            var p1 = new Point(baseP.X - uy * halfW, baseP.Y + ux * halfW);
            var p2 = new Point(baseP.X + uy * halfW, baseP.Y - ux * halfW);

            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(s, false, false);
                ctx.LineTo(e, true, false);

                ctx.BeginFigure(p1, true, true);
                ctx.LineTo(p2, true, false);
                ctx.LineTo(e, true, false);
                ctx.LineTo(p1, true, false);
            }
            g.Freeze();
            return g;
        }

        // ------------------------------------------------------------------
        // 文字标注（在图上直接输入）
        // ------------------------------------------------------------------
        private void BeginText(Point p)
        {
            if (_textBox != null) CommitText();

            double s = _scale <= 0 ? 1.0 : _scale;
            double pad = Math.Max(1, s);
            double x = Math.Min(p.X, _sel.X + _sel.Width - 30 * s);
            double y = Math.Min(p.Y, _sel.Y + _sel.Height - 18 * s);

            var tb = new TextBox
            {
                Text = "",
                Foreground = new SolidColorBrush(_color),
                Background = new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(170, _color.R, _color.G, _color.B)),
                BorderThickness = new Thickness(pad),
                CaretBrush = new SolidColorBrush(_color),
                FontFamily = TextTypeface.FontFamily,
                FontSize = 15 * s,
                Padding = new Thickness(pad * 2),
                MinWidth = 24 * s,
                MaxWidth = Math.Max(48 * s, _sel.X + _sel.Width - x),
                AcceptsReturn = false,
                AcceptsTab = false,
                TextWrapping = TextWrapping.NoWrap,
                Cursor = Cursors.IBeam
            };
            tb.KeyDown += TextBox_KeyDown;
            tb.LostKeyboardFocus += TextBox_LostKeyboardFocus;

            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, y);
            TextEditLayer.Children.Add(tb);
            _textBox = tb;
            tb.Focus();
            Keyboard.Focus(tb);
        }

        private void TextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                CancelText();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                CommitText();
                e.Handled = true;
            }
        }

        private void TextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (ReferenceEquals(sender, _textBox)) CommitText();
        }

        private void CommitText()
        {
            var tb = _textBox;
            if (tb == null) return;
            _textBox = null;

            string text = tb.Text;
            double x = Canvas.GetLeft(tb);
            double y = Canvas.GetTop(tb);
            TextEditLayer.Children.Remove(tb);

            if (!string.IsNullOrWhiteSpace(text))
            {
                double s = _scale <= 0 ? 1.0 : _scale;
                double offset = Math.Max(1, s) * 3; // TextBox 的边框 + padding
                _annos.Add(new Annotation
                {
                    Kind = AnnoKind.Text,
                    Start = new Point(x + offset, y + offset),
                    Color = _color,
                    FontSize = 15 * s,
                    Text = text
                });
                _redo.Clear();
                RebuildAnnotations();
                UpdateUndoButtons();
            }
            Focus();
        }

        private void CancelText()
        {
            var tb = _textBox;
            if (tb == null) return;
            _textBox = null;
            TextEditLayer.Children.Remove(tb);
            Focus();
        }

        // ------------------------------------------------------------------
        // 工具条 / 颜色 / 线宽 / 撤销
        // ------------------------------------------------------------------
        private void Tool_Click(object sender, RoutedEventArgs e)
        {
            var el = sender as FrameworkElement;
            var tag = el != null ? el.Tag as string : null;
            SnipTool tool;
            if (!Enum.TryParse(tag, out tool)) tool = SnipTool.Select;
            SetTool(tool);
        }

        private void SetTool(SnipTool tool)
        {
            if (_textBox != null) CommitText();
            _tool = tool;
            Cursor = tool == SnipTool.Text ? Cursors.IBeam : Cursors.Cross;
            UpdateToolButtons();
            Focus();
        }

        private void UpdateToolButtons()
        {
            SetActive(BtnSelect, _tool == SnipTool.Select);
            SetActive(BtnRect, _tool == SnipTool.Rect);
            SetActive(BtnArrow, _tool == SnipTool.Arrow);
            SetActive(BtnText, _tool == SnipTool.Text);
            SetActive(BtnMosaic, _tool == SnipTool.Mosaic);
            SetActive(BtnNumber, _tool == SnipTool.Number);
            SetActive(BtnThin, !_thick);
            SetActive(BtnThick, _thick);
        }

        private static void SetActive(Button b, bool active)
        {
            if (b == null) return;
            b.Background = active
                ? new SolidColorBrush(Color.FromRgb(0xFF, 0xE8, 0xD9))
                : Brushes.Transparent;
            b.Foreground = active
                ? new SolidColorBrush(Color.FromRgb(0xB5, 0x5A, 0x2A))
                : new SolidColorBrush(Color.FromRgb(0x4A, 0x3B, 0x30));
        }

        private void UpdateColorButtons()
        {
            foreach (var child in StyleBar.Children)
            {
                var b = child as Button;
                if (b == null) continue;
                var tag = b.Tag as string;
                if (string.IsNullOrEmpty(tag) || !tag.StartsWith("#")) continue;
                var brush = b.Background as SolidColorBrush;
                bool active = brush != null && brush.Color == _color;
                b.BorderBrush = active
                    ? new SolidColorBrush(Color.FromRgb(0xE8, 0xA8, 0x7C))
                    : Brushes.Transparent;
            }
        }

        private void Color_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var brush = btn != null ? btn.Background as SolidColorBrush : null;
            if (brush != null) _color = brush.Color;
            if (_textBox != null)
            {
                _textBox.Foreground = new SolidColorBrush(_color);
                _textBox.CaretBrush = new SolidColorBrush(_color);
                _textBox.BorderBrush = new SolidColorBrush(Color.FromArgb(170, _color.R, _color.G, _color.B));
            }
            UpdateColorButtons();
            Focus();
        }

        private void Thin_Click(object sender, RoutedEventArgs e)
        {
            _thick = false;
            UpdateToolButtons();
            Focus();
        }

        private void Thick_Click(object sender, RoutedEventArgs e)
        {
            _thick = true;
            UpdateToolButtons();
            Focus();
        }

        private void Undo_Click(object sender, RoutedEventArgs e) { Undo(); }
        private void Redo_Click(object sender, RoutedEventArgs e) { Redo(); }

        private void Undo()
        {
            if (_textBox != null) { CommitText(); return; }
            if (_annos.Count == 0) return;
            var a = _annos[_annos.Count - 1];
            _annos.RemoveAt(_annos.Count - 1);
            _redo.Add(a);
            RebuildAnnotations();
            UpdateUndoButtons();
        }

        private void Redo()
        {
            if (_textBox != null) CommitText();
            if (_redo.Count == 0) return;
            var a = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            _annos.Add(a);
            RebuildAnnotations();
            UpdateUndoButtons();
        }

        private void UpdateUndoButtons()
        {
            BtnUndo.IsEnabled = _annos.Count > 0;
            BtnRedo.IsEnabled = _redo.Count > 0;
        }

        // ------------------------------------------------------------------
        // 键盘
        // ------------------------------------------------------------------
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_textBox != null) return; // 文字输入框自己处理按键
            if (_scrollMode) { HandleScrollKey(e); return; }

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

            if (ctrl)
            {
                switch (e.Key)
                {
                    case Key.Z:
                        if (shift) Redo(); else Undo();
                        e.Handled = true;
                        return;
                    case Key.Y:
                        Redo();
                        e.Handled = true;
                        return;
                }
            }

            switch (e.Key)
            {
                case Key.Escape:
                    Finish(SnipAction.Cancel);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    if (_hasSelection) { Finish(SnipAction.Copy); e.Handled = true; }
                    break;
                case Key.V when !ctrl:
                    SetTool(SnipTool.Select);
                    e.Handled = true;
                    break;
                case Key.R when !ctrl:
                    SetTool(SnipTool.Rect);
                    e.Handled = true;
                    break;
                case Key.T when !ctrl:
                    SetTool(SnipTool.Text);
                    e.Handled = true;
                    break;
                case Key.A when ctrl:
                    _sel = new Int32Rect(0, 0, _pxW, _pxH);
                    _hasSelection = true;
                    _start = new Point(0, 0);
                    ApplySelectionVisuals();
                    ShowToolbar();
                    e.Handled = true;
                    break;
                case Key.A when !ctrl:
                    SetTool(SnipTool.Arrow);
                    e.Handled = true;
                    break;
                case Key.M when !ctrl:
                    SetTool(SnipTool.Mosaic);
                    e.Handled = true;
                    break;
                case Key.N when !ctrl:
                    SetTool(SnipTool.Number);
                    e.Handled = true;
                    break;
                case Key.C when ctrl:
                    if (_hasSelection) { Finish(SnipAction.Copy); e.Handled = true; }
                    break;
                case Key.S when ctrl:
                    if (_hasSelection) { Finish(SnipAction.Save); e.Handled = true; }
                    break;
                case Key.L when ctrl:
                    if (_hasSelection) { Finish(SnipAction.Scroll); e.Handled = true; }
                    break;
                case Key.G when ctrl:
                    if (_hasSelection) { Finish(SnipAction.Gif); e.Handled = true; }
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
            _sel = new Int32Rect(x, y, _sel.Width, _sel.Height);
            ApplySelectionVisuals();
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
            if (_textBox != null)
            {
                if (action == SnipAction.Cancel) CancelText(); else CommitText();
            }

            BitmapSource image = null;
            if (action != SnipAction.Cancel)
            {
                // 长图 / GIF 会重新采集实时画面，标注不参与；其余结果把标注合成进去
                if (action == SnipAction.Scroll || action == SnipAction.Gif)
                    image = ScreenCapture.Crop(_frozen, _sel.X, _sel.Y, _sel.Width, _sel.Height);
                else
                    image = ComposeSelection();
            }

            Log.Info("截图选区(px) " + _sel.X + "," + _sel.Y + " " + _sel.Width + "x" + _sel.Height +
                     " 显示器 " + _pxW + "x" + _pxH + " scale=" + _scale +
                     " 标注=" + _annos.Count + " 动作=" + action);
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

        /// <summary>把冻结的选区 + 所有标注合成为一张位图（物理像素输出）。</summary>
        private BitmapSource ComposeSelection()
        {
            int w = _sel.Width, h = _sel.Height;
            if (w <= 0 || h <= 0) return null;

            var crop = ScreenCapture.Crop(_frozen, _sel.X, _sel.Y, w, h);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(crop, new Rect(0, 0, w, h));
                // 标注存的是整屏物理坐标；平移到选区左上角后直接画，
                // 超出选区范围的部分由 RenderTargetBitmap 的边界自然裁掉。
                dc.PushTransform(new TranslateTransform(-_sel.X, -_sel.Y));
                int number = 0;
                foreach (var a in _annos)
                {
                    if (a.Kind == AnnoKind.Number) number++;
                    DrawAnnotation(dc, a, number);
                }
                dc.Pop();
            }

            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }

        private void DrawAnnotation(DrawingContext dc, Annotation a, int number)
        {
            var brush = new SolidColorBrush(a.Color);
            brush.Freeze();
            var pen = new Pen(brush, a.Thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();

            switch (a.Kind)
            {
                case AnnoKind.Rect:
                    dc.DrawRectangle(null, pen, new Rect(
                        Math.Min(a.Start.X, a.End.X),
                        Math.Min(a.Start.Y, a.End.Y),
                        Math.Abs(a.End.X - a.Start.X),
                        Math.Abs(a.End.Y - a.Start.Y)));
                    break;

                case AnnoKind.Arrow:
                    dc.DrawGeometry(brush, pen, BuildArrowGeometry(a.Start, a.End, a.Thickness));
                    break;

                case AnnoKind.Text:
                    var ft = new FormattedText(
                        a.Text ?? "",
                        CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight,
                        TextTypeface,
                        a.FontSize,
                        brush,
                        1.0);
                    dc.DrawText(ft, a.Start);
                    break;

                case AnnoKind.Mosaic:
                    Rect dest;
                    var bmp = BuildMosaicBitmap(a, out dest);
                    if (bmp != null) dc.DrawImage(bmp, dest);
                    break;

                case AnnoKind.Number:
                    {
                        double s = Scale();
                        double r = NumberBadgeDip * s / 2;
                        var ring = new Pen(Brushes.White, Math.Max(1.0, 1.2 * s));
                        ring.Freeze();
                        dc.DrawEllipse(brush, ring, a.Start, r, r);

                        var nf = new FormattedText(
                            number.ToString(CultureInfo.InvariantCulture),
                            CultureInfo.CurrentUICulture,
                            FlowDirection.LeftToRight,
                            NumberTypeface,
                            NumberBadgeDip * s * 0.55,
                            Brushes.White,
                            1.0);
                        dc.DrawText(nf, new Point(a.Start.X - nf.Width / 2, a.Start.Y - nf.Height / 2));
                        break;
                    }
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
