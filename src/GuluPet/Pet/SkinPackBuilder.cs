using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Media.Imaging;
using GuluPet.Core;

namespace GuluPet.Pet
{
    /// <summary>
    /// 形象工坊的打包器：扫一个文件夹里的 PNG，按"状态_序号"的前缀归类，
    /// 生成合法的形象包 zip（SkinPacks 那套格式）。
    /// </summary>
    public class PackDraft
    {
        public string Id = "my-skin";
        public string Name = "我的形象";
        public string Description = "用咕噜形象工坊打包的形象。";
        public int Canvas = 512;
        /// <summary>状态名 → 帧文件绝对路径（已排序）。</summary>
        public Dictionary<string, List<string>> States = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        public List<string> Ignored = new List<string>();

        public int FrameCount
        {
            get { int n = 0; foreach (var kv in States) n += kv.Value.Count; return n; }
        }
    }

    public static class SkinPackBuilder
    {
        /// <summary>官方支持的状态（也是工坊里的展示顺序）。</summary>
        public static readonly string[] StandardStates =
            { "idle", "walk", "sleep", "wake", "happy", "eat", "alarm", "drag", "sad", "jump" };

        public static readonly Dictionary<string, int> DefaultFps = new Dictionary<string, int>
        {
            { "idle", 8 }, { "walk", 10 }, { "sleep", 3 }, { "wake", 10 }, { "happy", 10 },
            { "eat", 10 }, { "alarm", 10 }, { "drag", 8 }, { "sad", 6 }, { "jump", 12 }
        };

        /// <summary>扫描文件夹并按前缀归类。</summary>
        public static PackDraft Scan(string folder)
        {
            var draft = new PackDraft();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return draft;

            int maxSide = 0;
            foreach (var file in Directory.GetFiles(folder, "*.png"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var state = StateOf(name);
                if (state == null) { draft.Ignored.Add(Path.GetFileName(file)); continue; }

                List<string> list;
                if (!draft.States.TryGetValue(state, out list))
                {
                    list = new List<string>();
                    draft.States[state] = list;
                }
                list.Add(file);

                try
                {
                    using (var fs = File.OpenRead(file))
                    {
                        var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        if (dec.Frames.Count > 0)
                            maxSide = Math.Max(maxSide, Math.Max(dec.Frames[0].PixelWidth, dec.Frames[0].PixelHeight));
                    }
                }
                catch { }
            }

            foreach (var kv in draft.States) kv.Value.Sort(StringComparer.OrdinalIgnoreCase);
            draft.Canvas = maxSide > 0 ? maxSide : 512;
            return draft;
        }

        /// <summary>idle_00.png / idle-1.png / idle.png → idle；不认识的前缀返回 null。</summary>
        public static string StateOf(string fileNameWithoutExt)
        {
            if (string.IsNullOrEmpty(fileNameWithoutExt)) return null;
            var lower = fileNameWithoutExt.ToLowerInvariant();
            foreach (var st in StandardStates)
            {
                if (lower == st) return st;
                if (lower.StartsWith(st + "_") || lower.StartsWith(st + "-") || lower.StartsWith(st + ".")) return st;
                if (lower.StartsWith(st) && lower.Length > st.Length && char.IsDigit(lower[st.Length])) return st;
            }
            return null;
        }

        /// <summary>生成 zip；返回 null 表示成功，否则是错误信息。</summary>
        public static string BuildZip(PackDraft draft, string zipPath)
        {
            if (draft == null || draft.States.Count == 0) return "没有可打包的帧（文件名要以 idle_ / walk_ 这类前缀开头）";
            if (!draft.States.ContainsKey("idle")) return "缺少 idle 状态的帧";

            try
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
                using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    var json = BuildJson(draft);
                    var entry = zip.CreateEntry("skin.json", CompressionLevel.Optimal);
                    using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                        w.Write(json);

                    foreach (var kv in draft.States)
                    {
                        foreach (var file in kv.Value)
                            zip.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.Optimal);
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                Log.Warn("打包形象失败: " + ex.Message);
                return ex.Message;
            }
        }

        public static string BuildJson(PackDraft draft)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"id\": \"" + Escape(draft.Id) + "\",");
            sb.AppendLine("  \"name\": \"" + Escape(draft.Name) + "\",");
            sb.AppendLine("  \"description\": \"" + Escape(draft.Description) + "\",");
            sb.AppendLine("  \"version\": 1,");
            sb.AppendLine("  \"canvas\": { \"width\": " + draft.Canvas + ", \"height\": " + draft.Canvas + " },");
            sb.AppendLine("  \"display\": { \"width\": 208, \"height\": 208 },");
            sb.AppendLine("  \"anchor\": { \"x\": " + (draft.Canvas / 2) + ", \"y\": " + (int)(draft.Canvas * 0.898) + " },");
            sb.AppendLine("  \"hitAreas\": {");
            sb.AppendLine("    \"head\": { \"x\": 0.22, \"y\": 0.10, \"w\": 0.56, \"h\": 0.36 },");
            sb.AppendLine("    \"body\": { \"x\": 0.20, \"y\": 0.44, \"w\": 0.60, \"h\": 0.40 },");
            sb.AppendLine("    \"tail\": { \"x\": 0.62, \"y\": 0.52, \"w\": 0.36, \"h\": 0.34 }");
            sb.AppendLine("  },");
            sb.AppendLine("  \"states\": {");

            var states = new List<string>();
            foreach (var st in StandardStates) if (draft.States.ContainsKey(st)) states.Add(st);
            foreach (var kv in draft.States) if (!states.Contains(kv.Key)) states.Add(kv.Key);

            for (int i = 0; i < states.Count; i++)
            {
                var st = states[i];
                int fps;
                if (!DefaultFps.TryGetValue(st, out fps)) fps = 10;
                bool loop = st != "jump" && st != "wake";
                sb.Append("    \"").Append(st).Append("\": { \"fps\": ").Append(fps)
                  .Append(", \"loop\": ").Append(loop ? "true" : "false").Append(", \"frames\": [");
                var files = draft.States[st];
                for (int f = 0; f < files.Count; f++)
                {
                    if (f > 0) sb.Append(", ");
                    sb.Append('"').Append(Path.GetFileName(files[f])).Append('"');
                }
                sb.Append("] }").AppendLine(i == states.Count - 1 ? "" : ",");
            }
            sb.AppendLine("  }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string Escape(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
