using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GuluPet.Core
{
    /// <summary>文件日志 + 内存环形缓冲（用于“诊断”页与崩溃摘要），不联网上报。</summary>
    public static class Log
    {
        private const int MaxMemoryLines = 400;
        private static readonly object Gate = new object();
        private static readonly Queue<string> Ring = new Queue<string>(MaxMemoryLines);
        private static string _file;

        public static void Init()
        {
            try
            {
                AppPaths.Init();
                var name = "app-" + DateTime.Now.ToString("yyyyMMdd") + ".log";
                _file = Path.Combine(AppPaths.LogDir, name);
                PruneOldFiles();
            }
            catch { }
        }

        public static void Info(string msg) { Write("INFO", msg); }
        public static void Warn(string msg) { Write("WARN", msg); }
        public static void Error(string msg) { Write("ERR ", msg); }

        public static void Error(string msg, Exception ex)
        {
            Write("ERR ", msg + " :: " + (ex == null ? "" : ex.GetType().Name + ": " + ex.Message));
            if (ex != null && ex.StackTrace != null)
            {
                foreach (var line in ex.StackTrace.Split('\n'))
                {
                    if (line.Trim().Length == 0) continue;
                    Write("ERR ", "   " + line.Trim());
                }
            }
        }

        public static string[] Snapshot()
        {
            lock (Gate) { return Ring.ToArray(); }
        }

        private static void Write(string level, string msg)
        {
            var line = DateTime.Now.ToString("HH:mm:ss.fff") + " [" + level + "] " + msg;
            lock (Gate)
            {
                Ring.Enqueue(line);
                while (Ring.Count > MaxMemoryLines) Ring.Dequeue();
                if (_file == null) return;
                try { File.AppendAllText(_file, line + Environment.NewLine, new UTF8Encoding(false)); }
                catch { }
            }
        }

        private static void PruneOldFiles()
        {
            try
            {
                var files = Directory.GetFiles(AppPaths.LogDir, "app-*.log");
                if (files.Length <= 7) return;
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length - 7; i++)
                {
                    try { File.Delete(files[i]); } catch { }
                }
            }
            catch { }
        }
    }
}
