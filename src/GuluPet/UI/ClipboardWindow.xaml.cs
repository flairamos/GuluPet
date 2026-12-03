using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GuluPet.ClipboardHistory;
using GuluPet.Core;

namespace GuluPet.UI
{
    /// <summary>剪贴板历史面板：点击即复制，支持删除与清空。</summary>
    public partial class ClipboardWindow : Window
    {
        private readonly ClipboardService _clip;

        public ClipboardWindow(ClipboardService clip)
        {
            InitializeComponent();
            _clip = clip;
            Chrome.SetupFloating(this);
            Loaded += (s, e) =>
            {
                Chrome.PlaceNearPet(this);
                Render();
            };
            _clip.Changed += Refresh;
            Closed += (s, e) => _clip.Changed -= Refresh;
        }

        private void Refresh()
        {
            try { Render(); } catch { }
        }

        private void Render()
        {
            ListPanel.Children.Clear();
            var items = _clip.Items;
            SubText.Text = items.Count == 0
                ? "还没有记录。"
                : ("最近 " + items.Count + " 条，点一条即可复制。");

            if (!App.Settings.Current.ClipboardHistoryEnabled)
            {
                ListPanel.Children.Add(Note("剪贴板历史是关闭的，先去「设置 · 扩展」里打开。"));
                return;
            }

            if (items.Count == 0)
            {
                ListPanel.Children.Add(Note("复制一段文字试试，它会出现在这里。"));
                return;
            }

            foreach (var it in items)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock
                {
                    Text = it.Preview,
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("Text")
                });
                text.Children.Add(new TextBlock
                {
                    Text = it.TimeText,
                    FontSize = 10.5,
                    Margin = new Thickness(0, 3, 0, 0),
                    Foreground = (Brush)FindResource("TextFaint")
                });
                row.Children.Add(text);

                var copyBtn = new Button
                {
                    Style = (Style)FindResource("GhostBtn"),
                    Content = "复制",
                    MinWidth = 54,
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                copyBtn.Click += (s, e) =>
                {
                    try
                    {
                        Clipboard.SetText(it.Text);
                        HintText.Text = "已复制这一条。";
                    }
                    catch (Exception ex) { HintText.Text = "复制失败：" + ex.Message; }
                };
                Grid.SetColumn(copyBtn, 1);
                row.Children.Add(copyBtn);

                var del = new Button
                {
                    Style = (Style)FindResource("IconBtn"),
                    Content = new System.Windows.Shapes.Path
                    {
                        Data = (Geometry)FindResource("IcoTrash"),
                        Fill = (Brush)FindResource("TextFaint"),
                        Stretch = Stretch.Uniform,
                        Width = 11,
                        Height = 11
                    },
                    ToolTip = "删除这条"
                };
                del.Click += (s, e) => _clip.Remove(it);
                Grid.SetColumn(del, 2);
                row.Children.Add(del);

                ListPanel.Children.Add(new Border
                {
                    Background = (Brush)FindResource("BgSoft"),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 8, 6, 8),
                    Child = row
                });
            }
        
            Core.I18n.Refresh(this);
        }

        private FrameworkElement Note(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                Foreground = (Brush)FindResource("TextFaint"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 20, 4, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (_clip.Items.Count == 0) return;
            _clip.Clear();
            HintText.Text = "已清空。";
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }
    }
}
