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
        private const string StartupApprovedRunKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string StartupApprovedRun32Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
        private const string StartupArg = "--startup";

        private AppSettings _current = new AppSettings();
        private bool _loading;

        public AppSettings Current { get { return _current; } }
        public string LastAutoStartError { get; private set; }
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
            get { return BuildAutoStartCommand(AppPaths.ExePath); }
        }

        internal static string BuildAutoStartCommand(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) throw new ArgumentException("exePath");
            string p = exePath.Trim();
            if (p.Length >= 2 && p[0] == '"' && p[p.Length - 1] == '"')
                p = p.Substring(1, p.Length - 2).Trim();
            if (p.Length == 0) throw new ArgumentException("exePath");
            return "\"" + p + "\" " + StartupArg;
        }

        /// <summary>StartupApproved 首字节 02/06 表示启用，03（或未知状态）表示被系统/优化工具禁用。</summary>
        internal static bool IsStartupApprovedBlocked(byte[] approval)
        {
            return approval != null && approval.Length > 0 &&
                   approval[0] != 0x02 && approval[0] != 0x06;
        }

        internal static void ApplyAutoStartRegistry(bool enabled, string exePath, string runSubKey,
            string approvedRunSubKey, string approvedRun32SubKey, string valueName)
        {
            if (enabled)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(runSubKey))
                {
                    if (key == null) throw new InvalidOperationException("无法打开注册表启动项");
                    key.SetValue(valueName, BuildAutoStartCommand(exePath), RegistryValueKind.String);
                }
            }
            else
            {
                // 关闭时不必新建 Run 键，存在才删
                using (var key = Registry.CurrentUser.OpenSubKey(runSubKey, true))
                {
                    if (key != null && key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) != null)
                        key.DeleteValue(valueName, false);
                }
            }
            // 任务管理器 / 清理软件禁用过该启动项时，只在 StartupApproved 里留了禁用标记；
            // 只重写 Run 值系统仍会忽略，所以开启或关闭都要把标记清掉。
            DeleteApprovalValue(approvedRunSubKey, valueName);
            DeleteApprovalValue(approvedRun32SubKey, valueName);
        }

        private static void DeleteApprovalValue(string subKey, string valueName)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(subKey, true))
                {
                    if (key == null) return;
                    if (key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) != null)
                        key.DeleteValue(valueName, false);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("清理启动项审批状态失败(" + subKey + "): " + ex.Message);
            }
        }

        private static byte[] ReadApproval(string subKey, string valueName)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(subKey, false))
                {
                    if (key == null) return null;
                    return key.GetValue(valueName) as byte[];
                }
            }
            catch { return null; }
        }

        private static string ReadRunValue(string runSubKey, string valueName)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(runSubKey, false))
                {
                    if (key == null) return null;
                    var v = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    return v as string;
                }
            }
            catch { return null; }
        }

        /// <summary>检查指定位置：Run 值是否精确指向 expectedCommand，且 StartupApproved 未标记禁用。</summary>
        internal static bool IsAutoStartEnabledAt(string runSubKey, string approvedRunSubKey,
            string approvedRun32SubKey, string valueName, string expectedCommand)
        {
            try
            {
                var v = ReadRunValue(runSubKey, valueName);
                if (string.IsNullOrEmpty(v) ||
                    !string.Equals(v.Trim(), expectedCommand, StringComparison.OrdinalIgnoreCase))
                    return false;
                return !IsStartupApprovedBlocked(ReadApproval(approvedRunSubKey, valueName)) &&
                       !IsStartupApprovedBlocked(ReadApproval(approvedRun32SubKey, valueName));
            }
            catch { return false; }
        }

        /// <summary>注册表里是否有指向"当前 exe"且在系统里未被禁用的自启动项（路径变了或被禁用都算未启用）。</summary>
        public bool IsAutoStartEnabled()
        {
            return IsAutoStartEnabledAt(RunKey, StartupApprovedRunKey, StartupApprovedRun32Key,
                RunValue, ExpectedCommand);
        }

        public bool SetAutoStart(bool enabled)
        {
            LastAutoStartError = null;
            try
            {
                string exe = AppPaths.ExePath;
                bool hadRun = !string.IsNullOrEmpty(ReadRunValue(RunKey, RunValue));
                ApplyAutoStartRegistry(enabled, exe, RunKey, StartupApprovedRunKey, StartupApprovedRun32Key, RunValue);
                if (enabled && !IsAutoStartEnabled())
                    throw new InvalidOperationException("启动项写入后校验失败（可能被系统策略或安全软件拦截）");
                if (enabled)
                    Log.Info("开机自启已启用：" + BuildAutoStartCommand(exe));
                else if (hadRun)
                    Log.Info("开机自启已关闭");
                return true;
            }
            catch (Exception ex)
            {
                LastAutoStartError = ex.Message;
                Log.Warn("设置开机自启失败: " + ex.Message);
                return false;
            }
        }

        public void SyncAutoStart()
        {
            // 总是重写，保证 exe 路径最新，并顺带清掉外部写入的禁用标记
            SetAutoStart(_current.LaunchOnStartup);
        }
    }
}
