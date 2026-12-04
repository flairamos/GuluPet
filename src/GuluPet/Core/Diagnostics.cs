using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using GuluPet.Pet;

namespace GuluPet.Core
{
    /// <summary>
    /// 诊断包：把排障需要的东西打成一个 zip，便于用户反馈问题时直接发过来。
    /// 刻意不包含：API Key、聊天记录、文件箱里的文件、文件名列表（只给数量）。
    /// </summary>
    public static class Diagnostics
    {
        public static string Export()
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var path = Path.Combine(AppPaths.BackupDir, "diagnose-" + stamp + ".zip");
            try
            {
                Directory.CreateDirectory(AppPaths.BackupDir);
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                {
                    Write(zip, "system.txt", BuildSystemInfo());
                    Write(zip, "settings.json", SanitizedSettings());
                    Write(zip, "state.json", SafeRead(AppPaths.PetStateFile));
                    Write(zip, "selftest.txt", SafeRead(Path.Combine(AppPaths.Root, "selftest.txt")));
                    Write(zip, "counts.txt", BuildCounts());

                    if (Directory.Exists(AppPaths.LogDir))
                    {
                        var logs = new List<FileInfo>();
                        foreach (var f in new DirectoryInfo(AppPaths.LogDir).GetFiles("*.log"))
                            logs.Add(f);
                        logs.Sort(delegate (FileInfo a, FileInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
                        for (int i = 0; i < logs.Count && i < 3; i++)
                            Write(zip, "logs/" + logs[i].Name, SafeRead(logs[i].FullName));
                    }
                }
                Log.Info("诊断包已导出: " + path);
                return path;
            }
            catch (Exception ex)
            {
                Log.Error("导出诊断包失败", ex);
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                return null;
            }
        }

        private static void Write(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var s = entry.Open())
            using (var w = new StreamWriter(s, new UTF8Encoding(false)))
                w.Write(content ?? "");
        }

        private static string SafeRead(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : ""; }
            catch (Exception ex) { return "读取失败: " + ex.Message; }
        }

        private static string BuildSystemInfo()
        {
            var sb = new StringBuilder();
            var proc = Process.GetCurrentProcess();
            sb.AppendLine("GuluPet 诊断信息");
            sb.AppendLine("生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("版本: " + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0)));
            sb.AppendLine("进程架构: " + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture);
            sb.AppendLine("运行时: " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
            sb.AppendLine("OS: " + Environment.OSVersion.VersionString);
            sb.AppendLine("64 位系统: " + Environment.Is64BitOperatingSystem);
            sb.AppendLine("CPU 核心: " + Environment.ProcessorCount);
            sb.AppendLine("物理内存: " + Math.Round(GetTotalMemoryGb(), 1) + " GB");
            sb.AppendLine("工作集: " + Math.Round(proc.WorkingSet64 / 1048576.0, 1) + " MB");
            sb.AppendLine("私有内存: " + Math.Round(proc.PrivateMemorySize64 / 1048576.0, 1) + " MB");
            sb.AppendLine("线程数: " + proc.Threads.Count);
            sb.AppendLine("句柄数: " + proc.HandleCount);
            sb.AppendLine("启动至今: " + (DateTime.Now - proc.StartTime).ToString(@"hh\:mm\:ss"));
            sb.AppendLine("渲染模式: " + RenderPolicy.ActiveMode);
            sb.AppendLine("数据目录: " + AppPaths.Root + (AppPaths.IsPortable ? "（便携模式）" : ""));
            sb.AppendLine();
            sb.AppendLine("显示器:");
            try
            {
                int idx = 1;
                foreach (var s in new[] { Interop.WindowFx.GetPrimaryScreen() })
                {
                    sb.AppendLine("  主屏 " + s.Monitor.Left + "," + s.Monitor.Top + "  " + s.Monitor.Width + "x" + s.Monitor.Height +
                                  "  工作区=" + s.Work.Width + "x" + s.Work.Height);
                    idx++;
                }
                var pet = App.Pet;
                if (pet != null)
                {
                    var ps = Interop.WindowFx.GetScreenForPoint(pet.AnchorX, pet.AnchorY);
                    sb.AppendLine("  宠物所在屏 " + ps.Monitor.Left + "," + ps.Monitor.Top + "  " +
                                  ps.Monitor.Width + "x" + ps.Monitor.Height + "  DPI≈" + pet.DpiPercent + "%");
                }
            }
            catch (Exception ex) { sb.AppendLine("  枚举失败: " + ex.Message); }
            sb.AppendLine();
            sb.AppendLine("已安装形象:");
            try
            {
                foreach (var s in SkinLibrary.All())
                    sb.AppendLine("  " + s.Id + "  " + s.Name + (s.IsExternal ? "  [外部]" : ""));
            }
            catch (Exception ex) { sb.AppendLine("  枚举失败: " + ex.Message); }
            return sb.ToString();
        }

        private static string BuildCounts()
        {
            var sb = new StringBuilder();
            try { sb.AppendLine("闹钟: " + (App.Alarms == null ? -1 : App.Alarms.EnabledCount)); } catch { }
            try { sb.AppendLine("文件箱条目: " + (App.Stash == null ? -1 : App.Stash.Count)); } catch { }
            try { sb.AppendLine("番茄记录: " + (App.Focus == null ? -1 : App.Focus.RecentRecords.Count)); } catch { }
            try { sb.AppendLine("对话条数: " + (App.Chat == null ? -1 : App.Chat.History.Count)); } catch { }
            try { sb.AppendLine("快捷键: " + Interop.HotKeyManager.Describe()); } catch { }
            return sb.ToString();
        }

        private static string SanitizedSettings()
        {
            var text = SafeRead(AppPaths.SettingsFile);
            if (string.IsNullOrEmpty(text)) return text;
            try
            {
                // 序列化是 camelCase，实际字段名是 "apiKey"；旧正则写的是 "ApiKey"，大小写敏感，
                // 等于没打码。这里直接反序列化后把密钥置空再序列化，最稳。
                var settings = Json.Load<Core.AppSettings>(AppPaths.SettingsFile, null);
                if (settings == null) return text;
                settings.ApiKey = null;
                return System.Text.Json.JsonSerializer.Serialize(settings, Json.Options);
            }
            catch { return text; }
        }

        private static double GetTotalMemoryGb()
        {
            try
            {
                var info = new MemoryStatusEx();
                info.dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(info);
                if (GlobalMemoryStatusEx(ref info))
                    return info.ullTotalPhys / 1073741824.0;
            }
            catch { }
            return 0;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
    }
}
