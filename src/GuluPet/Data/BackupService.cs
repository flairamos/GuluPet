using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using GuluPet.Core;

namespace GuluPet.Data
{
    /// <summary>
    /// 本地备份与迁移：把配置 / 养成 / 闹钟 / 番茄 / 待办 / 快捷目录 / 外部形象打成一个包，
    /// 可选口令加密（PBKDF2 + AES-GCM），全程不经过任何服务器。
    ///
    /// 文件格式：
    ///   未加密 = 普通 zip（内有 manifest.json 与 data/…）
    ///   加密   = "GPBK1" + 16B salt + 12B iv + 16B tag + AES-GCM 密文（密文就是上面那个 zip）
    /// </summary>
    public static class BackupService
    {
        private static readonly byte[] Magic = { (byte)'G', (byte)'P', (byte)'B', (byte)'K', (byte)'1' };
        private const int SaltSize = 16;
        private const int IvSize = 12;
        private const int TagSize = 16;
        private const int Pbkdf2Rounds = 100000;

        /// <summary>参与备份的数据文件（相对数据根目录）。</summary>
        private static readonly string[] DataFiles =
        {
            "settings.json", "petstate.json", "alarms.json", "focus.json",
            "quickfolders.json", "stash.json", "todos.json", "chathistory.json"
        };

        public class Result
        {
            public bool Ok;
            public string Message;
            public int Files;
        }

        /// <summary>导出备份。root 为空时用当前数据目录。</summary>
        public static Result Export(string outPath, string password, bool includeStashFiles, string root = null)
        {
            var r = new Result();
            root = string.IsNullOrEmpty(root) ? AppPaths.Root : root;
            try
            {
                var zipBytes = BuildZip(root, includeStashFiles, out int files);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));

                if (string.IsNullOrEmpty(password))
                {
                    File.WriteAllBytes(outPath, zipBytes);
                }
                else
                {
                    using (var fs = File.Create(outPath))
                        WriteEncrypted(fs, zipBytes, password);
                }

                r.Ok = true;
                r.Files = files;
                r.Message = "已导出 " + files + " 个文件，约 " + Math.Round(zipBytes.Length / 1024.0, 0) + " KB" +
                            (string.IsNullOrEmpty(password) ? "（未加密）" : "（已加密）");
                Log.Info("备份导出: " + outPath + " " + r.Message);
                return r;
            }
            catch (Exception ex)
            {
                Log.Error("导出备份失败", ex);
                r.Message = "导出失败：" + ex.Message;
                return r;
            }
        }

        /// <summary>
        /// 把 zip 条目里的相对路径解析到 baseDir 之内；任何越界（绝对路径、..、盘符）都判为非法。
        /// 导入别人发来的备份包时，这是唯一挡得住"写到你任意可写目录"的地方。
        /// </summary>
        private static bool TryResolveInside(string baseDir, string relative, out string fullPath)
        {
            fullPath = null;
            try
            {
                if (string.IsNullOrWhiteSpace(relative)) return false;
                if (Path.IsPathRooted(relative)) return false;
                if (relative.IndexOf(':') >= 0) return false;

                string rootFull = Path.GetFullPath(baseDir);
                if (!rootFull.EndsWith("\\")) rootFull += "\\";

                string candidate = Path.GetFullPath(Path.Combine(rootFull, relative));
                if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false;

                fullPath = candidate;
                return true;
            }
            catch { return false; }
        }

        /// <summary>导入备份：先把当前数据自动备份一份，再覆盖。</summary>
        public static Result Import(string path, string password, string root = null, bool autoBackup = true)
        {
            var r = new Result();
            root = string.IsNullOrEmpty(root) ? AppPaths.Root : root;
            try
            {
                var raw = File.ReadAllBytes(path);
                byte[] zipBytes;
                if (IsEncrypted(raw))
                {
                    if (string.IsNullOrEmpty(password))
                    {
                        r.Message = "这个备份有口令，请填写口令后再导入。";
                        return r;
                    }
                    zipBytes = ReadEncrypted(raw, password);
                    if (zipBytes == null)
                    {
                        r.Message = "口令不对，或者备份文件损坏。";
                        return r;
                    }
                }
                else zipBytes = raw;

                // 先校验 manifest
                using (var ms = new MemoryStream(zipBytes))
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
                {
                    var manifest = zip.GetEntry("manifest.json");
                    if (manifest == null)
                    {
                        r.Message = "这不是有效的咕噜备份（缺少 manifest.json）。";
                        return r;
                    }
                    string text;
                    using (var sr = new StreamReader(manifest.Open(), Encoding.UTF8)) text = sr.ReadToEnd();
                    int version = 1;
                    var m = System.Text.RegularExpressions.Regex.Match(text, "\"schemaVersion\"\\s*:\\s*(\\d+)");
                    if (m.Success) int.TryParse(m.Groups[1].Value, out version);
                    if (version > 1)
                    {
                        r.Message = "备份来自更新的版本（schema " + version + "），当前程序读不了。";
                        return r;
                    }

                    // 自动备份当前数据（失败不阻断）
                    try
                    {
                        if (!autoBackup) { /* 自检等场景不需要 */ }
                        else
                        {
                            var auto = Path.Combine(AppPaths.BackupDir, "auto-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".gpbak");
                            Directory.CreateDirectory(AppPaths.BackupDir);
                            File.WriteAllBytes(auto, BuildZip(root, true, out int _));
                            Log.Info("导入前已自动备份当前数据: " + auto);
                        }
                    }
                    catch (Exception ex) { Log.Warn("自动备份失败（继续导入）: " + ex.Message); }

                    int files = 0;
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
                        {
                            var rel = entry.FullName.Substring(5).Replace('/', '\\');
                            if (!TryResolveInside(root, rel, out string dest)) throw new InvalidDataException("备份包里有非法路径: " + entry.FullName);
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            entry.ExtractToFile(dest, true);
                            files++;
                        }
                        else if (entry.FullName.StartsWith("stash/", StringComparison.OrdinalIgnoreCase))
                        {
                            var rel = entry.FullName.Substring(6).Replace('/', '\\');
                            if (rel.Length == 0 || rel.EndsWith("\\")) continue;
                            if (!TryResolveInside(AppPaths.StashDir, rel, out string dest)) throw new InvalidDataException("备份包里有非法路径: " + entry.FullName);
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            entry.ExtractToFile(dest, true);
                            files++;
                        }
                    }
                    r.Ok = true;
                    r.Files = files;
                    r.Message = "已恢复 " + files + " 个文件。建议重启咕噜桌宠让设置完全生效。";
                    Log.Info("备份导入: " + path + " " + r.Message);
                    return r;
                }
            }
            catch (Exception ex)
            {
                Log.Error("导入备份失败", ex);
                r.Message = "导入失败：" + ex.Message;
                return r;
            }
        }

        public static bool IsEncrypted(byte[] head)
        {
            if (head == null || head.Length < Magic.Length) return false;
            for (int i = 0; i < Magic.Length; i++) if (head[i] != Magic[i]) return false;
            return true;
        }

        public static bool IsEncryptedFile(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var buf = new byte[Magic.Length];
                    if (fs.Read(buf, 0, buf.Length) < buf.Length) return false;
                    return IsEncrypted(buf);
                }
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------
        private static byte[] BuildZip(string root, bool includeStash, out int files)
        {
            files = 0;
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    foreach (var name in DataFiles)
                    {
                        var src = Path.Combine(root, name);
                        if (!File.Exists(src)) continue;
                        zip.CreateEntryFromFile(src, "data/" + name, CompressionLevel.Optimal);
                        files++;
                    }

                    // 外部形象包（内置形象在程序集里，不用备份）
                    var skins = Path.Combine(root, "skins");
                    if (Directory.Exists(skins))
                    {
                        foreach (var file in Directory.GetFiles(skins, "*", SearchOption.AllDirectories))
                        {
                            var rel = file.Substring(skins.Length).TrimStart('\\').Replace('\\', '/');
                            zip.CreateEntryFromFile(file, "data/skins/" + rel, CompressionLevel.Optimal);
                            files++;
                        }
                    }

                    if (includeStash)
                    {
                        var stash = AppPaths.StashDir;
                        if (Directory.Exists(stash))
                        {
                            foreach (var file in Directory.GetFiles(stash, "*", SearchOption.AllDirectories))
                            {
                                var rel = file.Substring(stash.Length).TrimStart('\\').Replace('\\', '/');
                                zip.CreateEntryFromFile(file, "stash/" + rel, CompressionLevel.Optimal);
                                files++;
                            }
                        }
                    }

                    var manifest = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                    using (var w = new StreamWriter(manifest.Open(), new UTF8Encoding(false)))
                    {
                        w.Write("{\n");
                        w.Write("  \"app\": \"GuluPet\",\n");
                        w.Write("  \"schemaVersion\": 1,\n");
                        w.Write("  \"version\": \"" + App.VersionText + "\",\n");
                        w.Write("  \"exportedAt\": \"" + DateTime.Now.ToString("o") + "\",\n");
                        w.Write("  \"includeStash\": " + (includeStash ? "true" : "false") + ",\n");
                        w.Write("  \"files\": " + files + "\n");
                        w.Write("}\n");
                    }
                }
                return ms.ToArray();
            }
        }

        private static void WriteEncrypted(Stream output, byte[] plain, string password)
        {
            var salt = new byte[SaltSize];
            var iv = new byte[IvSize];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(salt);
                rng.GetBytes(iv);
            }

            byte[] key = DeriveKey(password, salt);
            var cipher = new byte[plain.Length];
            var tag = new byte[TagSize];
            using (var aes = new AesGcm(key, TagSize))
                aes.Encrypt(iv, plain, cipher, tag);

            output.Write(Magic, 0, Magic.Length);
            output.Write(salt, 0, salt.Length);
            output.Write(iv, 0, iv.Length);
            output.Write(tag, 0, tag.Length);
            output.Write(cipher, 0, cipher.Length);

            Array.Clear(key, 0, key.Length);
        }

        private static byte[] ReadEncrypted(byte[] data, string password)
        {
            int header = Magic.Length + SaltSize + IvSize + TagSize;
            if (data.Length <= header) return null;
            var salt = new byte[SaltSize];
            var iv = new byte[IvSize];
            var tag = new byte[TagSize];
            Buffer.BlockCopy(data, Magic.Length, salt, 0, SaltSize);
            Buffer.BlockCopy(data, Magic.Length + SaltSize, iv, 0, IvSize);
            Buffer.BlockCopy(data, Magic.Length + SaltSize + IvSize, tag, 0, TagSize);

            int cipherLen = data.Length - header;
            var cipher = new byte[cipherLen];
            Buffer.BlockCopy(data, header, cipher, 0, cipherLen);

            byte[] key = DeriveKey(password, salt);
            var plain = new byte[cipherLen];
            try
            {
                using (var aes = new AesGcm(key, TagSize))
                    aes.Decrypt(iv, cipher, tag, plain);
                return plain;
            }
            catch
            {
                return null;   // 口令错误或数据被改
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
            }
        }

        private static byte[] DeriveKey(string password, byte[] salt)
        {
            using (var kdf = new Rfc2898DeriveBytes(password ?? "", salt, Pbkdf2Rounds, HashAlgorithmName.SHA256))
                return kdf.GetBytes(32);
        }
    }
}
