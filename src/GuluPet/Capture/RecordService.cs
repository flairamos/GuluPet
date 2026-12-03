using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using GuluPet.Core;
using GuluPet.UI;

namespace GuluPet.Capture
{
    /// <summary>
    /// 录制类功能：滚动长图与 GIF。
    /// 两者都不占用前台焦点（HUD 是 NOACTIVATE 窗口），这样用户还能在目标窗口里正常滚动。
    /// </summary>
    public static class RecordService
    {
        // ---------------- 共用 ----------------
        private static GlobalHook _hook;
        private static RecordHudWindow _hud;
        private static Int32Rect _rect;
        private static bool _active;

        private static UI.RegionFrameWindow _frame;

        private static void ShowHud(string title, string sub)
        {
            HideHud();
            double scale = ScaleForRect(_rect);

            // 区域框：让用户看清正在抓哪一块（鼠标穿透，不挡目标窗口）
            try
            {
                _frame = new UI.RegionFrameWindow();
                _frame.PlaceAt(_rect.X, _rect.Y, _rect.Width, _rect.Height, scale);
                _frame.Show();
            }
            catch (Exception ex) { Log.Warn("区域框显示失败: " + ex.Message); }

            _hud = new RecordHudWindow();
            _hud.SetText(title, sub);
            _hud.PlaceAt(_rect.X, _rect.Y, _rect.X + _rect.Width, _rect.Y + _rect.Height, scale);
            _hud.Show();
        }

        /// <summary>取截图区域所在显示器的缩放（窗口未上屏时 DpiScale 会返回 1，不能用）。</summary>
        private static double ScaleForRect(Int32Rect rect)
        {
            try
            {
                return CaptureService.DpiScaleForPointStatic(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            }
            catch { return 1; }
        }

        private static void HideHud()
        {
            if (_hud != null)
            {
                try { _hud.Close(); } catch { }
                _hud = null;
            }
            if (_frame != null)
            {
                try { _frame.Close(); } catch { }
                _frame = null;
            }
        }

        private static void InstallHook()
        {
            DisposeHook();
            _hook = new GlobalHook();
            if (!_hook.Install()) Log.Warn("全局钩子安装失败，滚动/录制可能收不到事件");
        }

        private static void DisposeHook()
        {
            if (_hook != null)
            {
                try { _hook.Dispose(); } catch { }
                _hook = null;
            }
        }

        private static void Cleanup()
        {
            _active = false;
            DisposeHook();
            HideHud();
            if (App.Pet != null) App.Pet.ShowPet();
        }

        private static void Say(string text, int ms = 3000)
        {
            try { if (App.Pet != null) App.Pet.Say(text, ms); } catch { }
        }

        // ==================================================================
        // 滚动长图
        // ==================================================================
        private static ScrollStitcher _stitcher;
        private static DispatcherTimer _debounce;
        private static bool _capturing;

        public static void BeginScroll(Int32Rect region)
        {
            try
            {
                if (_active) return;
                _rect = region;
                _active = true;
                if (App.Pet != null) App.Pet.HidePet(false);

                _stitcher = new ScrollStitcher(region.Width, region.Height);
                _scrollWheelEvents = 0;
                _scrollFrames = 0;
                _scrollRows = 0;
                _endStrikes = 0;

                // 第一帧
                var first = ScreenCapture.CaptureBgra(region.X, region.Y, region.Width, region.Height);
                _stitcher.Append(first);

                ShowHud("滚动截图", "在目标窗口里滚动鼠标滚轮；滚到底后按回车完成，Esc 取消");
                InstallHook();
                _hook.Wheel += OnScrollWheel;
                _hook.KeyDown += OnScrollKey;

                _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                _debounce.Tick += (s, e) => { _debounce.Stop(); CaptureScrollFrame(); };
                _debounce.Start();

                Log.Info("长图：开始 " + region.Width + "x" + region.Height);
            }
            catch (Exception ex)
            {
                Log.Error("开始滚动截图失败", ex);
                Cleanup();
                Say("长图没开始成功，看看日志。");
            }
        }

        private static void OnScrollWheel(int dir)
        {
            if (!_active || _debounce == null) return;
            _scrollWheelEvents++;
            Log.Info("长图：收到滚轮 dir=" + dir + " 次数=" + _scrollWheelEvents);
            // 每次滚轮都重置防抖，等画面停稳再抓
            _debounce.Stop();
            _debounce.Start();
        }

        private static int _scrollWheelEvents;
        private static int _scrollFrames;
        private static int _scrollRows;
        private static int _endStrikes;

        private static void CaptureScrollFrame()
        {
            if (!_active || _stitcher == null || _capturing) return;
            _capturing = true;
            try
            {
                var data = ScreenCapture.CaptureBgra(_rect.X, _rect.Y, _rect.Width, _rect.Height);
                var m = _stitcher.Append(data);
                _scrollFrames++;
                if (m.Matched) { _scrollRows += m.NewRows; _endStrikes = 0; }
                else if (m.ReachedEnd) _endStrikes++;
                else _endStrikes = 0;

                Log.Info("长图：抓帧#" + _scrollFrames + " matched=" + m.Matched + " new=" + m.NewRows +
                         " end=" + m.ReachedEnd + " 高度=" + _stitcher.CurrentHeight);

                bool gotSome = _stitcher.CurrentHeight > _rect.Height + 2;
                if (_hud != null)
                {
                    string sub = m.Matched
                        ? ("已拼接 " + _stitcher.CurrentHeight + " px，继续滚动；到底会自动完成，回车也可以")
                        : (m.ReachedEnd
                            ? (gotSome ? "看起来到底了，正在收尾…" : "没检测到滚动：确认区域里的内容会跟着滚轮动")
                            : "等待滚动…（回车完成，Esc 取消）");
                    _hud.SetText("滚动截图 · 已拼接 " + _stitcher.CurrentHeight + " px", sub);
                }

                // 已经拼到内容、又连续两帧没有新内容 → 认为滚到底了，自动收尾（省得非要按回车）
                if (gotSome && _endStrikes >= 2)
                {
                    Log.Info("长图：连续 " + _endStrikes + " 帧无新增，自动完成");
                    FinishScroll();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("滚动抓帧失败: " + ex.Message);
            }
            finally { _capturing = false; }
        }

        private static void OnScrollKey(int vk)
        {
            if (!_active) return;
            if (vk == 13) FinishScroll();          // Enter
            else if (vk == 27) CancelScroll();     // Esc
        }

        private static void FinishScroll()
        {
            int regionHeight = _rect.Height;
            int w = 0, h = 0;
            byte[] bytes = null;
            string path = null;
            string message = "长图已结束。";
            try
            {
                if (_stitcher == null) { Cleanup(); return; }

                if (_stitcher.CurrentHeight <= regionHeight + 2)
                {
                    // 一帧都没长高：说明区域里的内容没跟着滚轮动，直接明确告诉用户，别生成一张"假长图"
                    Log.Info("长图：没有检测到滚动，高度=" + _stitcher.CurrentHeight + " 区域=" + regionHeight);
                    message = "没检测到滚动，长图没生成：确认选择区域里的内容会跟着滚轮一起动。";
                    return;   // finally 里清理
                }

                bytes = _stitcher.Finish(out w, out h);
                if (bytes == null || w <= 0 || h <= 0)
                {
                    message = "没有拼到内容，换个区域再试试。";
                    return;
                }

                var image = ScreenCapture.FromBgra(bytes, w, h);
                path = ScreenCapture.NewImagePath("长图");
                ScreenCapture.SavePng(image, path);
                try { Clipboard.SetImage(image); } catch { }
                Log.Info("长图完成: " + path + " " + w + "x" + h);
                message = "长图拼好了（" + h + " px），已保存并复制。";
            }
            catch (Exception ex)
            {
                Log.Error("完成滚动截图失败", ex);
                message = "长图生成失败，看看日志。";
                path = null;
            }
            finally
            {
                if (_stitcher != null) { try { _stitcher.Dispose(); } catch { } _stitcher = null; }
                Cleanup();
                // 先清理（区域框/宠物都恢复）再说话，否则气泡是看不见的
                Say(message, 3600);
                UI.Toast.Show("滚动截图", message, path != null ? UI.Toast.Info : UI.Toast.Warning);
            }

            if (path != null)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                }
                catch { }
            }
        }

        private static void CancelScroll()
        {
            if (_stitcher != null) { try { _stitcher.Dispose(); } catch { } _stitcher = null; }
            Cleanup();
            Say("取消了。", 1600);
        }

        // ==================================================================
        // GIF 录制
        // ==================================================================
        private static DispatcherTimer _gifTimer;
        private static List<byte[]> _gifFrames;
        private static DateTime _gifStart;
        private static long _gifBytes;
        private const int GifFps = 10;
        private const int GifMaxSeconds = 15;
        private const long GifMaxBytes = 220L * 1024 * 1024;

        public static void BeginGif(Int32Rect region)
        {
            try
            {
                if (_active) return;
                _rect = region;
                _active = true;
                if (App.Pet != null) App.Pet.HidePet(false);

                _gifFrames = new List<byte[]>();
                _gifBytes = 0;
                _gifStart = DateTime.Now;

                ShowHud("GIF 录制 · 0.0s", "最长 15 秒；按回车或点「完成」结束，Esc 取消");
                InstallHook();
                _hook.KeyDown += OnGifKey;

                _gifTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000 / GifFps) };
                _gifTimer.Tick += (s, e) => CaptureGifFrame();
                _gifTimer.Start();

                Log.Info("GIF：开始录制 " + region.Width + "x" + region.Height);
            }
            catch (Exception ex)
            {
                Log.Error("开始 GIF 录制失败", ex);
                Cleanup();
                Say("录制没开始成功，看看日志。");
            }
        }

        private static void CaptureGifFrame()
        {
            if (!_active) return;
            try
            {
                double sec = (DateTime.Now - _gifStart).TotalSeconds;
                if (sec >= GifMaxSeconds || _gifBytes >= GifMaxBytes)
                {
                    FinishGif();
                    return;
                }
                var data = ScreenCapture.CaptureBgra(_rect.X, _rect.Y, _rect.Width, _rect.Height);
                _gifFrames.Add(data);
                _gifBytes += data.Length;
                if (_hud != null && _gifFrames.Count % 5 == 0)
                    _hud.SetText("GIF 录制 · " + sec.ToString("0.0") + "s",
                        _gifFrames.Count + " 帧 · " + (_gifBytes / 1048576.0).ToString("0.0") + " MB · 回车完成");
            }
            catch (Exception ex)
            {
                Log.Warn("GIF 抓帧失败: " + ex.Message);
                FinishGif();
            }
        }

        private static void OnGifKey(int vk)
        {
            if (!_active) return;
            if (vk == 13) FinishGif();
            else if (vk == 27) CancelGif();
        }

        private static void FinishGif()
        {
            var frames = _gifFrames;
            _gifFrames = null;
            try
            {
                if (_gifTimer != null) { _gifTimer.Stop(); _gifTimer = null; }
                if (frames == null || frames.Count == 0)
                {
                    Say("一帧都没录到。");
                    Cleanup();
                    return;
                }
                var path = Path.Combine(ScreenCapture.DefaultSaveDir(),
                    "录屏-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".gif");
                GifEncoder.Encode(path, frames, _rect.Width, _rect.Height, 1000 / GifFps, true);
                Log.Info("GIF 完成: " + path + " " + frames.Count + " 帧");
                Say("GIF 录好了，已保存。", 3600);
                RevealInExplorer(path);
            }
            catch (Exception ex)
            {
                Log.Error("导出 GIF 失败", ex);
                Say("GIF 导出失败，看看日志。");
            }
            finally
            {
                Cleanup();
            }
        }

        private static void CancelGif()
        {
            _gifFrames = null;
            if (_gifTimer != null) { _gifTimer.Stop(); _gifTimer = null; }
            Cleanup();
            Say("取消了。", 1600);
        }

        private static void RevealInExplorer(string path)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"");
                psi.UseShellExecute = true;
                System.Diagnostics.Process.Start(psi);
            }
            catch { }
        }
    }
}
