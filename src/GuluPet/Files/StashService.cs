using System;
using System.Collections.Generic;
using System.IO;
using GuluPet.Core;

namespace GuluPet.Files
{
    /// <summary>
    /// 拖拽暂存箱：文件移动进用户目录下的暂存目录，可打开 / 取回 / 删除。
    /// 数据一致性策略：每搬一个文件立刻落盘索引；失败即回滚；启动时用目录对账补回丢失的索引。
    /// </summary>
    public class StashService
    {
        private readonly object _gate = new object();
        private List<StashEntry> _entries = new List<StashEntry>();

        /// <summary>线程安全快照，UI 遍历时不会被后台拖放线程改写。</summary>
        public IReadOnlyList<StashEntry> Entries
        {
            get { lock (_gate) { return _entries.ToArray(); } }
        }

        public int Count { get { lock (_gate) { return _entries.Count; } } }

        public void Load()
        {
            try
            {
                var dir = AppPaths.StashDir;
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch (Exception ex) { Log.Warn("创建暂存目录失败: " + ex.Message); }

            var data = Json.Load(AppPaths.StashFile, new StashFile());
            lock (_gate)
            {
                _entries = (data == null || data.Items == null) ? new List<StashEntry>() : data.Items;
            }
            PurgeMissing();
            Reconcile();
        }

        /// <summary>
        /// 把文件箱整体搬迁到新目录（已有文件一并搬走，失败则尽量回滚）。
        /// 调用方负责在此之前/之后同步 AppPaths.StashDirOverride 与设置。
        /// </summary>
        public bool Relocate(string oldDir, string newDir, out string message)
        {
            message = null;
            if (string.IsNullOrWhiteSpace(newDir)) { message = "目录为空"; return false; }
            try
            {
                if (string.Equals(Path.GetFullPath(oldDir ?? "").TrimEnd('\\'),
                                  Path.GetFullPath(newDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    message = "目录没有变化";
                    return true;
                }
            }
            catch { }

            var moved = new List<string[]>();   // [from, to]
            try
            {
                Directory.CreateDirectory(newDir);
                var entries = Entries;
                foreach (var e in entries)
                {
                    if (string.IsNullOrEmpty(e.StoredName)) continue;
                    var from = Path.Combine(oldDir, e.StoredName);
                    bool isDir = Directory.Exists(from);
                    bool isFile = File.Exists(from);
                    if (!isDir && !isFile) continue;

                    var to = Path.Combine(newDir, e.StoredName);
                    int i = 1;
                    while (File.Exists(to) || Directory.Exists(to))
                    {
                        if (string.Equals(to, from, StringComparison.OrdinalIgnoreCase)) break;
                        to = Path.Combine(newDir, Path.GetFileNameWithoutExtension(e.StoredName) + "-" + i +
                                               Path.GetExtension(e.StoredName));
                        i++;
                    }
                    if (string.Equals(to, from, StringComparison.OrdinalIgnoreCase)) continue;

                    if (isDir) Directory.Move(from, to);
                    else File.Move(from, to);
                    moved.Add(new[] { from, to });
                }
                if (moved.Count > 0)
                {
                    AppPaths.StashDirOverride = newDir;
                    Save();
                }
                message = "已迁移 " + moved.Count + " 项到新位置";
                return true;
            }
            catch (Exception ex)
            {
                message = "迁移失败：" + ex.Message;
                Log.Warn("文件箱迁移失败: " + ex.Message);
                // 尽力回滚已移动的项目，避免文件停在中间状态
                for (int k = moved.Count - 1; k >= 0; k--)
                {
                    try
                    {
                        var from = moved[k][0];
                        var to = moved[k][1];
                        if (Directory.Exists(to) && !Directory.Exists(from)) Directory.Move(to, from);
                        else if (File.Exists(to) && !File.Exists(from)) File.Move(to, from);
                    }
                    catch { }
                }
                return false;
            }
        }

        public void Save()
        {
            StashFile snapshot;
            lock (_gate) { snapshot = new StashFile { Items = _entries }; }
            Json.Save(AppPaths.StashFile, snapshot);
        }

        public string PathOf(StashEntry e)
        {
            if (e == null || string.IsNullOrEmpty(e.StoredName)) return null;
            try
            {
                var full = Path.GetFullPath(Path.Combine(AppPaths.StashDir, e.StoredName));
                var root = Path.GetFullPath(AppPaths.StashDir).TrimEnd('\\') + "\\";
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null; // 防越界
                return full;
            }
            catch { return null; }
        }

        /// <summary>把文件/文件夹收进暂存箱，返回成功条数。</summary>
        public int AddFiles(IEnumerable<string> paths, out string firstError)
        {
            firstError = null;
            int ok = 0;
            if (paths == null) return 0;
            foreach (var p in paths)
            {
                string storedName = null;
                string dest = null;
                bool isDir = false;
                try
                {
                    bool fileExists = File.Exists(p);
                    bool dirExists = Directory.Exists(p);
                    if (!fileExists && !dirExists) continue;
                    if (IsInsideStash(p)) continue;

                    var stashDir = AppPaths.StashDir;
                    if (!Directory.Exists(stashDir)) Directory.CreateDirectory(stashDir);

                    string name = Path.GetFileName(p.TrimEnd('\\', '/'));
                    if (string.IsNullOrEmpty(name)) name = "未命名";
                    storedName = UniqueStoredName(name);
                    dest = Path.Combine(stashDir, storedName);

                    isDir = dirExists;
                    MoveRobust(p, dest, isDir);

                    var entry = new StashEntry
                    {
                        DisplayName = name,
                        OriginalPath = p,
                        StoredName = storedName,
                        SizeBytes = isDir ? DirSize(dest) : new FileInfo(dest).Length,
                        AddedUtc = DateTime.UtcNow
                    };

                    // 先记账再继续：索引写失败就把文件搬回去，避免"文件消失且无记录"
                    lock (_gate) { _entries.Insert(0, entry); }
                    if (!Json.Save(AppPaths.StashFile, new StashFile { Items = Snapshot() }))
                    {
                        lock (_gate) { _entries.Remove(entry); }
                        TryMoveBack(dest, p, isDir);
                        if (firstError == null) firstError = "索引写入失败";
                        continue;
                    }
                    ok++;
                }
                catch (Exception ex)
                {
                    Log.Warn("暂存失败: " + p + " -> " + ex.Message);
                    if (dest != null) TryMoveBack(dest, p, isDir);
                    if (firstError == null) firstError = ex.Message;
                }
            }
            if (ok > 0) Bus.RaiseStashChanged();
            return ok;
        }

        private List<StashEntry> Snapshot()
        {
            lock (_gate) { return new List<StashEntry>(_entries); }
        }

        private static void TryMoveBack(string dest, string original, bool isDir)
        {
            try
            {
                if (string.IsNullOrEmpty(dest)) return;
                if (isDir && Directory.Exists(dest) && !Directory.Exists(original)) Directory.Move(dest, original);
                else if (!isDir && File.Exists(dest) && !File.Exists(original)) File.Move(dest, original);
            }
            catch (Exception ex) { Log.Warn("回滚暂存失败: " + ex.Message); }
        }

        /// <summary>
        /// 跨卷移动：Directory.Move / File.Move 跨盘符（桌面 D: → %AppData% C:）会直接抛 IOException，
        /// 用户拖一个"另一个盘上的文件夹"到宠物身上就收不进来。这里先比较卷根，不同就复制后删除源。
        /// </summary>
        private static void MoveRobust(string from, string to, bool isDir)
        {
            string rootFrom = Path.GetPathRoot(from);
            string rootTo = Path.GetPathRoot(to);
            bool sameVolume = string.Equals(rootFrom, rootTo, StringComparison.OrdinalIgnoreCase);

            if (sameVolume)
            {
                if (isDir) Directory.Move(from, to);
                else File.Move(from, to);
                return;
            }

            if (isDir)
            {
                CopyDirectory(from, to);
                Directory.Delete(from, true);
            }
            else
            {
                File.Copy(from, to, true);
                File.Delete(from);
            }
        }

        private static void CopyDirectory(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src))
                CopyDirectory(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        public bool Restore(StashEntry e, out string message)
        {
            message = null;
            try
            {
                var src = PathOf(e);
                if (string.IsNullOrEmpty(src) || (!File.Exists(src) && !Directory.Exists(src)))
                {
                    message = "文件已不在暂存箱中";
                    RemoveEntry(e);
                    return false;
                }
                var target = e.OriginalPath;
                if (string.IsNullOrEmpty(target))
                {
                    message = "原路径未知，请从「打开暂存目录」自行处理";
                    return false;
                }
                // 只允许写回用户目录，符合"写入限定用户目录"的安全约束
                var userRoot = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).TrimEnd('\\');
                var targetFull = Path.GetFullPath(target);
                if (!targetFull.StartsWith(userRoot + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    message = "为避免写入系统目录，已阻止取回到该位置";
                    return false;
                }

                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                if (File.Exists(target) || Directory.Exists(target))
                {
                    var baseName = Path.GetFileNameWithoutExtension(target);
                    var ext = Path.GetExtension(target);
                    var folder = Path.GetDirectoryName(target);
                    for (int i = 1; i < 1000; i++)
                    {
                        var candidate = Path.Combine(folder, baseName + "(" + i + ")" + ext);
                        if (!File.Exists(candidate) && !Directory.Exists(candidate))
                        {
                            target = candidate;
                            break;
                        }
                    }
                }

                if (Directory.Exists(src)) Directory.Move(src, target);
                else File.Move(src, target);

                RemoveEntry(e);
                message = "已经放回原处";
                return true;
            }
            catch (Exception ex)
            {
                message = "取回失败：" + ex.Message;
                Log.Warn(message);
                return false;
            }
        }

        public bool Delete(StashEntry e, bool toRecycleBin, out string message)
        {
            message = null;
            try
            {
                var src = PathOf(e);
                if (!string.IsNullOrEmpty(src))
                {
                    if (Directory.Exists(src))
                    {
                        if (toRecycleBin)
                        {
                            if (!Interop.WindowFx.Recycle(src)) { message = "无法移入回收站，文件仍保留在文件箱里"; return false; }
                        }
                        else Directory.Delete(src, true);
                    }
                    else if (File.Exists(src))
                    {
                        if (toRecycleBin)
                        {
                            if (!Interop.WindowFx.Recycle(src)) { message = "无法移入回收站，文件仍保留在文件箱里"; return false; }
                        }
                        else File.Delete(src);
                    }
                }
                RemoveEntry(e);
                return true;
            }
            catch (Exception ex)
            {
                message = "删除失败：" + ex.Message;
                Log.Warn("删除暂存项失败: " + ex.Message);
                return false;
            }
        }

        public bool Delete(StashEntry e, bool toRecycleBin = true)
        {
            string msg;
            return Delete(e, toRecycleBin, out msg);
        }        /// <summary>清空文件箱，返回成功条数；失败项会保留在列表里。</summary>
        public int ClearAll(bool toRecycleBin = true)
        {
            int ok = 0;
            foreach (var e in Entries)
            {
                string msg;
                if (Delete(e, toRecycleBin, out msg)) ok++;
            }
            return ok;
        }

        public void PurgeMissing()
        {
            // 目录整体不可达（U 盘拔出、网络盘离线、自定义暂存目录暂时不可写）时，
            // 每个条目的 File.Exists 都是 false，会把索引连同"从哪来、什么时候存的"一起删掉。
            // 这种情况直接跳过对账，等目录回来再说。
            if (!Directory.Exists(AppPaths.StashDir))
            {
                Log.Warn("暂存目录不可达，跳过对账: " + AppPaths.StashDir);
                return;
            }

            bool changed = false;
            lock (_gate)
            {
                foreach (var e in _entries.ToArray())
                {
                    var p = PathOf(e);
                    if (string.IsNullOrEmpty(p) || (!File.Exists(p) && !Directory.Exists(p)))
                    {
                        _entries.Remove(e);
                        changed = true;
                    }
                }
            }
            if (changed) Save();
        }

        /// <summary>
        /// 目录对账：把暂存目录里"索引中没有"的文件补建条目。
        /// 用于进程被强杀等极端情况下，保证用户的文件始终能在界面上被找到。
        /// </summary>
        public void Reconcile()
        {
            try
            {
                if (!Directory.Exists(AppPaths.StashDir)) return;
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                lock (_gate)
                {
                    foreach (var e in _entries)
                        if (!string.IsNullOrEmpty(e.StoredName)) known.Add(e.StoredName);
                }

                int added = 0;
                foreach (var path in Directory.EnumerateFileSystemEntries(AppPaths.StashDir))
                {
                    var name = Path.GetFileName(path);
                    if (known.Contains(name)) continue;
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    bool isDir = Directory.Exists(path);
                    lock (_gate)
                    {
                        _entries.Add(new StashEntry
                        {
                            DisplayName = name,
                            OriginalPath = null,
                            StoredName = name,
                            SizeBytes = isDir ? 0 : new FileInfo(path).Length,
                            AddedUtc = File.GetLastWriteTimeUtc(path)
                        });
                    }
                    added++;
                }
                if (added > 0)
                {
                    Log.Warn("暂存目录对账补回 " + added + " 个未登记文件");
                    Save();
                    Bus.RaiseStashChanged();
                }
            }
            catch (Exception ex) { Log.Warn("暂存目录对账失败: " + ex.Message); }
        }

        private void RemoveEntry(StashEntry e)
        {
            lock (_gate) { _entries.Remove(e); }
            Save();
            Bus.RaiseStashChanged();
        }

        private bool IsInsideStash(string p)
        {
            try
            {
                var full = Path.GetFullPath(p);
                var stash = Path.GetFullPath(AppPaths.StashDir);
                return full.StartsWith(stash, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private string UniqueStoredName(string name)
        {
            var baseName = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            var candidate = name;
            int i = 1;
            while (File.Exists(Path.Combine(AppPaths.StashDir, candidate)) ||
                   Directory.Exists(Path.Combine(AppPaths.StashDir, candidate)))
            {
                candidate = baseName + "-" + i + ext;
                i++;
            }
            return candidate;
        }

        private static long DirSize(string dir)
        {
            try
            {
                long total = 0;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
                return total;
            }
            catch { return 0; }
        }

        private class StashFile
        {
            public List<StashEntry> Items { get; set; } = new List<StashEntry>();
        }
    }
}
