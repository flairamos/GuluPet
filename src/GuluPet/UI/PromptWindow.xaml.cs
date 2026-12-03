using System.Windows;
using System.Windows.Input;

namespace GuluPet.UI
{
    /// <summary>通用输入框（支持密码模式），用于备份口令这类一次性输入。</summary>
    public partial class PromptWindow : Window
    {
        private PromptWindow()
        {
            InitializeComponent();
        }

        public string Value
        {
            get { return ValuePassword.Visibility == Visibility.Visible ? ValuePassword.Password : ValueBox.Text; }
        }

        /// <summary>返回用户输入；取消返回 null。</summary>
        public static string Ask(Window owner, string title, string message, bool password = false, string initial = "")
        {
            var w = new PromptWindow { Owner = owner };
            w.TitleText.Text = title;
            w.MessageText.Text = message;
            if (password)
            {
                w.ValueBox.Visibility = Visibility.Collapsed;
                w.ValuePassword.Visibility = Visibility.Visible;
                w.ValuePassword.Password = initial ?? "";
            }
            else
            {
                w.ValueBox.Text = initial ?? "";
            }

            w.Loaded += (s, e) =>
            {
                if (password) w.ValuePassword.Focus();
                else { w.ValueBox.Focus(); w.ValueBox.SelectAll(); }
            };
            var ok = w.ShowDialog();
            return ok == true ? w.Value : null;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Enter) { DialogResult = true; e.Handled = true; }
            else if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        }
    }
}
