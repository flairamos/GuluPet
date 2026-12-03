using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Windows.Media.Imaging;
using GuluPet.Core;

namespace GuluPet.Pet
{
    /// <summary>
    /// 形象包导入：zip 里必须有一份声明式 skin.json + 图片帧。
    /// 安全约束（对应 PRD 5.3）：只解析图片与 JSON，不执行任何脚本；
    /// 拦截路径穿越与可执行文件；单包体积与帧数都有上限。
    /// </summary>
    public static class SkinPacks
    {
        private const long MaxUncompressedBytes = 80L * 1024 * 1024;
        private const int MaxEntries = 600;
        private const int MaxImageSide = 1024;

        private static readonly string[] BlockedExtensions =
        {
            ".exe", ".dll", ".bat", ".cmd", ".ps1", ".psm1", ".js", ".jse", ".vbs", ".vbe",
            ".scr", ".msi", ".lnk", ".com", ".cpl", ".hta", ".wsf", ".jar"
        };

        public class ImportResult
        {
            public bool Ok { get; set; }
            public string Message { get; set; }
            public Skin Skin { get; set; }
        }

        /// <summary>已安装的外部形象（扫描 %AppData%\GuluPet\skins）。</summary>
        public static List<Skin> LoadInstalled()
        {
            var list = new List<Skin>();
            try
            {
                if (!Directory.Exists(AppPaths.SkinsDir)) return list;
                foreach (var dir in Directory.GetDirectories(AppPaths.SkinsDir))
                {
                    var jsonPath = Path.Combine(dir, "skin.json");
                    if (!File.Exists(jsonPath)) continue;
                    try
                    {
                        var skin = Skin.LoadFromJson(File.ReadAllText(jsonPath), dir);
                        if (skin == null) continue;
                        if (string.IsNullOrEmpty(skin.Id)) skin.Id = Path.GetFileName(dir);
                        skin.IsExternal = true;
                        skin.BaseDir = dir;
                        list.Add(skin);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("加载外部形象失败 " + dir + " : " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("扫描形象包目录失败: " + ex.Message);
            }
            return list;
        }

        public static ImportResult Import(string zipPath)
        {
            return ImportCore(zipPath, true);
        }

        /// <summary>只校验、不安装（形象工坊与 --check-skin 用）。</summary>
        public static ImportResult Validate(string zipPath)
        {
            return ImportCore(zipPath, false);
        }

        private static ImportResult ImportCore(string zipPath, bool install)
        {
            var result = new ImportResult();
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            {
                result.Message = "文件不存在";
                return result;
            }

            string tempDir = Path.Combine(AppPaths.Root, "skins-tmp-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    if (zip.Entries.Count == 0) { result.Message = "压缩包是空的"; return result; }
                    if (zip.Entries.Count > MaxEntries) { result.Message = "压缩包里文件太多了"; return result; }

                    long total = 0;
                    foreach (var e in zip.Entries)
                    {
                        var name = (e.FullName ?? "").Replace('\\', '/');
                        if (name.Length == 0) continue;
                        if (name.Contains("..")) { result.Message = "压缩包里有非法路径"; return result; }
                        if (name.StartsWith("/") || name.Contains(":")) { result.Message = "压缩包里有非法路径"; return result; }
                        var ext = Path.GetExtension(name).ToLowerInvariant();
                        if (BlockedExtensions.Contains(ext))
                        {
                            result.Message = "形象包不允许包含可执行文件（" + Path.GetFileName(name) + "）";
                            return result;
                        }
                        total += e.Length;
                        if (total > MaxUncompressedBytes) { result.Message = "形象包太大了（解压后超过 80MB）"; return result; }
                    }

                    // 找 skin.json（根目录，或只套了一层文件夹）
                    var entry = zip.Entries.FirstOrDefault(e =>
                        string.Equals(e.FullName.Replace('\\', '/'), "skin.json", StringComparison.OrdinalIgnoreCase))
                        ?? zip.Entries.FirstOrDefault(e =>
                            e.FullName.Replace('\\', '/').EndsWith("/skin.json", StringComparison.OrdinalIgnoreCase)
                            && e.FullName.Replace('\\', '/').Count(ch => ch == '/') == 1);
                    if (entry == null) { result.Message = "没有找到 skin.json（形象包根目录需要它）"; return result; }

                    string prefix = entry.FullName.Replace('\\', '/');
                    prefix = prefix.Substring(0, prefix.Length - "skin.json".Length);

                    Directory.CreateDirectory(tempDir);
                    foreach (var e in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(e.Name)) continue;      // 目录项
                        var rel = e.FullName.Replace('\\', '/');
                        if (!rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                        rel = rel.Substring(prefix.Length);
                        if (rel.Length == 0) continue;
                        var dest = Path.Combine(tempDir, rel.Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        e.ExtractToFile(dest, true);
                    }
                }

                var jsonPath = Path.Combine(tempDir, "skin.json");
                if (!File.Exists(jsonPath)) { result.Message = "形象包结构不完整"; return result; }

                Skin skin;
                try
                {
                    skin = Skin.LoadFromJson(File.ReadAllText(jsonPath), null);
                }
                catch (Exception ex)
                {
                    result.Message = "skin.json 解析失败：" + ex.Message;
                    return result;
                }
                if (skin == null || string.IsNullOrWhiteSpace(skin.Name))
                {
                    result.Message = "skin.json 缺少必要字段（name / states）";
                    return result;
                }
                if (skin.States == null || skin.States.Count == 0)
                {
                    result.Message = "形象包没有声明任何动画状态";
                    return result;
                }
                if (!skin.States.ContainsKey("idle"))
                {
                    result.Message = "形象包缺少 idle 状态";
                    return result;
                }

                // 逐帧校验：存在、可解码、尺寸合理
                int frames = 0;
                foreach (var kv in skin.States)
                {
                    var st = kv.Value;
                    if (st.Frames == null || st.Frames.Length == 0)
                    {
                        result.Message = "状态 " + kv.Key + " 没有帧";
                        return result;
                    }
                    foreach (var f in st.Frames)
                    {
                        var path = Path.Combine(tempDir, f.Replace('/', '\\'));
                        if (!File.Exists(path)) { result.Message = "缺少图片：" + f; return result; }
                        frames++;
                        if (frames > 400) { result.Message = "帧数过多"; return result; }
                        if (!ValidateImage(path, out var why))
                        {
                            result.Message = "图片有问题（" + f + "）：" + why;
                            return result;
                        }
                    }
                }

                // 只校验：直接返回解析结果，不落地
                if (!install)
                {
                    skin.IsExternal = true;
                    skin.BaseDir = tempDir;
                    result.Ok = true;
                    result.Skin = skin;
                    result.Message = "校验通过：" + skin.Name + "（" + skin.States.Count + " 个状态，" + frames + " 帧）";
                    return result;
                }

                // 生成不与内置冲突的目录名
                string baseId = Slug(skin.Id, skin.Name);
                string finalId = baseId;
                int n = 2;
                while (SkinLibrary.All().Any(s => string.Equals(s.Id, finalId, StringComparison.OrdinalIgnoreCase)) ||
                       Directory.Exists(Path.Combine(AppPaths.SkinsDir, finalId)))
                {
                    finalId = baseId + "-" + n++;
                }

                var targetDir = Path.Combine(AppPaths.SkinsDir, finalId);
                Directory.CreateDirectory(targetDir);
                CopyDir(tempDir, targetDir);

                // 把 id 写回清单，避免后续加载对不上
                try
                {
                    var doc = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(jsonPath));
                    var dict = doc ?? new Dictionary<string, JsonElement>();
                    var text = File.ReadAllText(Path.Combine(targetDir, "skin.json"));
                    text = System.Text.RegularExpressions.Regex.Replace(text,
                        "\"id\"\\s*:\\s*\"[^\"]*\"", "\"id\": \"" + finalId + "\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    File.WriteAllText(Path.Combine(targetDir, "skin.json"), text, System.Text.Encoding.UTF8);
                }
                catch (Exception ex) { Log.Warn("回写形象包 id 失败: " + ex.Message); }

                SkinLibrary.ReloadExternal();
                var loaded = SkinLibrary.Get(finalId);
                if (loaded == null)
                {
                    result.Message = "导入后加载失败，请检查图片与清单";
                    return result;
                }

                result.Ok = true;
                result.Skin = loaded;
                result.Message = "导入成功：" + skin.Name + "（" + frames + " 帧）";
                Log.Info("形象包导入成功: " + zipPath + " -> " + finalId);
                return result;
            }
            catch (InvalidDataException)
            {
                result.Message = "不是有效的 zip 文件";
                return result;
            }
            catch (Exception ex)
            {
                Log.Error("形象包导入失败", ex);
                result.Message = "导入失败：" + ex.Message;
                return result;
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        public static bool Remove(Skin skin, out string message)
        {
            message = null;
            if (skin == null || !skin.IsExternal || string.IsNullOrEmpty(skin.BaseDir))
            {
                message = "内置形象不能删除";
                return false;
            }
            try
            {
                if (Directory.Exists(skin.BaseDir)) Directory.Delete(skin.BaseDir, true);
                SkinLibrary.ReloadExternal();
                message = "已删除形象：" + skin.Name;
                return true;
            }
            catch (Exception ex)
            {
                message = "删除失败：" + ex.Message;
                return false;
            }
        }

        private static bool ValidateImage(string path, out string why)
        {
            why = null;
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);
                    if (decoder.Frames.Count == 0) { why = "空图片"; return false; }
                    var f = decoder.Frames[0];
                    if (f.PixelWidth < 16 || f.PixelHeight < 16) { why = "图片太小"; return false; }
                    if (f.PixelWidth > MaxImageSide || f.PixelHeight > MaxImageSide)
                    {
                        why = "图片太大（最长边需 ≤ " + MaxImageSide + "）";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                why = ex.Message;
                return false;
            }
        }

        private static string Slug(string id, string name)
        {
            var raw = string.IsNullOrWhiteSpace(id) ? name : id;
            var sb = new System.Text.StringBuilder();
            foreach (var ch in raw)
            {
                if (char.IsLetterOrDigit(ch) && ch < 128) sb.Append(char.ToLowerInvariant(ch));
                else if (ch == '-' || ch == '_') sb.Append(ch);
            }
            var s = sb.ToString().Trim('-', '_');
            if (s.Length == 0) s = "pack";
            if (s.Length > 32) s = s.Substring(0, 32);
            return "x-" + s;
        }

        private static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = file.Substring(from.Length).TrimStart('\\');
                var dest = Path.Combine(to, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(file, dest, true);
            }
        }
    }
}
