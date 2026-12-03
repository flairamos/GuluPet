using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GuluPet.Core;
using GuluPet.Todos;

namespace GuluPet.UI
{
    /// <summary>待办面板：新增、勾选、删除、到点提醒。</summary>
    public partial class TodoWindow : Window
    {
        private readonly TodoService _todos;

        public TodoWindow(TodoService todos)
        {
            InitializeComponent();
            _todos = todos;
            Chrome.SetupFloating(this);
            Loaded += (s, e) =>
            {
                Chrome.PlaceNearPet(this);
                Render();
                InputBox.Focus();
            };
            _todos.Changed += Refresh;
            Closed += (s, e) => _todos.Changed -= Refresh;
        }

        private void Refresh()
        {
            try { Render(); } catch { }
        }

        private void Render()
        {
            ListPanel.Children.Clear();
            var items = _todos.Items;
            int open = 0;
            foreach (var it in items) if (!it.Done) open++;

            SubText.Text = items.Count == 0
                ? "写下要做的事，到点咕噜会提醒你。"
                : ("共 " + items.Count + " 条，" + open + " 条未完成。");

            if (items.Count == 0)
            {
                var empty = new StackPanel { Margin = new Thickness(0, 60, 0, 0) };
                empty.Children.Add(new TextBlock
                {
                    Text = "这里空空的",
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextSub"),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                empty.Children.Add(new TextBlock
                {
                    Text = "在上面输入要做的事，回车即可添加",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("TextFaint"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 6, 0, 0)
                });
                ListPanel.Children.Add(empty);
                return;
            }

            foreach (var it in items)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var check = new CheckBox
                {
                    IsChecked = it.Done,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 0, 8, 0),
                    Tag = it.Id
                };
                check.Click += (s, e) => _todos.Toggle(it.Id);
                row.Children.Add(check);

                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(new TextBlock
                {
                    Text = it.Text,
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("Text"),
                    TextDecorations = it.Done ? TextDecorations.Strikethrough : null
                });
                if (!string.IsNullOrEmpty(it.DueText))
                {
                    texts.Children.Add(new TextBlock
                    {
                        Text = "提醒 " + it.DueText + (it.IsOverdue ? " · 已到点" : ""),
                        FontSize = 11,
                        Margin = new Thickness(0, 3, 0, 0),
                        Foreground = it.IsOverdue ? (Brush)FindResource("Warn") : (Brush)FindResource("TextFaint")
                    });
                }
                Grid.SetColumn(texts, 1);
                row.Children.Add(texts);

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
                    ToolTip = "删除",
                    Tag = it.Id
                };
                del.Click += (s, e) => _todos.Remove(it.Id);
                Grid.SetColumn(del, 2);
                row.Children.Add(del);

                var border = new Border
                {
                    Background = (Brush)FindResource("BgSoft"),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 8, 6, 8),
                    Child = row
                };
                ListPanel.Children.Add(border);
            }
        
            Core.I18n.Refresh(this);
        }

        private void Add_Click(object sender, RoutedEventArgs e) { AddCurrent(); }

        private void InputBox_KeyDown(object sender, KeyEventArgs e)
        {
            // 中文输入法激活时 Enter 会以 ImeProcessed 形式送进来，必须取 ImeProcessedKey
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (key == Key.Enter || key == Key.Return)
            {
                e.Handled = true;
                AddCurrent();
            }
        }

        private void AddCurrent()
        {
            var text = (InputBox.Text ?? "").Trim();
            if (text.Length == 0) { InputBox.Focus(); return; }

            DateTime? due = null;
            var dueText = (DueBox.Text ?? "").Trim();
            if (dueText.Length > 0)
            {
                TimeSpan t;
                if (!AppSettings.TryParseTime(dueText, out t))
                {
                    HintText.Text = "提醒时间格式不对，用 HH:mm，例如 09:30。";
                    return;
                }
                var when = DateTime.Today.Add(t);
                if (when <= DateTime.Now) when = when.AddDays(1);   // 过点就顺延到明天
                due = when;
            }

            _todos.Add(text, due);
            InputBox.Clear();
            DueBox.Clear();
            HintText.Text = "提醒时间填 HH:mm（今天）；到点只会提醒一次，勾掉就不再打扰。";
            InputBox.Focus();
        }

        private void ClearDone_Click(object sender, RoutedEventArgs e)
        {
            if (_todos.Items.Count == 0) return;
            _todos.ClearDone();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }
    }
}
