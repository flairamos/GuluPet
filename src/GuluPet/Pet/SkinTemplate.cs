using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GuluPet.Core;

namespace GuluPet.Pet
{
    /// <summary>
    /// 形象包模板生成器（形象工坊的"骨架"）：产出一个可以直接打包的目录，
    /// 里面有 skin.json、每个状态两帧占位图、以及一份说明。
    /// 用户把占位图换成自己的图、再压成 zip 就能导入。
    /// </summary>
    public static class SkinTemplate
    {
        private static readonly string[] States = { "idle", "walk", "sleep", "wake", "happy", "eat", "alarm", "drag", "sad", "jump" };

        private static readonly Dictionary<string, string> StateNames = new Dictionary<string, string>
        {
            { "idle", "待机" }, { "walk", "走路" }, { "sleep", "睡觉" }, { "wake", "醒来" }, { "happy", "开心" },
            { "eat", "吃东西" }, { "alarm", "叫醒" }, { "drag", "被拎起" }, { "sad", "低落" }, { "jump", "跳一下" }
        };

        public static string Create(string dir)
        {
            try
            {
                dir = Path.GetFullPath(dir);
                Directory.CreateDirectory(dir);

                var json = new StringBuilder();
                json.AppendLine("{");
                json.AppendLine("  \"id\": \"my-skin\",");
                json.AppendLine("  \"name\": \"我的形象\",");
                json.AppendLine("  \"description\": \"把占位图换成自己的图，再压成 zip 导入咕噜。\",");
                json.AppendLine("  \"version\": 1,");
                json.AppendLine("  \"canvas\": { \"width\": 512, \"height\": 512 },");
                json.AppendLine("  \"display\": { \"width\": 208, \"height\": 208 },");
                json.AppendLine("  \"anchor\": { \"x\": 256, \"y\": 460 },");
                json.AppendLine("  \"hitAreas\": {");
                json.AppendLine("    \"head\": { \"x\": 0.22, \"y\": 0.10, \"w\": 0.56, \"h\": 0.36 },");
                json.AppendLine("    \"body\": { \"x\": 0.20, \"y\": 0.44, \"w\": 0.60, \"h\": 0.40 },");
                json.AppendLine("    \"tail\": { \"x\": 0.62, \"y\": 0.52, \"w\": 0.36, \"h\": 0.34 }");
                json.AppendLine("  },");
                json.AppendLine("  \"states\": {");
                for (int i = 0; i < States.Length; i++)
                {
                    var st = States[i];
                    int fps = st == "sleep" ? 3 : 12;
                    json.Append("    \"").Append(st).Append("\": { \"fps\": ").Append(fps).Append(", \"loop\": ")
                        .Append(st == "jump" || st == "wake" ? "false" : "true").Append(", \"frames\": [");
                    json.Append("\"").Append(st).Append("_00.png\", \"").Append(st).Append("_01.png\"] }");
                    json.AppendLine(i == States.Length - 1 ? "" : ",");
                }
                json.AppendLine("  }");
                json.AppendLine("}");
                File.WriteAllText(Path.Combine(dir, "skin.json"), json.ToString(), new UTF8Encoding(false));

                int made = 0;
                foreach (var st in States)
                {
                    for (int f = 0; f < 2; f++)
                    {
                        var path = Path.Combine(dir, st + "_" + f.ToString("00") + ".png");
                        RenderPlaceholder(path, st, f);
                        made++;
                    }
                }

                var readme = "咕噜桌宠 · 形象包模板\r\n" +
                             "========================\r\n\r\n" +
                             "1. 每个状态的图都放在这个目录里，文件名不要改（例如 idle_00.png）。\r\n" +
                             "2. 图片要求：PNG（可透明）、正方形、最长边不超过 1024，建议 512×512。\r\n" +
                             "3. 建议把角色的脚底画在画布高度的 90% 处（锚点 256,460），这样站着不会浮空。\r\n" +
                             "4. 待机建议 8–12 帧、走路 8 帧、睡觉 2–4 帧；帧率在 skin.json 里改。\r\n" +
                             "5. 改好 skin.json 里的 id / name / description。\r\n" +
                             "6. 全选这些文件 → 右键压缩成 zip（不要套文件夹）→ 设置 · 形象管理 → 导入形象包。\r\n\r\n" +
                             "校验：GuluPet.exe --check-skin <你的.zip>\r\n" +
                             "当前占位帧只是色块，用来确认尺寸和帧序，请全部替换。\r\n";
                File.WriteAllText(Path.Combine(dir, "README.txt"), readme, new UTF8Encoding(false));

                Log.Info("形象包模板已生成: " + dir);
                return "模板已生成：" + dir + "（" + made + " 张占位图，" + States.Length + " 个状态）";
            }
            catch (Exception ex)
            {
                Log.Warn("生成形象包模板失败: " + ex.Message);
                return "FAIL " + ex.Message;
            }
        }

        private static void RenderPlaceholder(string path, string state, int frame)
        {
            const int size = 512;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                // 背景透明，画一个圆角方块 + 状态名 + 帧号
                var color = ColorFromState(state);
                var brush = new SolidColorBrush(color);
                dc.DrawRoundedRectangle(brush, null, new Rect(56, 64, 400, 400), 60, 60);

                var typeface = new Typeface("Microsoft YaHei UI");
                var name = StateNames.ContainsKey(state) ? StateNames[state] : state;
                var t1 = new FormattedText(name + " " + state, System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, typeface, 46, Brushes.White, 1.0);
                dc.DrawText(t1, new Point(256 - t1.Width / 2, 220));

                var t2 = new FormattedText("第 " + (frame + 1) + " 帧 · 请替换成你的图",
                    System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 22,
                    new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), 1.0);
                dc.DrawText(t2, new Point(256 - t2.Width / 2, 300));
            }

            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) encoder.Save(fs);
        }

        private static Color ColorFromState(string state)
        {
            switch (state)
            {
                case "idle": return Color.FromRgb(0xF2, 0xB2, 0x6B);
                case "walk": return Color.FromRgb(0x6B, 0xB2, 0xF2);
                case "sleep": return Color.FromRgb(0x8B, 0x8B, 0xC8);
                case "wake": return Color.FromRgb(0xF2, 0xD0, 0x6B);
                case "happy": return Color.FromRgb(0xF2, 0x8B, 0x8B);
                case "eat": return Color.FromRgb(0x8B, 0xC8, 0x8B);
                case "alarm": return Color.FromRgb(0xF2, 0x6B, 0x6B);
                case "drag": return Color.FromRgb(0xB2, 0x8B, 0xF2);
                case "sad": return Color.FromRgb(0x8B, 0xA8, 0xC8);
                default: return Color.FromRgb(0x6B, 0xC8, 0xB2);
            }
        }
    }
}
