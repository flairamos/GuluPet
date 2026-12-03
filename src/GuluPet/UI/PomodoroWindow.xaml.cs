using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using GuluPet.Core;
using GuluPet.Focus;

namespace GuluPet.UI
{
    /// <summary>番茄钟面板：圆形进度环 + 主操作 + 今日/本周统计与最近记录。</summary>
    public partial class PomodoroWindow : Window
    {
        // 与 XAML 里进度环的尺寸保持一致（Path 用绝对坐标绘制 ArcSegment）
        private const double RingDiameter = 198;
        private const double RingThickness = 12;
        private const double RingArcBox = RingDiameter - RingThickness;

        private readonly PomodoroService _service;

        public class RecentRow
        {
            public string Time { get; set; }
            public string Text { get; set; }
            public Brush DotBrush { get; set; }
        }

        public PomodoroWindow(PomodoroService service)
        {
            _service = service ?? new PomodoroService();
            InitializeComponent();
            Chrome.SetupFloating(this);

            _service.Changed += OnServiceChanged;
            Bus.SettingsChanged += OnServiceChanged;
            Loaded += (s, e) => { Chrome.PlaceNearPet(this); Refresh(); };
            Closed += (s, e) =>
            {
                _service.Changed -= OnServiceChanged;
                Bus.SettingsChanged -= OnServiceChanged;
            };
        }

        private void OnServiceChanged()
        {
            if (!IsLoaded) return;
            if (Dispatcher.CheckAccess()) Refresh();
            else Dispatcher.BeginInvoke(new Action(Refresh));
        }

        // ------------------------------------------------------------------
        // 刷新
        // ------------------------------------------------------------------
        private void Refresh()
        {
            if (_service == null) return;

            SubText.Text = BuildSubtitle();
            PhaseText.Text = PhaseName(_service.Phase);
            TimeText.Text = FormatRemaining(_service.Remaining);
            UpdateRing(_service.Progress);

            if (_service.Phase == PomodoroPhase.Idle)
                PrimaryButton.Content = "开始专注";
            else if (_service.IsPaused)
                PrimaryButton.Content = "继续";
            else if (_service.IsRunning)
                PrimaryButton.Content = "暂停";
            else
                PrimaryButton.Content = _service.Phase == PomodoroPhase.Focus ? "开始专注" : "开始休息";

            bool working = _service.Phase != PomodoroPhase.Idle;
            SkipButton.IsEnabled = working;
            EndButton.IsEnabled = working;

            TodayCountText.Text = _service.CompletedToday.ToString();
            TodayMinutesText.Text = _service.FocusMinutesToday.ToString();
            TotalCountText.Text = _service.CompletedTotal.ToString();
            WeekText.Text = "本周 " + _service.FocusMinutesWeek + " 分钟";

            RefreshRecords();
        
            Core.I18n.Refresh(this);
        }

        private void RefreshRecords()
        {
            var rows = new List<RecentRow>();
            foreach (var record in _service.RecentRecords)
            {
                if (rows.Count >= 5) break;
                bool isBreak = string.Equals(record.Kind, "break", StringComparison.OrdinalIgnoreCase);
                string kind = isBreak ? "休息" : "专注";
                string text = record.Minutes > 0 ? kind + " " + record.Minutes + " 分钟" : kind;
                if (!record.Completed) text += "（未完成）";
                rows.Add(new RecentRow
                {
                    Time = record.AtLocal.ToString("HH:mm"),
                    Text = text,
                    DotBrush = !record.Completed ? (Brush)FindResource("TextFaint")
                             : isBreak ? (Brush)FindResource("Mint")
                             : (Brush)FindResource("Accent")
                });
            }
            RecentList.ItemsSource = rows;
            RecentList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            EmptyRecent.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>按当前设置生成副标题，设置页改了时长也能立刻反映。</summary>
        private static string BuildSubtitle()
        {
            var settings = App.Settings == null ? null : App.Settings.Current;
            int focus = settings == null ? 25 : settings.FocusMinutes;
            int shortBreak = settings == null ? 5 : settings.ShortBreakMinutes;
            int longBreak = settings == null ? 15 : settings.LongBreakMinutes;
            int every = settings == null ? 4 : settings.LongBreakEvery;
            if (focus < 1) focus = 25;
            if (shortBreak < 1) shortBreak = 5;
            if (longBreak < 1) longBreak = 15;
            if (every < 1) every = 4;
            return string.Format(Core.I18n.Translate("专注 {0} 分钟，休息 {1} 分钟，每 {2} 轮长休 {3} 分钟"), focus, shortBreak, every, longBreak);
        }

        private static string PhaseName(PomodoroPhase phase)
        {
            switch (phase)
            {
                case PomodoroPhase.Focus: return "专注";
                case PomodoroPhase.ShortBreak: return "短休";
                case PomodoroPhase.LongBreak: return "长休";
                default: return "未开始";
            }
        }

        private static string FormatRemaining(TimeSpan value)
        {
            if (value < TimeSpan.Zero) value = TimeSpan.Zero;
            int totalSeconds = (int)Math.Ceiling(value.TotalSeconds);
            return (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
        }

        // ------------------------------------------------------------------
        // 进度环
        // ------------------------------------------------------------------
        private void UpdateRing(double progress)
        {
            if (progress <= 0.0005)
            {
                RingArc.Data = Geometry.Empty;
                return;
            }

            double radius = RingArcBox / 2.0;
            double center = RingArcBox / 2.0;
            // 留一点余量，进度接近 1 时用大弧近似整圆（ArcSegment 起终点重合会不绘制）
            double sweep = Math.Min(progress, 0.9999) * 360.0;
            double radians = sweep * Math.PI / 180.0;

            var start = new Point(center, center - radius);
            var end = new Point(center + radius * Math.Sin(radians), center - radius * Math.Cos(radians));

            var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
            figure.Segments.Add(new ArcSegment(end, new Size(radius, radius), 0, sweep > 180.0,
                                               SweepDirection.Clockwise, true));

            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            geometry.Freeze();
            RingArc.Data = geometry;
        }

        // ------------------------------------------------------------------
        // 交互
        // ------------------------------------------------------------------
        private void Primary_Click(object sender, RoutedEventArgs e)
        {
            if (_service.Phase == PomodoroPhase.Idle) _service.Start();
            else if (_service.IsRunning) _service.Pause();
            else _service.Resume();
        }

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            _service.Skip();
        }

        private void End_Click(object sender, RoutedEventArgs e)
        {
            _service.Stop();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
