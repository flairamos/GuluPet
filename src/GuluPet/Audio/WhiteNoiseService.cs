using System;
using System.IO;
using System.Media;
using GuluPet.Core;

namespace GuluPet.Audio
{
    /// <summary>
    /// 白噪音：程序内合成一段"雨声"WAV 循环播放，不打包任何音频素材、不联网。
    /// 用首尾交叉淡化保证循环无缝；音量在生成时缩放，避免播放器不支持音量控制。
    /// </summary>
    public static class WhiteNoiseService
    {
        private const int SampleRate = 44100;
        private const int LoopSeconds = 4;
        private const double FadeSeconds = 0.5;

        private static SoundPlayer _player;
        private static MemoryStream _stream;
        private static double _volume = 0.35;

        public static bool IsPlaying { get { return _player != null; } }

        public static void Start(double volume = 0.35)
        {
            try
            {
                Stop();
                _volume = Math.Max(0.05, Math.Min(1.0, volume));
                var wav = BuildRainWav(_volume);
                _stream = new MemoryStream(wav);
                _player = new SoundPlayer(_stream);
                _player.PlayLooping();
                Log.Info("白噪音开始播放，音量 " + _volume.ToString("0.00"));
            }
            catch (Exception ex)
            {
                Log.Warn("播放白噪音失败: " + ex.Message);
                Stop();
            }
        }

        public static void Stop()
        {
            try
            {
                if (_player != null) { _player.Stop(); _player.Dispose(); }
            }
            catch { }
            _player = null;
            try { if (_stream != null) { _stream.Dispose(); _stream = null; } } catch { }
        }

        public static void Toggle(double volume = 0.35)
        {
            if (IsPlaying) Stop();
            else Start(volume);
        }

        /// <summary>合成一段可无缝循环的雨声（16bit 单声道 WAV）。</summary>
        public static byte[] BuildRainWav(double volume)
        {
            int loop = SampleRate * LoopSeconds;
            int fade = (int)(SampleRate * FadeSeconds);
            int total = loop + fade;
            var samples = new double[total];

            var rnd = new Random(20261202);
            double low = 0;          // 低通状态
            const double a = 0.22;   // 低通系数：越小越闷

            for (int i = 0; i < total; i++)
            {
                double white = rnd.NextDouble() * 2.0 - 1.0;
                low += a * (white - low);
                // 低频雨幕 + 一点高频沙沙声
                double s = low * 1.25 + white * 0.18;

                // 缓慢起伏（周期取 loop 的整数分频，保证循环处连续）
                double mod = 0.86 + 0.14 * Math.Sin(2 * Math.PI * 3.0 * i / loop);
                samples[i] = s * mod;
            }

            // 把尾巴交叉淡入到开头，消除循环接缝
            for (int i = 0; i < fade; i++)
            {
                double t = (double)i / fade;
                samples[i] = samples[i] * t + samples[loop + i] * (1 - t);
            }

            // 归一化到目标音量
            double peak = 0.0001;
            for (int i = 0; i < loop; i++) peak = Math.Max(peak, Math.Abs(samples[i]));
            double gain = (volume * 32767.0) / peak;

            var pcm = new byte[loop * 2];
            for (int i = 0; i < loop; i++)
            {
                short v = (short)Math.Max(-32767, Math.Min(32767, samples[i] * gain));
                pcm[i * 2] = (byte)(v & 0xFF);
                pcm[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
            }

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                int dataBytes = pcm.Length;
                w.Write(new[] { 'R', 'I', 'F', 'F' });
                w.Write(36 + dataBytes);
                w.Write(new[] { 'W', 'A', 'V', 'E' });
                w.Write(new[] { 'f', 'm', 't', ' ' });
                w.Write(16);
                w.Write((short)1);              // PCM
                w.Write((short)1);              // 单声道
                w.Write(SampleRate);
                w.Write(SampleRate * 2);        // 字节率
                w.Write((short)2);              // 块对齐
                w.Write((short)16);             // 位深
                w.Write(new[] { 'd', 'a', 't', 'a' });
                w.Write(dataBytes);
                w.Write(pcm);
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
