using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace GuluPet.Core
{
    /// <summary>
    /// 渲染策略：决定 WPF 走硬件还是软件渲染。
    ///
    /// 背景（实测数据，见 docs/PERF.md）：在没有真实 GPU 的机器（虚拟机、远程桌面、
    /// 仅 Microsoft Basic Display 的设备）上，WPF 的硬件渲染路径会在创建第一个 Window 时
    /// 一次性提交数百 MB 的显存/表面，导致空闲内存从几十 MB 涨到近 700MB；
    /// 同一个窗口在软件渲染下只有 ~85MB。而本程序的画面复杂度极低（一张精灵图 + 少量圆角面板），
    /// 软件渲染的 CPU 开销完全可以接受，因此默认使用软件渲染换取内存与稳定性，
    /// 用户可在「设置 · 通用」里自行切回硬件加速。
    /// </summary>
    public static class RenderPolicy
    {
        public static string ActiveMode { get; private set; } = "unknown";

        /// <summary>必须在创建任何窗口之前调用。</summary>
        public static void Apply(AppSettings settings)
        {
            try
            {
                bool hardware = settings != null && settings.HardwareRendering;
                RenderOptions.ProcessRenderMode = hardware ? RenderMode.Default : RenderMode.SoftwareOnly;
                ActiveMode = hardware ? "hardware" : "software";
            }
            catch (Exception ex)
            {
                ActiveMode = "software(fallback)";
                Log.Warn("设置渲染模式失败，回退软件渲染: " + ex.Message);
                try { RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; } catch { }
            }
        }

        /// <summary>把渲染模式写进日志，便于用户排查性能问题。</summary>
        public static void LogCurrent()
        {
            try
            {
                string tier = "unknown";
                try { tier = RenderCapability.Tier.ToString(); } catch { }
                Log.Info("渲染模式=" + ActiveMode + " 渲染层=" + tier + " 进程模式=" + RenderOptions.ProcessRenderMode);
            }
            catch { }
        }
    }
}
