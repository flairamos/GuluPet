using System;
using System.Diagnostics;
using System.Text;

namespace GuluPet.Core
{
    /// <summary>性能采样：内存 / 线程 / 帧缓存。用于满足 N1 指标的回归验证。</summary>
    public static class Perf
    {
        /// <summary>稳定运行压测用的一行数据（CSV）。</summary>
        public static string CsvLine(int minute)
        {
            try
            {
                using (var p = Process.GetCurrentProcess())
                {
                    return string.Join(",",
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        minute.ToString(),
                        (p.WorkingSet64 / 1024 / 1024).ToString(),
                        (p.PrivateMemorySize64 / 1024 / 1024).ToString(),
                        (GC.GetTotalMemory(false) / 1024 / 1024).ToString(),
                        p.Threads.Count.ToString(),
                        p.HandleCount.ToString(),
                        p.TotalProcessorTime.TotalSeconds.ToString("0.0"));
                }
            }
            catch { return ""; }
        }

        public const string CsvHeader = "时间,运行分钟,WS(MB),私有(MB),托管(MB),线程,句柄,CPU(s)";

        public static string Snapshot(string tag = "")
        {
            var sb = new StringBuilder();
            try
            {
                using (var p = Process.GetCurrentProcess())
                {
                    sb.Append("内存[WS=").Append(p.WorkingSet64 / 1024 / 1024).Append("MB");
                    sb.Append(" 私有=").Append(p.PrivateMemorySize64 / 1024 / 1024).Append("MB");
                    sb.Append(" 托管=").Append(GC.GetTotalMemory(false) / 1024 / 1024).Append("MB");
                    sb.Append(" 线程=").Append(p.Threads.Count);
                    sb.Append(" 句柄=").Append(p.HandleCount).Append("]");
                }
                sb.Append(" 帧缓存=").Append(Pet.SpriteCache.Count);
                if (!string.IsNullOrEmpty(tag)) sb.Insert(0, tag + " ");
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "内存采样失败: " + ex.Message;
            }
        }
    }
}
