using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GuluPet.Chat;
using GuluPet.Core;
using GuluPet.Pet;

namespace GuluPet.UI
{
    public partial class SettingsWindow : Window
    {
        private bool _loading = true;   // 构造期间不写回设置，避免把界面默认值覆盖到用户配置
        private string _section = "general";
        private string _chatBackend = "auto";

        public class SkinCard
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Description { get; set; }
            public ImageSource Preview { get; set; }
            public Visibility InUseVisibility { get; set; }
            public Visibility ExternalVisibility { get; set; }
            public Visibility DeleteVisibility { get; set; }
        }

        public class QuickRow
        {
            public string Name { get; set; }
            public string Path { get; set; }
            public QuickFolder Folder { get; set; }
        }

        public SettingsWindow()
        {
            InitializeComponent();
            Chrome.SetupFloating(this);
            Loaded += (s, e) =>
            {
                Chrome.PlaceNearPet(this);
                LoadAll();
            };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            Closing += (s, e) => { try { if (ApiBaseBox != null) SaveApiConfig(); } catch { } CommitTexts(); };

            int idx = 0;
            var tab = App.PendingSettingsTab;
            if (tab == "hotkeys") idx = 1;
            else if (tab == "alarm") idx = 2;
            else if (tab == "health") idx = 3;
            else if (tab == "focus") idx = 4;
            else if (tab == "files") idx = 5;
            else if (tab == "skin") idx = 6;
            else if (tab == "chat") idx = 7;
            else if (tab == "extra") idx = 8;
            else if (tab == "about") idx = 9;
            NavList.SelectedIndex = idx;
            App.PendingSettingsTab = null;
        }

        // =====================================================================
        // 载入 / 保存
        // =====================================================================
        private void LoadAll()
        {
            _loading = true;
            try
            {
                var c = App.Settings.Current;
                NameBox.Text = c.PetName;
                if (Math.Abs(c.PetScale - 0.85) < 0.01) SizeSmall.IsChecked = true;
                else if (Math.Abs(c.PetScale - 1.2) < 0.01) SizeLarge.IsChecked = true;
                else SizeNormal.IsChecked = true;

                TopmostChk.IsChecked = c.AlwaysOnTop;
                ClickThroughChk.IsChecked = c.ClickThrough;
                BubbleChk.IsChecked = c.ShowBubbles;
                FullscreenChk.IsChecked = c.AutoHideFullscreen;
                HardwareChk.IsChecked = c.HardwareRendering;
                WorkModeChk.IsChecked = c.WorkMode;
                if (c.LaunchOnStartup && !App.Settings.IsAutoStartEnabled())
                    App.Settings.SetAutoStart(true);   // 启动项被外部删除/禁用时，打开设置页顺手修复
                AutoStartChk.IsChecked = c.LaunchOnStartup;
                LocalStatsChk.IsChecked = c.LocalStats;

                SnoozeBox.Text = c.SnoozeMinutes.ToString();
                SoundChk.IsChecked = c.AlarmSound;
                SleepWakeChk.IsChecked = c.SleepWake;
                MissedChk.IsChecked = c.MissedAlarmTips;
                SedentaryChk.IsChecked = c.SedentaryEnabled;
                SedentaryBox.Text = c.SedentaryMinutes.ToString();

                TidyRootBox.Text = c.EffectiveTidyRoot;
                PreviewChk.IsChecked = c.PreviewBeforeOrganize;
                AutoOrgChk.IsChecked = c.AutoOrganizeIdle;
                AutoOrgMinutesBox.Text = c.AutoOrganizeIdleMinutes.ToString();
                ExcludeBox.Text = string.Join(",", c.ExcludeExtensions.ToArray());
                StashDirBox.Text = AppPaths.StashDir;

                DropGroundChk.IsChecked = c.DropToGround;
                EdgeSnapChk.IsChecked = c.EdgeSnap;
                DoubleClickChk.IsChecked = c.DoubleClickProfile;
                HotKeyEnabledChk.IsChecked = c.HotKeysEnabled;
                HkCaptureBox.Text = c.HotKeyCapture;
                HkPinBox.Text = c.HotKeyPin;
                HkSummonBox.Text = c.HotKeySummon;
                HkPomodoroBox.Text = c.HotKeyPomodoro;
                HkTodoBox.Text = c.HotKeyTodo;
                HotKeyStatusText.Text = "当前状态：" + Interop.HotKeyManager.Describe();
                WaterChk.IsChecked = c.WaterEnabled;
                WaterMinutesBox.Text = c.WaterMinutes.ToString();
                EyeChk.IsChecked = c.EyeEnabled;
                EyeMinutesBox.Text = c.EyeMinutes.ToString();
                DndChk.IsChecked = c.DndEnabled;
                DndStartBox.Text = c.DndStartText;
                DndEndBox.Text = c.DndEndText;
                RefreshLangButtons();
                AnimFpsBox.Text = c.AnimFpsCap.ToString();
                ToastChk.IsChecked = c.ToastEnabled;
                VoiceChk.IsChecked = c.VoiceEnabled;
                VoiceRateBox.Text = c.VoiceRate.ToString();
                WhiteNoiseChk.IsChecked = c.WhiteNoiseInFocus;
                WhiteNoiseVolumeBox.Text = c.WhiteNoiseVolume.ToString();
                ClipboardChk.IsChecked = c.ClipboardHistoryEnabled;
                FestivalChk.IsChecked = c.FestivalEnabled;
                DataDirHintText.Text = AppPaths.IsPortable
                    ? "当前为便携模式，数据在 exe 同目录的 data\\ 下。"
                    : "改目录会把现有数据复制过去并切换到新位置，原目录保留作为备份。";
                FocusMinutesBox.Text = c.FocusMinutes.ToString();
                ShortBreakBox.Text = c.ShortBreakMinutes.ToString();
                LongBreakBox.Text = c.LongBreakMinutes.ToString();
                LongBreakEveryBox.Text = c.LongBreakEvery.ToString();
                AutoNextChk.IsChecked = c.AutoStartNextPhase;
                FocusSoundChk.IsChecked = c.FocusSound;
                LoadChatSettings();

                RefreshSkinCards();
                RefreshQuick();
                RefreshStats();
                VersionText.Text = "咕噜桌宠 v" + App.VersionText + " · Windows 10/11 x64";
                DataPathText.Text = AppPaths.Root;
            }
            catch (Exception ex)
            {
                Log.Error("设置页载入失败", ex);
            }
            finally { _loading = false; }
        }

        private void RefreshSkinCards()
        {
            var list = new List<SkinCard>();
            foreach (var s in SkinLibrary.All())
            {
                ImageSource preview = null;
                var idle = s.GetState("idle");
                if (idle != null && idle.Frames != null && idle.Frames.Length > 0)
                    preview = SpriteCache.Get(s, idle.Frames[0]);
                list.Add(new SkinCard
                {
                    Id = s.Id,
                    Name = s.Name,
                    Description = s.Description,
                    Preview = preview,
                    InUseVisibility = s.Id == App.Settings.Current.SkinId ? Visibility.Visible : Visibility.Collapsed,
                    ExternalVisibility = s.IsExternal ? Visibility.Visible : Visibility.Collapsed,
                    DeleteVisibility = s.IsExternal ? Visibility.Visible : Visibility.Collapsed
                });
            }
            SkinList.ItemsSource = list;
            RefreshAccessories();
        }

        /// <summary>配饰下拉：来自当前形象的 accessories 定义。</summary>
        private void RefreshAccessories()
        {
            var skin = SkinLibrary.Get(App.Settings.Current.SkinId);
            var items = new List<AccOption> { new AccOption { Id = "", Name = "不戴配饰" } };
            if (skin != null && skin.Accessories != null && skin.Accessories.Count > 0)
            {
                foreach (var a in skin.Accessories)
                    items.Add(new AccOption { Id = a.Id, Name = a.Name });
            }

            AccessoryCombo.ItemsSource = items;
            var current = App.Settings.Current.EquippedAccessory ?? "";
            int idx = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Id, current, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            }
            AccessoryCombo.SelectedIndex = idx;
            AccessoryCombo.IsEnabled = items.Count > 1;
        }

        public class AccOption
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public override string ToString() { return Name; }
        }

        /// <summary>语言按钮：点一下立即切换整界面并保存，不需要重启。</summary>
        private void LangZh_Click(object sender, RoutedEventArgs e) { SetLanguage("zh"); }

        private void LangEn_Click(object sender, RoutedEventArgs e) { SetLanguage("en"); }

        private void RefreshLangButtons()
        {
            try
            {
                bool en = string.Equals(App.Settings.Current.Lang, "en", StringComparison.OrdinalIgnoreCase);
                LangZhBtn.Style = (Style)FindResource(en ? "BtnBase" : "PrimaryBtn");
                LangEnBtn.Style = (Style)FindResource(en ? "PrimaryBtn" : "BtnBase");
            }
            catch { }
        }

        private void SetLanguage(string lang)
        {
            if (_loading) return;
            try
            {
                var cfg = App.Settings.Current;
                if (string.Equals(lang, cfg.Lang, StringComparison.OrdinalIgnoreCase))
                {
                    RefreshLangButtons();
                    return;
                }

                App.Settings.Update(c => c.Lang = lang);
                Core.I18n.ApplyLanguage();
                App.RefreshTodoBadge();
                Bus.RaiseSettingsChanged();
                RefreshLangButtons();

                if (App.Pet != null)
                    App.Pet.Say(Core.I18n.IsEnglish ? "Switched to English." : "已切换为中文。", 2600);
            }
            catch (Exception ex) { Log.Warn("切换语言失败: " + ex.Message); }
        }
        private void Accessory_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            var opt = AccessoryCombo.SelectedItem as AccOption;
            var id = opt == null ? "" : opt.Id;
            if (string.Equals(App.Settings.Current.EquippedAccessory, id, StringComparison.OrdinalIgnoreCase)) return;
            App.Settings.Update(c => c.EquippedAccessory = id);
            if (App.Pet != null) App.Pet.ApplyAccessory();
        }

        private void RefreshQuick()
        {
            var rows = new List<QuickRow>();
            foreach (var f in App.QuickFolders.Items)
                rows.Add(new QuickRow { Name = f.Name, Path = f.Path, Folder = f });
            QuickList.ItemsSource = rows;
        }

        private void RefreshStats()
        {
            var org = App.Organizer;
            var text = "累计整理 " + org.TotalFiles + " 个文件";
            if (org.LastRunLocal.HasValue) text += " · 最近一次 " + Core.I18n.FormatDate(org.LastRunLocal.Value, "M月d日 HH:mm");
            else text += " · 还没有整理记录";
            StatsText.Text = text;
            UndoBtn.IsEnabled = org.LastUndoableBatch != null;
        }

        private void LoadChatSettings()
        {
            var c = App.Settings.Current;
            _chatBackend = string.IsNullOrEmpty(c.ChatBackend) ? "auto" : c.ChatBackend;
            ChatAutoRadio.IsChecked = _chatBackend == "auto";
            ChatSkillRadio.IsChecked = _chatBackend == "skill";
            ChatApiRadio.IsChecked = _chatBackend == "api";
            ApiBaseBox.Text = c.ApiBaseUrl;
            ApiModelBox.Text = c.ApiModel;
            ApiTokensBox.Text = c.ApiMaxTokens.ToString();
            SystemPromptBox.Text = c.ChatSystemPrompt;
            ApiKeyBox.Password = "";
            ApiStatusText.Text = string.IsNullOrEmpty(c.ApiKey)
                ? "尚未保存 API Key"
                : "已保存 API Key（留空则保持不变）；当前回复来源：" + (App.Chat == null ? _chatBackend : App.Chat.BackendLabel);
        }

        private void CommitFocusTexts()
        {
            if (_loading) return;
            var c = App.Settings.Current;
            bool changed = false;

            int v;
            if (int.TryParse((FocusMinutesBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(1, Math.Min(120, v));
                if (v != c.FocusMinutes) { c.FocusMinutes = v; changed = true; }
                FocusMinutesBox.Text = v.ToString();
            }
            else FocusMinutesBox.Text = c.FocusMinutes.ToString();

            if (int.TryParse((ShortBreakBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(1, Math.Min(30, v));
                if (v != c.ShortBreakMinutes) { c.ShortBreakMinutes = v; changed = true; }
                ShortBreakBox.Text = v.ToString();
            }
            else ShortBreakBox.Text = c.ShortBreakMinutes.ToString();

            if (int.TryParse((LongBreakBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(1, Math.Min(60, v));
                if (v != c.LongBreakMinutes) { c.LongBreakMinutes = v; changed = true; }
                LongBreakBox.Text = v.ToString();
            }
            else LongBreakBox.Text = c.LongBreakMinutes.ToString();

            if (int.TryParse((LongBreakEveryBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(2, Math.Min(8, v));
                if (v != c.LongBreakEvery) { c.LongBreakEvery = v; changed = true; }
                LongBreakEveryBox.Text = v.ToString();
            }
            else LongBreakEveryBox.Text = c.LongBreakEvery.ToString();

            if (changed) { App.Settings.Save(); Bus.RaiseSettingsChanged(); }
        }

        private void LoadChatSettingsFromStore() { if (_loading) return; }

        private void CommitTexts()
        {
            if (_loading) return;
            var c = App.Settings.Current;
            bool changed = false;

            var name = (NameBox.Text ?? "").Trim();
            if (name.Length == 0) name = "咕噜";
            if (name != c.PetName) { c.PetName = name; changed = true; }

            int snooze;
            if (int.TryParse((SnoozeBox.Text ?? "").Trim(), out snooze))
            {
                snooze = Math.Max(1, Math.Min(30, snooze));
                if (snooze != c.SnoozeMinutes) { c.SnoozeMinutes = snooze; changed = true; }
                SnoozeBox.Text = snooze.ToString();
            }
            else SnoozeBox.Text = c.SnoozeMinutes.ToString();

            int sed;
            if (int.TryParse((SedentaryBox.Text ?? "").Trim(), out sed))
            {
                sed = Math.Max(15, Math.Min(240, sed));
                if (sed != c.SedentaryMinutes) { c.SedentaryMinutes = sed; changed = true; }
                SedentaryBox.Text = sed.ToString();
            }
            else SedentaryBox.Text = c.SedentaryMinutes.ToString();

            var root = (TidyRootBox.Text ?? "").Trim();
            if (root != c.TidyRoot)
            {
                c.TidyRoot = root;
                changed = true;
            }

            var exts = new List<string>();
            foreach (var part in (ExcludeBox.Text ?? "").Split(new[] { ',', '，', ';', '；', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim();
                if (p.Length == 0) continue;
                if (!p.StartsWith(".")) p = "." + p;
                exts.Add(p.ToLowerInvariant());
            }
            if (!SameList(exts, c.ExcludeExtensions)) { c.ExcludeExtensions = exts; changed = true; }

            if (changed)
            {
                App.Settings.Save();
                Bus.RaiseSettingsChanged();
                if (App.Clipboard != null)
                {
                    if (c.ClipboardHistoryEnabled && !App.Clipboard.IsListening) App.Clipboard.Start();
                    else if (!c.ClipboardHistoryEnabled && App.Clipboard.IsListening) App.Clipboard.Stop();
                }
            }
        }

        private static bool SameList(List<string> a, List<string> b)
        {
            if (a == null || b == null) return false;
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private void Apply(Action<AppSettings> mutate)
        {
            if (_loading) return;
            App.Settings.Update(mutate, true, true);
            if (!string.IsNullOrEmpty(_section)) ApplyLiveEffects();
        }

        private void ApplyLiveEffects()
        {
            try
            {
                var c = App.Settings.Current;
                if (App.Pet != null)
                {
                    App.Pet.RefreshScale();
                    App.Pet.ApplyTopmost();
                    App.Pet.SetClickThrough(c.ClickThrough);
                }
                App.RefreshSedentary();
                App.RefreshSleepWake();
                Bus.RaisePetStateChanged();
            }
            catch (Exception ex) { Log.Warn("应用设置失败: " + ex.Message); }
        }

        // =====================================================================
        // 交互
        // =====================================================================
        private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = NavList.SelectedItem as ListBoxItem;
            if (item == null) return;
            _section = item.Tag as string;
            // 对话页的接口配置也随切页自动提交（其余分页都走 CommitTexts）
            try { if (ApiBaseBox != null) SaveApiConfig(); } catch { }
            CommitTexts();
            CommitFocusTexts();
            CommitHealthTexts();
            CommitExtraTexts();
            ApplyHotKeys(false);
            PanelGeneral.Visibility = _section == "general" ? Visibility.Visible : Visibility.Collapsed;
            PanelHotKeys.Visibility = _section == "hotkeys" ? Visibility.Visible : Visibility.Collapsed;
            PanelAlarm.Visibility = _section == "alarm" ? Visibility.Visible : Visibility.Collapsed;
            PanelHealth.Visibility = _section == "health" ? Visibility.Visible : Visibility.Collapsed;
            PanelFocus.Visibility = _section == "focus" ? Visibility.Visible : Visibility.Collapsed;
            PanelFiles.Visibility = _section == "files" ? Visibility.Visible : Visibility.Collapsed;
            PanelSkin.Visibility = _section == "skin" ? Visibility.Visible : Visibility.Collapsed;
            PanelChat.Visibility = _section == "chat" ? Visibility.Visible : Visibility.Collapsed;
            PanelExtra.Visibility = _section == "extra" ? Visibility.Visible : Visibility.Collapsed;
            PanelAbout.Visibility = _section == "about" ? Visibility.Visible : Visibility.Collapsed;
            if (_section == "files") RefreshStats();
            if (_section == "chat") LoadChatSettings();
            if (_section == "skin") RefreshSkinCards();
        }

        private void Size_Checked(object sender, RoutedEventArgs e)
        {
            var rb = sender as RadioButton;
            if (rb == null || _loading) return;
            double scale = 1.0;
            if (rb.Tag != null) double.TryParse(rb.Tag.ToString(), out scale);
            Apply(c => c.PetScale = scale);
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }

        private void Toggle(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            bool wasWorkMode = App.Settings.Current.WorkMode;
            bool wasAutoStart = App.Settings.Current.LaunchOnStartup;
            bool wasHardware = App.Settings.Current.HardwareRendering;
            bool autoStartClick = ReferenceEquals(sender, AutoStartChk);
            bool wantAutoStart = AutoStartChk.IsChecked == true;
            Apply(c =>
            {
                c.AlwaysOnTop = TopmostChk.IsChecked == true;
                c.ClickThrough = ClickThroughChk.IsChecked == true;
                c.ShowBubbles = BubbleChk.IsChecked == true;
                c.AutoHideFullscreen = FullscreenChk.IsChecked == true;
                c.HardwareRendering = HardwareChk.IsChecked == true;
                c.DropToGround = DropGroundChk.IsChecked == true;
                c.EdgeSnap = EdgeSnapChk.IsChecked == true;
                c.DoubleClickProfile = DoubleClickChk.IsChecked == true;
                c.HotKeysEnabled = HotKeyEnabledChk.IsChecked == true;
                c.WaterEnabled = WaterChk.IsChecked == true;
                c.EyeEnabled = EyeChk.IsChecked == true;
                c.DndEnabled = DndChk.IsChecked == true;
                bool clipWasOn = c.ClipboardHistoryEnabled;

                c.ToastEnabled = ToastChk.IsChecked == true;
                c.VoiceEnabled = VoiceChk.IsChecked == true;
                c.WhiteNoiseInFocus = WhiteNoiseChk.IsChecked == true;
                c.ClipboardHistoryEnabled = ClipboardChk.IsChecked == true;
                c.FestivalEnabled = FestivalChk.IsChecked == true;
                c.AutoStartNextPhase = AutoNextChk.IsChecked == true;
                c.FocusSound = FocusSoundChk.IsChecked == true;
                c.WorkMode = WorkModeChk.IsChecked == true;
                c.LaunchOnStartup = wantAutoStart;
                c.LocalStats = LocalStatsChk.IsChecked == true;
                c.AlarmSound = SoundChk.IsChecked == true;
                c.SleepWake = SleepWakeChk.IsChecked == true;
                c.MissedAlarmTips = MissedChk.IsChecked == true;
                c.SedentaryEnabled = SedentaryChk.IsChecked == true;
                c.PreviewBeforeOrganize = PreviewChk.IsChecked == true;
                c.AutoOrganizeIdle = AutoOrgChk.IsChecked == true;
            });
            if (autoStartClick || App.Settings.Current.LaunchOnStartup != wasAutoStart)
            {
                if (!App.Settings.SetAutoStart(wantAutoStart))
                {
                    string err = App.Settings.LastAutoStartError ?? "未知错误";
                    AutoStartChk.IsChecked = wasAutoStart;
                    App.Settings.Update(c => c.LaunchOnStartup = wasAutoStart);
                    ConfirmWindow.Ask("开机自启设置失败",
                        "无法修改 Windows 开机启动项，请检查安全软件是否拦截了启动项写入后重试。\n" + err,
                        "知道了");
                }
            }
            if (App.Settings.Current.ClickThrough) App.NotifyClickThroughOn();
            if (App.Settings.Current.HardwareRendering != wasHardware && App.Pet != null)
                App.Pet.Say("渲染模式改动会在下次启动生效。", 3600);
            if (App.Settings.Current.WorkMode != wasWorkMode)
                Bus.RaiseWorkModeChanged(App.Settings.Current.WorkMode);
        }

        // 为了减少 XAML 里的事件重复，把开关统一挂到这里
        private void HookToggles()
        {
            CheckBox[] boxes = { TopmostChk, ClickThroughChk, BubbleChk, FullscreenChk, HardwareChk, DropGroundChk,
                                 EdgeSnapChk, DoubleClickChk, HotKeyEnabledChk, WaterChk, EyeChk, DndChk,
                                 ToastChk, VoiceChk, WhiteNoiseChk, ClipboardChk, FestivalChk,
                                 AutoNextChk, FocusSoundChk, WorkModeChk,
                                 AutoStartChk, LocalStatsChk, SoundChk, SleepWakeChk, MissedChk,
                                 SedentaryChk, PreviewChk, AutoOrgChk };
            foreach (var b in boxes) b.Click += Toggle;
        }

        private void BrowseTidy_Click(object sender, RoutedEventArgs e)
        {
            var dir = WindowFxPicker();
            if (dir != null) { TidyRootBox.Text = dir; CommitTexts(); }
        }

        private string WindowFxPicker()
        {
            return Interop.WindowFx.PickFolder(this, "选择桌面整理的目标目录");
        }

        private void OpenTidy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dir = App.Settings.Current.EffectiveTidyRoot;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Warn("打开整理目录失败: " + ex.Message); }
        }

        // ---------------- 文件箱存放位置 ----------------
        private void BrowseStash_Click(object sender, RoutedEventArgs e)
        {
            var dir = Interop.WindowFx.PickFolder(this, "选择文件箱的存放目录");
            if (string.IsNullOrEmpty(dir)) return;
            ApplyStashDir(dir);
        }

        private void ResetStash_Click(object sender, RoutedEventArgs e)
        {
            ApplyStashDir("");
        }

        private void ApplyStashDir(string dir)
        {
            string msg;
            bool ok = App.ChangeStashDir(dir, out msg);
            StashDirBox.Text = AppPaths.StashDir;
            if (App.Pet != null) App.Pet.Say(ok ? ("文件箱换到新地方啦。" + (string.IsNullOrEmpty(msg) ? "" : msg)) : msg, 4000);
            if (!ok) Log.Warn("切换文件箱目录失败: " + msg);
        }

        private void OpenStash_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dir = AppPaths.StashDir;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Warn("打开文件箱目录失败: " + ex.Message); }
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            int n = App.Organizer.UndoLast();
            RefreshStats();
            if (n > 0) { if (App.Pet != null) App.Pet.Say("已经把 " + n + " 个文件放回去了", 3000); }
            else if (App.Pet != null) App.Pet.Say("没有可以撤销的整理了", 2600);
        }

        private void AddQuickFolder_Click(object sender, RoutedEventArgs e)
        {
            var dir = Interop.WindowFx.PickFolder(this, "选择要收藏的目录");
            if (dir == null) return;
            App.QuickFolders.Add(dir);
            RefreshQuick();
        }

        private void MoveQuickUp_Click(object sender, RoutedEventArgs e)
        {
            var row = (sender as Button)?.Tag as QuickRow;
            if (row == null) return;
            App.QuickFolders.Move(row.Folder, -1);
            RefreshQuick();
        }

        private void RemoveQuick_Click(object sender, RoutedEventArgs e)
        {
            var row = (sender as Button)?.Tag as QuickRow;
            if (row == null) return;
            App.QuickFolders.Remove(row.Folder);
            RefreshQuick();
        }

        private void Skin_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var id = btn == null ? null : btn.Tag as string;
            if (string.IsNullOrEmpty(id)) return;
            App.SwitchSkin(id);
            RefreshSkinCards();
        }

        private void OpenData_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.Root + "\"") { UseShellExecute = true }); }
            catch { }
        }

        private void OpenLog_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.LogDir + "\"") { UseShellExecute = true }); }
            catch { }
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmWindow.Ask("重置养成数据", "好感度、等级、饱食度会回到初始值，这个操作不能撤销。", "确定重置", true))
                return;
            App.PetState.ResetAll();
            if (App.Pet != null) App.Pet.Say("我们重新认识一下吧！", 3000);
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
            App.ShutdownApp();
        }

        // =====================================================================
        // 形象包
        // =====================================================================
        private void OpenWorkshop_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var w = new SkinWorkshopWindow { Owner = this };
                w.ShowDialog();
                RefreshSkinCards();
            }
            catch (Exception ex) { ConfirmWindow.Ask("打不开形象工坊", ex.Message, "知道了"); }
        }

        private void ImportSkin_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择形象包（zip）",
                Filter = "形象包 (*.zip)|*.zip|所有文件 (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog() != true) return;

            var res = SkinPacks.Import(dlg.FileName);
            if (!res.Ok)
            {
                ConfirmWindow.Ask("导入失败", res.Message ?? "未知错误", "知道了");
                return;
            }
            RefreshSkinCards();
            if (res.Skin != null) App.SwitchSkin(res.Skin.Id);
            if (App.Pet != null) App.Pet.Say("新形象装好啦！", 3200);
        }

        private void DeleteSkin_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var id = btn == null ? null : btn.Tag as string;
            if (string.IsNullOrEmpty(id)) return;
            var skin = SkinLibrary.Get(id);
            if (skin == null) return;
            if (!ConfirmWindow.Ask("删除形象包", "会把这个形象包的文件从本机删掉，养成数据不受影响。", "删除", true))
                return;

            string msg;
            if (!SkinPacks.Remove(skin, out msg))
            {
                ConfirmWindow.Ask("删除失败", msg, "知道了");
                return;
            }
            if (string.Equals(App.Settings.Current.SkinId, id, StringComparison.OrdinalIgnoreCase))
                App.SwitchSkin("cat");
            RefreshSkinCards();
        }

        private void OpenSkinDir_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!Directory.Exists(AppPaths.SkinsDir)) Directory.CreateDirectory(AppPaths.SkinsDir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.SkinsDir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Warn("打开形象包目录失败: " + ex.Message); }
        }

        // =====================================================================
        // 对话
        // =====================================================================
        private void ChatBackend_Checked(object sender, RoutedEventArgs e)
        {
            var rb = sender as RadioButton;
            if (rb == null || _loading) return;
            var tag = rb.Tag as string;
            if (string.IsNullOrEmpty(tag)) return;
            _chatBackend = tag;
            App.Settings.Update(c => c.ChatBackend = tag, false, true);
            ApiStatusText.Text = "回复来源已切换为：" + (App.Chat == null ? tag : App.Chat.BackendLabel);
        }

        private void SaveApi_Click(object sender, RoutedEventArgs e)
        {
            SaveApiConfig();
            ApiStatusText.Text = "已保存。当前回复来源：" + (App.Chat == null ? _chatBackend : App.Chat.BackendLabel);
            if (App.Pet != null) App.Pet.Say("对话配置已保存。", 2600);
        }

        private void SaveApiConfig()
        {
            var key = ApiKeyBox.Password;
            int tokens;
            if (!int.TryParse((ApiTokensBox.Text ?? "").Trim(), out tokens)) tokens = 160;
            tokens = Math.Max(32, Math.Min(512, tokens));
            ApiTokensBox.Text = tokens.ToString();

            App.Settings.Update(c =>
            {
                c.ApiBaseUrl = (ApiBaseBox.Text ?? "").Trim();
                c.ApiModel = (ApiModelBox.Text ?? "").Trim();
                c.ApiMaxTokens = tokens;
                c.ChatSystemPrompt = (SystemPromptBox.Text ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(key)) c.ApiKey = SecretStore.Protect(key);
                c.ChatBackend = _chatBackend;
            });
            ApiKeyBox.Password = "";
        }

        private async void TestApi_Click(object sender, RoutedEventArgs e)
        {
            SaveApiConfig();
            var c = App.Settings.Current;
            if (string.IsNullOrWhiteSpace(c.ApiBaseUrl) || string.IsNullOrWhiteSpace(c.ApiModel))
            {
                ApiStatusText.Text = "请先填写接口地址和模型名。";
                return;
            }
            if (string.IsNullOrEmpty(c.ApiKey))
            {
                ApiStatusText.Text = "还没有填写 API Key。";
                return;
            }

            TestApiButton.IsEnabled = false;
            ApiStatusText.Text = "正在连接 " + c.ApiModel + " …";
            try
            {
                var client = new OpenAiChatClient(c.ApiBaseUrl, SecretStore.Unprotect(c.ApiKey), c.ApiModel, c.ApiMaxTokens);
                var history = new List<ChatMessage> { new ChatMessage { Role = "user", Text = "用一个短句跟我打个招呼" } };
                string reply = await client.CompleteAsync(
                    string.IsNullOrWhiteSpace(c.ChatSystemPrompt) ? "你是一只桌面宠物，用一句中文短句回答，不超过 30 字。" : c.ChatSystemPrompt,
                    history, CancellationToken.None);
                if (reply.Length > 60) reply = reply.Substring(0, 60) + "…";
                ApiStatusText.Text = "连接成功：" + reply;
            }
            catch (Exception ex)
            {
                ApiStatusText.Text = "连接失败：" + ex.Message;
            }
            finally
            {
                TestApiButton.IsEnabled = true;
            }
        }

        private void ClearChat_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmWindow.Ask("清空对话记录", "本机保存的聊天记录会被全部删除，不能撤销。", "清空", true)) return;
            if (App.Chat != null) App.Chat.Clear();
            ApiStatusText.Text = "对话记录已清空。";
        }

        private void OpenPomodoro_Click(object sender, RoutedEventArgs e)
        {
            App.OpenPanel("pomodoro");
        }

        // =====================================================================
        // 快捷键
        // =====================================================================
        private string _hotKeyBefore;

        private void HotKeyBox_GotFocus(object sender, RoutedEventArgs e)
        {
            var box = sender as TextBox;
            if (box != null) _hotKeyBefore = box.Text;
        }

        private void HotKeyBox_LostFocus(object sender, RoutedEventArgs e)
        {
            ApplyHotKeys(true);
        }

        private void HotKeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var box = sender as TextBox;
            if (box == null) return;
            e.Handled = true;

            if (e.Key == Key.Escape)
            {
                box.Text = _hotKeyBefore ?? "";
                Keyboard.ClearFocus();
                return;
            }

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            // 只按修饰键时先不落值，等用户按主键
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin)
                return;

            var mods = Keyboard.Modifiers;
            var sb = new System.Text.StringBuilder();
            if ((mods & ModifierKeys.Control) != 0) sb.Append("Ctrl+");
            if ((mods & ModifierKeys.Alt) != 0) sb.Append("Alt+");
            if ((mods & ModifierKeys.Shift) != 0) sb.Append("Shift+");
            if ((mods & ModifierKeys.Windows) != 0) sb.Append("Win+");
            sb.Append(key.ToString());
            box.Text = sb.ToString();
        }

        private void ResetHotKeys_Click(object sender, RoutedEventArgs e)
        {
            HkCaptureBox.Text = "F1";
            HkPinBox.Text = "F3";
            HkSummonBox.Text = "Ctrl+Alt+G";
            HkPomodoroBox.Text = "Ctrl+Alt+T";
            HkTodoBox.Text = "Ctrl+Alt+J";
            ApplyHotKeys(true);
        }

        private void ReapplyHotKeys_Click(object sender, RoutedEventArgs e)
        {
            ApplyHotKeys(true);
            Interop.HotKeyManager.Apply(App.Settings.Current);
            HotKeyStatusText.Text = "当前状态：" + Interop.HotKeyManager.Describe();
        }

        /// <summary>扩展页的数字在离开该页时提交。</summary>
        private void CommitExtraTexts()
        {
            if (_loading) return;
            var c = App.Settings.Current;
            bool changed = false;
            int v;
            if (int.TryParse((VoiceRateBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(-5, Math.Min(5, v));
                if (v != c.VoiceRate) { c.VoiceRate = v; changed = true; }
                VoiceRateBox.Text = v.ToString();
            }
            else VoiceRateBox.Text = c.VoiceRate.ToString();

            if (int.TryParse((AutoOrgMinutesBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(5, Math.Min(240, v));
                AutoOrgMinutesBox.Text = v.ToString();
                if (v != c.AutoOrganizeIdleMinutes) { c.AutoOrganizeIdleMinutes = v; changed = true; }
            }
            else AutoOrgMinutesBox.Text = c.AutoOrganizeIdleMinutes.ToString();

            if (int.TryParse((AnimFpsBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(10, Math.Min(30, v));
                AnimFpsBox.Text = v.ToString();
                if (v != c.AnimFpsCap) { c.AnimFpsCap = v; changed = true; }
            }
            else AnimFpsBox.Text = c.AnimFpsCap.ToString();

            if (int.TryParse((WhiteNoiseVolumeBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(0, Math.Min(100, v));
                if (v != c.WhiteNoiseVolume) { c.WhiteNoiseVolume = v; changed = true; }
                WhiteNoiseVolumeBox.Text = v.ToString();
            }
            else WhiteNoiseVolumeBox.Text = c.WhiteNoiseVolume.ToString();

            if (changed) { App.Settings.Save(); Bus.RaiseSettingsChanged(); }
        }

        /// <summary>健康页的数字与时间在离开该页时提交。</summary>
        private void CommitHealthTexts()
        {
            if (_loading) return;
            var c = App.Settings.Current;
            bool changed = false;
            int v;
            if (int.TryParse((WaterMinutesBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(15, Math.Min(240, v));
                if (v != c.WaterMinutes) { c.WaterMinutes = v; changed = true; }
                WaterMinutesBox.Text = v.ToString();
            }
            else WaterMinutesBox.Text = c.WaterMinutes.ToString();

            if (int.TryParse((EyeMinutesBox.Text ?? "").Trim(), out v))
            {
                v = Math.Max(5, Math.Min(120, v));
                if (v != c.EyeMinutes) { c.EyeMinutes = v; changed = true; }
                EyeMinutesBox.Text = v.ToString();
            }
            else EyeMinutesBox.Text = c.EyeMinutes.ToString();

            TimeSpan t;
            if (AppSettings.TryParseTime(DndStartBox.Text, out t))
            {
                var text = t.ToString(@"hh\:mm");
                if (text != c.DndStartText) { c.DndStart = text; changed = true; }
                DndStartBox.Text = text;
            }
            else DndStartBox.Text = c.DndStartText;

            if (AppSettings.TryParseTime(DndEndBox.Text, out t))
            {
                var text = t.ToString(@"hh\:mm");
                if (text != c.DndEndText) { c.DndEnd = text; changed = true; }
                DndEndBox.Text = text;
            }
            else DndEndBox.Text = c.DndEndText;

            if (changed) { App.Settings.Save(); Bus.RaiseSettingsChanged(); }
        }

        /// <summary>把五个输入框里的键位写回设置并重新注册（save=false 时只更新状态文字）。</summary>
        private void ApplyHotKeys(bool save)
        {
            if (_loading) return;
            var c = App.Settings.Current;
            string cap = Interop.HotKeyManager.Normalize(HkCaptureBox.Text);
            string pin = Interop.HotKeyManager.Normalize(HkPinBox.Text);
            string summon = Interop.HotKeyManager.Normalize(HkSummonBox.Text);
            string pomo = Interop.HotKeyManager.Normalize(HkPomodoroBox.Text);
            string todo = Interop.HotKeyManager.Normalize(HkTodoBox.Text);

            bool changed = cap != c.HotKeyCapture || pin != c.HotKeyPin || summon != c.HotKeySummon ||
                           pomo != c.HotKeyPomodoro || todo != c.HotKeyTodo;

            HkCaptureBox.Text = cap;
            HkPinBox.Text = pin;
            HkSummonBox.Text = summon;
            HkPomodoroBox.Text = pomo;
            HkTodoBox.Text = todo;

            if (!save && !changed) return;

            c.HotKeyCapture = cap;
            c.HotKeyPin = pin;
            c.HotKeySummon = summon;
            c.HotKeyPomodoro = pomo;
            c.HotKeyTodo = todo;
            if (save && changed)
            {
                App.Settings.Save();
                Interop.HotKeyManager.Apply(c);
            }
            if (HotKeyStatusText != null) HotKeyStatusText.Text = "当前状态：" + Interop.HotKeyManager.Describe();
        }

        // =====================================================================
        // 数据目录与诊断
        // =====================================================================
        private void ChangeDataDir_Click(object sender, RoutedEventArgs e)
        {
            var dir = Interop.WindowFx.PickFolder(this, "选择新的数据目录（会复制现有数据）");
            if (string.IsNullOrEmpty(dir)) return;
            if (string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), AppPaths.Root.TrimEnd('\\'),
                              StringComparison.OrdinalIgnoreCase))
                return;

            string msg;
            if (!App.ChangeDataRoot(dir, out msg))
            {
                ConfirmWindow.Ask("切换失败", msg, "知道了");
                return;
            }
            DataPathText.Text = AppPaths.Root;
            ConfirmWindow.Ask("数据目录已切换", msg + "\n\n重启咕噜桌宠后完全生效。", "知道了");
        }

        private void ExportBackup_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出备份",
                Filter = "咕噜备份 (*.gpbak)|*.gpbak",
                FileName = "GuluPet-备份-" + DateTime.Now.ToString("yyyyMMdd") + ".gpbak"
            };
            if (dlg.ShowDialog() != true) return;

            var pwd = PromptWindow.Ask(this, "备份口令（可留空）",
                "填了口令就用它加密这个备份；换电脑导入时需要同一个口令。\n留空则导出未加密的备份。", true);
            if (pwd == null) return;   // 用户取消

            // 问一下要不要连文件箱里的文件一起备份（点取消 = 只备份清单，仍继续导出）
            bool includeStash = ConfirmWindow.Ask("包含文件箱里的文件？",
                "把文件箱里的实际文件也打进去，备份会变大一整份；\n只备份清单则换电脑后文件箱是空的，但设置与养成都在。\n\n点「包含文件」一起备份，点「取消」只备份清单。",
                "包含文件", false);

            var res = Data.BackupService.Export(dlg.FileName, pwd, includeStash);
            BackupHintText.Text = res.Message;
            if (res.Ok)
            {
                if (App.Pet != null) App.Pet.Say("备份好了，收好它。", 3200);
                try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + dlg.FileName + "\"") { UseShellExecute = true }); } catch { }
            }
            else ConfirmWindow.Ask("导出失败", res.Message, "知道了");
        }

        private void ImportBackup_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择备份文件",
                Filter = "咕噜备份 (*.gpbak;*.zip)|*.gpbak;*.zip|所有文件 (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog() != true) return;

            string pwd = "";
            if (Data.BackupService.IsEncryptedFile(dlg.FileName))
            {
                pwd = PromptWindow.Ask(this, "备份口令", "这个备份是加密的，请输入导出时设置的口令。", true);
                if (pwd == null) return;
            }

            if (!ConfirmWindow.Ask("导入备份",
                    "会用备份里的设置、养成、闹钟等覆盖当前数据（当前数据会先自动备份到 backups 目录）。\n\n继续吗？",
                    "导入", false))
                return;

            var res = Data.BackupService.Import(dlg.FileName, pwd);
            BackupHintText.Text = res.Message;
            if (res.Ok)
            {
                // 导入只写了文件，内存里还是旧的一份。若此时退出，Cleanup 会把旧数据再写回去，
                // 等于导入白做。所以这里直接重启，让新数据从磁盘重新加载。
                bool restart = ConfirmWindow.Ask("导入完成",
                    res.Message + "\n\n需要重启咕噜桌宠才能完全生效，现在重启吗？", "现在重启", false);
                if (restart)
                {
                    App.RestartApp();
                    return;
                }
                ConfirmWindow.Ask("稍后重启", "那请手动退出并重新启动，否则本次导入会在退出时被旧数据覆盖。", "知道了");
            }
            else ConfirmWindow.Ask("导入失败", res.Message, "知道了");
        }

        private void ExportDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            var path = Diagnostics.Export();
            if (string.IsNullOrEmpty(path))
            {
                ConfirmWindow.Ask("导出失败", "请查看日志；也可能是数据目录不可写。", "知道了");
                return;
            }
            try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); }
            catch { }
            ConfirmWindow.Ask("诊断包已导出", "已打开文件所在位置：\n" + path +
                "\n\n里面只有日志、版本、配置（API Key 已打码），不含聊天记录与文件内容。", "知道了");
        }

        private void ImportIcs_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择日历文件",
                Filter = "日历文件 (*.ics)|*.ics|所有文件 (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                var events = Calendar.IcsImporter.ParseFile(dlg.FileName);
                int skipped;
                var alarms = Calendar.IcsImporter.ToAlarms(events, out skipped);
                if (alarms.Count == 0)
                {
                    ConfirmWindow.Ask("没有可导入的日程",
                        "解析到 " + events.Count + " 条日程，但没有可用的提醒（全天事件或时间已过）。", "知道了");
                    return;
                }
                if (!ConfirmWindow.Ask("导入日历",
                        "解析到 " + events.Count + " 条日程，可导入 " + alarms.Count + " 个提醒" +
                        (skipped > 0 ? "，跳过 " + skipped + " 条（全天 / 已过期）" : "") + "。\n\n导入后会出现在闹钟列表里，可随时修改或删除。",
                        "导入", false))
                    return;

                foreach (var a in alarms) App.Alarms.Add(a);
                App.Alarms.Save();
                ConfirmWindow.Ask("导入完成", "已添加 " + alarms.Count + " 个提醒。", "知道了");
                Log.Info("日历导入: " + dlg.FileName + " → " + alarms.Count + " 个提醒");
            }
            catch (Exception ex)
            {
                Log.Warn("导入日历失败: " + ex.Message);
                ConfirmWindow.Ask("导入失败", ex.Message, "知道了");
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HookToggles();
        }
    }
}
