using System;
using System.Windows;
using System.Windows.Media;
using GuluPet.Core;

namespace GuluPet.UI
{
    public partial class ReminderWindow : Window
    {
        private readonly Alarm _alarm;

        public event Action Acknowledged;
        public event Action Snoozed;

        public ReminderWindow(Alarm alarm, int snoozeMinutes)
        {
            InitializeComponent();
            _alarm = alarm;

            Chrome.SetupFloating(this);
            Loaded += (s, e) => Chrome.PlaceNearPet(this);

            LabelText.Text = string.IsNullOrWhiteSpace(alarm.Label) ? "闹钟" : alarm.Label;

            string timeText = alarm.Kind == AlarmKind.Once
                ? Core.I18n.FormatDate(alarm.OnceAtLocal, "M月d日 HH:mm")
                : alarm.Hour.ToString("00") + ":" + alarm.Minute.ToString("00");
            if (alarm.SnoozeCount > 0) timeText += " · 第 " + (alarm.SnoozeCount + 1) + " 次提醒";
            TimeText.Text = timeText;

            var name = App.Settings.Current.PetName;
            BodyText.Text = "到点啦！" + name + "在这里等你，处理完记得点一下「知道了」。";

            SnoozeButton.Content = "贪睡 " + snoozeMinutes + " 分钟";
            SnoozeButton.Click += (s, e) =>
            {
                _decided = true;
                var h = Snoozed;
                if (h != null) h();
                Close();
            };
            AckButton.Click += (s, e) =>
            {
                _decided = true;
                var h = Acknowledged;
                if (h != null) h();
                Close();
            };

            var face = Chrome.FaceImage(46);
            if (face != null) FaceImage.Source = face;
        }

        private bool _decided;

        public Alarm Alarm { get { return _alarm; } }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            // 用 Esc / Alt+F4 关掉卡片时，按"知道了"处理，避免闹钟状态悬空
            if (!_decided)
            {
                _decided = true;
                var h = Acknowledged;
                if (h != null) h();
            }
        }
    }
}
