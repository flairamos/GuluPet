using System;

namespace GuluPet.Core
{
    /// <summary>进程内事件总线：闹钟、互动、文件、形象各模块统一通过它解耦通信。</summary>
    public static class Bus
    {
        /// <summary>宠物气泡台词。</summary>
        public static event Action<string> Say;

        /// <summary>设置被修改（需要刷新 UI / 应用窗口属性）。</summary>
        public static event Action SettingsChanged;

        /// <summary>形象切换。</summary>
        public static event Action<string> SkinChanged;

        /// <summary>工作模式切换。</summary>
        public static event Action<bool> WorkModeChanged;

        /// <summary>闹钟触发（引擎 -> UI）。</summary>
        public static event Action<Alarm> AlarmFired;

        /// <summary>久坐提醒触发。</summary>
        public static event Action SedentaryFired;

        /// <summary>暂存箱内容变化。</summary>
        public static event Action StashChanged;

        /// <summary>养成数据变化。</summary>
        public static event Action PetStateChanged;

        /// <summary>请求宠物做一次性演出（状态名由宠物自解释）。</summary>
        public static event Action<string> PlayState;

        /// <summary>托盘/外的面板请求打开。</summary>
        public static event Action<string> OpenPanel;

        public static void RaiseSay(string text) { var h = Say; if (h != null) h(text); }
        public static void RaiseSettingsChanged() { var h = SettingsChanged; if (h != null) h(); }
        public static void RaiseSkinChanged(string id) { var h = SkinChanged; if (h != null) h(id); }
        public static void RaiseWorkModeChanged(bool on) { var h = WorkModeChanged; if (h != null) h(on); }
        public static void RaiseAlarmFired(Alarm a) { var h = AlarmFired; if (h != null) h(a); }
        public static void RaiseSedentaryFired() { var h = SedentaryFired; if (h != null) h(); }
        public static void RaiseStashChanged() { var h = StashChanged; if (h != null) h(); }
        public static void RaisePetStateChanged() { var h = PetStateChanged; if (h != null) h(); }
        public static void RaisePlayState(string state) { var h = PlayState; if (h != null) h(state); }
        public static void RaiseOpenPanel(string panel) { var h = OpenPanel; if (h != null) h(panel); }
    }
}
