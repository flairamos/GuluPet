using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GuluPet.Core
{
    /// <summary>轻量 JSON 持久化：串行写入 + 原子替换 + 损坏回退到 .bak，避免半写文件导致数据丢失。</summary>
    public static class Json
    {
        public static readonly JsonSerializerOptions Options = CreateOptions();

        // 同一路径的写入必须串行，否则两次 Save 会争抢同一个 .tmp（后台任务 + UI 线程同时写）
        private static readonly object SaveGate = new object();

        private static JsonSerializerOptions CreateOptions()
        {
            var o = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                DefaultIgnoreCondition = JsonIgnoreCondition.Never
            };
            o.Converters.Add(new JsonStringEnumConverter());
            return o;
        }

        public static T Load<T>(string path, T fallback) where T : class
        {
            var value = TryLoadFile<T>(path);
            if (value != null) return value;

            // 主文件不可用（不存在/损坏）时尝试上一次的备份
            var bak = path + ".bak";
            if (File.Exists(bak))
            {
                var fromBak = TryLoadFile<T>(bak);
                if (fromBak != null)
                {
                    Log.Warn("主数据文件不可用，已从备份恢复: " + path);
                    try { File.Copy(bak, path, true); } catch { }
                    return fromBak;
                }
            }

            if (File.Exists(path)) TryBackupCorrupt(path);
            return fallback;
        }

        private static T TryLoadFile<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                var text = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(text)) return null;
                return JsonSerializer.Deserialize<T>(text, Options);
            }
            catch (Exception ex)
            {
                Log.Warn("读取 JSON 失败: " + path + " -> " + ex.Message);
                return null;
            }
        }

        public static T LoadFromText<T>(string text) where T : class
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                return JsonSerializer.Deserialize<T>(text, Options);
            }
            catch (Exception ex)
            {
                Log.Warn("解析 JSON 文本失败: " + ex.Message);
                return null;
            }
        }

        public static T LoadValue<T>(string path, T fallback) where T : struct
        {
            try
            {
                if (!File.Exists(path)) return fallback;
                var text = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(text)) return fallback;
                return JsonSerializer.Deserialize<T>(text, Options);
            }
            catch { return fallback; }
        }

        public static bool Save<T>(string path, T value)
        {
            lock (SaveGate)
            {
                try
                {
                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                    var json = JsonSerializer.Serialize(value, Options);
                    var tmp = path + "." + System.Threading.Thread.CurrentThread.ManagedThreadId + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));

                    if (File.Exists(path))
                    {
                        var bak = path + ".bak";
                        try
                        {
                            if (File.Exists(bak)) File.Delete(bak);
                            File.Copy(path, bak, true);
                        }
                        catch { }
                    }
                    File.Move(tmp, path, true);
                    return true;
                }
                catch (Exception ex)
                {
                    Log.Warn("写入 JSON 失败: " + path + " -> " + ex.Message);
                    try
                    {
                        var tmp = path + "." + System.Threading.Thread.CurrentThread.ManagedThreadId + ".tmp";
                        if (File.Exists(tmp)) File.Delete(tmp);
                    }
                    catch { }
                    return false;
                }
            }
        }

        public static T Clone<T>(T value)
        {
            try { return JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options); }
            catch { return value; }
        }

        private static void TryBackupCorrupt(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                var bak = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                File.Move(path, bak, true);
            }
            catch { }
        }
    }
}
