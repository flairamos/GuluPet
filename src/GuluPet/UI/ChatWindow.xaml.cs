using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GuluPet.Chat;
using GuluPet.Core;

namespace GuluPet.UI
{
    public partial class ChatWindow : Window
    {
        private readonly ChatService _chat;
        private readonly ObservableCollection<Row> _rows = new ObservableCollection<Row>();
        private CancellationTokenSource _pending;
        private bool _busy;

        private class Row
        {
            public string Text { get; set; }
            public string Time { get; set; }
            public HorizontalAlignment Align { get; set; }
            public Brush Bg { get; set; }
            public Brush Fg { get; set; }
            public Brush Border { get; set; }
            public Brush TimeFg { get; set; }
        }

        public ChatWindow(ChatService chat)
        {
            InitializeComponent();
            _chat = chat;

            Chrome.SetupFloating(this);
            Loaded += (s, e) =>
            {
                Chrome.PlaceNearPet(this);
                FaceInit();
                RenderAll();
                InputBox.Focus();
            };
            Closed += (s, e) =>
            {
                if (_pending != null) { try { _pending.Cancel(); } catch { } }
            };

            TitleText.Text = "和" + (App.Settings.Current.PetName ?? "咕噜") + "聊聊";
            BackendText.Text = _chat.BackendLabel;
            MsgList.ItemsSource = _rows;
        }

        private void FaceInit()
        {
            var face = Chrome.FaceImage(38);
            if (face != null) FaceImage.Source = face;
        }

        public void RefreshBackend()
        {
            BackendText.Text = _chat.BackendLabel;
        }

        private void RenderAll()
        {
            _rows.Clear();
            foreach (var m in _chat.History) _rows.Add(MakeRow(m));
            ScrollToEnd();
        
            Core.I18n.Refresh(this);
        }

        private Row MakeRow(ChatMessage m)
        {
            var user = m.IsUser;
            return new Row
            {
                Text = m.Text,
                Time = m.TimeText,
                Align = user ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Bg = user ? (Brush)FindResource("Accent") : (Brush)FindResource("BgSoft"),
                Fg = user ? Brushes.White : (Brush)FindResource("Text"),
                Border = user ? (Brush)FindResource("Accent") : (Brush)FindResource("Line"),
                TimeFg = user ? new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF))
                              : (Brush)FindResource("TextFaint")
            };
        }

        private void ScrollToEnd()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { Scroller.ScrollToEnd(); } catch { }
            }), DispatcherPriority.Background);
        }

        // ------------------------------------------------------------------
        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            await SendCurrentAsync();
        }

        private void InputBox_KeyDown(object sender, KeyEventArgs e)
        {
            // 中文输入法下 Enter 会变成 ImeProcessed，需要看 ImeProcessedKey
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                _ = SendCurrentAsync();   // fire-and-forget：内部自己 try/catch
            }
        }

        private async Task SendCurrentAsync()
        {
            if (_busy) return;
            var text = (InputBox.Text ?? "").Trim();
            if (text.Length == 0) return;

            InputBox.Clear();
            _busy = true;
            SendButton.IsEnabled = false;

            var userMsg = new ChatMessage { Role = "user", Text = text, AtLocal = DateTime.Now };
            _rows.Add(MakeRow(userMsg));
            var thinking = new Row
            {
                Text = "想一想…",
                Time = "",
                Align = HorizontalAlignment.Left,
                Bg = (Brush)FindResource("BgSoft"),
                Fg = (Brush)FindResource("TextFaint"),
                Border = (Brush)FindResource("Line"),
                TimeFg = (Brush)FindResource("TextFaint")
            };
            _rows.Add(thinking);
            ScrollToEnd();

            _pending = new CancellationTokenSource();
            ChatReply reply;
            try
            {
                reply = await _chat.SendAsync(text, _pending.Token);
            }
            catch (OperationCanceledException)
            {
                _rows.Remove(thinking);
                _busy = false; SendButton.IsEnabled = true;
                return;
            }
            catch (Exception ex)
            {
                Log.Error("发送对话失败", ex);
                reply = new ChatReply { Full = "出了点小问题，再说一次？", Short = "出了点小问题。", Backend = "skill", IsError = true };
            }
            finally
            {
                _pending = null;
            }

            _rows.Remove(thinking);
            var petMsg = new ChatMessage { Role = "assistant", Text = reply.Full, AtLocal = DateTime.Now };
            _rows.Add(MakeRow(petMsg));
            BackendText.Text = _chat.BackendLabel;
            ScrollToEnd();

            // 宠物本体同步冒出精简版气泡
            if (App.Pet != null && !string.IsNullOrEmpty(reply.Short))
                App.Pet.Say(reply.Short, 4200);

            _busy = false;
            SendButton.IsEnabled = true;
            InputBox.Focus();
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmWindow.Ask("清空对话", "本机保存的聊天记录会被全部删除，这个操作不能撤销。", "清空", true))
                return;
            _chat.Clear();
            _rows.Clear();
            RenderAll();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }
    }
}
