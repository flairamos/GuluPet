using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GuluPet.Core;
using GuluPet.Pet;

namespace GuluPet.UI
{
    public partial class OnboardingWindow : Window
    {
        private int _step = 1;
        private string _skinId;

        public class Card
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public ImageSource Preview { get; set; }
            public Visibility SelectedVisibility { get; set; }
        }

        public OnboardingWindow()
        {
            InitializeComponent();
            Chrome.SetupFloating(this);
            Topmost = true;
            _skinId = App.Settings.Current.SkinId;
            NameBox.Text = App.Settings.Current.PetName;
            WorkModeChk.IsChecked = false;
            LoadCards();
            TryItButtonVisibility();
            Loaded += (s, e) => Chrome.CenterOnPrimary(this);
        }

        private void LoadCards()
        {
            var list = new List<Card>();
            foreach (var s in SkinLibrary.All())
            {
                ImageSource preview = null;
                var idle = s.GetState("idle");
                if (idle != null && idle.Frames != null && idle.Frames.Length > 0)
                    preview = SpriteCache.Get(s, idle.Frames[0]);
                list.Add(new Card
                {
                    Id = s.Id,
                    Name = s.Name,
                    Preview = preview,
                    SelectedVisibility = s.Id == _skinId ? Visibility.Visible : Visibility.Collapsed
                });
            }
            SkinList.ItemsSource = list;
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            var skin = SkinLibrary.Get(_skinId);
            if (skin == null) return;
            var idle = skin.GetState("idle");
            if (idle != null && idle.Frames != null && idle.Frames.Length > 0)
                BigPreview.Source = SpriteCache.Get(skin, idle.Frames[0]);
        }

        private void TryItButtonVisibility() { }

        private void Skin_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var id = btn == null ? null : btn.Tag as string;
            if (string.IsNullOrEmpty(id)) return;
            _skinId = id;
            LoadCards();
            UpdatePreview();
            var skin = SkinLibrary.Get(id);
            if (skin != null) App.SwitchSkin(id);
        }

        private void ShowStep(int step)
        {
            _step = step;
            Step1.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
            Step2.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
            Step3.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
            Dot1.Fill = (Brush)FindResource(step == 1 ? "Accent" : "LineStrong");
            Dot2.Fill = (Brush)FindResource(step == 2 ? "Accent" : "LineStrong");
            Dot3.Fill = (Brush)FindResource(step == 3 ? "Accent" : "LineStrong");
            BackButton.Visibility = step > 1 ? Visibility.Visible : Visibility.Collapsed;
            NextButton.Content = step == 3 ? "完成，开始" : "下一步";
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_step == 1) { CommitName(); ShowStep(2); return; }
            if (_step == 2)
            {
                CommitWorkMode();
                ShowStep(3);
                return;
            }
            Finish();
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (_step > 1) ShowStep(_step - 1);
        }

        private void Skip_Click(object sender, RoutedEventArgs e) { Finish(); }

        private void TryIt_Click(object sender, RoutedEventArgs e)
        {
            if (App.Pet != null && App.Pet.IsVisible)
            {
                App.Pet.PlayState("happy", true);
                App.Pet.Say("嘿嘿，第一次见面就摸头吗？", 3200);
            }
        }

        private void CommitName()
        {
            var name = (NameBox.Text ?? "").Trim();
            if (name.Length == 0) name = "咕噜";
            App.Settings.Update(c => { c.PetName = name; c.SkinId = _skinId; });
        }

        private void CommitWorkMode()
        {
            if (WorkModeChk.IsChecked == true)
            {
                App.Settings.Update(c => c.WorkMode = true);
                Bus.RaiseWorkModeChanged(true);
            }
        }

        private void Finish()
        {
            CommitName();
            CommitWorkMode();
            App.Settings.Update(c => c.FirstRunDone = true);
            Close();
            if (App.Pet != null && App.Settings.Current.ShowBubbles)
                App.Pet.Say(App.Quotes.Greeting(App.Settings.Current.PetName), 4200);
        }
    }
}
