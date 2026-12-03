using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GuluPet.Core;

namespace GuluPet.UI
{
    public partial class AlarmPanelWindow : Window
    {
        private readonly List<CheckBox> _dayBoxes = new List<CheckBox>();
        private Alarm _editing;

        public class AlarmRow
        {
            public Alarm Alarm { get; set; }
            public string Title { get; set; }
            public string Schedule { get; set; }
            public Visibility EnabledVisibility { get; set; }
            public Brush ToggleBrush { get; set; }
        }

        public AlarmPanelWindow()
        {
            InitializeComponent();
            Chrome.SetupFloating(this);

            for (int i = 0; i < 7; i++)
            {
                var cb = new CheckBox();
                cb.Style = (Style)FindResource("ChipCheck");
                cb.Content = "一二三四五六日".Substring(i, 1);
                cb.Tag = i + 1;
                cb.Margin = new Thickness(0, 0, 5, 5);
                DayPanel.Children.Add(cb);
                _dayBoxes.Add(cb);
            }

            WeeklyRadio.Checked += (s, e) => { WeeklySection.Visibility = Visibility.Visible; OnceSection.Visibility = Visibility.Collapsed; };
            OnceRadio.Checked += (s, e) => { WeeklySection.Visibility = Visibility.Collapsed; OnceSection.Visibility = Visibility.Visible; };

            Loaded += (s, e) => { Chrome.PlaceNearPet(this); RefreshList(); ResetEditor(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            App.Alarms.Triggered += OnAlarmTriggered;
            Closed += (s, e) => { App.Alarms.Triggered -= OnAlarmTriggered; AckPendingMissed(); };
        }

        private void OnAlarmTriggered(Alarm a) { RefreshList(); }

        // ------------------------------------------------------------------
        // 列表
        // ------------------------------------------------------------------
        private void RefreshList()
        {
            var rows = new List<AlarmRow>();
            // 运行期/启动期错过的闹钟置顶显示，关闭面板时标记为已读
            var missed = App.Alarms.PendingMissed;
            foreach (var a in missed)
            {
                rows.Add(new AlarmRow
                {
                    Alarm = a,
                    Title = (string.IsNullOrWhiteSpace(a.Label) ? "闹钟" : a.Label) + "（已错过）",
                    Schedule = a.DescribeSchedule(),
                    EnabledVisibility = Visibility.Collapsed,
                    ToggleBrush = (Brush)FindResource("TextFaint")
                });
            }
            foreach (var a in App.Alarms.Alarms)
            {
                if (missed.Any(m => m.Id == a.Id)) continue;
                rows.Add(new AlarmRow
                {
                    Alarm = a,
                    Title = string.IsNullOrWhiteSpace(a.Label) ? "闹钟" : a.Label,
                    Schedule = a.DescribeSchedule(),
                    EnabledVisibility = a.Enabled ? Visibility.Visible : Visibility.Collapsed,
                    ToggleBrush = a.Enabled ? (Brush)FindResource("Mint") : (Brush)FindResource("TextFaint")
                });
            }
            AlarmList.ItemsSource = rows;
            EmptyHint.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var next = App.Alarms.NextUpcoming();
            NextText.Text = next.HasValue ? Core.I18n.FormatDate(next.Value, "M月d日 HH:mm") : "暂无开启的闹钟";
            SubText.Text = App.Alarms.EnabledCount + " 个闹钟已开启 · 声音" +
                           (App.Settings.Current.AlarmSound ? "已开启" : "默认关闭") +
                           (missed.Count > 0 ? " · " + missed.Count + " 个已错过" : "");
            SoundHint.Text = App.Settings.Current.SleepWake
                ? "睡眠唤醒已开启：电脑睡眠时也会尝试按时提醒（需系统允许唤醒定时器）。"
                : "提醒声音默认关闭，可在「设置 · 提醒」中开启；睡眠唤醒同样在设置中开启。";
        
            Core.I18n.Refresh(this);
        }

        private void AckPendingMissed()
        {
            bool any = false;
            foreach (var a in App.Alarms.PendingMissed) { App.Alarms.AckMissed(a, true); any = true; }
            if (any) App.Alarms.ClearPendingMissed();
        }

        private void AlarmList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var row = AlarmList.SelectedItem as AlarmRow;
            if (row == null) return;
            LoadEditor(row.Alarm);
        }

        private void ToggleAlarm_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var a = btn == null ? null : btn.Tag as Alarm;
            if (a == null) return;
            App.Alarms.Toggle(a);
            RefreshList();
        }

        private void DeleteAlarm_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            var a = btn == null ? null : btn.Tag as Alarm;
            if (a == null) return;
            App.Alarms.Delete(a);
            if (_editing != null && _editing.Id == a.Id) ResetEditor();
            RefreshList();
            App.RefreshSleepWake();
        }

        // ------------------------------------------------------------------
        // 编辑
        // ------------------------------------------------------------------
        private void ResetEditor()
        {
            _editing = null;
            EditorTitle.Text = "新建闹钟";
            LabelBox.Text = Core.I18n.Translate("提醒");
            OnceRadio.IsChecked = true;
            var now = DateTime.Now.AddMinutes(30);
            DateBox.Text = now.ToString("yyyy-MM-dd");
            HourBox.Text = now.Hour.ToString("00");
            MinuteBox.Text = now.Minute.ToString("00");
            foreach (var cb in _dayBoxes) cb.IsChecked = false;
            int dow = ((int)DateTime.Now.DayOfWeek + 6) % 7 + 1;
            foreach (var cb in _dayBoxes) if ((int)cb.Tag == dow) cb.IsChecked = true;
            SaveButton.Content = "保存闹钟";
            CancelEditButton.Visibility = Visibility.Collapsed;
            ErrorText.Visibility = Visibility.Collapsed;
            AlarmList.SelectedItem = null;
        }

        private void LoadEditor(Alarm a)
        {
            _editing = a;
            EditorTitle.Text = "编辑闹钟";
            LabelBox.Text = a.Label;
            if (a.Kind == AlarmKind.Once)
            {
                OnceRadio.IsChecked = true;
                DateBox.Text = a.OnceAtLocal.ToString("yyyy-MM-dd");
                HourBox.Text = a.OnceAtLocal.Hour.ToString("00");
                MinuteBox.Text = a.OnceAtLocal.Minute.ToString("00");
            }
            else
            {
                WeeklyRadio.IsChecked = true;
                HourBox.Text = a.Hour.ToString("00");
                MinuteBox.Text = a.Minute.ToString("00");
                foreach (var cb in _dayBoxes) cb.IsChecked = a.Days.Contains((int)cb.Tag);
            }
            SaveButton.Content = "保存修改";
            CancelEditButton.Visibility = Visibility.Visible;
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e) { ResetEditor(); }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.Visibility = Visibility.Collapsed;
            string label = (LabelBox.Text ?? "").Trim();
            if (label.Length == 0) label = "提醒";

            int hour, minute;
            if (!int.TryParse(HourBox.Text, out hour) || hour < 0 || hour > 23)
            { ShowError("时间格式不正确，小时应为 0-23。"); return; }
            if (!int.TryParse(MinuteBox.Text, out minute) || minute < 0 || minute > 59)
            { ShowError("时间格式不正确，分钟应为 0-59。"); return; }

            Alarm alarm = _editing ?? new Alarm();
            alarm.Label = label;

            if (OnceRadio.IsChecked == true)
            {
                DateTime date;
                if (!DateTime.TryParseExact((DateBox.Text ?? "").Trim(), new[] { "yyyy-MM-dd", "yyyy/MM/dd", "M月d日" },
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                {
                    if (!DateTime.TryParse((DateBox.Text ?? "").Trim(), out date))
                    { ShowError("日期格式不正确，示例：2026-12-05。"); return; }
                }
                var fireAt = date.Date.AddHours(hour).AddMinutes(minute);
                if (fireAt <= DateTime.Now)
                { ShowError("这个时间已经过去了，请选择一个未来的时间。"); return; }
                alarm.Kind = AlarmKind.Once;
                alarm.OnceAtLocal = fireAt;
            }
            else
            {
                var days = new List<int>();
                foreach (var cb in _dayBoxes) if (cb.IsChecked == true) days.Add((int)cb.Tag);
                if (days.Count == 0) { ShowError("至少选择一天。"); return; }
                days.Sort();
                alarm.Kind = AlarmKind.Weekly;
                alarm.Days = days;
                alarm.Hour = hour;
                alarm.Minute = minute;
            }

            alarm.Enabled = true;
            alarm.SnoozeUntilLocal = null;
            alarm.SnoozeCount = 0;
            if (_editing == null) App.Alarms.Add(alarm);
            else App.Alarms.MarkChanged();

            ResetEditor();
            RefreshList();
            App.RefreshSleepWake();
            if (App.Pet != null && App.Settings.Current.ShowBubbles)
                App.Pet.Say("闹钟已设好：" + alarm.DescribeSchedule(), 3000);
        }

        private void ShowError(string msg)
        {
            ErrorText.Text = msg;
            ErrorText.Visibility = Visibility.Visible;
        }

        // ------------------------------------------------------------------
        private void Kind_Changed(object sender, RoutedEventArgs e) { }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }
    }
}
