using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GuluPet.Core;
using GuluPet.Pet;

namespace GuluPet.UI
{
    /// <summary>形象工坊：扫文件夹 → 自动归类 → 预览 → 导出 zip / 直接导入试用。</summary>
    public partial class SkinWorkshopWindow : Window
    {
        /// <summary>命令行 --workshop &lt;目录&gt; 打开时预填的文件夹。</summary>
        public static string PendingFolder;

        private PackDraft _draft;
        private string _folder;
        private readonly DispatcherTimer _preview = new DispatcherTimer();
        private List<BitmapSource> _frames = new List<BitmapSource>();
        private int _frameIndex;

        public SkinWorkshopWindow()
        {
            InitializeComponent();
            Chrome.SetupFloating(this);
            Loaded += (s, e) =>
            {
                Chrome.PlaceNearPet(this);
                if (!string.IsNullOrEmpty(PendingFolder) && Directory.Exists(PendingFolder))
                {
                    var f = PendingFolder;
                    PendingFolder = null;
                    LoadFolder(f);
                }
            };

            _preview.Tick += (s, e) =>
            {
                if (_frames.Count == 0) return;
                _frameIndex = (_frameIndex + 1) % _frames.Count;
                PreviewImage.Source = _frames[_frameIndex];
            };

            // Alt+F4 / Esc 直接关掉窗口时不走 Close_Click，这里必须停掉预览定时器，
            // 否则每开一次工坊就漏一个定时器 + 一组位图（闭包还强引用着窗口，收不回来）。
            Closed += (s, e) =>
            {
                _preview.Stop();
                _frames.Clear();
                PreviewImage.Source = null;
            };
        }

        private void PickFolder_Click(object sender, RoutedEventArgs e)
        {
            // 用文件夹选择对话框（WPF 原生没有，借 OpenFileDialog 的 hack 太丑，这里用 SaveFileDialog 的目录技巧不可行）
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择图片所在的文件夹（随便选里面一张 PNG 即可）",
                Filter = "图片 (*.png)|*.png",
                CheckFileExists = false,
                ValidateNames = false,
                FileName = "选择此文件夹"
            };
            if (dlg.ShowDialog() != true) return;
            var folder = Path.GetDirectoryName(dlg.FileName);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                HintText.Text = "没选到有效的文件夹。";
                return;
            }
            LoadFolder(folder);
        }

        private void LoadFolder(string folder)
        {
            _folder = folder;
            _draft = SkinPackBuilder.Scan(folder);
            FolderText.Text = folder;

            StateList.Items.Clear();
            foreach (var st in SkinPackBuilder.StandardStates)
            {
                List<string> frames;
                if (!_draft.States.TryGetValue(st, out frames) || frames.Count == 0) continue;
                StateList.Items.Add(new StateRow { Name = st, Frames = frames.Count, Frames2 = frames });
            }
            foreach (var kv in _draft.States)
            {
                if (Array.IndexOf(SkinPackBuilder.StandardStates, kv.Key) >= 0) continue;
                StateList.Items.Add(new StateRow { Name = kv.Key, Frames = kv.Value.Count, Frames2 = kv.Value });
            }

            SummaryText.Text = _draft.States.Count == 0
                ? "没找到可用的帧（文件名要以 idle_ 这类前缀开头）"
                : (_draft.States.Count + " 个状态 · " + _draft.FrameCount + " 帧" +
                   (_draft.Ignored.Count > 0 ? " · 忽略 " + _draft.Ignored.Count + " 个" : ""));

            if (_draft.States.Count > 0 && StateList.Items.Count > 0) StateList.SelectedIndex = 0;
            else { _preview.Stop(); PreviewImage.Source = null; _frames.Clear(); }

            IdBox.Text = _draft.Id;
            NameBox.Text = _draft.Name;
            DescBox.Text = _draft.Description;
            HintText.Text = _draft.States.Count > 0
                ? "共 " + _draft.FrameCount + " 帧，画布按最大边长 " + _draft.Canvas + "px 计算。可以导出 zip 自己留着，也可以直接导入试用。"
                : "这个文件夹里没有符合命名规则的图片，看看下面的说明。";
        
            Core.I18n.Refresh(this);
        }

        public class StateRow
        {
            public string Name { get; set; }
            public int Frames { get; set; }
            public List<string> Frames2 { get; set; }
            public override string ToString() { return Name + "  ·  " + Frames + " 帧"; }
        }

        private void State_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var row = StateList.SelectedItem as StateRow;
            _preview.Stop();
            _frames.Clear();
            _frameIndex = 0;
            PreviewImage.Source = null;

            if (row == null || row.Frames2 == null || row.Frames2.Count == 0)
            {
                PreviewHint.Visibility = Visibility.Visible;
                return;
            }

            foreach (var f in row.Frames2)
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bmp.UriSource = new Uri(f, UriKind.Absolute);
                    bmp.EndInit();
                    bmp.Freeze();
                    _frames.Add(bmp);
                }
                catch { }
            }

            if (_frames.Count == 0) return;
            PreviewHint.Visibility = Visibility.Collapsed;
            PreviewImage.Source = _frames[0];
            PreviewStateText.Text = row.Name + " · " + _frames.Count + " 帧";

            int fps;
            if (!SkinPackBuilder.DefaultFps.TryGetValue(row.Name, out fps)) fps = 10;
            _preview.Interval = TimeSpan.FromMilliseconds(Math.Max(40, 1000.0 / Math.Max(1, fps)));
            _preview.Start();
        }

        private void ApplyMetadata()
        {
            if (_draft == null) return;
            var name = (NameBox.Text ?? "").Trim();
            if (name.Length > 0) _draft.Name = name;
            var id = (IdBox.Text ?? "").Trim().ToLowerInvariant();
            if (id.Length > 0) _draft.Id = id;
            var desc = (DescBox.Text ?? "").Trim();
            if (desc.Length > 0) _draft.Description = desc;
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            if (_draft == null || _draft.States.Count == 0) { HintText.Text = "还没有可打包的帧。"; return; }
            ApplyMetadata();

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出形象包",
                Filter = "形象包 (*.zip)|*.zip",
                FileName = _draft.Id + ".zip"
            };
            if (dlg.ShowDialog() != true) return;

            var err = SkinPackBuilder.BuildZip(_draft, dlg.FileName);
            if (err != null)
            {
                HintText.Text = "打包失败：" + err;
                ConfirmWindow.Ask("打包失败", err, "知道了");
                return;
            }

            var check = SkinPacks.Validate(dlg.FileName);
            HintText.Text = check.Message;
            if (check.Ok)
            {
                ConfirmWindow.Ask("导出成功", check.Message + "\n\n文件：" + dlg.FileName, "知道了");
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe",
                    "/select,\"" + dlg.FileName + "\"") { UseShellExecute = true }); } catch { }
            }
            else ConfirmWindow.Ask("导出后校验没通过", check.Message, "知道了");
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            if (_draft == null || _draft.States.Count == 0) { HintText.Text = "还没有可打包的帧。"; return; }
            ApplyMetadata();

            var tmp = Path.Combine(Path.GetTempPath(), "gulu-workshop-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                var err = SkinPackBuilder.BuildZip(_draft, tmp);
                if (err != null) { ConfirmWindow.Ask("打包失败", err, "知道了"); return; }

                var res = SkinPacks.Import(tmp);
                if (!res.Ok)
                {
                    ConfirmWindow.Ask("导入失败", res.Message, "知道了");
                    return;
                }

                App.Settings.Update(c => { c.SkinId = res.Skin.Id; c.EquippedAccessory = ""; });
                if (App.Pet != null) App.Pet.ApplySkin(res.Skin.Id);
                Log.Info("形象工坊导入并切换: " + res.Skin.Id);
                HintText.Text = "已导入并切换到「" + res.Skin.Name + "」。";
                Close();
            }
            catch (Exception ex)
            {
                ConfirmWindow.Ask("导入失败", ex.Message, "知道了");
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            _preview.Stop();
            Close();
        }
    }
}
