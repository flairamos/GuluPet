using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GuluPet.Core;
using GuluPet.Interop;

namespace GuluPet.Files
{
    /// <summary>桌面整理：按类型归档，仅移动不删除，全过程记录日志以支持一键撤销。</summary>
    public class OrganizerService
    {
        public static readonly string[] Categories = { "文档", "图片", "压缩包", "安装包", "其他" };

        private OrganizeJournal _journal = new OrganizeJournal();

        public OrganizeJournal Journal { get { return _journal; } }

        public class Plan
        {
            public List<OrganizeMove> Moves { get; set; } = new List<OrganizeMove>();
            public List<string> CreatedDirs { get; set; } = new List<string>();
            public long TotalBytes { get; set; }
            public int Skipped { get; set; }
            public string SourceDir { get; set; }
            public string TargetRoot { get; set; }
            public Dictionary<string, int> ByCategory { get; set; } = new Dictionary<string, int>();
        }

        public void Load()
        {
            _journal = Json.Load(AppPaths.OrganizeFile, new OrganizeJournal()) ?? new OrganizeJournal();
            if (_journal.Batches == null) _journal.Batches = new List<OrganizeBatch>();
        }

        public void Save() { Json.Save(AppPaths.OrganizeFile, _journal); }

        // ------------------------------------------------------------------
        // 分类规则
        // ------------------------------------------------------------------
        public static string Classify(string fileName)
        {
            var ext = (Path.GetExtension(fileName) ?? "").ToLowerInvariant();
            switch (ext)
            {
                case ".doc": case ".docx": case ".pdf": case ".txt": case ".md": case ".rtf":
                case ".odt": case ".wps": case ".xls": case ".xlsx": case ".csv": case ".ppt":
                case ".pptx": case ".odp": case ".ods": case ".epub": case ".mobi": case ".ofd":
                case ".xmind": case ".vsdx": case ".pages": case ".numbers": case ".key":
                    return "文档";
                case ".png": case ".jpg": case ".jpeg": case ".bmp": case ".gif": case ".webp":
                case ".svg": case ".tif": case ".tiff": case ".psd": case ".ai": case ".heic":
                case ".raw": case ".cr2": case ".ico": case ".avif":
                    return "图片";
                case ".zip": case ".rar": case ".7z": case ".tar": case ".gz": case ".bz2":
                case ".xz": case ".iso": case ".zst":
                    return "压缩包";
                case ".exe": case ".msi": case ".msix": case ".appx": case ".apk": case ".dmg":
                case ".pkg": case ".jar":
                    return "安装包";
                default:
                    return "其他";
            }
        }

        private bool IsExcluded(string filePath, AppSettings cfg)
        {
            var name = Path.GetFileName(filePath);
            var ext = (Path.GetExtension(filePath) ?? "").ToLowerInvariant();
            if (cfg.ExcludeExtensions != null)
            {
                foreach (var e in cfg.ExcludeExtensions)
                {
                    if (string.IsNullOrWhiteSpace(e)) continue;
                    var norm = e.StartsWith(".") ? e : "." + e;
                    if (string.Equals(norm, ext, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            if (cfg.ExcludeNames != null)
            {
                foreach (var n in cfg.ExcludeNames)
                {
                    if (string.IsNullOrWhiteSpace(n)) continue;
                    if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            if (name.StartsWith("~$", StringComparison.Ordinal)) return true; // Office 临时文件
            if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ------------------------------------------------------------------
        // 计划
        // ------------------------------------------------------------------
        public Plan BuildPlan(string sourceDirOverride = null)
        {
            var cfg = App.Settings.Current;
            var plan = new Plan { SourceDir = AppPaths.DesktopPath, TargetRoot = cfg.EffectiveTidyRoot };
            if (!string.IsNullOrEmpty(sourceDirOverride)) plan.SourceDir = sourceDirOverride;

            string[] files;
            try
            {
                files = Directory.GetFiles(plan.SourceDir);
            }
            catch (Exception ex)
            {
                Log.Warn("读取桌面失败: " + ex.Message);
                return plan;
            }

            var root = plan.TargetRoot;
            foreach (var f in files)
            {
                try
                {
                    var attrs = File.GetAttributes(f);
                    if ((attrs & FileAttributes.Hidden) != 0 || (attrs & FileAttributes.System) != 0)
                    {
                        plan.Skipped++;
                        continue;
                    }
                    if (IsExcluded(f, cfg))
                    {
                        plan.Skipped++;
                        continue;
                    }
                    // 不移动目标目录自身
                    if (IsUnder(f, root))
                    {
                        plan.Skipped++;
                        continue;
                    }
                    var cat = Classify(f);
                    var destDir = Path.Combine(root, cat);
                    var dest = UniqueDestination(destDir, Path.GetFileName(f), plan);
                    plan.Moves.Add(new OrganizeMove { From = f, To = dest, Category = cat });
                    plan.TotalBytes += new FileInfo(f).Length;
                    if (plan.ByCategory.ContainsKey(cat)) plan.ByCategory[cat]++;
                    else plan.ByCategory[cat] = 1;
                }
                catch (Exception ex)
                {
                    Log.Warn("整理计划跳过 " + f + " : " + ex.Message);
                    plan.Skipped++;
                }
            }
            return plan;
        }

        private static string UniqueDestination(string destDir, string fileName, Plan plan)
        {
            var candidate = Path.Combine(destDir, fileName);
            var baseName = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            int i = 1;
            while (File.Exists(candidate) || Directory.Exists(candidate) || plan.Moves.Any(m => string.Equals(m.To, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                candidate = Path.Combine(destDir, baseName + " (" + i + ")" + ext);
                i++;
                if (i > 5000) break;
            }
            return candidate;
        }

        private static bool IsUnder(string filePath, string dir)
        {
            try
            {
                var a = Path.GetFullPath(filePath).TrimEnd('\\');
                var b = Path.GetFullPath(dir).TrimEnd('\\');
                return a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase) || string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------
        // 执行
        // ------------------------------------------------------------------
        public OrganizeBatch Execute(Plan plan)
        {
            if (plan == null || plan.Moves.Count == 0) return null;
            var batch = new OrganizeBatch { AtLocal = DateTime.Now };
            var createdDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var move in plan.Moves)
            {
                try
                {
                    var dir = Path.GetDirectoryName(move.To);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                        if (createdDirs.Add(dir)) batch.CreatedDirs.Add(dir);
                    }
                    if (File.Exists(move.To)) continue;
                    File.Move(move.From, move.To);
                    batch.Moves.Add(move);
                }
                catch (Exception ex)
                {
                    Log.Warn("移动失败 " + move.From + " -> " + move.To + " : " + ex.Message);
                }
            }

            if (batch.Moves.Count == 0) return null;

            batch.Summary = "整理 " + batch.Moves.Count + " 个文件";
            _journal.Batches.Insert(0, batch);
            while (_journal.Batches.Count > 20) _journal.Batches.RemoveAt(_journal.Batches.Count - 1);
            _journal.TotalFiles += batch.Moves.Count;
            _journal.LastRunLocal = DateTime.Now;
            Save();

            App.PetState.CountOrganize(batch.Moves.Count);
            return batch;
        }

        public OrganizeBatch LastUndoableBatch
        {
            get
            {
                foreach (var b in _journal.Batches)
                {
                    if (!b.Undone && b.Moves != null && b.Moves.Count > 0) return b;
                }
                return null;
            }
        }

        public int Undo(OrganizeBatch batch)
        {
            if (batch == null) return 0;
            int restored = 0;
            for (int i = batch.Moves.Count - 1; i >= 0; i--)
            {
                var m = batch.Moves[i];
                try
                {
                    if (!File.Exists(m.To)) continue;
                    var target = m.From;
                    if (File.Exists(target) || Directory.Exists(target))
                    {
                        var dir = Path.GetDirectoryName(target);
                        var baseName = Path.GetFileNameWithoutExtension(target);
                        var ext = Path.GetExtension(target);
                        for (int k = 1; k < 1000; k++)
                        {
                            var cand = Path.Combine(dir, baseName + "-撤销" + k + ext);
                            if (!File.Exists(cand) && !Directory.Exists(cand)) { target = cand; break; }
                        }
                    }
                    File.Move(m.To, target);
                    restored++;
                }
                catch (Exception ex)
                {
                    Log.Warn("撤销失败 " + m.To + " : " + ex.Message);
                }
            }

            foreach (var dir in batch.CreatedDirs)
            {
                try
                {
                    if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0)
                        Directory.Delete(dir);
                }
                catch { }
            }

            // 一个都没恢复成功时保留批次，允许用户重试
            batch.Undone = restored > 0;
            Save();
            Log.Info("撤销整理，恢复 " + restored + " / " + batch.Moves.Count + " 个文件");
            return restored;
        }

        public int UndoLast()
        {
            var b = LastUndoableBatch;
            return b == null ? 0 : Undo(b);
        }

        public DateTime? LastRunLocal { get { return _journal.LastRunLocal; } }
        public int TotalFiles { get { return _journal.TotalFiles; } }
    }
}
