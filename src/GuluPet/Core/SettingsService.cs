using System;
using System.IO;
using Microsoft.Win32;

namespace GuluPet.Core
{
    /// <summary>设置服务：读写 + 变更广播 + 开机自启注册。</summary>
    public class SettingsService
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "GuluPet";

        private AppSettings _current = new AppSettings();
        private bool _loading;

        public AppSettings Current { get { return _current; } }
        public event Action Changed;

        public void Load()
        {
            _loading = true;
            try
            {
                _current = Json.Load(AppPaths.SettingsFile, new AppSettings()) ?? new AppSettings();
                if (_current.ExcludeExtensions == null) _current.ExcludeExtensions = new System.Collections.Generic.List<string>();
                if (_current.ExcludeNames == null) _current.ExcludeNames = new System.Collections.Generic.List<string>();
                if (string.IsNullOrWhiteSpace(_current.PetName)) _current.PetName = "咕噜";
                if (_current.SnoozeMinutes < 1 || _current.SnoozeMinutes > 30) _current.SnoozeMinutes = 5;
                if (_current.SedentaryMinutes < 15 || _current.SedentaryMinutes > 240) _current.SedentaryMinutes = 45;
                if (_current.PetScale < 0.6 || _current.PetScale > 1.6) _current.PetScale = 1.0;
            }
            catch (Exception ex)
            {
                Log.Error("设置加载失败，使用默认值", ex);
                _current = new AppSettings();
            }
            finally { _loading = false; }
        }

        public void Save()
        {
            Json.Save(AppPaths.SettingsFile, _current);
        }

        /// <summary>修改并保存；notify=false 用于高频写（例如拖动位置）。</summary>
        public void Update(Action<AppSettings> mutate, bool notify = true, bool persist = true)
        {
            if (mutate != null) mutate(_current);
            if (persist) Save();
            if (notify && !_loading)
            {
                var h = Changed;
                if (h != null) h();
                Bus.RaiseSettingsChanged();
            }
        }

        // ---------------- 开机自启 ----------------
        private static string ExpectedCommand
        {
            get { return "\"" + AppPaths.ExePath + "\" --startup"; }
        }

        /// <summary>注册表里是否有指向"当前 exe"的自启动项（路径变了也算未启用）。</summary>
        public bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (key == null) return false;
                    var v = key.GetValue(RunValue) as string;
                    return !string.IsNullOrEmpty(v) &&
                           string.Equals(v.Trim(), ExpectedCommand, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        public bool SetAutoStart(bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key == null) return false;
                    if (enabled)
                        key.SetValue(RunValue, ExpectedCommand);
                    else if (key.GetValue(RunValue) != null)
                        key.DeleteValue(RunValue, false);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("设置开机自启失败: " + ex.Message);
                return false;
            }
        }

        public void SyncAutoStart()
        {
            if (_current.LaunchOnStartup) SetAutoStart(true);   // 总是重写，保证 exe 路径最新
            else SetAutoStart(false);
        }
    }
}
