using System;
using System.Windows;

namespace GuluPet.UI
{
    public partial class ConfirmWindow : Window
    {
        public ConfirmWindow(string title, string message, string okText, bool danger)
        {
            InitializeComponent();
            TitleText.Text = title;
            MessageText.Text = message;
            OkButton.Content = okText;
            if (danger)
            {
                OkButton.Style = (Style)FindResource("DangerBtn");
                OkButton.MinWidth = 82;
            }
            CancelButton.Click += (s, e) => { DialogResult = false; Close(); };
            OkButton.Click += (s, e) => { DialogResult = true; Close(); };
            Loaded += (s, e) => { try { Activate(); } catch { } Chrome.CenterOnPrimary(this); };
        }

        public static bool Ask(string title, string message, string okText = "确定", bool danger = false)
        {
            try
            {
                var w = new ConfirmWindow(title, message, okText, danger);
                var r = w.ShowDialog();
                return r == true;
            }
            catch (Exception ex)
            {
                Core.Log.Warn("确认框失败: " + ex.Message);
                return false;
            }
        }
    }
}
