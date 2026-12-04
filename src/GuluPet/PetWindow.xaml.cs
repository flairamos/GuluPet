using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GuluPet.Core;
using GuluPet.Interop;
using GuluPet.Pet;

namespace GuluPet
{
    /// <summary>
    /// 宠物本体窗口：无边框透明置顶，负责渲染、移动、演出、交互与拖拽接收。
    /// 该窗口的透明像素由系统按逐像素 alpha 命中测试，天然鼠标穿透，不遮挡下层窗口。
    /// </summary>
    public partial class PetWindow : Window
    {
        // ---- 尺寸常量 ----
        private const double BubbleAreaHeight = 92;   // 气泡预留高度（DIP），不够时会自动加高
        private const double MinWindowWidth = 248;
        private const double FallGravity = 2600;      // px/s²
        private const double HopBoost = 0.0;

        // ---- 状态 ----
        private readonly Animator _anim = new Animator();
        private Skin _skin;
        private DispatcherTimer _timer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _lastTickMs;
        private string _lastFrameFile;
        private double _dpiScale = 1.0;

        private int _anchorX;      // 精灵底部中心点（物理像素）
        private int _anchorY;
        private int _groundY;
        private bool _onScreen;

        private string _state = "idle";
        private Emotion _emotion = Emotion.Calm;

        private bool _walking;
        private int _walkTargetX;
        private double _walkSpeedPx;

        private bool _falling;
        private double _fallVelocity;

        private bool _dragging;
        private bool _dragMoved;
        private DispatcherTimer _longPress;
        private POINT _dragStartCursor;
        private int _dragStartAnchorX;
        private int _dragStartAnchorY;

        private int _bubbleToken;
        private double _bubbleArea = BubbleAreaHeight;
        private double _zzzAcc;
        private bool _sleeping;
        private bool _userHidden;
        private bool _systemHidden;
        private bool _paused;
        private bool _clickThrough;
        private bool _dropHover;

        public Skin CurrentSkin { get { return _skin; } }
        public string CurrentState { get { return _state; } }
        public bool IsUserHidden { get { return _userHidden; } }
        public int AnchorX { get { return _anchorX; } }
        public int AnchorY { get { return _anchorY; } }

        /// <summary>当前窗口所在屏的 DPI 百分比（诊断包用）。</summary>
        public int DpiPercent { get { return (int)Math.Round(_dpiScale * 100); } }

        public event Action<string> PartTouched;      // head / body / tail
        public event Action MenuRequested;            // 右键
        public event Action<string[]> FilesDropped;   // 拖入文件
        public event Action<int, int> AnchorChanged;  // 拖动结束（用于持久化）

        public PetWindow()
        {
            InitializeComponent();
            WindowFx.ApplyExtendedStyles(this);

            _timer = new DispatcherTimer(DispatcherPriority.Render);
            _timer.Tick += OnTick;

            Loaded += OnLoaded;
            SourceInitialized += OnSourceInitialized;
            DpiChanged += (s, e) => { _dpiScale = e.NewDpi.DpiScaleX; ApplyLayout(); ApplyPosition(); };
            // 分辨率/显示器变化（拔插屏、改缩放）后把宠物拉回可见范围。
            // 注意：SystemEvents.DisplaySettingsChanged 是**静态**事件，必须用具名方法并在 Closed 时退订，
            // 否则匿名 lambda 会钉住这个窗口实例（无法 -=，也回收不了）。
            try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged; }
            catch { }
            SizeChanged += (s, e) => ApplyPosition();
            Closing += (s, e) => { StopTimer(); };
            Closed += (s, e) =>
            {
                try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; }
                catch { }
            };

            PetImage.MouseLeftButtonDown += OnPetMouseDown;
            PetImage.MouseMove += OnPetMouseMove;
            PetImage.MouseLeftButtonUp += OnPetMouseUp;
            PetImage.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                var h = MenuRequested;
                if (h != null) h();
            };
            PetHost.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                var h = MenuRequested;
                if (h != null) h();
            };

            AllowDrop = true;
            DragEnter += OnDragEnter;
            DragOver += OnDragOver;
            DragLeave += OnDragLeave;
            Drop += OnDrop;

            SetupTransforms();
        }

        private void SetupTransforms()
        {
            var group = new TransformGroup();
            group.Children.Add(new ScaleTransform(1, 1));
            group.Children.Add(new TranslateTransform(0, 0));
            PetImage.RenderTransform = group;
            PetImage.RenderTransformOrigin = new Point(0.5, 0.5);
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _dpiScale = WindowFx.GetScreenForWindow(this).Scale;
            if (_dpiScale <= 0) _dpiScale = 1.0;
            WindowFx.ApplyExtendedStyles(this);
            Topmost = App.Settings.Current.AlwaysOnTop;
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var scr = WindowFx.GetScreenForPoint(_anchorX, _anchorY);
                    ClampAnchor(scr);
                    ApplyLayout();
                    ApplyPosition();
                }));
            }
            catch { }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplySkin(App.Settings.Current.SkinId);
            RestorePosition();
            StartTimer();
            _lastTickMs = _clock.Elapsed.TotalMilliseconds;
            // 首次显示后框架仍可能做一次布局，延时再校正两次位置
            ReapplyPositionLater(60);
            ReapplyPositionLater(220);
            ReapplyPositionLater(600);
        }

        private void ReapplyPositionLater(int delayMs)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMs) };
            timer.Tick += (s, e) => { timer.Stop(); ApplyPosition(); };
            timer.Start();
        }

        // =====================================================================
        // 形象 / 布局
        // =====================================================================
        public void ApplySkin(string skinId)
        {
            var skin = SkinLibrary.Get(skinId);
            if (skin == null)
            {
                Log.Warn("形象不存在，回退默认: " + skinId);
                skin = SkinLibrary.Get("cat");
            }
            if (skin == null) return;
            _skin = skin;
            _anim.SetSkin(skin);
            _lastFrameFile = null;
            ApplyLayout();
            PlayState(string.IsNullOrEmpty(_state) ? "idle" : _state, true);
            RenderFrame(true);
            ApplyAccessory();
        }

        public void RefreshScale()
        {
            ApplyLayout();
            ApplyPosition();
            ApplyAccessory();   // 配饰跟着宠物大小缩放
        }

        private void ApplyLayout()
        {
            if (_skin == null) return;
            double scale = App.Settings == null ? 1.0 : App.Settings.Current.PetScale;
            if (scale < 0.6) scale = 0.6;
            if (scale > 1.6) scale = 1.6;

            double petW = _skin.DisplayWidth * scale;
            double petH = _skin.DisplayHeight * scale;
            double winW = Math.Max(MinWindowWidth, petW + 20);
            double bubbleArea = Math.Max(BubbleAreaHeight, _bubbleArea);
            double winH = petH + bubbleArea;

            PetHost.Width = petW;
            PetHost.Height = petH;
            Width = winW;
            Height = winH;
            // 兜底：窗口永远不能比宠物本身还小，否则精灵顶部会被窗口裁掉（表现为"少了半个脑袋"）
            MinWidth = petW;
            MinHeight = petH;
            Bubble.MaxWidth = winW - 14;
        }

        /// <summary>气泡比预留区域更高时把窗口加高，保证文字永远不被裁掉。</summary>
        private void EnsureBubbleSpace(double bubbleHeight)
        {
            double need = bubbleHeight + 8;
            if (need <= _bubbleArea + 0.5) return;
            _bubbleArea = need;
            if (_skin != null)
            {
                Height = PetHost.Height + _bubbleArea;
                ApplyPosition();
            }
        }

        private void ResetBubbleSpace()
        {
            if (Math.Abs(_bubbleArea - BubbleAreaHeight) < 0.5) return;
            _bubbleArea = BubbleAreaHeight;
            if (_skin != null)
            {
                Height = PetHost.Height + _bubbleArea;
                ApplyPosition();
            }
        }

        /// <summary>
        /// 把气泡摆在脑袋正上方：底边（含小尾巴）落在头顶之上，绝不压住五官。
        /// 头部位置取自 skin.json 的命中区域，换形象也准确。
        /// </summary>
        private void PositionBubble()
        {
            double h = BubbleHost.ActualHeight;
            if (h <= 0) h = BubbleHost.DesiredSize.Height;
            if (h <= 0) return;

            EnsureBubbleSpace(h);

            double headRatio = 0.10;
            if (_skin != null)
            {
                Rect head;
                if (_skin.HitAreas != null && _skin.HitAreas.TryGetValue("head", out head) && head.Y > 0)
                    headRatio = head.Y;
            }
            double spriteTop = Height - PetHost.Height;
            double headTop = spriteTop + PetHost.Height * headRatio;
            double top = Math.Max(2, headTop - h - 3);
            BubbleHost.Margin = new Thickness(0, top, 0, 0);
        }

        // =====================================================================
        // 位置
        // =====================================================================
        private void RestorePosition()
        {
            var s = App.Settings.Current;
            var scr = WindowFx.GetPrimaryScreen();
            _groundY = scr.Work.Bottom;

            if (s.HasSavedPos && s.PosX > -5000 && s.PosY > -5000)
            {
                _anchorX = s.PosX;
                _anchorY = s.PosY;
            }
            else
            {
                _anchorX = scr.Work.Right - 180;
                _anchorY = _groundY;
            }
            var current = WindowFx.GetScreenForPoint(_anchorX, _anchorY - 4);
            _groundY = current.Work.Bottom;
            ClampAnchor(current);
            ApplyPosition();
        }

        private void ClampAnchor(ScreenInfo scr)
        {
            // 水平：整个窗口留在本屏内
            double scale = _dpiScale <= 0 ? 1.0 : _dpiScale;
            int halfWin = (int)Math.Round(Width * scale / 2) + 4;
            int minX = scr.Monitor.Left + halfWin;
            int maxX = scr.Monitor.Right - halfWin;
            if (maxX < minX) { minX = scr.Monitor.Left; maxX = scr.Monitor.Right; }
            if (_anchorX < minX) _anchorX = minX;
            if (_anchorX > maxX) _anchorX = maxX;

            // 竖直：_anchorY 是"脚底"的坐标。
            // 下界到屏幕最底（可以站在任务栏上），上界保证整只宠物留在屏内，
            // 否则窗口顶端超出屏幕时脑袋会被屏幕边缘切掉。
            double petH = PetHost.Height > 1 ? PetHost.Height : 208;
            double ratio = 1.0;
            if (_skin != null && _skin.CanvasHeight > 0 && _skin.AnchorY > 0)
                ratio = Math.Max(0.5, Math.Min(1.0, _skin.AnchorY / (double)_skin.CanvasHeight));
            int minY = scr.Monitor.Top + (int)Math.Round(petH * ratio * scale) + 2;
            int maxY = scr.Monitor.Bottom - 2;
            if (maxY < minY) maxY = minY;
            if (_anchorY < minY) _anchorY = minY;
            if (_anchorY > maxY) _anchorY = maxY;
        }

        /// <summary>脚底到窗口顶部的距离（DIP）：上面的气泡区 + 锚点以下那点留白。</summary>
        private double FeetFromWindowTop
        {
            get
            {
                double petH = PetHost.Height > 1 ? PetHost.Height : 208;
                double ratio = 1.0;
                if (_skin != null && _skin.CanvasHeight > 0 && _skin.AnchorY > 0)
                    ratio = Math.Max(0.5, Math.Min(1.0, _skin.AnchorY / (double)_skin.CanvasHeight));
                return (Height - petH) + petH * ratio;
            }
        }

        private void ApplyPosition()
        {
            if (!IsLoaded) return;
            var hwnd = WindowFx.Handle(this);
            if (hwnd == IntPtr.Zero) return;
            double scale = _dpiScale <= 0 ? 1.0 : _dpiScale;
            int winW = (int)Math.Round(Width * scale);
            int winH = (int)Math.Round(Height * scale);
            int left = _anchorX - winW / 2;
            // _anchorY 是脚底：窗口顶部要再往上让出"气泡区 + 锚点留白"
            int feetFromTop = (int)Math.Round(FeetFromWindowTop * scale);
            if (feetFromTop < 1) feetFromTop = winH;
            int top = _anchorY - feetFromTop;
            // WPF 在布局/尺寸变化时会用自身的 Left/Top 重新摆放窗口，
            // 因此必须同步这两个值，否则窗口会被框架挪回旧坐标。
            try
            {
                Left = left / scale;
                Top = top / scale;
            }
            catch { }
            WindowFx.MoveToPixels(this, left, top);
        }

        public void SetAnchor(int xPx, int yPx)
        {
            _anchorX = xPx;
            _anchorY = yPx;
            var scr = WindowFx.GetScreenForPoint(_anchorX, _anchorY);
            _groundY = scr.Work.Bottom;
            ClampAnchor(scr);
            ApplyPosition();
        }

        // =====================================================================
        // 播放循环
        // =====================================================================
        public void StartTimer()
        {
            _lastTickMs = _clock.Elapsed.TotalMilliseconds;
            if (!_timer.IsEnabled) _timer.Start();
            ApplyTickInterval();
        }

        public void StopTimer()
        {
            if (_timer != null && _timer.IsEnabled) _timer.Stop();
        }

        private void ApplyTickInterval()
        {
            double ms;
            if (_walking || _falling || _dragging) ms = 33;
            else
            {
                var st = _skin == null ? null : _skin.GetState(_state);
                double fps = st == null ? 8 : Math.Max(1, st.Fps);
                // 帧率上限：低功耗模式下可把 30fps 的补帧动画降到 15fps 播放（动画时长不变，只是少画几帧）
                int cap = App.Settings == null ? 30 : App.Settings.Current.AnimFpsCap;
                if (cap < 10) cap = 30;
                if (fps > cap) fps = cap;
                ms = 1000.0 / fps;
                if (ms < 1000.0 / cap) ms = 1000.0 / cap;
                if (ms > 400) ms = 400;
            }
            _timer.Interval = TimeSpan.FromMilliseconds(ms);
        }

        private void OnTick(object sender, EventArgs e)
        {
            double now = _clock.Elapsed.TotalMilliseconds;
            double dt = now - _lastTickMs;
            _lastTickMs = now;
            if (dt <= 0) return;
            if (dt > 250) dt = 250; // 系统休眠/卡顿后不要瞬移

            UpdateMovement(dt);
            UpdateAnimation(dt);
            UpdateSleepFx(dt);
        }


        private void UpdateMovement(double dtMs)
        {
            if (_dragging) return;
            double dt = dtMs / 1000.0;

            if (_walking)
            {
                double step = _walkSpeedPx * dt;
                if (Math.Abs(_walkTargetX - _anchorX) <= step)
                {
                    _anchorX = _walkTargetX;
                    StopWalking();
                }
                else
                {
                    _anchorX += (int)Math.Round((_walkTargetX > _anchorX ? step : -step));
                    FaceDirection(_walkTargetX > _anchorX ? +1 : -1);
                    ApplyPosition();
                }
            }
            else if (_falling)
            {
                _fallVelocity += FallGravity * dt;
                _anchorY += (int)Math.Round(_fallVelocity * dt);
                if (_anchorY >= _groundY)
                {
                    bool hard = _fallVelocity > 900;
                    _anchorY = _groundY;
                    _falling = false;
                    _fallVelocity = 0;
                    ApplyPosition();
                    PlayState(hard ? "jump" : "idle", true);
                }
                else
                {
                    ApplyPosition();
                }
            }
        }

        private void UpdateAnimation(double dtMs)
        {
            if (_skin == null) return;
            var file = _anim.Advance(dtMs);
            if (file != _lastFrameFile)
            {
                _lastFrameFile = file;
                RenderFrame(false);
            }
            if (_anim.Finished)
            {
                OnStateFinished();
            }
        }

        private void RenderFrame(bool force)
        {
            if (_skin == null) return;
            var file = _anim.CurrentFrameFile();
            if (file == null) return;
            if (!force && file == _lastFrameFile && PetImage.Source != null) return;
            var src = SpriteCache.Get(_skin, file);
            if (src != null) PetImage.Source = src;
            else if (PetImage.Source == null) PetImage.Source = PlaceholderArt(_skin);
        }

        /// <summary>
        /// 待办徽章：未完成条数直接显示在宠物右上角，细节在右键菜单里看。
        /// 工作模式下也显示（它只是个数字，不打扰）。
        /// </summary>
        public void RefreshTodoBadge()
        {
            try
            {
                if (TodoBadge == null) return;
                int n = App.Todos == null ? 0 : App.Todos.OpenCount;
                if (n <= 0)
                {
                    TodoBadge.Visibility = Visibility.Collapsed;
                    return;
                }
                TodoBadgeText.Text = n > 99 ? "99+" : n.ToString();
                TodoBadge.Visibility = Visibility.Visible;
            }
            catch { }
        }

        /// <summary>按 skin.json 的配饰定义把配饰贴到形象上（换形象/换配饰时调用）。</summary>
        public void ApplyAccessory()
        {
            try
            {
                if (_skin == null || AccImage == null) return;
                var acc = _skin.GetAccessory(App.Settings.Current.EquippedAccessory);
                if (acc == null)
                {
                    AccImage.Visibility = Visibility.Collapsed;
                    AccImage.Source = null;
                    return;
                }

                var img = SpriteCache.Get(_skin, acc.Image);
                if (img == null)
                {
                    AccImage.Visibility = Visibility.Collapsed;
                    return;
                }

                double spriteW = PetHost.Width > 1 ? PetHost.Width : _skin.DisplayWidth;
                double spriteH = PetHost.Height > 1 ? PetHost.Height : _skin.DisplayHeight;
                double canvasW = _skin.CanvasWidth > 0 ? _skin.CanvasWidth : 512;
                double canvasH = _skin.CanvasHeight > 0 ? _skin.CanvasHeight : 512;

                double w = img.PixelWidth / canvasW * spriteW * (acc.Scale <= 0 ? 1 : acc.Scale);
                double h = img.PixelHeight / canvasH * spriteH * (acc.Scale <= 0 ? 1 : acc.Scale);

                AccImage.Source = img;
                AccImage.Width = Math.Max(2, w);
                AccImage.Height = Math.Max(2, h);
                AccImage.Margin = new Thickness(acc.X * spriteW, acc.Y * spriteH, 0, 0);
                AccRotate.Angle = acc.Rotation;
                AccImage.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                Log.Warn("应用配饰失败: " + ex.Message);
                AccImage.Visibility = Visibility.Collapsed;
            }
        }

        private static ImageSource _placeholder;

        /// <summary>资源缺失时的兜底图形，保证程序永远有可见的宠物而不是空白窗口。</summary>
        private static ImageSource PlaceholderArt(Skin skin)
        {
            if (_placeholder != null) return _placeholder;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var body = new SolidColorBrush(Color.FromRgb(0xF9, 0xDC, 0xA6));
                var ink = new SolidColorBrush(Color.FromRgb(0x8A, 0x55, 0x27));
                dc.DrawEllipse(body, new Pen(ink, 3), new Point(128, 150), 86, 74);
                dc.DrawEllipse(body, new Pen(ink, 3), new Point(128, 86), 66, 58);
                dc.DrawEllipse(ink, null, new Point(106, 84), 7, 9);
                dc.DrawEllipse(ink, null, new Point(150, 84), 7, 9);
                dc.DrawEllipse(Brushes.White, null, new Point(103, 81), 2.6, 3.2);
                dc.DrawEllipse(Brushes.White, null, new Point(147, 81), 2.6, 3.2);
            }
            var rtb = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            _placeholder = rtb;
            return _placeholder;
        }

        // =====================================================================
        // 状态机
        // =====================================================================
        public void PlayState(string state, bool interrupt = false)
        {
            if (_skin == null) { _state = state; return; }
            if (!_skin.States.ContainsKey(state))
            {
                if (state != "idle") state = "idle";
            }
            if (!interrupt && _state == state) return;
            _state = state;
            _anim.Play(state, true);
            _lastFrameFile = null;
            RenderFrame(true);
            _sleeping = state == "sleep";
            _zzzAcc = 0;
            if (state == "happy") SpawnHearts();
            if (state == "walk" && !_walking) { }
            ApplyTickInterval();
        }

        private void OnStateFinished()
        {
            string next = "idle";
            if (_state == "walk") next = "idle";
            PlayState(next, true);
        }

        public void SetEmotion(Emotion e)
        {
            _emotion = e;
        }

        /// <summary>被计划任务唤醒时直接进入叫醒演出。</summary>
        public void WakeUpForAlarm()
        {
            if (!IsVisible) return;
            _sleeping = false;
            PlayState("alarm", true);
        }

        private void FaceDirection(int dir)
        {
            var tg = PetImage.RenderTransform as TransformGroup;
            if (tg == null) return;
            var st = tg.Children[0] as ScaleTransform;
            if (st == null) return;
            double want = dir < 0 ? -1 : 1;
            if (Math.Abs(st.ScaleX - want) > 0.01) st.ScaleX = want;
        }

        // =====================================================================
        // 行走 / 掉落
        // =====================================================================
        public void StandOnGround()
        {
            var scr = WindowFx.GetScreenForPoint(_anchorX, _anchorY);
            _groundY = scr.Work.Bottom;
            if (_anchorY != _groundY)
            {
                _falling = true;
                _fallVelocity = 0;
                ApplyTickInterval();
            }
        }

        public void WalkTo(int targetX)
        {
            if (_falling || _dragging) return;
            var scr = WindowFx.GetScreenForPoint(_anchorX, _anchorY);
            _groundY = scr.Work.Bottom;
            if (_anchorY < _groundY - 6)
            {
                // 被用户"钉"在半空时不乱跑；只有允许落回桌面时才下去
                if (App.Settings.Current.DropToGround) StandOnGround();
                else PlayState("idle", true);
                return;
            }
            int halfSprite = (int)Math.Round(PetHost.Width * _dpiScale / 2) + 6;
            int minX = scr.Work.Left + halfSprite;
            int maxX = scr.Work.Right - halfSprite;
            if (targetX < minX) targetX = minX;
            if (targetX > maxX) targetX = maxX;
            if (Math.Abs(targetX - _anchorX) < 12)
            {
                PlayState("idle", true);
                return;
            }
            _walkTargetX = targetX;
            _walking = true;
            _walkSpeedPx = 46 * _dpiScale;
            FaceDirection(targetX > _anchorX ? +1 : -1);
            PlayState("walk", true);
            ApplyTickInterval();
        }

        public void WalkRandom(int rangePx = 0)
        {
            if (rangePx <= 0) rangePx = 260;
            var rnd = new Random();
            int delta = rnd.Next(60, rangePx);
            int dir = rnd.Next(2) == 0 ? -1 : 1;
            WalkTo(_anchorX + delta * dir);
        }

        public void StopWalking()
        {
            _walking = false;
            PlayState("idle", true);
            ApplyTickInterval();
        }

        // =====================================================================
        // 气泡 / 特效
        // =====================================================================
        public void Say(string text, int durationMs = 3600)
        {
            if (!App.Settings.Current.ShowBubbles) return;
            if (string.IsNullOrEmpty(text)) return;
            var token = ++_bubbleToken;
            BubbleText.Text = Core.I18n.Translate(text);

            // 先让它可见并完成一次布局，才能拿到真实高度（Collapsed 的元素量为 0，
            // 之前就是因此在定位时把气泡算矮了，结果压到脑袋上）。
            BubbleHost.Visibility = Visibility.Visible;
            BubbleHost.Opacity = 0;
            BubbleHost.UpdateLayout();
            PositionBubble();

            var sb = new Storyboard();
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160));
            Storyboard.SetTarget(fade, BubbleHost);
            Storyboard.SetTargetProperty(fade, new PropertyPath("Opacity"));
            sb.Children.Add(fade);
            sb.Begin();
            HideBubbleLater(token, durationMs);

            // 语音朗读（默认关闭，走系统 SAPI，本地合成）
            try
            {
                if (App.Settings.Current.VoiceEnabled)
                    GuluPet.Speech.Voice.Speak(GuluPet.Speech.Voice.CleanForSpeech(text), App.Settings.Current.VoiceRate);
            }
            catch { }
        }

        private async void HideBubbleLater(int token, int durationMs)
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(durationMs);
                if (token != _bubbleToken) return;
                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
                Storyboard.SetTarget(fade, BubbleHost);
                Storyboard.SetTargetProperty(fade, new PropertyPath("Opacity"));
                fade.Completed += (s, e) =>
                {
                    if (token == _bubbleToken)
                    {
                        BubbleHost.Visibility = Visibility.Collapsed;
                        ResetBubbleSpace();   // 气泡收起后把窗口缩回最小，减少合成面积
                    }
                };
                var sb = new Storyboard();
                sb.Children.Add(fade);
                sb.Begin();
            }
            catch { }
        }

        private void SpawnHearts()
        {
            string[] glyphs = { "♥", "❤", "✦", "♥" };
            var rnd = new Random();
            for (int i = 0; i < 3; i++)
            {
                double x = PetHost.Width * (0.30 + rnd.NextDouble() * 0.40);
                SpawnFloat(glyphs[rnd.Next(glyphs.Length)], "#FF9B7A", x, PetHost.Height * 0.30,
                           13 + rnd.NextDouble() * 6, 1100 + rnd.Next(500), -34 - rnd.Next(20));
            }
        }

        private void UpdateSleepFx(double dtMs)
        {
            if (!_sleeping) return;
            _zzzAcc += dtMs;
            if (_zzzAcc < 950) return;
            _zzzAcc = 0;
            var rnd = new Random();
            SpawnFloat("Z", "#9FB3C8", PetHost.Width * (0.62 + rnd.NextDouble() * 0.12),
                       PetHost.Height * 0.26, 11 + rnd.NextDouble() * 5, 2200, -46);
        }

        private void SpawnFloat(string glyph, string colorHex, double x, double y, double size,
                                int durationMs, double riseY)
        {
            try
            {
                var tb = new TextBlock();
                tb.Text = glyph;
                tb.FontSize = size;
                tb.FontWeight = FontWeights.Bold;
                tb.Foreground = (Brush)new BrushConverter().ConvertFromString(colorHex);
                tb.Opacity = 0.95;
                tb.IsHitTestVisible = false;
                Canvas.SetLeft(tb, x);
                Canvas.SetTop(tb, y);
                FxLayer.Children.Add(tb);

                var dur = TimeSpan.FromMilliseconds(durationMs);
                var move = new DoubleAnimation(0, riseY, dur) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } };
                tb.RenderTransform = new TranslateTransform(0, 0);
                tb.RenderTransform.BeginAnimation(TranslateTransform.YProperty, move);
                var fade = new DoubleAnimation(0.95, 0, dur, FillBehavior.HoldEnd);
                tb.BeginAnimation(OpacityProperty, fade);
                var timer = new DispatcherTimer { Interval = dur };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    FxLayer.Children.Remove(tb);
                };
                timer.Start();
            }
            catch { }
        }

        public void ClearEffects()
        {
            FxLayer.Children.Clear();
        }

        // =====================================================================
        // 交互
        // =====================================================================
        private void OnPetMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_clickThrough) return;
            if (e.ChangedButton != MouseButton.Left) return;

            // 双击开档案（不进入拖拽）
            if (e.ClickCount == 2 && App.Settings.Current.DoubleClickProfile)
            {
                e.Handled = true;
                App.OpenPanel("profile");
                return;
            }

            POINT p;
            NativeMethods.GetCursorPos(out p);
            _dragStartCursor = p;
            _dragStartAnchorX = _anchorX;
            _dragStartAnchorY = _anchorY;
            _dragging = true;
            _dragMoved = false;
            _walking = false;
            _falling = false;
            PetImage.CaptureMouse();
            StartLongPress();
            e.Handled = true;
        }

        /// <summary>按住不动 600ms 算"摸头"，用来补足右键菜单之外的快捷互动。</summary>
        private void StartLongPress()
        {
            StopLongPress();
            _longPress = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(620) };
            _longPress.Tick += (s, e) =>
            {
                StopLongPress();
                if (!_dragging || _dragMoved) return;
                _dragging = false;
                PetImage.ReleaseMouseCapture();
                try { App.Brain.PatHead(); } catch { }
            };
            _longPress.Start();
        }

        private void StopLongPress()
        {
            if (_longPress != null)
            {
                try { _longPress.Stop(); } catch { }
                _longPress = null;
            }
        }

        private void OnPetMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            POINT p;
            NativeMethods.GetCursorPos(out p);
            int dx = p.X - _dragStartCursor.X;
            int dy = p.Y - _dragStartCursor.Y;
            if (!_dragMoved && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4))
            {
                _dragMoved = true;
                StopLongPress();
                PlayState("drag", true);
                ApplyTickInterval();
            }
            if (!_dragMoved) return;
            _anchorX = _dragStartAnchorX + dx;
            _anchorY = _dragStartAnchorY + dy;
            var scr = WindowFx.GetScreenForPoint(_anchorX, _anchorY);
            ClampAnchor(scr);
            ApplyPosition();
            e.Handled = true;
        }

        private void OnPetMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            StopLongPress();
            PetImage.ReleaseMouseCapture();
            e.Handled = true;

            if (_dragMoved)
            {
                var scr = WindowFx.GetScreenForPoint(_anchorX, _anchorY);
                _groundY = scr.Work.Bottom;

                // 边缘吸附：靠近左右边缘时贴边，避免半截露在屏幕外
                if (App.Settings.Current.EdgeSnap)
                {
                    double scale = _dpiScale <= 0 ? 1.0 : _dpiScale;
                    int halfWin = (int)Math.Round(Width * scale / 2);
                    int snap = (int)Math.Round(10 * scale);
                    if (_anchorX - halfWin - scr.Monitor.Left <= snap) _anchorX = scr.Monitor.Left + halfWin;
                    else if (scr.Monitor.Right - (_anchorX + halfWin) <= snap) _anchorX = scr.Monitor.Right - halfWin;
                }

                var h = AnchorChanged;
                if (h != null) h(_anchorX, _anchorY);
                // 默认"拖到哪里就固定在哪里"；开启"松手落回桌面"时才做自由落体
                if (App.Settings.Current.DropToGround && _anchorY < _groundY - 4)
                {
                    _falling = true;
                    _fallVelocity = 120;
                    ApplyTickInterval();
                }
                else
                {
                    // 允许停在任务栏上（脚底可以低于工作区底边），但不能超出屏幕
                    var dropScr = WindowFx.GetScreenForPoint(_anchorX, _anchorY);
                    if (_anchorY > dropScr.Monitor.Bottom - 2) _anchorY = dropScr.Monitor.Bottom - 2;
                    ApplyPosition();
                    PlayState("wake", true);
                }
            }
            else
            {
                string part = HitPart(e.GetPosition(PetHost));
                var h = PartTouched;
                if (h != null) h(part);
            }
        }

        private string HitPart(Point posInHost)
        {
            if (_skin == null || PetHost.Width <= 0 || PetHost.Height <= 0) return "body";
            double nx = posInHost.X / PetHost.Width;
            double ny = posInHost.Y / PetHost.Height;
            return _skin.PartAt(nx, ny);
        }

        // =====================================================================
        // 文件拖放
        // =====================================================================
        private void OnDragEnter(object sender, DragEventArgs e) { SetDropHover(true, e); }
        private void OnDragOver(object sender, DragEventArgs e) { SetDropHover(true, e); }

        private void SetDropHover(bool on, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                _dropHover = true;
                DropHint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                e.Effects = DragDropEffects.None;
                DropHint.Visibility = Visibility.Collapsed;
            }
            e.Handled = true;
        }

        private void OnDragLeave(object sender, DragEventArgs e)
        {
            _dropHover = false;
            DropHint.Visibility = Visibility.Collapsed;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            _dropHover = false;
            DropHint.Visibility = Visibility.Collapsed;
            e.Handled = true;
            try
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;
                var h = FilesDropped;
                if (h != null) h(files);
            }
            catch (Exception ex)
            {
                Log.Error("处理拖放失败", ex);
            }
        }

        // =====================================================================
        // 可见性 / 置顶 / 穿透
        // =====================================================================
        public void HidePet(bool byUser)
        {
            _userHidden = byUser;
            StopTimer();
            Hide();
        }

        public void ShowPet()
        {
            _userHidden = false;
            _systemHidden = false;
            Show();
            ApplyPosition();
            StartTimer();
            if (_skin != null) PlayState("wake", true);
        }

        /// <summary>全屏游戏/视频时临时隐藏，退出全屏后恢复。</summary>
        public void SetSystemHidden(bool hidden)
        {
            if (hidden == _systemHidden) return;
            _systemHidden = hidden;
            if (hidden)
            {
                if (!_userHidden) { StopTimer(); Hide(); }
            }
            else
            {
                if (!_userHidden)
                {
                    Show();
                    ApplyPosition();
                    StartTimer();
                }
            }
        }

        public void SetClickThrough(bool enabled)
        {
            _clickThrough = enabled;
            WindowFx.SetClickThrough(this, enabled);
        }

        public void ApplyTopmost()
        {
            Topmost = App.Settings.Current.AlwaysOnTop;
            WindowFx.SetTopmost(this, App.Settings.Current.AlwaysOnTop);
        }

        public void SetPaused(bool paused)
        {
            _paused = paused;
            if (paused) StopTimer();
            else if (IsVisible) StartTimer();
        }

        public bool IsPaused { get { return _paused; } }

        // =====================================================================
        // 便捷状态查询
        // =====================================================================
        public bool IsBusy
        {
            get { return _walking || _falling || _dragging || _state == "happy" || _state == "eat" || _state == "alarm"; }
        }
    }
}
