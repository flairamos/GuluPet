using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GuluPet.Core;

namespace GuluPet.Pet
{
    public class AnimState
    {
        public string Name { get; set; }
        public int Fps { get; set; } = 10;
        public bool Loop { get; set; } = true;
        public string[] Frames { get; set; } = new string[0];

        public double FrameMs { get { return 1000.0 / Math.Max(1, Fps); } }
    }

    /// <summary>
    /// 声明式行为：形象包可以声明"什么时候做什么"，运行时不执行任何脚本。
    /// when 支持：idle_5m / idle_15m / hourly。
    /// </summary>
    public class BehaviorRule
    {
        public string When { get; set; } = "idle_15m";
        public string State { get; set; } = "happy";
        public string Line { get; set; } = "";
        /// <summary>最小触发间隔（分钟），避免刷屏。</summary>
        public int EveryMinutes { get; set; } = 30;

        /// <summary>满足触发条件吗（纯函数，便于自检）。</summary>
        public static bool Matches(string when, double idleSeconds, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(when)) return false;
            switch (when.Trim().ToLowerInvariant())
            {
                case "idle_5m": return idleSeconds >= 300;
                case "idle_15m": return idleSeconds >= 900;
                case "idle_30m": return idleSeconds >= 1800;
                case "hourly": return now.Minute <= 1;
                default: return false;
            }
        }
    }

    /// <summary>配饰图层：独立 PNG，按归一化锚点贴在形象上，可缩放/旋转。</summary>
    public class Accessory
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Image { get; set; }
        /// <summary>锚点（相对画布的 0-1 归一化坐标，指配饰的左上角）。</summary>
        public double X { get; set; } = 0.5;
        public double Y { get; set; } = 0.1;
        public double Scale { get; set; } = 1.0;
        public double Rotation { get; set; }
        /// <summary>只在这些状态显示；空 = 所有状态。</summary>
        public string[] States { get; set; }
    }

    /// <summary>一套宠物形象（内置或外部导入）。数据与动画资源分离，切换形象不影响养成数据。</summary>
    public class Skin
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public int Version { get; set; }
        public int CanvasWidth { get; set; } = 256;
        public int CanvasHeight { get; set; } = 256;
        public double DisplayWidth { get; set; } = 208;
        public double DisplayHeight { get; set; } = 208;
        public double AnchorX { get; set; } = 128;
        public double AnchorY { get; set; } = 230;
        public Dictionary<string, Rect> HitAreas { get; set; } = new Dictionary<string, Rect>();
        public Dictionary<string, AnimState> States { get; set; } = new Dictionary<string, AnimState>();
        public List<Accessory> Accessories { get; set; } = new List<Accessory>();
        public List<BehaviorRule> Behaviors { get; set; } = new List<BehaviorRule>();

        public bool IsExternal { get; set; }
        public string BaseDir { get; set; }

        public Accessory GetAccessory(string id)
        {
            if (string.IsNullOrEmpty(id) || Accessories == null) return null;
            foreach (var a in Accessories)
                if (string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        public AnimState GetState(string name)
        {
            AnimState st;
            if (!string.IsNullOrEmpty(name) && States.TryGetValue(name, out st) && st.Frames != null && st.Frames.Length > 0)
                return st;
            if (States.TryGetValue("idle", out st) && st.Frames != null && st.Frames.Length > 0) return st;
            return null;
        }

        public Rect HitArea(string part)
        {
            Rect r;
            if (HitAreas != null && HitAreas.TryGetValue(part, out r)) return r;
            return new Rect(0, 0, 1, 1);
        }

        /// <summary>把皮肤坐标（画布归一化 0-1）映射到命中部位。</summary>
        public string PartAt(double nx, double ny)
        {
            // 尾巴常常与身体区域重叠，先判定尾巴
            string[] order = { "tail", "head", "body" };
            foreach (var part in order)
            {
                if (!HitAreas.ContainsKey(part)) continue;
                if (HitArea(part).Contains(nx, ny)) return part;
            }
            return "body";
        }

        public static Skin LoadFromJson(string json, string baseDir = null)
        {
            var doc = JsonSerializer.Deserialize<SkinJson>(json, Json.Options);
            if (doc == null) return null;
            var skin = new Skin
            {
                Id = doc.Id,
                Name = doc.Name,
                Description = doc.Description,
                Version = doc.Version,
                CanvasWidth = doc.Canvas != null ? doc.Canvas.Width : 256,
                CanvasHeight = doc.Canvas != null ? doc.Canvas.Height : 256,
                DisplayWidth = doc.Display != null ? doc.Display.Width : 208,
                DisplayHeight = doc.Display != null ? doc.Display.Height : 208,
                AnchorX = doc.Anchor != null ? doc.Anchor.X : 128,
                AnchorY = doc.Anchor != null ? doc.Anchor.Y : 230,
                BaseDir = baseDir,
                IsExternal = baseDir != null
            };
            if (doc.HitAreas != null)
            {
                foreach (var kv in doc.HitAreas)
                    skin.HitAreas[kv.Key] = new Rect(kv.Value.X, kv.Value.Y, kv.Value.W, kv.Value.H);
            }
            if (doc.States != null)
            {
                foreach (var kv in doc.States)
                {
                    var s = new AnimState
                    {
                        Name = kv.Key,
                        Fps = kv.Value.Fps <= 0 ? 10 : kv.Value.Fps,
                        Loop = kv.Value.Loop,
                        Frames = kv.Value.Frames ?? new string[0]
                    };
                    skin.States[kv.Key] = s;
                }
            }
            if (doc.Accessories != null)
            {
                foreach (var a in doc.Accessories)
                {
                    if (a == null || string.IsNullOrWhiteSpace(a.Image)) continue;
                    if (string.IsNullOrWhiteSpace(a.Id)) a.Id = System.IO.Path.GetFileNameWithoutExtension(a.Image);
                    skin.Accessories.Add(new Accessory
                    {
                        Id = a.Id,
                        Name = string.IsNullOrWhiteSpace(a.Name) ? a.Id : a.Name,
                        Image = a.Image,
                        X = a.X,
                        Y = a.Y,
                        Scale = a.Scale <= 0 ? 1.0 : a.Scale,
                        Rotation = a.Rotation,
                        States = a.States
                    });
                }
            }
            if (doc.Behaviors != null)
            {
                foreach (var b in doc.Behaviors)
                {
                    if (b == null) continue;
                    skin.Behaviors.Add(new BehaviorRule
                    {
                        When = b.When ?? "idle_15m",
                        State = string.IsNullOrWhiteSpace(b.State) ? "happy" : b.State,
                        Line = b.Line ?? "",
                        EveryMinutes = b.EveryMinutes <= 0 ? 30 : b.EveryMinutes
                    });
                }
            }
            return skin;
        }

        // ---- 内部 DTO（与 skin.json 一一对应） ----
        public class SkinJson
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Description { get; set; }
            public int Version { get; set; }
            public SizeJson Canvas { get; set; }
            public SizeJson Display { get; set; }
            public PointJson Anchor { get; set; }
            public Dictionary<string, RectJson> HitAreas { get; set; }
            public Dictionary<string, StateJson> States { get; set; }
            public List<AccessoryJson> Accessories { get; set; }
            public List<BehaviorJson> Behaviors { get; set; }
        }
        public class SizeJson { public int Width { get; set; } public int Height { get; set; } }
        public class PointJson { public double X { get; set; } public double Y { get; set; } }
        public class RectJson { public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; } }
        public class StateJson { public int Fps { get; set; } public bool Loop { get; set; } public string[] Frames { get; set; } }
        public class AccessoryJson
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Image { get; set; }
            public double X { get; set; } = 0.5;
            public double Y { get; set; } = 0.1;
            public double Scale { get; set; } = 1.0;
            public double Rotation { get; set; }
            public string[] States { get; set; }
        }
        public class BehaviorJson
        {
            public string When { get; set; }
            public string State { get; set; }
            public string Line { get; set; }
            public int EveryMinutes { get; set; }
        }
    }

    /// <summary>内置与外部形象的统一仓库：内置读程序集资源，外部读 %AppData%\GuluPet\skins。</summary>
    public static class SkinLibrary
    {
        public static readonly string[] BuiltinIds = { "cat", "mint", "fox" };
        private static readonly List<Skin> _builtins = new List<Skin>();
        private static readonly List<Skin> _external = new List<Skin>();
        private static readonly List<Skin> _all = new List<Skin>();

        public static IReadOnlyList<Skin> All()
        {
            EnsureLoaded();
            return _all;
        }

        private static void EnsureLoaded()
        {
            if (_all.Count > 0) return;
            if (_builtins.Count == 0)
            {
                foreach (var id in BuiltinIds)
                {
                    var s = LoadBuiltin(id);
                    if (s != null) _builtins.Add(s);
                }
            }
            ReloadExternal();
        }

        /// <summary>重新扫描已安装的外部形象包（导入/删除后调用）。</summary>
        public static void ReloadExternal()
        {
            _external.Clear();
            try { _external.AddRange(SkinPacks.LoadInstalled()); }
            catch (Exception ex) { Log.Warn("扫描外部形象失败: " + ex.Message); }

            _all.Clear();
            _all.AddRange(_builtins);
            _all.AddRange(_external);
        }

        public static IEnumerable<Skin> Builtins { get { EnsureLoaded(); return _builtins; } }
        public static IEnumerable<Skin> External { get { EnsureLoaded(); return _external; } }

        public static Skin Get(string id)
        {
            var all = All();
            foreach (var s in all)
            {
                if (string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) return s;
            }
            return all.Count > 0 ? all[0] : null;
        }

        public static Skin LoadBuiltin(string id)
        {
            try
            {
                var json = ReadResourceText("assets/skins/" + id + "/skin.json");
                if (json == null) { Log.Warn("内置形象清单缺失: " + id); return null; }
                var skin = Skin.LoadFromJson(json);
                if (skin == null || skin.Id == null) skin = new Skin { Id = id, Name = id };
                skin.Id = id;
                return skin;
            }
            catch (Exception ex)
            {
                Log.Error("加载内置形象失败: " + id, ex);
                return null;
            }
        }

        public static string ReadResourceText(string relativePath)
        {
            var uri = new Uri("pack://application:,,,/" + relativePath.Replace('\\', '/'), UriKind.Absolute);
            try
            {
                var info = Application.GetResourceStream(uri);
                if (info == null) return null;
                using (var reader = new StreamReader(info.Stream, System.Text.Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch (Exception ex)
            {
                Log.Warn("资源读取失败 " + relativePath + " : " + ex.Message);
                return null;
            }
        }
    }

    /// <summary>帧缓存：按需解码 + LRU 淘汰，保证常驻内存远低于预算。</summary>
    public static class SpriteCache
    {
        private const int Capacity = 20; // 512×512×4B ≈ 1MB/帧，上限约 20MB

        public static int Count
        {
            get { lock (Gate) { return Lru.Count; } }
        }
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, LinkedListNode<KeyValuePair<string, BitmapSource>>> Map =
            new Dictionary<string, LinkedListNode<KeyValuePair<string, BitmapSource>>>();
        private static readonly LinkedList<KeyValuePair<string, BitmapSource>> Lru =
            new LinkedList<KeyValuePair<string, BitmapSource>>();

        public static BitmapSource Get(Skin skin, string fileName)
        {
            if (skin == null || string.IsNullOrEmpty(fileName)) return null;
            var key = skin.Id + "/" + fileName;
            lock (Gate)
            {
                LinkedListNode<KeyValuePair<string, BitmapSource>> node;
                if (Map.TryGetValue(key, out node))
                {
                    Lru.Remove(node);
                    Lru.AddFirst(node);
                    return node.Value.Value;
                }
            }

            var bmp = Decode(skin, fileName);
            if (bmp == null) return null;

            lock (Gate)
            {
                LinkedListNode<KeyValuePair<string, BitmapSource>> node;
                if (Map.TryGetValue(key, out node)) return node.Value.Value;
                node = Lru.AddFirst(new KeyValuePair<string, BitmapSource>(key, bmp));
                Map[key] = node;
                while (Lru.Count > Capacity)
                {
                    var last = Lru.Last;
                    Lru.RemoveLast();
                    Map.Remove(last.Value.Key);
                }
            }
            return bmp;
        }

        private static BitmapSource Decode(Skin skin, string fileName)
        {
            try
            {
                if (skin.IsExternal && !string.IsNullOrEmpty(skin.BaseDir))
                {
                    var path = Path.Combine(skin.BaseDir, fileName.Replace('/', '\\'));
                    if (!File.Exists(path)) return null;
                    using (var fs = File.OpenRead(path))
                        return DecodeStream(fs, skin);
                }

                string resourcePath = "assets/skins/" + skin.Id + "/" + fileName;
                var uri = new Uri("pack://application:,,,/" + resourcePath, UriKind.Absolute);
                var info = Application.GetResourceStream(uri);
                if (info == null) return null;
                using (var stream = info.Stream)
                    return DecodeStream(stream, skin);
            }
            catch (Exception ex)
            {
                Log.Warn("解码帧失败 " + skin.Id + "/" + fileName + " : " + ex.GetType().Name + " " + ex.Message);
                return null;
            }
        }

        private static BitmapSource DecodeStream(Stream stream, Skin skin)
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.StreamSource = stream;
            img.CacheOption = BitmapCacheOption.OnLoad;
            // 按显示尺寸的 2 倍解码：200% DPI 下刚好 1:1，省下大量纹理内存
            int decodeW = (int)Math.Round(skin.DisplayWidth * 2.0);
            if (decodeW > 64 && decodeW < 4096) img.DecodePixelWidth = decodeW;
            img.EndInit();
            img.Freeze();
            return img;
        }
    }
}
