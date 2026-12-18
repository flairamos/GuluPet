using System;
using System.IO;

namespace GuluPet.Core
{
    /// <summary>所有本地数据的位置。零服务端，全部文件都在用户目录内。</summary>
    public static class AppPaths
    {
        public const string AppName = "GuluPet";

        public static string Root { get; private set; }
        public static string LogDir { get; private set; }
        public static string SkinsDir { get; private set; }

        private static string _defaultStashDir;

        /// <summary>用户自定义的文件箱存放位置（空 = 使用默认目录）。</summary>
        public static string StashDirOverride { get; set; }

        public static string DefaultStashDir { get { return _defaultStashDir; } }

        /// <summary>文件箱当前实际使用的目录。</summary>
        public static string StashDir
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(StashDirOverride)) return StashDirOverride;
                return _defaultStashDir;
            }
        }

        public static string SettingsFile { get { return Path.Combine(Root, "settings.json"); } }
        public static string PetStateFile { get { return Path.Combine(Root, "petstate.json"); } }
        public static string AlarmsFile { get { return Path.Combine(Root, "alarms.json"); } }
        public static string StashFile { get { return Path.Combine(Root, "stash.json"); } }
        public static string OrganizeFile { get { return Path.Combine(Root, "organize.json"); } }
        public static string QuickFoldersFile { get { return Path.Combine(Root, "quickfolders.json"); } }
        public static string FocusFile { get { return Path.Combine(Root, "focus.json"); } }
        public static string ChatHistoryFile { get { return Path.Combine(Root, "chathistory.json"); } }
        public static string TodoFile { get { return Path.Combine(Root, "todos.json"); } }

        /// <summary>桌面整理默认落地目录（用户目录内）。</summary>
        public static string DefaultTidyRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "桌面整理"); }
        }

        /// <summary>仅用于自动化测试/排查时替换"桌面"来源目录。</summary>
        public static string DesktopOverride { get; set; }

        public static string DesktopPath
        {
            get
            {
                if (!string.IsNullOrEmpty(DesktopOverride) && Directory.Exists(DesktopOverride))
                    return DesktopOverride;
                return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
        }

        public static string ExePath
        {
            get
            {
                var p = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(p))
                {
                    // 用 `dotnet GuluPet.dll` 启动时 ProcessPath 是 dotnet.exe，不能写进开机启动项
                    if (!string.Equals(Path.GetFileName(p), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
                        return p;
                }
                var local = Path.Combine(AppContext.BaseDirectory, "GuluPet.exe");
                if (File.Exists(local)) return local;
                return string.IsNullOrWhiteSpace(p) ? local : p;
            }
        }

        public static string StartMenuShortcut
        {
            get
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "咕噜桌宠");
                return Path.Combine(dir, "咕噜桌宠.lnk");
            }
        }

        public static void Init()
        {
            var appDataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

            // 数据根目录的优先级：便携模式 > 用户自定义 > %AppData%
            // 自定义根目录记在 %AppData%\GuluPet\location.json（引导文件，本身不跟随迁移）
            string custom = ReadCustomRoot(appDataRoot);
            string portableDir = Path.Combine(AppContext.BaseDirectory, "data");
            bool portable = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag")) && CanWrite(portableDir);

            Root = portable ? portableDir : (!string.IsNullOrWhiteSpace(custom) ? custom : appDataRoot);
            IsPortable = portable;
            _bootstrapDir = appDataRoot;

            _defaultStashDir = Path.Combine(Root, "stash");
            LogDir = Path.Combine(Root, "logs");
            SkinsDir = Path.Combine(Root, "skins");
            TryCreate(Root);
            TryCreate(_defaultStashDir);
            TryCreate(LogDir);
            TryCreate(SkinsDir);
            TryCreate(Path.Combine(Root, "backups"));
        }

        private static string _bootstrapDir;

        /// <summary>是否运行在便携模式（数据跟着 exe 走）。</summary>
        public static bool IsPortable { get; private set; }

        /// <summary>便携模式/自定义目录都不可用时的兜底数据目录。</summary>
        public static string DefaultRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName); }
        }

        /// <summary>用户自定义的数据根目录（空 = 用默认目录）。</summary>
        public static string CustomRoot
        {
            get
            {
                try
                {
                    var file = Path.Combine(DefaultRoot, "location.json");
                    if (!File.Exists(file)) return "";
                    var text = File.ReadAllText(file);
                    int a = text.IndexOf('"');
                    int b = text.LastIndexOf('"');
                    if (a < 0 || b <= a) return "";
                    var value = text.Substring(a + 1, b - a - 1).Replace("\\\\", "\\");
                    return value.Trim();
                }
                catch { return ""; }
            }
        }

        /// <summary>把自定义数据根目录写进引导文件（空字符串表示恢复默认）。</summary>
        public static void SaveCustomRoot(string dir)
        {
            try
            {
                TryCreate(DefaultRoot);
                var file = Path.Combine(DefaultRoot, "location.json");
                if (string.IsNullOrWhiteSpace(dir))
                {
                    if (File.Exists(file)) File.Delete(file);
                    return;
                }
                var json = "{\n  \"root\": \"" + dir.Replace("\\", "\\\\") + "\"\n}\n";
                File.WriteAllText(file, json, new System.Text.UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Warn("写入数据目录配置失败: " + ex.Message); }
        }

        private static string ReadCustomRoot(string appDataRoot)
        {
            try
            {
                var file = Path.Combine(appDataRoot, "location.json");
                if (!File.Exists(file)) return "";
                var text = File.ReadAllText(file);
                var m = System.Text.RegularExpressions.Regex.Match(text, "\"root\"\\s*:\\s*\"([^\"]*)\"");
                if (!m.Success) return "";
                var dir = m.Groups[1].Value.Replace("\\\\", "\\");
                return Directory.Exists(dir) ? dir : "";
            }
            catch { return ""; }
        }

        /// <summary>目录是否可写（用于便携模式判定）。</summary>
        public static bool CanWrite(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".writetest");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>备份目录（迁移前的自动备份也放这里）。</summary>
        public static string BackupDir { get { return Path.Combine(Root, "backups"); } }

        private static void TryCreate(string dir)
        {
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch { /* 目录不可写时其余功能仍应以内存态运行 */ }
        }
    }
}
