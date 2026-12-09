using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using GuluPet.Reminder;
using GuluPet.Core;
using GuluPet.Files;
using GuluPet.Interop;
using GuluPet.Pet;
using GuluPet.UI;

namespace GuluPet
{
    public partial class App : Application
    {
        public const string ProductName = "咕噜桌宠";

        public static App Instance { get; private set; }
        public static SettingsService Settings { get; private set; }
        public static PetStateService PetState { get; private set; }
        public static QuoteService Quotes { get; private set; }
        public static AlarmService Alarms { get; private set; }
        public static StashService Stash { get; private set; }
        public static OrganizerService Organizer { get; private set; }
        public static QuickFolderService QuickFolders { get; private set; }
        public static SedentaryService Sedentary { get; private set; }
        public static SleepWakeService SleepWake { get; private set; }
        public static Health.HealthService Health { get; private set; }
        public static Todos.TodoService Todos { get; private set; }
        public static ClipboardHistory.ClipboardService Clipboard { get; private set; }
        public static Focus.PomodoroService Focus { get; private set; }
        public static Chat.ChatService Chat { get; private set; }
        public static PetBrain Brain { get; private set; }
        public static TrayIcon Tray { get; private set; }

        /// <summary>待办数量徽章刷新（宠物右上角）。</summary>
        public static void RefreshTodoBadge()
        {
            try { if (Pet != null) Pet.RefreshTodoBadge(); } catch { }
        }        public static PetWindow Pet { get; private set; }

        public static string VersionText
        {
            get
            {
                try
                {
                    var v = typeof(App).Assembly.GetName().Version;
                    return v.Major + "." + v.Minor + "." + v.Build;
                }
                catch { return "1.1.0"; }
            }
        }

        private static Mutex _mutex;
        private static EventWaitHandle _activateEvent;
        private readonly Dictionary<string, Window> _panels = new Dictionary<string, Window>();
        private readonly List<ReminderWindow> _reminders = new List<ReminderWindow>();
        private DispatcherTimer _fullscreenTimer;
        private bool _shuttingDown;
        private bool _skipSaveOnExit;
        private bool _clickThroughWarned;

        /// <summary>打开设置中心时默认定位到的分页（供菜单/命令行跳转使用）。</summary>
        public static string PendingSettingsTab { get; set; }

        // =====================================================================
        // 启动
        // =====================================================================
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Instance = this;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // 把 UI 线程显式切到 PerMonitorV2：否则（尤其是用 dotnet GuluPet.dll 跑时）
            // GDI 与窗口坐标会被按系统 DPI 虚拟化，跨屏截图浮层会只覆盖一半大小
            try { Interop.NativeMethods.SetThreadDpiAwarenessContext(Interop.NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); }
            catch (Exception ex) { Log.Warn("设置线程 DPI 上下文失败: " + ex.Message); }

            AppPaths.Init();
            Log.Init();
            Log.Info("=== 咕噜桌宠启动 v" + VersionText + " ===");

            if (!AcquireSingleInstance())
            {
                SignalExistingInstance();
                Log.Info("已有实例在运行，退出当前进程");
                Shutdown();
                return;
            }

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                var ex = args.ExceptionObject as Exception;
                if (ex != null) Log.Error("未处理异常", ex);
            };

            try
            {
                string organizeSource = ArgValue(e.Args, "--organize-source");
                if (!string.IsNullOrEmpty(organizeSource) && Directory.Exists(organizeSource))
                {
                    AppPaths.DesktopOverride = organizeSource;
                    Log.Info("桌面来源被覆盖（仅用于测试/排查）: " + organizeSource);
                }

                InitServices();
                Log.Info("S1 " + Perf.Snapshot());

                // 渲染模式必须在创建任何窗口之前确定（默认软件渲染，见 RenderPolicy）
                string renderArg = ArgValue(e.Args, "--render");
                if (!string.IsNullOrEmpty(renderArg))
                {
                    bool hw = string.Equals(renderArg, "hardware", StringComparison.OrdinalIgnoreCase);
                    Settings.Update(c => c.HardwareRendering = hw, false, false);
                }
                RenderPolicy.Apply(Settings.Current);
                RenderPolicy.LogCurrent();

                if (HasArg(e.Args, "--selftest"))
                {
                    int code = SelfTest.Run();
                    Shutdown(code);
                    return;
                }

                CreatePet();
                LogScreenInfo();
                Log.Info("启动后资源快照 S2 " + Perf.Snapshot());
                Delay(6000, () => Log.Info("运行 6 秒后 S5 " + Perf.Snapshot("pet=" + Pet.CurrentState)));

                if (HasArg(e.Args, "--perf"))
                {
                    var perfTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                    int n = 0;
                    perfTimer.Tick += (s, ev) =>
                    {
                        n++;
                        Log.Info("周期采样#" + n + " " + Perf.Snapshot("pet=" + Pet.CurrentState));
                        if (n >= 24) perfTimer.Stop();
                    };
                    perfTimer.Start();
                }
                InstallTray();
                Log.Info("S3 " + Perf.Snapshot());
                WireEvents();
                StartTimers();
                Log.Info("S4 " + Perf.Snapshot());

                bool startup = HasArg(e.Args, "--startup");
                bool wake = HasArg(e.Args, "--wake");
                Log.Info("启动来源：" + (wake ? "计划任务唤醒" : startup ? "开机自启" : "手动") );

                if (HasArg(e.Args, "--skip-onboarding"))
                    Settings.Update(c => c.FirstRunDone = true, false, false);

                if (!Settings.Current.FirstRunDone)
                {
                    Delay(700, () => OpenPanel("onboarding"));
                }
                else
                {
                    Delay(1200, () =>
                    {
                        int missed = CheckMissedAlarms();
                        if (!Settings.Current.WorkMode)
                        {
                            // 有错过提醒时不要用问候语把它立刻顶掉
                            if (missed > 0) return;
                            string line = null;
                            if (Settings.Current.FestivalEnabled)
                                line = Culture.Festival.TodayLine(DateTime.Now, Settings.Current.PetName);
                            if (string.IsNullOrEmpty(line)) line = Quotes.Greeting(Settings.Current.PetName);
                            Pet.Say(wake ? "闹钟到啦，我先把你叫醒！" : line, 4000);
                        }
                    });
                }

                if (wake) Delay(400, () => { if (Pet != null) Pet.WakeUpForAlarm(); });

                // 命令行导入形象包（也方便脚本化安装）：--import-skin <zip>
                string importSkin = ArgValue(e.Args, "--import-skin");
                if (!string.IsNullOrEmpty(importSkin))
                {
                    var r = GuluPet.Pet.SkinPacks.Import(importSkin);
                    string line = (r.Ok ? "OK " : "FAIL ") + (r.Message ?? "");
                    Console.WriteLine(line);
                    try { File.WriteAllText(Path.Combine(AppPaths.Root, "import-skin.txt"), line + Environment.NewLine, System.Text.Encoding.UTF8); } catch { }
                    Log.Info("命令行导入形象包: " + line);
                    Shutdown(r.Ok ? 0 : 2);
                    return;
                }

                // 通知自检：--toast-demo
                if (Array.IndexOf(e.Args, "--toast-demo") >= 0)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        Settings.Update(c => c.ToastEnabled = true);
                        UI.Toast.Show("咕噜提醒", "这是一条测试通知：到点、喝水、护眼都会用这种方式提示你。",
                            UI.Toast.Info);
                    }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }

                // 形象工坊：--workshop <图片文件夹>
                string wsDir = ArgValue(e.Args, "--workshop");
                if (!string.IsNullOrEmpty(wsDir))
                {
                    UI.SkinWorkshopWindow.PendingFolder = wsDir;
                    Dispatcher.BeginInvoke(new Action(() => OpenPanel("workshop")));
                }

                // 形象包：生成模板 / 只校验
                                // 压测：--soak <分钟>，等宠物窗口建好后再启动采样
                string soakArg = ArgValue(e.Args, "--soak");
                if (soakArg != null)
                {
                    int m0;
                    int minutes = int.TryParse(soakArg, out m0) ? m0 : 0;
                    Dispatcher.BeginInvoke(new Action(() => StartSoak(minutes)),
                        System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }
string tplDir = ArgValue(e.Args, "--make-skin-template");
                if (!string.IsNullOrEmpty(tplDir))
                {
                    var msg = GuluPet.Pet.SkinTemplate.Create(tplDir);
                    Console.WriteLine(msg);
                    Shutdown(0);
                    return;
                }
                string checkZip = ArgValue(e.Args, "--check-skin");
                if (!string.IsNullOrEmpty(checkZip))
                {
                    var vr = GuluPet.Pet.SkinPacks.Validate(checkZip);
                    Console.WriteLine((vr.Ok ? "OK " : "FAIL ") + vr.Message);
                    Shutdown(vr.Ok ? 0 : 2);
                    return;
                }

                // 命令行导出诊断包：--diagnose
                if (HasArg(e.Args, "--diagnose"))
                {
                    var diagPath = Diagnostics.Export();
                    Console.WriteLine(diagPath ?? "FAIL");
                    Shutdown(string.IsNullOrEmpty(diagPath) ? 2 : 0);
                    return;
                }

                // 截图链路自检（抓屏 → PNG → GIF），排查用：--capture-demo
                if (HasArg(e.Args, "--capture-demo"))
                {
                    int code = RunCaptureDemo();
                    Shutdown(code);
                    return;
                }

                // 滚动长图端到端演练（不用真实滚动）：--scroll-demo
                if (HasArg(e.Args, "--scroll-demo"))
                {
                    int code2 = RunScrollDemo();
                    Shutdown(code2);
                    return;
                }

                // 拼接算法离线验证：--stitch-test <a.png> <b.png>
                if (HasArg(e.Args, "--stitch-test"))
                {
                    int code = RunStitchTest(e.Args);
                    Shutdown(code);
                    return;
                }

                // 开发/排查用：--panel alarm|stash|settings|profile|onboarding 直接打开面板
                string skinArg = ArgValue(e.Args, "--skin");
                if (!string.IsNullOrEmpty(skinArg)) Delay(300, () => SwitchSkin(skinArg));
                string panel = ArgValue(e.Args, "--panel");
                if (!string.IsNullOrEmpty(panel))
                {
                    PendingSettingsTab = ArgValue(e.Args, "--settings-tab");
                    Log.Info("命令行请求打开面板: " + panel + (PendingSettingsTab == null ? "" : " tab=" + PendingSettingsTab));
                    Delay(600, () => OpenPanel(panel));
                }

                Settings.SyncAutoStart();
                if (Settings.Current.ClickThrough) Pet.SetClickThrough(true);
                RefreshSleepWake();
            }
            catch (Exception ex)
            {
                Log.Error("启动失败", ex);
                MessageBox.Show("咕噜桌宠启动失败：\n" + ex.Message + "\n\n日志：" + AppPaths.LogDir,
                    ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }

        /// <summary>
        /// 滚动长图端到端演练：渲染一张"长网页"，按真实滚动的方式切成多帧喂给拼接器，
        /// 再把结果存盘并和原图比对。不依赖真实滚轮，用来验证整条链路。
        /// </summary>
        private static int RunScrollDemo()
        {
            try
            {
                const int w = 1200, h = 3600, viewH = 900;
                // 画一张长图：标题条 + 每 40px 一行带随机色块的文字
                var visual = new System.Windows.Media.DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, w, h));
                    var rnd = new Random(7);
                    var linePen = new System.Windows.Media.Pen(
                        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x33, 0x33, 0x33)), 1);
                    for (int y = 40; y < h - 20; y += 40)
                    {
                        var brush = new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb((byte)rnd.Next(40, 90), (byte)rnd.Next(40, 90), (byte)rnd.Next(40, 90)));
                        dc.DrawText(new System.Windows.Media.FormattedText("第 " + (y / 40) + " 行  " + Guid.NewGuid().ToString("N"),
                                System.Globalization.CultureInfo.CurrentCulture,
                                FlowDirection.LeftToRight,
                                new System.Windows.Media.Typeface("Consolas"), 18, brush, 1.0),
                            new Point(30, y));
                        dc.DrawRectangle(brush, null, new Rect(w - 220 - rnd.Next(0, 120), y + 6, rnd.Next(40, 160), 16));
                        dc.DrawLine(linePen, new Point(0, y + 30), new Point(w, y + 30));
                    }
                }
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(visual);

                // 原图 BGRA
                var full = new byte[w * h * 4];
                var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(rtb, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                conv.CopyPixels(full, w * 4, 0);

                using (var st = new Capture.ScrollStitcher(w, viewH))
                {
                    int step = 300;   // 每次滚 300px，重叠 600px
                    int frames = 0, matched = 0;
                    for (int y = 0; y + viewH <= h; y += step)
                    {
                        var frame = new byte[w * viewH * 4];
                        for (int row = 0; row < viewH; row++)
                            Buffer.BlockCopy(full, ((y + row) * w) * 4, frame, (row * w) * 4, w * 4);
                        var m = st.Append(frame);
                        frames++;
                        if (m.Matched) matched++;
                        if (m.ReachedEnd) break;
                    }
                    int ow, oh;
                    var stitched = st.Finish(out ow, out oh);
                    var outPath = Path.Combine(Capture.ScreenCapture.DefaultSaveDir(), "scroll-demo.png");
                    Capture.ScreenCapture.SavePng(Capture.ScreenCapture.FromBgra(stitched, ow, oh), outPath);
                    Console.WriteLine("帧数=" + frames + " 匹配=" + matched + " 输出=" + ow + "x" + oh + " -> " + outPath);
                    return matched >= frames - 1 ? 0 : 2;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL " + ex.Message);
                return 2;
            }
        }

        /// <summary>离线验证拼接头：给两张"滚动前后"的 PNG，看能不能算出正确偏移。</summary>
        private static int RunStitchTest(string[] args)
        {
            try
            {
                var files = new List<string>();
                for (int i = 0; i < args.Length - 1; i++)
                    if (args[i] == "--stitch-test") { files.Add(args[i + 1]); if (i + 2 < args.Length && !args[i + 2].StartsWith("--")) files.Add(args[i + 2]); }
                if (files.Count < 2) { Console.WriteLine("需要两张图片"); return 2; }

                var images = new List<byte[]>();
                int w = 0, h = 0;
                foreach (var f in files)
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(f, UriKind.Absolute);
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    w = bmp.PixelWidth; h = bmp.PixelHeight;
                    var pixels = new byte[w * h * 4];
                    var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(bmp,
                        System.Windows.Media.PixelFormats.Bgra32, null, 0);
                    conv.CopyPixels(pixels, w * 4, 0);
                    images.Add(pixels);
                }

                using (var st = new Capture.ScrollStitcher(w, h))
                {
                    var m1 = st.Append(images[0]);
                    var m2 = st.Append(images[1]);
                    Console.WriteLine("尺寸 " + w + "x" + h);
                    Console.WriteLine("帧1 matched=" + m1.Matched + " new=" + m1.NewRows + " end=" + m1.ReachedEnd);
                    Console.WriteLine("帧2 matched=" + m2.Matched + " new=" + m2.NewRows + " end=" + m2.ReachedEnd);
                    Console.WriteLine("高度=" + st.CurrentHeight);
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL " + ex.Message);
                return 2;
            }
        }

        /// <summary>抓屏 → 存 PNG → 录 10 帧 GIF，验证整条截图链路（排查/自检用）。</summary>
        private static int RunCaptureDemo()
        {
            try
            {
                const int w = 320, h = 200;
                var data = Capture.ScreenCapture.CaptureBgra(600, 400, w, h);
                var image = Capture.ScreenCapture.FromBgra(data, w, h);
                var png = Capture.ScreenCapture.NewImagePath("demo");
                Capture.ScreenCapture.SavePng(image, png);

                var frames = new System.Collections.Generic.List<byte[]>();
                for (int i = 0; i < 10; i++)
                {
                    frames.Add(Capture.ScreenCapture.CaptureBgra(600, 400, w, h));
                    System.Threading.Thread.Sleep(70);
                }
                var gif = Path.Combine(Capture.ScreenCapture.DefaultSaveDir(), "demo.gif");
                Capture.GifEncoder.Encode(gif, frames, w, h, 100, true);

                Console.WriteLine("PNG=" + png);
                Console.WriteLine("GIF=" + gif);
                Console.WriteLine("PNG大小=" + new FileInfo(png).Length + " GIF大小=" + new FileInfo(gif).Length);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL " + ex.Message);
                return 2;
            }
        }

        private static bool HasArg(string[] args, string token)
        {
            if (args == null) return false;
            foreach (var a in args)
                if (string.Equals(a, token, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string ArgValue(string[] args, string token)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], token, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static void Delay(int ms, Action action)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (s, e) => { timer.Stop(); try { action(); } catch (Exception ex) { Log.Error("延时任务失败", ex); } };
            timer.Start();
        }

        private void InitServices()
        {
            Settings = new SettingsService();
            Settings.Load();
            AppPaths.StashDirOverride = Settings.Current.StashDir;

            PetState = new PetStateService();
            PetState.Load();

            Quotes = new QuoteService();
            Quotes.Load();

            Stash = new StashService();
            Stash.Load();

            Organizer = new OrganizerService();
            Organizer.Load();

            QuickFolders = new QuickFolderService();
            QuickFolders.Load();

            Alarms = new AlarmService();
            Alarms.Load();

            Sedentary = new SedentaryService();
            SleepWake = new SleepWakeService();
            Health = new Health.HealthService();
            Todos = new Todos.TodoService();
            Todos.Load();
            Clipboard = new ClipboardHistory.ClipboardService();
            Brain = new PetBrain();

            Focus = new Focus.PomodoroService();

            Chat = new Chat.ChatService();
            Chat.Load();
        }

        private void CreatePet()
        {
            I18n.Hook();
            Pet = new PetWindow();
            Pet.MenuRequested += ShowPetMenu;
            Pet.FilesDropped += OnFilesDropped;
            Pet.AnchorChanged += OnPetAnchorChanged;
            Pet.Show();
            RefreshTodoBadge();

            Brain.Attach(Pet);
            Brain.Start();
            Brain.ApplyEmotion();

        }

        private void LogScreenInfo()
        {
            try
            {
                var scr = WindowFx.GetScreenForWindow(Pet);
                Log.Info("屏幕：显示器=(" + scr.Monitor.Left + "," + scr.Monitor.Top + ")-(" + scr.Monitor.Right + "," + scr.Monitor.Bottom +
                         ") 工作区=(" + scr.Work.Left + "," + scr.Work.Top + ")-(" + scr.Work.Right + "," + scr.Work.Bottom +
                         ") 缩放=" + scr.Scale.ToString("0.##") + " 锚点=(" + Pet.AnchorX + "," + Pet.AnchorY + ")");
            }
            catch { }
        }

        private void InstallTray()
        {
            Tray = new TrayIcon();
            Tray.Install();
            Tray.SetTooltip(I18n.IsEnglish ? "Gulu Desktop Pet" : ProductName + " · 左键显示/隐藏，右键菜单");
            Tray.LeftClick += TogglePetVisibility;
            Tray.DoubleClick += ShowPetFromTray;
            Tray.RightClick += ShowTrayMenu;
        }

        private void WireEvents()
        {
            Alarms.Triggered += OnAlarmTriggered;
            Alarms.MissedDetected += OnAlarmMissed;
            Sedentary.Fired += OnSedentaryFired;
            Health.Reminded += OnHealthReminded;
            Todos.Due += OnTodoDue;
            Todos.Changed += RefreshTodoBadge;
            Bus.SettingsChanged += OnSettingsChanged;
            Bus.WorkModeChanged += OnWorkModeChanged;
            Bus.PetStateChanged += UpdateTrayTooltip;

            // 全局快捷键：解析/注册失败会在设置页提示，不会静默失效
            Interop.HotKeyManager.Init();
            Interop.HotKeyManager.Apply(Settings.Current);
            Interop.HotKeyManager.Pressed += OnHotKey;
            Log.Info("快捷键: " + Interop.HotKeyManager.Describe());
        }

        private static void OnHotKey(string action)
        {
            try
            {
                switch (action)
                {
                    case "summon": TogglePetVisibilityStatic(); break;
                    case "pomodoro": OpenPanel("pomodoro"); break;
                    case "todo": OpenPanel("todo"); break;
                    case "capture": Capture.CaptureService.StartCapture(); break;
                    case "pin": Capture.CaptureService.PinLast(); break;
                }
            }
            catch (Exception ex) { Log.Warn("快捷键动作失败(" + action + "): " + ex.Message); }
        }

        private void StartTimers()
        {
            Alarms.Start();
            if (Settings.Current.SedentaryEnabled) Sedentary.Start();
            Health.Start();
            Todos.Start();
            if (Settings.Current.ClipboardHistoryEnabled) Clipboard.Start();
            Focus.Changed += OnFocusChanged;

            _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background);
            _fullscreenTimer.Interval = TimeSpan.FromSeconds(2.5);
            _fullscreenTimer.Tick += (s, e) => DetectFullscreen();
            _fullscreenTimer.Start();

            var saveTimer = new DispatcherTimer(DispatcherPriority.Background);
            saveTimer.Interval = TimeSpan.FromMinutes(2);
            saveTimer.Tick += (s, e) => { try { PetState.Save(); } catch { } };
            saveTimer.Start();
        }

        // =====================================================================
        // 单实例
        // =====================================================================
        private static bool AcquireSingleInstance()
        {
            try
            {
                bool created;
                _mutex = new Mutex(true, "Local\\GuluPet.SingleInstance.v1", out created);
                if (!created) return false;
                _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\GuluPet.Activate.v1");
                var th = new Thread(() =>
                {
                    while (true)
                    {
                        try
                        {
                            _activateEvent.WaitOne();
                            var app = Application.Current;
                            if (app != null) app.Dispatcher.BeginInvoke(new Action(() => ShowPetFromTray()));
                        }
                        catch { break; }
                    }
                });
                th.IsBackground = true;
                th.Name = "GuluPet.ActivateWatcher";
                th.Start();
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("单实例检测失败: " + ex.Message);
                return true;
            }
        }

        private static void SignalExistingInstance()
        {
            try
            {
                var ev = EventWaitHandle.OpenExisting("Local\\GuluPet.Activate.v1");
                ev.Set();
                ev.Dispose();
            }
            catch { }
        }

        // =====================================================================
        // 宠物窗口事件
        // =====================================================================
        private void ShowPetMenu()
        {
            try
            {
                var hwnd = WindowFx.Handle(Pet);
                if (hwnd != IntPtr.Zero) NativeMethods.SetForegroundWindow(hwnd);
                var menu = MenuFactory.BuildPetMenu();
                menu.PlacementTarget = Pet;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                menu.IsOpen = true;
                KickPopupRepaint(menu);
            }
            catch (Exception ex) { Log.Error("打开宠物菜单失败", ex); }
        }

        /// <summary>
        /// 菜单第一次弹出时，软件渲染下偶尔整块是黑的（内容已经翻译过、尺寸也变了，弹出的分层窗口没重绘）。
        /// 打开后强制失效并重排一次，第二次绘制就正常了。
        /// </summary>
        private static void KickPopupRepaint(System.Windows.Controls.ContextMenu menu)
        {
            if (menu == null) return;
            menu.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    menu.UpdateLayout();
                    menu.InvalidateVisual();
                }
                catch { }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void ShowTrayMenu()
        {
            try
            {
                if (Tray != null && Tray.SinkHandle != IntPtr.Zero)
                    NativeMethods.SetForegroundWindow(Tray.SinkHandle);
                var menu = MenuFactory.BuildTrayMenu();
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                menu.IsOpen = true;
            }
            catch (Exception ex) { Log.Error("打开托盘菜单失败", ex); }
        }

        private void OnPetAnchorChanged(int x, int y)
        {
            Settings.Update(c => { c.PosX = x; c.PosY = y; c.HasSavedPos = true; }, false, true);
        }

        private async void OnFilesDropped(string[] files)
        {
            try
            {
                if (files == null || files.Length == 0) return;
                var res = await System.Threading.Tasks.Task.Run(() =>
                {
                    string err;
                    int ok = Stash.AddFiles(files, out err);
                    return new { Ok = ok, Error = err };
                });

                if (res.Ok > 0)
                {
                    PetState.CountStash(res.Ok);
                    Brain.NotifyStash(res.Ok == 1 ? "我先帮你收着。" : "接住啦，一共 " + res.Ok + " 个文件。");
                    UpdateTrayTooltip();
                }
                else
                {
                    Pet.Say("这个我还接不住……（" + (res.Error ?? "不支持的类型") + "）", 3400);
                }
            }
            catch (Exception ex)
            {
                Log.Error("暂存失败", ex);
                if (Pet != null) Pet.Say("好像出了点小问题，先没能收下。", 3000);
            }
        }

        // =====================================================================
        // 闹钟
        // =====================================================================
        private void OnAlarmTriggered(Alarm a)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (Settings.Current.AlarmSound) WindowFx.PlaySystemSound("SystemAsterisk");

                    if (Pet != null && Pet.IsVisible) Brain.PlayAlarmShow();

                    var w = new ReminderWindow(a, Settings.Current.SnoozeMinutes);
                    w.Acknowledged += () =>
                    {
                        Alarms.Acknowledge(a);
                        PetState.CountAlarmAck(false);
                        if (Brain != null) Brain.EndAlarmShow();
                        RemoveReminder(w);
                        UpdateTrayTooltip();
                        RefreshSleepWake();
                    };
                    w.Snoozed += () =>
                    {
                        Alarms.Snooze(a, Settings.Current.SnoozeMinutes);
                        PetState.CountAlarmAck(true);
                        if (Brain != null) Brain.EndAlarmShow();
                        RemoveReminder(w);
                        if (Pet != null) Pet.Say("好，那我 " + Settings.Current.SnoozeMinutes + " 分钟后再叫你一次。", 3200);
                        RefreshSleepWake();
                    };
                    w.Closed += (s, e) => RemoveReminder(w);
                    _reminders.Add(w);
                    w.Show();
                    OffsetReminder(w, _reminders.Count - 1);
                    Log.Info("闹钟触发：" + a.Label + " " + a.Id);
                }
                catch (Exception ex) { Log.Error("闹钟提醒展示失败", ex); }
            }));
        }

        private void OffsetReminder(ReminderWindow w, int index)
        {
            if (index <= 0) return;
            try
            {
                RECT r;
                WindowFx.GetWindowRectPx(w, out r);
                WindowFx.MoveToPixels(w, r.Left - 14 * index, r.Top - 22 * index);
            }
            catch { }
        }

        private void RemoveReminder(ReminderWindow w)
        {
            if (w == null) return;
            _reminders.Remove(w);
            if (_reminders.Count == 0 && Brain != null) Brain.EndAlarmShow();
        }

        public int CheckMissedAlarms()
        {
            try
            {
                var missed = Alarms.CollectMissed();
                if (missed.Count == 0) return 0;
                foreach (var a in missed) Alarms.AckMissed(a, true);
                NotifyMissed(missed);
                return missed.Count;
            }
            catch (Exception ex)
            {
                Log.Warn("检查错过闹钟失败: " + ex.Message);
                return 0;
            }
        }

        /// <summary>到点但没能演出（睡眠恢复、程序刚启动、贪睡过期）时的统一提示。</summary>
        private void OnAlarmMissed(Alarm a)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var list = new List<Alarm>(Alarms.PendingMissed);
                    if (list.Count == 0 || list.Count > 1) return;   // 批量漏过由面板汇总
                    NotifyMissed(list);
                }
                catch (Exception ex) { Log.Warn("错过提醒展示失败: " + ex.Message); }
            }));
        }

        private void NotifyMissed(IReadOnlyList<Alarm> missed)
        {
            if (missed == null || missed.Count == 0) return;
            string first = missed[0].Label + " · " + missed[0].DescribeSchedule();
            string text = missed.Count == 1
                ? "你不在的时候，有一个闹钟错过了：" + first
                : "你不在的时候，有 " + missed.Count + " 个闹钟错过了，我记在小本本上了。";
            if (Pet != null) Pet.Say(text, 7000);
            Delay(1600, () => OpenPanel("alarm"));
        }

        /// <summary>番茄钟进入/离开专注阶段时，按设置自动开始/停止白噪音。</summary>
        private static GuluPet.Focus.PomodoroPhase _lastFocusPhase = GuluPet.Focus.PomodoroPhase.Idle;

        private static void OnFocusChanged()
        {
            try
            {
                var phase = Focus.Phase;
                if (phase == _lastFocusPhase) return;
                _lastFocusPhase = phase;

                bool focusing = phase == GuluPet.Focus.PomodoroPhase.Focus;
                if (focusing && Settings.Current.WhiteNoiseInFocus)
                    Audio.WhiteNoiseService.Start(Settings.Current.WhiteNoiseVolume / 100.0);
                else if (!focusing)
                    Audio.WhiteNoiseService.Stop();
            }
            catch (Exception ex) { Log.Warn("切换白噪音失败: " + ex.Message); }
        }

        private void OnTodoDue(Todos.TodoItem item)
        {
            try
            {
                if (Pet == null || item == null) return;
                string text = string.IsNullOrEmpty(item.Text) ? "到点了" : item.Text;
                if (text.Length > 18) text = text.Substring(0, 18) + "…";
                Pet.Say("该做啦：" + text, 6000);
                Pet.PlayState("alarm", true);
                if (Settings.Current.AlarmSound) Interop.WindowFx.PlaySystemSound("SystemExclamation");
                UI.Toast.Show("待办提醒", item.Text, UI.Toast.Warning);
                Log.Info("待办到点: " + item.Text);
            }
            catch (Exception ex) { Log.Warn("待办提醒失败: " + ex.Message); }
        }

        /// <summary>勿扰时段（不主动说话、不弹健康提醒；闹钟与番茄钟照常）。</summary>
        public static bool IsDoNotDisturb
        {
            get { return Settings != null && Settings.Current != null && Settings.Current.IsDndNow(DateTime.Now); }
        }

        private void OnHealthReminded(string kind)
        {
            try
            {
                if (IsDoNotDisturb || Pet == null) return;
                var cfg = Settings.Current;
                if (cfg.WorkMode) return;      // 工作模式下不打扰
                bool water = kind == "water";
                Pet.Say(water ? Health.WaterLine() : Health.EyeLine(), 4500);
                Pet.PlayState(water ? "happy" : "wake", true);
                if (cfg.AlarmSound) Interop.WindowFx.PlaySystemSound(water ? "SystemAsterisk" : "SystemExclamation");
                UI.Toast.Show(water ? "喝水时间" : "护眼时间",
                    water ? "起来喝口水吧，我等你回来。" : "看远处 20 秒，让眼睛歇一下。", UI.Toast.Info);
                Log.Info("健康提醒: " + kind);
            }
            catch (Exception ex) { Log.Warn("健康提醒失败: " + ex.Message); }
        }

        private void OnSedentaryFired()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (Pet == null) return;
                    if (Settings.Current.AlarmSound) WindowFx.PlaySystemSound("SystemExclamation");
                    Brain.ReactSedentary();
                }
                catch (Exception ex) { Log.Warn("久坐提醒失败: " + ex.Message); }
            }));
        }

        // =====================================================================
        // 设置 / 工作模式 / 形象
        // =====================================================================
        private static int? _pendingSoakMinutes;
        private DispatcherTimer _soakTimer;
        private DateTime _soakStart;
        private int _soakMinutes;

        /// <summary>
        /// 稳定运行压测（G3）：每分钟往 soak.csv 追加一行内存/CPU，
        /// 到设定分钟数自动退出（0 表示一直跑，靠 Ctrl+C 或关窗口结束）。
        /// </summary>
        public void StartSoak(int minutes)
        {
            try
            {
                _soakMinutes = minutes;
                _soakStart = DateTime.Now;
                var path = Path.Combine(AppPaths.Root, "soak.csv");
                if (!File.Exists(path))
                    File.AppendAllText(path, Perf.CsvHeader + "\r\n", new System.Text.UTF8Encoding(false));

                void Sample()
                {
                    try
                    {
                        int min = (int)(DateTime.Now - _soakStart).TotalMinutes;
                        var line = Perf.CsvLine(min);
                        if (line.Length > 0)
                            File.AppendAllText(path, line + "\r\n", new System.Text.UTF8Encoding(false));
                        Log.Info("压测采样 " + min + " 分钟: " + Perf.Snapshot());
                    }
                    catch { }
                }

                Sample();
                _soakTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
                _soakTimer.Tick += (s, e) =>
                {
                    Sample();
                    if (_soakMinutes > 0 && (DateTime.Now - _soakStart).TotalMinutes >= _soakMinutes)
                    {
                        Log.Info("压测结束：" + _soakMinutes + " 分钟，数据写入 " + path);
                        _soakTimer.Stop();
                        Shutdown(0);
                    }
                };
                _soakTimer.Start();
                Log.Info("压测开始：" + (_soakMinutes > 0 ? _soakMinutes + " 分钟后自动退出" : "不限时") + "，数据 -> " + path);
            }
            catch (Exception ex) { Log.Warn("压测启动失败: " + ex.Message); }
        }

        private static DateTime _lastAutoOrganize = DateTime.MinValue;
        private static int _autoOrganizePending;

        /// <summary>
        /// 后台整理（G1）：用户离开超过设定时间后，悄悄按整理规则收拾一遍桌面，
        /// 等用户回来再一次性汇报。工作模式与勿扰都不动，避免意外。
        /// </summary>
        public static void MaybeAutoOrganize(double idleSeconds)
        {
            try
            {
                var cfg = Settings.Current;
                if (!cfg.AutoOrganizeIdle || cfg.WorkMode || IsDoNotDisturb) return;
                if (idleSeconds < Math.Max(5, cfg.AutoOrganizeIdleMinutes) * 60) return;
                if ((DateTime.Now - _lastAutoOrganize).TotalMinutes < 60) return;
                _lastAutoOrganize = DateTime.Now;

                var plan = Organizer.BuildPlan();
                if (plan.Moves.Count == 0) return;
                var batch = Organizer.Execute(plan);
                if (batch != null && batch.Moves.Count > 0)
                {
                    _autoOrganizePending += batch.Moves.Count;
                    Log.Info("后台整理完成：收起 " + batch.Moves.Count + " 个文件（用户离开 " +
                             (int)(idleSeconds / 60) + " 分钟）");
                }
            }
            catch (Exception ex) { Log.Warn("后台整理失败: " + ex.Message); }
        }

        /// <summary>用户回来时把后台整理的结果汇报一次。</summary>
        public static void FlushAutoOrganizeReport(PetWindow pet)
        {
            if (_autoOrganizePending <= 0) return;
            int n = _autoOrganizePending;
            _autoOrganizePending = 0;
            try
            {
                if (pet == null) return;
                pet.PlayState("jump", true);
                pet.Say("你不在的时候我收拾了 " + n + " 个文件，都还在整理目录里。", 4200);
                UI.Toast.Show("后台整理完成", "你离开时整理好了 " + n + " 个文件，随时可以在设置里撤回。", UI.Toast.Info);
            }
            catch { }
        }

        private void OnSettingsChanged()
        {
            Interop.HotKeyManager.Apply(Settings.Current);
            if (_shuttingDown) return;

            try
            {
                if (Pet != null)
                {
                    Pet.RefreshScale();
                    Pet.ApplyTopmost();
                    Pet.SetClickThrough(Settings.Current.ClickThrough);
                }
                RefreshSedentary();
                RefreshSleepWake();
                UpdateTrayTooltip();
            }
            catch (Exception ex) { Log.Warn("应用设置失败: " + ex.Message); }
        }

        private void OnWorkModeChanged(bool on)
        {
            if (Pet == null) return;
            Pet.ClearEffects();
            if (on)
            {
                Pet.PlayState("idle", true);
                Pet.Say(Quotes.Get("work_mode", Settings.Current.PetName), 3200);
            }
            else
            {
                Pet.Say("工作模式关闭，我又可以到处走走啦。", 3000);
            }
        }

        public static void ToggleWorkMode()
        {
            if (Settings == null) return;
            bool next = !Settings.Current.WorkMode;
            Settings.Update(c => c.WorkMode = next);
            Bus.RaiseWorkModeChanged(next);
        }

        public static void SwitchSkin(string skinId)
        {
            if (string.IsNullOrEmpty(skinId)) return;
            if (Settings.Current.SkinId == skinId) return;
            Settings.Update(c => c.SkinId = skinId, true, true);
            if (Pet != null)
            {
                Pet.ApplySkin(skinId);
                var skin = SkinLibrary.Get(skinId);
                Pet.Say("换好啦，" + (skin == null ? "这" : skin.Name) + "来报到！", 3200);
            }
            Bus.RaiseSkinChanged(skinId);
        }

        /// <summary>
        /// 切换文件箱存放位置：校验可写 → 把已有文件整体搬过去 → 落盘设置。
        /// 传空字符串表示恢复默认目录（%AppData%\GuluPet\stash）。
        /// </summary>
        public static bool ChangeStashDir(string newDir, out string message)
        {
            message = null;
            if (Instance == null || Stash == null) { message = "程序尚未就绪"; return false; }
            string target;
            try
            {
                target = string.IsNullOrWhiteSpace(newDir) ? AppPaths.DefaultStashDir : Path.GetFullPath(newDir.Trim());
            }
            catch (Exception ex)
            {
                message = "路径无效：" + ex.Message;
                return false;
            }

            var old = AppPaths.StashDir;
            bool useDefault = string.Equals(target.TrimEnd('\\'), AppPaths.DefaultStashDir.TrimEnd('\\'),
                                            StringComparison.OrdinalIgnoreCase);

            try
            {
                Directory.CreateDirectory(target);
                var probe = Path.Combine(target, ".gulupet-write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                message = "这个目录不可写：" + ex.Message;
                return false;
            }

            string relocateMsg;
            if (!Stash.Relocate(old, target, out relocateMsg))
            {
                message = relocateMsg;
                return false;
            }

            AppPaths.StashDirOverride = useDefault ? null : target;
            Settings.Update(c => c.StashDir = AppPaths.StashDirOverride ?? "");
            Bus.RaiseStashChanged();
            message = relocateMsg;
            Log.Info("文件箱目录切换到: " + AppPaths.StashDir + "（" + relocateMsg + "）");
            return true;
        }

        /// <summary>
        /// 切换数据根目录：把现有数据完整复制到新目录，写引导文件，下次启动生效。
        /// 原目录保留不动（等于免费的一次备份）。
        /// </summary>
        public static bool ChangeDataRoot(string newDir, out string message)
        {
            message = null;
            if (AppPaths.IsPortable)
            {
                message = "便携模式下数据目录由 exe 旁边的 portable.flag 决定，移除该文件后才能自定义目录。";
                return false;
            }
            try
            {
                newDir = Path.GetFullPath(newDir.Trim());
                if (string.Equals(newDir.TrimEnd('\\'), AppPaths.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    message = "目录没有变化";
                    return true;
                }
                if (!AppPaths.CanWrite(newDir))
                {
                    message = "这个目录不可写，换一个试试。";
                    return false;
                }

                int files = 0;
                foreach (var file in Directory.GetFiles(AppPaths.Root, "*", SearchOption.AllDirectories))
                {
                    var rel = file.Substring(AppPaths.Root.Length).TrimStart('\\');
                    var dest = Path.Combine(newDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(file, dest, true);
                    files++;
                }

                AppPaths.SaveCustomRoot(newDir);
                message = "已复制 " + files + " 个文件到 " + newDir + "，原目录保留作为备份。";
                Log.Info("数据目录切换到: " + newDir + "（" + files + " 个文件）");
                return true;
            }
            catch (Exception ex)
            {
                message = "切换失败：" + ex.Message;
                Log.Error("切换数据目录失败", ex);
                return false;
            }
        }

        public static void RefreshSedentary()
        {
            if (Sedentary == null) return;
            if (Settings.Current.SedentaryEnabled) Sedentary.Start();
            else Sedentary.Stop();
        }

        public static void RefreshSleepWake()
        {
            if (SleepWake == null) return;
            if (Settings.Current.SleepWake) SleepWake.Refresh();
            else SleepWake.DeleteTask();
        }

        public static void NotifyClickThroughOn()
        {
            if (Instance == null) return;
            if (Instance._clickThroughWarned) return;
            Instance._clickThroughWarned = true;
            if (Settings.Current.ShowBubbles && Pet != null)
                Pet.Say("鼠标穿透已开启，之后请从托盘图标右键菜单关闭。", 5200);
        }

        // =====================================================================
        // 托盘 / 显隐
        // =====================================================================
        public static void ShowPetFromTray()
        {
            if (Pet == null) return;
            Pet.ShowPet();
            Pet.ApplyTopmost();
            if (Settings.Current.ClickThrough) Pet.SetClickThrough(true);
            UpdateTrayTooltipStatic();
        }

        public static void HidePetToTray()
        {
            if (Pet == null) return;
            Pet.HidePet(true);
            UpdateTrayTooltipStatic();
        }

        public static void ShowPetQuietly()
        {
            if (Pet != null && !Pet.IsVisible) Pet.ShowPet();
        }

        private void TogglePetVisibility()
        {
            if (Pet == null) return;
            if (Pet.IsVisible) HidePetToTray();
            else ShowPetFromTray();
        }

        /// <summary>全局快捷键用的静态入口（快捷键事件不是实例方法）。</summary>
        public static void TogglePetVisibilityStatic()
        {
            var app = Current as App;
            if (app != null) app.Dispatcher.BeginInvoke(new Action(app.TogglePetVisibility));
        }

        private void UpdateTrayTooltip()
        {
            UpdateTrayTooltipStatic();
        }

        public static void UpdateTrayTooltipStatic()
        {
            if (Tray == null) return;
            try
            {
                var st = PetState == null ? null : PetState.Current;
                string tip = ProductName;
                if (st != null) tip += " · Lv." + st.Level + " · 好感 " + (int)st.Affection;
                if (Alarms != null)
                {
                    var next = Alarms.NextUpcoming();
                    if (next.HasValue) tip += " · 下次 " + next.Value.ToString("HH:mm");
                }
                if (Stash != null && Stash.Count > 0) tip += " · 文件箱 " + Stash.Count;
                Tray.SetTooltip(I18n.IsEnglish ? "Gulu Desktop Pet" : tip);
            }
            catch { }
        }

        // =====================================================================
        // 文件功能
        // =====================================================================
        public static void RunOrganize(bool skipPreview)
        {
            if (Instance == null) return;
            Instance.DoRunOrganize(skipPreview);
        }

        private void DoRunOrganize(bool skipPreview)
        {
            try
            {
                var plan = Organizer.BuildPlan();
                if (plan.Moves.Count == 0)
                {
                    if (Pet != null) Pet.Say("桌面已经很干净啦，没有需要整理的文件。", 3600);
                    return;
                }
                if (Settings.Current.PreviewBeforeOrganize && !skipPreview)
                {
                    var dlg = new OrganizePreviewWindow(plan);
                    var ok = dlg.ShowDialog();
                    if (ok == true && dlg.Result != null)
                    {
                        if (Pet != null)
                        {
                            Pet.PlayState("jump", true);
                            Pet.Say(Quotes.Get("organize_done", Settings.Current.PetName), 3800);
                        }
                        UpdateTrayTooltipStatic();
                    }
                }
                else
                {
                    var batch = Organizer.Execute(plan);
                    if (batch != null && Pet != null)
                    {
                        Pet.PlayState("jump", true);
                        Pet.Say("整理好啦，收起了 " + batch.Moves.Count + " 个文件。", 3800);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("桌面整理失败", ex);
                if (Pet != null) Pet.Say("整理的时候遇到一点问题，我什么都没动。", 3600);
            }
        }

        public static void UndoOrganize()
        {
            if (Instance == null || Organizer == null) return;
            int n = Organizer.UndoLast();
            if (Pet != null)
            {
                if (n > 0) Pet.Say("已经把 " + n + " 个文件放回桌面啦。", 3600);
                else Pet.Say("现在没有可以撤销的整理。", 2800);
            }
        }

        public static void OpenFolder(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                if (!Directory.Exists(path))
                {
                    if (Pet != null) Pet.Say("这个目录已经不在啦。", 2800);
                    return;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Warn("打开目录失败: " + ex.Message); }
        }

        // =====================================================================
        // 面板
        // =====================================================================
        public static void OpenPanel(string key)
        {
            if (Instance == null) return;
            Instance.ShowPanel(key);
        }

        private void ShowPanel(string key)
        {
            try
            {
                Window existing;
                if (_panels.TryGetValue(key, out existing) && existing != null)
                {
                    if (existing.IsVisible) { existing.Activate(); return; }
                    _panels.Remove(key);
                }

                Window w;
                switch (key)
                {
                    case "alarm": w = new AlarmPanelWindow(); break;
                    case "stash": w = new StashPanelWindow(); break;
                    case "settings": w = new SettingsWindow(); break;
                    case "profile": w = new ProfileWindow(); break;
                    case "onboarding": w = new OnboardingWindow(); break;
                    case "pomodoro": w = new PomodoroWindow(Focus); break;
                    case "todo": w = new TodoWindow(Todos); break;
                    case "clipboard": w = new ClipboardWindow(Clipboard); break;
                    case "workshop": w = new SkinWorkshopWindow(); break;
                    case "chat":
                        if (Chat == null) return;
                        w = new ChatWindow(Chat);
                        break;
                    case "organize": RunOrganize(false); return;
                    default: return;
                }
                w.Closed += (s, e) => { _panels.Remove(key); };
                _panels[key] = w;
                w.Show();
                w.Activate();
                Log.Info("面板已打开: " + key + " 可见=" + w.IsVisible);
            }
            catch (Exception ex)
            {
                Log.Error("打开面板失败: " + key, ex);
            }
        }

        private void DetectFullscreen()
        {
            try
            {
                if (Pet == null || _shuttingDown) return;
                bool autoHide = Settings.Current.AutoHideFullscreen;
                bool full = autoHide && WindowFx.IsForegroundFullscreen() && !WindowFx.IsForegroundDesktopOrShell();
                Pet.SetSystemHidden(full);
            }
            catch { }
        }

        // =====================================================================
        // 退出
        // =====================================================================
        public static void ShutdownApp()
        {
            if (Instance == null) return;
            Instance._shuttingDown = true;
            Instance.Shutdown();
        }

        /// <summary>
        /// 重启自己（导入备份后必须用）。关键是**跳过退出时的保存**：
        /// 此时内存里还是导入前的旧数据，Cleanup 一保存就把刚导入的文件覆盖回去了。
        /// </summary>
        public static void RestartApp()
        {
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName;
                var info = new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory };
                if (Settings != null && Settings.Current.FirstRunDone)
                    info.Arguments = "--skip-onboarding";
                Process.Start(info);
            }
            catch (Exception ex) { Log.Warn("重启失败: " + ex.Message); }

            if (Instance != null)
            {
                Instance._skipSaveOnExit = true;
                Instance._shuttingDown = true;
                Instance.Shutdown();
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Cleanup();
            base.OnExit(e);
        }

        private void Cleanup()
        {
            try
            {
                Log.Info("开始退出清理");
                if (Pet != null)
                {
                    try { Settings.Update(c => { c.PosX = Pet.AnchorX; c.PosY = Pet.AnchorY; c.HasSavedPos = true; }, false, true); }
                    catch { }
                }
                // 导入备份后重启：磁盘上已经是新数据，内存里还是旧副本，
                // 此时保存会把刚导入的内容覆盖回去，所以整体跳过持久化。
                if (!_skipSaveOnExit)
                {
                    if (Settings != null) Settings.Save();
                    if (PetState != null) PetState.Save(true);
                    if (Chat != null) Chat.Save();
                    if (Alarms != null) Alarms.Save();
                    if (Organizer != null) Organizer.Save();
                    if (Stash != null) Stash.Save();
                }
                if (Sedentary != null) Sedentary.Stop();
                if (Alarms != null) Alarms.Stop();
                if (Brain != null) Brain.Stop();
                if (Pet != null) Pet.StopTimer();
                if (Tray != null) Tray.Dispose();
                foreach (var w in new List<Window>(_panels.Values)) { try { w.Close(); } catch { } }
                foreach (var w in _reminders.ToArray()) { try { w.Close(); } catch { } }
                Log.Info("=== 咕噜桌宠退出 ===");
            }
            catch (Exception ex) { Log.Error("退出清理失败", ex); }
        }

        private int _exceptionCount;
        private DateTime _exceptionWindowStart = DateTime.UtcNow;

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Error("界面线程异常", e.Exception);
            // 桌宠常驻，单个界面异常不应导致整个程序退出；
            // 但同一个异常风暴（60 秒内 >25 次）说明状态已不可信，主动退出让用户重启。
            if ((DateTime.UtcNow - _exceptionWindowStart).TotalSeconds > 60)
            {
                _exceptionWindowStart = DateTime.UtcNow;
                _exceptionCount = 0;
            }
            _exceptionCount++;
            if (_exceptionCount > 25)
            {
                Log.Error("异常风暴，主动退出", e.Exception);
                try { ShutdownApp(); } catch { }
                return;
            }
            e.Handled = true;
        }
    }
}
