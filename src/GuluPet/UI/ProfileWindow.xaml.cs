using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using GuluPet.Core;

namespace GuluPet.UI
{
    public partial class ProfileWindow : Window
    {
        public ProfileWindow()
        {
            InitializeComponent();
            Chrome.SetupFloating(this);
            Loaded += (s, e) => { Chrome.PlaceNearPet(this); Refresh(); };
            SizeChanged += (s, e) => UpdateBars();
        }

        private void Refresh()
        {
            var st = App.PetState.Current;
            var cfg = App.Settings.Current;
            NameText.Text = cfg.PetName;
            LevelText.Text = "Lv." + st.Level;
            DaysText.Text = "共同生活 " + st.SharedDays + " 天";
            MoodText.Text = "心情：" + EmotionText(st.Emotion) + "　·　" + SkinName(cfg.SkinId);
            TouchText.Text = st.TotalTouches.ToString();
            FeedText.Text = st.TotalFeeds.ToString();
            OrganizeText.Text = st.TotalFilesOrganized.ToString();
            SatietyValue.Text = ((int)st.Satiety).ToString();
            MoodValue.Text = ((int)st.Mood).ToString();
            SinceText.Text = "相遇于 " + Core.I18n.FormatDate(st.FirstMetUtc.ToLocalTime(), "yyyy年M月d日") +
                             "　·　好感度累计 " + (int)st.Affection;
            var face = Chrome.FaceImage(94);
            if (face != null) FaceImage.Source = face;
            UpdateBars();
        
            Core.I18n.Refresh(this);
        }

        private void UpdateBars()
        {
            var st = App.PetState.Current;
            AffectionText.Text = (int)st.AffectionIntoLevel + " / 50" + (st.Level >= 20 ? "（满级）" : "");
            SetBar(AffectionBar, st.LevelProgress);
            SetBar(SatietyBar, st.Satiety / 100.0);
            SetBar(MoodBar, st.Mood / 100.0);
        }

        private static void SetBar(FrameworkElement bar, double ratio)
        {
            if (bar == null) return;
            var parent = bar.Parent as FrameworkElement;
            if (parent == null) return;
            if (ratio < 0) ratio = 0;
            if (ratio > 1) ratio = 1;
            bar.Width = Math.Max(0, parent.ActualWidth * ratio);
        }

        private static string EmotionText(Emotion e)
        {
            if (e == Emotion.Happy) return "开心";
            if (e == Emotion.Sad) return "有点低落";
            return "平静";
        }

        private static string SkinName(string id)
        {
            var s = Pet.SkinLibrary.Get(id);
            return s == null ? id : s.Name;
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }

        private void OpenData_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.Root + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { Log.Warn("打开数据目录失败: " + ex.Message); }
        }
    }
}
