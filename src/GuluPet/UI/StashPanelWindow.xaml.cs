using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GuluPet.Core;

namespace GuluPet.UI
{
    public partial class StashPanelWindow : Window
    {
        public class StashRow
        {
            public StashEntry Entry { get; set; }
            public string Name { get; set; }
            public string Extension { get; set; }
            public string SizeText { get; set; }
            public string AgeText { get; set; }
            public Brush AgeBrush { get; set; }
            public Brush IconBg { get; set; }
            public Brush IconFg { get; set; }
            public Brush RowBackground { get; set; }
        }

        public StashPanelWindow()
        {
            InitializeComponent();
            Chrome.SetupFloating(this);
            Loaded += (s, e) => { Chrome.PlaceNearPet(this); RefreshList(); };
            Bus.StashChanged += OnStashChanged;
            Closed += (s, e) => { Bus.StashChanged -= OnStashChanged; };
        }

        private void OnStashChanged()
        {
            Dispatcher.BeginInvoke(new Action(RefreshList));
        }

        private void RefreshList()
        {
            var rows = new List<StashRow>();
            foreach (var e in App.Stash.Entries)
            {
                var ext = (Path.GetExtension(e.DisplayName) ?? "").TrimStart('.').ToUpperInvariant();
                if (ext.Length > 4) ext = ext.Substring(0, 4);
                if (ext.Length == 0) ext = "文件";
                rows.Add(new StashRow
                {
                    Entry = e,
                    Name = e.DisplayName,
                    Extension = ext,
                    SizeText = e.SizeText,
                    AgeText = e.AgeDays == 0 ? "今天存入" : e.AgeDays + " 天前",
                    AgeBrush = e.IsExpired ? (Brush)FindResource("Warn") : (Brush)FindResource("TextFaint"),
                    IconBg = e.IsExpired ? (Brush)FindResource("WarnSoft") : (Brush)FindResource("AccentSoft"),
                    IconFg = e.IsExpired ? (Brush)FindResource("Warn") : (Brush)FindResource("AccentDark"),
                    RowBackground = e.IsExpired ? (Brush)FindResource("WarnSoft") : (Brush)FindResource("BgSoft")
                });
            }
            StashList.ItemsSource = rows;
            EmptyPanel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StashList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

            long total = 0;
            int expired = 0;
            foreach (var e in App.Stash.Entries) { total += e.SizeBytes; if (e.IsExpired) expired++; }
            SubText.Text = rows.Count == 0
                ? "把文件拖到宠物身上，就会先收在这里"
                : "共 " + rows.Count + " 项 · " + Interop.WindowFx.HumanSize(total) +
                  (expired > 0 ? " · " + expired + " 项超过 7 天" : "");
            HintText.Text = expired > 0
                ? "有 " + expired + " 项超过 7 天了，建议取回或删除。"
                : "保存 7 天以上会高亮提醒，文件始终保存在你自己的电脑上。";
        
            Core.I18n.Refresh(this);
        }

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            var entry = (sender as Button)?.Tag as StashEntry;
            if (entry == null) return;
            try
            {
                var path = App.Stash.PathOf(entry);
                if (string.IsNullOrEmpty(path) || (!File.Exists(path) && !Directory.Exists(path))) return;
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Warn("打开暂存文件失败: " + ex.Message); }
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            var entry = (sender as Button)?.Tag as StashEntry;
            if (entry == null) return;
            string msg;
            App.Stash.Restore(entry, out msg);
            if (App.Pet != null && !string.IsNullOrEmpty(msg)) App.Pet.Say(msg, 2600);
            RefreshList();
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var entry = (sender as Button)?.Tag as StashEntry;
            if (entry == null) return;
            App.Stash.Delete(entry);
            RefreshList();
        }

        private void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            if (App.Stash.Count == 0) return;
            if (!ConfirmWindow.Ask("清空文件箱", "文件箱里的 " + App.Stash.Count + " 项会被移到回收站，不会永久删除。", "清空", true))
                return;
            App.Stash.ClearAll();
            RefreshList();
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.StashDir + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { Log.Warn("打开暂存目录失败: " + ex.Message); }
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }
    }
}
