using GuluPet.Core;
using GuluPet.Interop;

namespace GuluPet.UI
{
    /// <summary>
    /// 系统通知的单一入口：走托盘气泡，不弹自己画的窗口，也不依赖 WinRT。
    /// 关掉「系统通知」开关时静默。
    /// </summary>
    public static class Toast
    {
        public const uint Info = 0x01;
        public const uint Warning = 0x02;
        public const uint Error = 0x03;

        public static void Show(string title, string body, uint flags = Info)
        {
            try
            {
                if (App.Settings == null || !App.Settings.Current.ToastEnabled) return;
                var tray = App.Tray;
                if (tray == null) return;
                tray.ShowBalloon(I18n.Translate(title), I18n.Translate(body), flags);
                Log.Info("系统通知: " + title + " / " + body);
            }
            catch { }
        }
    }
}
