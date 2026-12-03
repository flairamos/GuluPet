using System;
using System.Diagnostics;
using GuluPet.Core;

namespace GuluPet.Reminder
{
    /// <summary>
    /// 睡眠唤醒：通过 Windows 计划任务（Task Scheduler）注册一个可唤醒电脑的定时任务，
    /// 到点后拉起本程序触发闹钟。COM 调用全部包裹异常，失败时降级为“仅开机提示”，
    /// 不会影响闹钟本身的本地计时。
    /// </summary>
    public class SleepWakeService
    {
        private const string TaskName = "GuluPetWake";

        public string LastError { get; private set; }
        public bool LastSucceeded { get; private set; }

        public void Refresh()
        {
            try
            {
                var cfg = App.Settings.Current;
                if (!cfg.SleepWake)
                {
                    DeleteTask();
                    return;
                }
                var next = App.Alarms == null ? null : App.Alarms.NextUpcoming();
                if (!next.HasValue)
                {
                    DeleteTask();
                    LastSucceeded = true;
                    LastError = null;
                    return;
                }
                Register(next.Value);
            }
            catch (Exception ex)
            {
                LastSucceeded = false;
                LastError = ex.Message;
                Log.Warn("睡眠唤醒注册失败: " + ex.Message);
            }
        }

        private void Register(DateTime fireAtLocal)
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null)
            {
                LastSucceeded = false;
                LastError = "系统计划任务服务不可用";
                return;
            }

            dynamic svc = Activator.CreateInstance(type);
            svc.Connect();
            dynamic root = svc.GetFolder("\\");

            dynamic task = svc.NewTask(0);
            task.RegistrationInfo.Description = "咕噜桌宠 - 睡眠唤醒闹钟";
            task.RegistrationInfo.Author = "GuluPet";
            task.Principal.LogonType = 3;      // TASK_LOGON_INTERACTIVE_TOKEN
            task.Principal.RunLevel = 0;       // 普通权限，避免要求管理员
            task.Settings.Enabled = true;
            task.Settings.WakeToRun = true;
            task.Settings.StartWhenAvailable = true;
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.ExecutionTimeLimit = "PT10M";
            task.Settings.AllowHardTerminate = true;
            task.Settings.MultipleInstances = 2; // TASK_INSTANCES_IGNORE_NEW

            dynamic trigger = task.Triggers.Create(1); // TASK_TRIGGER_TIME
            trigger.StartBoundary = fireAtLocal.ToString("yyyy-MM-dd'T'HH:mm:ss");
            trigger.Enabled = true;

            dynamic action = task.Actions.Create(0);   // TASK_ACTION_EXEC
            action.Path = AppPaths.ExePath;
            action.Arguments = "--wake";
            try { action.WorkingDirectory = System.IO.Path.GetDirectoryName(AppPaths.ExePath); }
            catch { }

            root.RegisterTaskDefinition(TaskName, task, 6, null, null, 3);
            LastSucceeded = true;
            LastError = null;
            Log.Info("睡眠唤醒任务已注册：" + trigger.StartBoundary);
        }

        public void DeleteTask()
        {
            try
            {
                var type = Type.GetTypeFromProgID("Schedule.Service");
                if (type == null) return;
                dynamic svc = Activator.CreateInstance(type);
                svc.Connect();
                dynamic root = svc.GetFolder("\\");
                try { root.DeleteTask(TaskName, 0); }
                catch { /* 任务不存在 */ }
            }
            catch (Exception ex)
            {
                Log.Warn("删除睡眠唤醒任务失败: " + ex.Message);
            }
        }

        /// <summary>检查系统是否允许唤醒定时器（仅作提示，不影响功能）。</summary>
        public static bool WakeTimersMaybeAllowed()
        {
            try
            {
                var psi = new ProcessStartInfo("powercfg.exe", "/q SCHEME_CURRENT SUB_SLEEP RTCWAKE")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return true;
                    var text = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(1200);
                    return text.IndexOf("0x00000000", StringComparison.OrdinalIgnoreCase) < 0;
                }
            }
            catch { return true; }
        }
    }
}
