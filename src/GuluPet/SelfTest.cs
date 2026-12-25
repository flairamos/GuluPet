using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using GuluPet.Core;
using GuluPet.Files;
using GuluPet.Pet;
using GuluPet.Reminder;

namespace GuluPet
{
    /// <summary>
    /// 无界面自检：资源完整性、持久化、闹钟时刻推算、暂存/取回、桌面分类规则。
    /// 通过 `GuluPet.exe --selftest` 触发，结果写入 %AppData%\GuluPet\selftest.txt。
    /// </summary>
    public static class SelfTest
    {
        private static readonly StringBuilder Sb = new StringBuilder();
        private static int _pass;
        private static int _fail;

        public static int Run()
        {
            Sb.Clear();
            _pass = 0;
            _fail = 0;
            Line("咕噜桌宠 自检 v" + App.VersionText + "  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Line(new string('-', 62));

            CheckAssets();
            CheckSkins();
            CheckPersistence();
            CheckAlarms();
            CheckClassification();
            CheckOrganizerRoundtrip();
            CheckStash();
            CheckStashRelocation();
            CheckQuotes();
            CheckChat();
            CheckSkinPackImport();
            CheckCaptureTools();
            CheckDndAndHealth();
            CheckTodos();
            CheckProductivityExtras();
            CheckBackup();
            CheckAccessories();
            CheckBehaviors();
            CheckWorkshop();
            CheckI18n();
            CheckAutoStart();
            CheckFinalExtras();

            Line(new string('-', 62));
            Line("结果：通过 " + _pass + " 项，失败 " + _fail + " 项");
            var text = Sb.ToString();

            try
            {
                File.WriteAllText(Path.Combine(AppPaths.Root, "selftest.txt"), text, new UTF8Encoding(false));
            }
            catch { }

            try
            {
                Console.Out.Write(text);
                Console.Out.Flush();
            }
            catch { }

            return _fail == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------
        private static void CheckAssets()
        {
            var quotes = SkinLibrary.ReadResourceText("assets/quotes.json");
            Assert("内嵌语录库存在", quotes != null && quotes.Length > 100);
            var icon = ReadResource("assets/app.ico");
            Assert("内嵌应用图标存在", icon != null && icon.Length > 1000);
        }

        private static void CheckSkins()
        {
            var skins = SkinLibrary.All();
            Assert("内置形象数量 >= 3（当前 " + skins.Count + "）", skins.Count >= 3);

            foreach (var skin in skins)
            {
                Assert("形象 [" + skin.Id + "] 名称有效", !string.IsNullOrEmpty(skin.Name));
                Assert("形象 [" + skin.Id + "] 状态数 >= 10（" + skin.States.Count + "）", skin.States.Count >= 10);
                int frames = 0;
                bool allDecoded = true;
                string bad = null;
                var sizes = new HashSet<string>();
                foreach (var kv in skin.States)
                {
                    var st = kv.Value;
                    if (st.Frames == null || st.Frames.Length == 0) { allDecoded = false; bad = kv.Key + " 无帧"; continue; }
                    frames += st.Frames.Length;
                    foreach (var f in st.Frames)
                    {
                        var bmp = SpriteCache.Get(skin, f);
                        if (bmp == null) { allDecoded = false; bad = f; continue; }
                        sizes.Add(bmp.PixelWidth + "x" + bmp.PixelHeight);
                    }
                }
                Assert("形象 [" + skin.Id + "] 共 " + frames + " 帧全部可解码" + (bad == null ? "" : "（失败：" + bad + "）"), allDecoded);
                Assert("形象 [" + skin.Id + "] 帧尺寸一致 [" + string.Join(",", new List<string>(sizes).ToArray()) + "]", sizes.Count == 1);
                Assert("形象 [" + skin.Id + "] 命中区域完整",
                    skin.HitAreas.ContainsKey("head") && skin.HitAreas.ContainsKey("body") && skin.HitAreas.ContainsKey("tail"));
                Assert("形象 [" + skin.Id + "] 必备状态齐全",
                    skin.States.ContainsKey("idle") && skin.States.ContainsKey("walk") && skin.States.ContainsKey("sleep") &&
                    skin.States.ContainsKey("wake") && skin.States.ContainsKey("happy") && skin.States.ContainsKey("eat") &&
                    skin.States.ContainsKey("alarm") && skin.States.ContainsKey("drag") && skin.States.ContainsKey("sad") &&
                    skin.States.ContainsKey("jump"));
            }
        }

        private static byte[] ReadResource(string path)
        {
            try
            {
                var uri = new Uri("pack://application:,,,/" + path, UriKind.Absolute);
                var info = Application.GetResourceStream(uri);
                if (info == null) return null;
                using (var ms = new MemoryStream())
                {
                    info.Stream.CopyTo(ms);
                    return ms.ToArray();
                }
            }
            catch (Exception ex)
            {
                Line("    资源读取异常: " + path + " -> " + ex.GetType().Name + " " + ex.Message);
                return null;
            }
        }

        private static void CheckPersistence()
        {
            var path = Path.Combine(AppPaths.Root, "selftest-roundtrip.json");
            var data = new PetState { Affection = 123.5, Satiety = 42, Mood = 66, TotalTouches = 7 };
            bool ok = Json.Save(path, data);
            var back = Json.Load(path, new PetState());
            Assert("JSON 写入/读取往返", ok && back != null && Math.Abs(back.Affection - 123.5) < 0.001 && back.TotalTouches == 7);
            try { File.Delete(path); } catch { }

            var bad = Json.LoadFromText<PetState>("{ this is not json ");
            Assert("损坏 JSON 不会抛异常（返回 null）", bad == null);
        }

        private static void CheckAlarms()
        {
            var now = new DateTime(2026, 12, 1, 10, 0, 0); // 周二
            var weekly = new Alarm
            {
                Kind = AlarmKind.Weekly,
                Enabled = true,
                Days = new List<int> { 3, 5 }, // 周三 / 周五
                Hour = 8,
                Minute = 30
            };
            var next = weekly.NextOccurrence(now);
            Assert("重复闹钟推算下次时刻", next.HasValue && next.Value == new DateTime(2026, 12, 2, 8, 30, 0));

            var once = new Alarm { Kind = AlarmKind.Once, Enabled = true, OnceAtLocal = now.AddMinutes(5) };
            Assert("单次闹钟推算下次时刻", once.NextOccurrence(now) == now.AddMinutes(5));

            var past = new Alarm { Kind = AlarmKind.Once, Enabled = true, OnceAtLocal = now.AddMinutes(-5) };
            Assert("过期的单次闹钟不再触发", past.NextOccurrence(now) == null);

            var snoozed = new Alarm
            {
                Kind = AlarmKind.Weekly, Enabled = true, Days = new List<int> { 3 }, Hour = 8, Minute = 0,
                SnoozeUntilLocal = now.AddMinutes(5)
            };
            Assert("贪睡优先于常规时刻", snoozed.NextOccurrence(now) == now.AddMinutes(5));

            var disabled = new Alarm { Kind = AlarmKind.Weekly, Enabled = false, Days = new List<int> { 2 }, Hour = 9, Minute = 0 };
            Assert("停用的闹钟不参与推算", disabled.NextOccurrence(now) == null);

            var recent = AlarmService.MostRecentOccurrence(weekly, now);
            Assert("最近一次应响时刻（周二回看应为上周五）",
                recent.HasValue && recent.Value == new DateTime(2026, 11, 27, 8, 30, 0));
        }

        private static void CheckClassification()
        {
            var cases = new Dictionary<string, string>
            {
                { "合同.docx", "文档" }, { "报表.xlsx", "文档" }, { "说明书.pdf", "文档" },
                { "截图.PNG", "图片" }, { "photo.jpg", "图片" },
                { "备份.zip", "压缩包" }, { "镜像.7z", "压缩包" },
                { "setup.exe", "安装包" }, { "patch.msi", "安装包" },
                { "unknown.xyz", "其他" }, { "noext", "其他" }
            };
            bool all = true;
            foreach (var kv in cases)
            {
                var got = OrganizerService.Classify(kv.Key);
                if (got != kv.Value) { all = false; Line("    分类不符: " + kv.Key + " -> " + got + "（期望 " + kv.Value + "）"); }
            }
            Assert("桌面整理分类规则（" + cases.Count + " 个样例）", all);
        }

        private static void CheckOrganizerRoundtrip()
        {
            string src = Path.Combine(Path.GetTempPath(), "gulupet-org-" + Guid.NewGuid().ToString("N"));
            string tidy = Path.Combine(Path.GetTempPath(), "gulupet-tidy-" + Guid.NewGuid().ToString("N"));
            string oldRoot = App.Settings.Current.TidyRoot;
            var oldExclude = App.Settings.Current.ExcludeExtensions;
            string journalPath = AppPaths.OrganizeFile;
            byte[] journalBackup = null;
            string petStatePath = AppPaths.PetStateFile;
            byte[] petStateBackup = null;
            try
            {
                if (File.Exists(journalPath)) journalBackup = File.ReadAllBytes(journalPath);
                if (File.Exists(petStatePath)) petStateBackup = File.ReadAllBytes(petStatePath);
                App.Settings.Current.ExcludeExtensions = new List<string> { ".lnk", ".url", ".ini" };

                Directory.CreateDirectory(src);
                File.WriteAllText(Path.Combine(src, "季度汇报.docx"), "x");
                File.WriteAllText(Path.Combine(src, "截图.png"), "x");
                File.WriteAllText(Path.Combine(src, "备份.zip"), "x");
                File.WriteAllText(Path.Combine(src, "快捷方式.lnk"), "x"); // 默认排除
                App.Settings.Current.TidyRoot = tidy;

                var plan = App.Organizer.BuildPlan(src);
                Assert("整理计划：3 个可归类 + 1 个被排除（实际 " + plan.Moves.Count + "/" + plan.Skipped + "）",
                    plan.Moves.Count == 3 && plan.Skipped == 1);

                var batch = App.Organizer.Execute(plan);
                bool moved = batch != null && batch.Moves.Count == 3
                             && File.Exists(Path.Combine(tidy, "文档", "季度汇报.docx"))
                             && File.Exists(Path.Combine(tidy, "图片", "截图.png"))
                             && File.Exists(Path.Combine(tidy, "压缩包", "备份.zip"));
                Assert("整理执行：按类型归档到子目录", moved);
                Assert("整理执行：排除项留在原处", File.Exists(Path.Combine(src, "快捷方式.lnk")) &&
                                                 Directory.GetFiles(src).Length == 1);

                int restored = App.Organizer.UndoLast();
                Assert("撤销整理：文件全部回到原处", restored == 3
                        && File.Exists(Path.Combine(src, "季度汇报.docx"))
                        && !File.Exists(Path.Combine(tidy, "文档", "季度汇报.docx")));
            }
            catch (Exception ex)
            {
                Assert("桌面整理往返测试", false);
                Line("    异常: " + ex.Message);
            }
            finally
            {
                App.Settings.Current.TidyRoot = oldRoot;
                App.Settings.Current.ExcludeExtensions = oldExclude;
                try
                {
                    if (journalBackup != null) File.WriteAllBytes(journalPath, journalBackup);
                    else if (File.Exists(journalPath)) File.Delete(journalPath);
                    App.Organizer.Load();

                    // 自检不应污染用户真实的养成数据
                    if (petStateBackup != null) File.WriteAllBytes(petStatePath, petStateBackup);
                    else if (File.Exists(petStatePath)) File.Delete(petStatePath);
                    App.PetState.Load();
                }
                catch { }
                try { if (Directory.Exists(src)) Directory.Delete(src, true); } catch { }
                try { if (Directory.Exists(tidy)) Directory.Delete(tidy, true); } catch { }
            }
        }

        private static void CheckStash()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "gulupet-selftest-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(tmp, "hello gulu");
                string err;
                int added = App.Stash.AddFiles(new[] { tmp }, out err);
                Assert("拖入暂存（文件被移动到暂存目录）", added == 1 && !File.Exists(tmp));

                var entries = new List<StashEntry>(App.Stash.Entries);
                var entry = entries.Count > 0 ? entries[0] : null;
                Assert("暂存索引条目有效", entry != null && !string.IsNullOrEmpty(entry.OriginalPath));

                if (entry != null)
                {
                    string msg;
                    bool restored = App.Stash.Restore(entry, out msg);
                    Assert("取回原路径", restored && File.Exists(tmp));
                }
            }
            catch (Exception ex)
            {
                Assert("暂存箱流程", false);
                Line("    异常: " + ex.Message);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        private static void CheckQuotes()
        {
            var q = App.Quotes;
            string[] cats = { "idle", "greet_morning", "pet_head", "pet_body", "pet_tail", "feed", "alarm",
                              "sedentary", "organize_done", "stash_in", "level_up", "work_mode" };
            bool all = true;
            foreach (var c in cats)
            {
                var s = q.Get(c, "咕噜");
                if (string.IsNullOrEmpty(s) || s == "……") { all = false; Line("    缺台词分类: " + c); }
            }
            Assert("语录库覆盖 " + cats.Length + " 个场景", all);
            Assert("问候会按时间选择", !string.IsNullOrEmpty(q.Greeting("咕噜")));
        }

        /// <summary>文件箱目录可切换，且已有文件会一并迁移过去。</summary>
        private static void CheckStashRelocation()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "gulupet-stashmove-" + Guid.NewGuid().ToString("N"));
            var originalOverride = AppPaths.StashDirOverride;
            try
            {
                string src = Path.Combine(Path.GetTempPath(), "gulupet-mv-" + Guid.NewGuid().ToString("N") + ".txt");
                File.WriteAllText(src, "x");
                string err;
                int n = App.Stash.AddFiles(new[] { src }, out err);

                string msg = null;
                bool moved = n == 1 && App.ChangeStashDir(tmp, out msg);
                var entries = new List<StashEntry>(App.Stash.Entries);
                bool usable = entries.Count > 0 && !string.IsNullOrEmpty(entries[0].StoredName) &&
                              File.Exists(Path.Combine(tmp, entries[0].StoredName));
                Assert("文件箱目录可切换并迁移已有文件（" + (moved ? msg : "切换失败") + "）", moved && usable);
            }
            catch (Exception ex)
            {
                Assert("文件箱目录迁移", false);
                Line("    异常: " + ex.Message);
            }
            finally
            {
                try { string m; App.ChangeStashDir(originalOverride ?? "", out m); } catch { }
                // 自检自身产生的临时条目要清掉，不能留在用户的文件箱里
                try
                {
                    foreach (var e in new List<StashEntry>(App.Stash.Entries))
                    {
                        if (e.DisplayName != null &&
                            e.DisplayName.StartsWith("gulupet-mv-", StringComparison.OrdinalIgnoreCase))
                            App.Stash.Delete(e, false);
                    }
                }
                catch { }
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
            }
        }

        // ------------------------------------------------------------------
        /// <summary>内置聊天技能：必须有短回复、能覆盖常见问法，且气泡版本不超长。</summary>
        private static void CheckChat()
        {
            var engine = new Chat.SkillEngine();
            Assert("技能回复：打招呼", engine.Reply("你好").Length > 0);
            Assert("技能回复：问时间带冒号", engine.Reply("现在几点了").Contains(":"));
            Assert("技能回复：问闹钟不空", engine.Reply("我的闹钟呢").Length > 0);
            Assert("技能回复：问番茄钟不空", engine.Reply("番茄钟在跑吗").Length > 0);
            Assert("技能回复：问文件箱不空", engine.Reply("文件箱里有啥").Length > 0);
            Assert("技能回复：未知问题有兜底", engine.Reply("请帮我证明黎曼猜想").Length > 0);
            Assert("技能回复都不超过 30 字",
                engine.Reply("你好").Length <= 30 && engine.Reply("现在几点了").Length <= 30 &&
                engine.Reply("我的闹钟呢").Length <= 30 && engine.Reply("请帮我证明黎曼猜想").Length <= 30);

            var longText = "这是一段为了测试气泡截断而特意写得很长很长的回复内容，它应该被裁剪到气泡能放下的长度为止。";
            var shortText = Chat.ChatService.MakeShort(longText);
            Assert("气泡精简版不超过 34 字（实际 " + shortText.Length + "）", shortText.Length <= 34);

            Assert("接口地址补全：裸域名", Chat.OpenAiChatClient.NormalizeEndpoint("api.example.com") == "https://api.example.com/v1/chat/completions");
            Assert("接口地址补全：带 /v1", Chat.OpenAiChatClient.NormalizeEndpoint("https://api.openai.com/v1") == "https://api.openai.com/v1/chat/completions");
            Assert("接口地址补全：完整端点不改写",
                Chat.OpenAiChatClient.NormalizeEndpoint("https://x.ai/v1/chat/completions") == "https://x.ai/v1/chat/completions");

            var cipher = Chat.SecretStore.Protect("sk-test-123");
            Assert("API Key 加密存储可还原", Chat.SecretStore.Unprotect(cipher) == "sk-test-123" && cipher != "sk-test-123");
        }

        /// <summary>形象包导入：合法包能装上并切换，含可执行文件的包必须被拒绝。</summary>
        private static void CheckSkinPackImport()
        {
            string work = Path.Combine(Path.GetTempPath(), "gulupet-pack-" + Guid.NewGuid().ToString("N"));
            string goodZip = work + "-good.zip";
            string badZip = work + "-bad.zip";
            string installedId = null;
            try
            {
                Directory.CreateDirectory(work);
                var png = ReadResourceBytes("assets/skins/cat/idle_00.png");
                Assert("形象包测试素材可读", png != null && png.Length > 1000);
                File.WriteAllBytes(Path.Combine(work, "idle_00.png"), png ?? new byte[0]);
                File.WriteAllBytes(Path.Combine(work, "idle_01.png"), png ?? new byte[0]);
                File.WriteAllText(Path.Combine(work, "skin.json"), @"{
  ""id"": ""selftestpack"",
  ""name"": ""自检形象"",
  ""description"": ""自检用的一次性形象包"",
  ""canvas"": { ""width"": 512, ""height"": 512 },
  ""display"": { ""width"": 208, ""height"": 208 },
  ""anchor"": { ""x"": 256, ""y"": 460 },
  ""hitAreas"": {
    ""head"": { ""x"": 0.22, ""y"": 0.10, ""w"": 0.56, ""h"": 0.36 },
    ""body"": { ""x"": 0.20, ""y"": 0.44, ""w"": 0.60, ""h"": 0.40 },
    ""tail"": { ""x"": 0.62, ""y"": 0.52, ""w"": 0.36, ""h"": 0.34 }
  },
  ""states"": {
    ""idle"": { ""fps"": 8, ""loop"": true, ""frames"": [""idle_00.png"", ""idle_01.png""] }
  }
}", new UTF8Encoding(false));

                if (File.Exists(goodZip)) File.Delete(goodZip);
                System.IO.Compression.ZipFile.CreateFromDirectory(work, goodZip);
                var ok = Pet.SkinPacks.Import(goodZip);
                Assert("形象包导入成功（" + (ok.Message ?? "") + "）", ok.Ok && ok.Skin != null);
                if (ok.Ok && ok.Skin != null)
                {
                    installedId = ok.Skin.Id;
                    Assert("导入后出现在形象列表并可解码",
                        Pet.SkinLibrary.Get(installedId) != null && Pet.SpriteCache.Get(ok.Skin, "idle_00.png") != null);
                }

                // 恶意包：不允许可执行文件
                var badDir = Path.Combine(work, "bad");
                Directory.CreateDirectory(badDir);
                File.Copy(Path.Combine(work, "skin.json"), Path.Combine(badDir, "skin.json"), true);
                File.WriteAllBytes(Path.Combine(badDir, "evil.exe"), new byte[] { 0x4D, 0x5A });
                if (File.Exists(badZip)) File.Delete(badZip);
                System.IO.Compression.ZipFile.CreateFromDirectory(badDir, badZip);
                var bad = Pet.SkinPacks.Import(badZip);
                Assert("形象包拒绝包含可执行文件（" + (bad.Message ?? "") + "）", !bad.Ok);
            }
            catch (Exception ex)
            {
                Assert("形象包导入流程", false);
                Line("    异常: " + ex.Message);
            }
            finally
            {
                try
                {
                    if (installedId != null)
                    {
                        var s = Pet.SkinLibrary.Get(installedId);
                        string m;
                        if (s != null && s.IsExternal) Pet.SkinPacks.Remove(s, out m);
                    }
                }
                catch { }
                try { if (File.Exists(goodZip)) File.Delete(goodZip); } catch { }
                try { if (File.Exists(badZip)) File.Delete(badZip); } catch { }
                try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { }
            }
        }

        private static byte[] ReadResourceBytes(string path)
        {
            try
            {
                var uri = new Uri("pack://application:,,,/" + path, UriKind.Absolute);
                var info = Application.GetResourceStream(uri);
                if (info == null) return null;
                using (var ms = new MemoryStream())
                {
                    info.Stream.CopyTo(ms);
                    return ms.ToArray();
                }
            }
            catch { return null; }
        }

        /// <summary>截图工具链：GIF 编码器与滚动拼接算法的自检。</summary>
        private static void CheckCaptureTools()
        {
            try
            {
                string detail;
                bool ok = Capture.GifEncoder.SelfCheck(out detail);
                Assert("GIF 编码器可用（" + detail + "）", ok);
            }
            catch (Exception ex) { Assert("GIF 编码器可用", false); Line("    异常: " + ex.Message); }

            try
            {
                string detail;
                bool ok = Capture.ScrollStitcher.SelfCheck(out detail);
                Assert("滚动长图拼接可用（" + detail + "）", ok);
            }
            catch (Exception ex) { Assert("滚动长图拼接可用", false); Line("    异常: " + ex.Message); }

            try
            {
                var bytes = Capture.ScreenCapture.CaptureBgra(0, 0, 16, 12);
                Assert("抓屏接口可返回像素", bytes != null && bytes.Length == 16 * 12 * 4);
            }
            catch (Exception ex) { Assert("抓屏接口可返回像素", false); Line("    异常: " + ex.Message); }

            try
            {
                var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "gulupet-hotkey-" + Guid.NewGuid().ToString("N"));
                uint mods, vk;
                string why;
                bool ok1 = Interop.HotKeyManager.TryParse("Ctrl+Alt+G", out mods, out vk, out why) && vk == 'G';
                bool ok2 = Interop.HotKeyManager.TryParse("F1", out mods, out vk, out why) && mods == 0;
                bool ok3 = !Interop.HotKeyManager.TryParse("Ctrl+NoSuchKey", out mods, out vk, out why);
                Assert("快捷键解析：组合键/单键/非法键", ok1 && ok2 && ok3);

                var def = new Core.AppSettings();
                bool ok4 = def.HotKeyCapture == "F1" && def.HotKeyPin == "F3" &&
                           Interop.HotKeyManager.Normalize(def.HotKeyCapture) == "F1" &&
                           Interop.HotKeyManager.Normalize(def.HotKeyPin) == "F3";
                Assert("快捷键：默认 F1 截图 / F3 贴图不串键", ok4);
            }
            catch (Exception ex) { Assert("快捷键解析", false); Line("    异常: " + ex.Message); }
        }

        /// <summary>勿扰时段与健康提醒的时间解析。</summary>
        private static void CheckDndAndHealth()
        {
            TimeSpan t;
            Assert("时间解析：8:5 → 08:05", Core.AppSettings.TryParseTime("8:5", out t) && t.Hours == 8 && t.Minutes == 5);
            Assert("时间解析：25:00 非法", !Core.AppSettings.TryParseTime("25:00", out t));
            Assert("时间解析：全角冒号", Core.AppSettings.TryParseTime("22：30", out t) && t.Hours == 22 && t.Minutes == 30);

            var s = new Core.AppSettings { DndEnabled = true, DndStart = "22:30", DndEnd = "08:00" };
            bool night = s.IsDndNow(new DateTime(2026, 12, 2, 23, 0, 0));
            bool earlyMorning = s.IsDndNow(new DateTime(2026, 12, 2, 7, 0, 0));
            bool noon = s.IsDndNow(new DateTime(2026, 12, 2, 12, 0, 0));
            Assert("勿扰时段：跨零点正确（23:00✓ 07:00✓ 12:00✗）", night && earlyMorning && !noon);

            var day = new Core.AppSettings { DndEnabled = true, DndStart = "09:00", DndEnd = "18:00" };
            Assert("勿扰时段：普通区间", day.IsDndNow(new DateTime(2026, 12, 2, 10, 0, 0)) &&
                                       !day.IsDndNow(new DateTime(2026, 12, 2, 19, 0, 0)));
            Assert("勿扰时段：关闭时不生效", !new Core.AppSettings { DndEnabled = false }.IsDndNow(DateTime.Now));
        }

        /// <summary>待办：增删改、到点提醒只触发一次、持久化。</summary>
        private static void CheckTodos()
        {
            string backup = null;
            bool hadFile = File.Exists(AppPaths.TodoFile);
            try
            {
                if (hadFile) backup = File.ReadAllText(AppPaths.TodoFile);
                File.WriteAllText(AppPaths.TodoFile, "{\"items\":[]}", new UTF8Encoding(false));

                var svc = new Todos.TodoService();
                svc.Load();
                int fired = 0;
                svc.Due += t => fired++;

                var a = svc.Add("写周报", null);
                var b = svc.Add("到点的事", DateTime.Now.AddSeconds(-1));
                Assert("待办：新增两条且新的在前", svc.Items.Count == 2 && svc.Items[0].Id == b.Id);

                svc.Toggle(a.Id);
                bool toggled = false;
                foreach (var it in svc.Items) if (it.Id == a.Id && it.Done) toggled = true;
                Assert("待办：勾选完成", toggled);

                svc.CheckDue();
                Assert("待办：到点触发一次", fired == 1);
                svc.CheckDue();
                Assert("待办：不重复提醒", fired == 1);

                svc.Remove(b.Id);
                Assert("待办：删除", svc.Items.Count == 1);
                Assert("待办：持久化到文件", File.ReadAllText(AppPaths.TodoFile).Contains("写周报"));
            }
            catch (Exception ex)
            {
                Assert("待办流程", false);
                Line("    异常: " + ex.Message);
            }
            finally
            {
                try
                {
                    if (backup != null) File.WriteAllText(AppPaths.TodoFile, backup, new UTF8Encoding(false));
                    else if (File.Exists(AppPaths.TodoFile)) File.Delete(AppPaths.TodoFile);
                }
                catch { }
            }
        }

        /// <summary>P3 扩展：ICS 解析、节日彩蛋、语音清洗、白噪音 WAV、剪贴板条目。</summary>
        private static void CheckProductivityExtras()
        {
            try
            {
                // 用将来的日期，避免固定日期过期后被 ToAlarms 当成已过期事件过滤掉
                string stampOnce = DateTime.Today.AddDays(7).ToString("yyyyMMdd") + "T140000";
                string stampWeekly = DateTime.Today.AddDays(8).ToString("yyyyMMdd") + "T093000";
                string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" +
                             "BEGIN:VEVENT\r\nSUMMARY:项目评审\r\nDTSTART:" + stampOnce + "\r\nEND:VEVENT\r\n" +
                             "BEGIN:VEVENT\r\nSUMMARY:每周站会\r\nDTSTART:" + stampWeekly + "\r\n" +
                             "RRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\r\nEND:VEVENT\r\n" +
                             "END:VCALENDAR\r\n";
                var events = Calendar.IcsImporter.Parse(ics);
                Assert("ICS：解析出两条日程", events.Count == 2);
                int skipped;
                var alarms = Calendar.IcsImporter.ToAlarms(events, out skipped);
                Assert("ICS：单次日程转成一次性闹钟",
                    alarms.Count == 2 && alarms[0].Kind == Core.AlarmKind.Once &&
                    alarms[0].OnceAtLocal.Hour == 14 && alarms[0].OnceAtLocal.Minute == 0);
                Assert("ICS：周重复转成周一三五 09:30",
                    alarms[1].Kind == Core.AlarmKind.Weekly && alarms[1].Hour == 9 && alarms[1].Minute == 30 &&
                    alarms[1].Days.Count == 3 && alarms[1].Days.Contains(1) && alarms[1].Days.Contains(3) &&
                    alarms[1].Days.Contains(5));
            }
            catch (Exception ex) { Assert("ICS 解析", false); Line("    异常: " + ex.Message); }

            Assert("节日彩蛋：圣诞当天有台词",
                Culture.Festival.TodayLine(new DateTime(2026, 12, 25), "咕噜") != null);
            Assert("节日彩蛋：平常日子不硬凑",
                Culture.Festival.TodayLine(new DateTime(2026, 11, 15), "咕噜") == null);

            Assert("语音清洗：去掉括号说明与省略号",
                Speech.Voice.CleanForSpeech("好呀（蹭蹭）……马上来") == "好呀，马上来");

            try
            {
                var wav = Audio.WhiteNoiseService.BuildRainWav(0.3);
                bool header = wav.Length > 44 && wav[0] == 'R' && wav[1] == 'I' && wav[2] == 'F' && wav[3] == 'F' &&
                              wav[8] == 'W' && wav[9] == 'A' && wav[10] == 'V' && wav[11] == 'E';
                int dataLen = BitConverter.ToInt32(wav, 40);
                Assert("白噪音：WAV 头与数据长度正确",
                    header && dataLen == wav.Length - 44 && dataLen > 300000);
            }
            catch (Exception ex) { Assert("白噪音 WAV 生成", false); Line("    异常: " + ex.Message); }

            try
            {
                var item = new ClipboardHistory.ClipItem { Text = new string('x', 300) };
                Assert("剪贴板：长文本预览会被截断", item.Preview.Length <= 92 && item.Preview.EndsWith("…"));
            }
            catch (Exception ex) { Assert("剪贴板条目", false); Line("    异常: " + ex.Message); }

            try
            {
                // SAPI 属于系统组件：这台机器没装语音包时只做提示，不算失败
                bool ok = Speech.Voice.Available;
                if (ok) Assert("语音引擎可用（系统 SAPI）", true);
                else Line("  [SKIP] 系统未安装语音组件，语音朗读不可用（功能本身可关闭）");
            }
            catch (Exception ex) { Line("  [SKIP] 语音检测异常: " + ex.Message); }
        }

        /// <summary>备份迁移：导出（含加密）、错误口令拒绝、正确口令恢复、损坏文件拒绝。</summary>
        private static void CheckBackup()
        {
            string root = Path.Combine(Path.GetTempPath(), "gulu-bak-root-" + Guid.NewGuid().ToString("N"));
            string plain = Path.Combine(Path.GetTempPath(), "gulu-bak-" + Guid.NewGuid().ToString("N") + ".gpbak");
            string enc = plain + ".enc";
            try
            {
                Directory.CreateDirectory(root);
                File.WriteAllText(Path.Combine(root, "settings.json"), "{\"petName\":\"测试猫\"}");
                File.WriteAllText(Path.Combine(root, "petstate.json"), "{\"affection\":123}");

                var e1 = Data.BackupService.Export(plain, null, false, root);
                Assert("备份导出（未加密）", e1.Ok && File.Exists(plain) && !Data.BackupService.IsEncryptedFile(plain));

                var e2 = Data.BackupService.Export(enc, "pw123", false, root);
                Assert("备份导出（加密）", e2.Ok && Data.BackupService.IsEncryptedFile(enc));

                var wrong = Data.BackupService.Import(enc, "wrong", root, false);
                Assert("错误口令不能导入", !wrong.Ok);

                var restore1 = root + "-r1";
                Directory.CreateDirectory(restore1);
                var i1 = Data.BackupService.Import(enc, "pw123", restore1, false);
                Assert("加密备份可恢复且内容一致",
                    i1.Ok && File.ReadAllText(Path.Combine(restore1, "settings.json")).Contains("测试猫"));

                var restore2 = root + "-r2";
                Directory.CreateDirectory(restore2);
                var i2 = Data.BackupService.Import(plain, "", restore2, false);
                Assert("未加密备份可恢复", i2.Ok && File.Exists(Path.Combine(restore2, "petstate.json")));

                var junk = Path.Combine(Path.GetTempPath(), "gulu-junk-" + Guid.NewGuid().ToString("N") + ".gpbak");
                File.WriteAllText(junk, "this is not a backup");
                var i3 = Data.BackupService.Import(junk, "", root, false);
                Assert("损坏文件被拒绝", !i3.Ok);
                try { File.Delete(junk); } catch { }
            }
            catch (Exception ex)
            {
                Assert("备份迁移流程", false);
                Line("    异常: " + ex.Message);
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
                try { if (Directory.Exists(root + "-r1")) Directory.Delete(root + "-r1", true); } catch { }
                try { if (Directory.Exists(root + "-r2")) Directory.Delete(root + "-r2", true); } catch { }
                try { if (File.Exists(plain)) File.Delete(plain); } catch { }
                try { if (File.Exists(enc)) File.Delete(enc); } catch { }
            }
        }

        /// <summary>配饰：skin.json 里的 accessories 能被解析出来，并按 id 取到。</summary>
        private static void CheckAccessories()
        {
            try
            {
                var json = "{\"id\":\"t\",\"name\":\"测试\",\"canvas\":{\"width\":512,\"height\":512}," +
                           "\"states\":{\"idle\":{\"fps\":8,\"loop\":true,\"frames\":[\"idle_00.png\"]}}," +
                           "\"accessories\":[{\"id\":\"badge\",\"name\":\"徽章\",\"image\":\"acc_badge.png\"," +
                           "\"x\":0.0,\"y\":0.0,\"scale\":1.0,\"rotation\":0}]}";
                var skin = Pet.Skin.LoadFromJson(json, null);
                Assert("配饰：能从 skin.json 解析", skin != null && skin.Accessories.Count == 1 &&
                    skin.Accessories[0].Id == "badge" && skin.Accessories[0].Name == "徽章");
                Assert("配饰：按 id 能取到", skin.GetAccessory("badge") != null && skin.GetAccessory("nope") == null);

                int count = 0;
                foreach (var s in Pet.SkinLibrary.Builtins)
                    if (s.Accessories != null && s.Accessories.Count > 0) count++;
                Assert("配饰：内置形象都带了一件（" + count + "/3）", count == 3);
            }
            catch (Exception ex)
            {
                Assert("配饰解析", false);
                Line("    异常: " + ex.Message);
            }
        }

        /// <summary>行为包：解析 + 触发条件判定。</summary>
        private static void CheckBehaviors()
        {
            try
            {
                var json = "{\"id\":\"t\",\"name\":\"测试\",\"canvas\":{\"width\":512,\"height\":512}," +
                           "\"states\":{\"idle\":{\"fps\":8,\"loop\":true,\"frames\":[\"idle_00.png\"]}}," +
                           "\"behaviors\":[{\"when\":\"hourly\",\"state\":\"happy\",\"line\":\"整点啦\",\"everyMinutes\":45}]}";
                var skin = Pet.Skin.LoadFromJson(json, null);
                Assert("行为包：从 skin.json 解析",
                    skin != null && skin.Behaviors.Count == 1 && skin.Behaviors[0].When == "hourly" &&
                    skin.Behaviors[0].EveryMinutes == 45);

                var now = new DateTime(2026, 12, 2, 10, 0, 30);
                Assert("行为包：hourly 在整点触发", Pet.BehaviorRule.Matches("hourly", 0, now));
                Assert("行为包：hourly 非整点不触发",
                    !Pet.BehaviorRule.Matches("hourly", 0, new DateTime(2026, 12, 2, 10, 20, 0)));
                Assert("行为包：idle_15m 需满 15 分钟",
                    Pet.BehaviorRule.Matches("idle_15m", 901, now) && !Pet.BehaviorRule.Matches("idle_15m", 600, now));
                Assert("行为包：未知条件不触发", !Pet.BehaviorRule.Matches("magic", 99999, now));

                int total = 0;
                foreach (var s in Pet.SkinLibrary.Builtins) total += s.Behaviors == null ? 0 : s.Behaviors.Count;
                Assert("行为包：内置形象都带了一条（" + total + "/6）", total >= 6);
            }
            catch (Exception ex)
            {
                Assert("行为包解析", false);
                Line("    异常: " + ex.Message);
            }
        }

        /// <summary>形象工坊：文件夹归类 → 生成 skin.json → 打包 → 能被校验通过。</summary>
        private static void CheckWorkshop()
        {
            var dir = Path.Combine(Path.GetTempPath(), "gulu-ws-" + Guid.NewGuid().ToString("N"));
            var zip = dir + ".zip";
            try
            {
                Directory.CreateDirectory(dir);
                MakeTestPng(Path.Combine(dir, "idle_00.png"), Color.FromRgb(0xF2, 0xB2, 0x6B));
                MakeTestPng(Path.Combine(dir, "idle_01.png"), Color.FromRgb(0xF2, 0xC8, 0x8B));
                MakeTestPng(Path.Combine(dir, "walk_00.png"), Color.FromRgb(0x6B, 0xB2, 0xF2));
                MakeTestPng(Path.Combine(dir, "封面图.png"), Color.FromRgb(0x88, 0x88, 0x88));   // 不认识的前缀

                var draft = Pet.SkinPackBuilder.Scan(dir);
                Assert("工坊：按前缀归类出 idle×2 + walk×1",
                    draft.States.Count == 2 && draft.States["idle"].Count == 2 && draft.States["walk"].Count == 1);
                Assert("工坊：不认识的文件被忽略", draft.Ignored.Count == 1);

                var json = Pet.SkinPackBuilder.BuildJson(draft);
                var skin = Pet.Skin.LoadFromJson(json, null);
                Assert("工坊：生成的 skin.json 可解析且帧数正确",
                    skin != null && skin.States.ContainsKey("idle") && skin.States["idle"].Frames.Length == 2);

                var err = Pet.SkinPackBuilder.BuildZip(draft, zip);
                Assert("工坊：能打包成 zip", err == null && File.Exists(zip));

                var vr = Pet.SkinPacks.Validate(zip);
                Assert("工坊：打出的包能通过校验", vr.Ok);
            }
            catch (Exception ex)
            {
                Assert("形象工坊流程", false);
                Line("    异常: " + ex.Message);
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
                try { if (File.Exists(zip)) File.Delete(zip); } catch { }
            }
        }

        /// <summary>写一张纯色 PNG（自检用，不依赖外部素材）。</summary>
        private static void MakeTestPng(string path, Color color)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, 128, 128));
            var rtb = new RenderTargetBitmap(128, 128, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) enc.Save(fs);
        }

        /// <summary>i18n：中英文切换、语料语言切换、词条完整性。</summary>
        private static void CheckI18n()
        {
            try
            {
                string old = App.Settings == null ? null : App.Settings.Current.Lang;
                if (App.Settings == null) { Line("  [SKIP] 设置未初始化，跳过 i18n 自检"); return; }

                App.Settings.Current.Lang = "zh";
                string zh = Core.I18n.T("menu.settings");
                string zhQuote = App.Quotes.Idle("咕噜");

                App.Settings.Current.Lang = "en";
                string en = Core.I18n.T("menu.settings");
                string enQuote = App.Quotes.Idle("Gulu");

                // 整界面翻译：整句命中、片段拼接、用户内容不动
                string whole = Core.I18n.Translate("待办");
                string mixed = Core.I18n.Translate("共 3 条未完成。");
                string user = Core.I18n.Translate("我的周报");

                Assert("i18n：中文文案", zh == "设置…");
                Assert("i18n：英文文案", en == "Settings…");
                Assert("i18n：英文台词不含中文", IsAscii(enQuote) && enQuote.Length > 0);
                Assert("i18n：中文台词含中文", !IsAscii(zhQuote));
                Assert("i18n：整句翻译", whole == "To-dos");
                Assert("i18n：拼接句翻译成英文", IsAscii(mixed) && mixed.Contains("3"));
                Assert("i18n：用户内容不被改写", user == "我的周报");

                // 界面元素级别：英文翻译 → 切回中文能原样还原
                var panel = new System.Windows.Controls.StackPanel();
                var tb = new System.Windows.Controls.TextBlock { Text = "待办" };
                var btn = new System.Windows.Controls.Button { Content = "保存闹钟" };
                panel.Children.Add(tb);
                panel.Children.Add(btn);

                App.Settings.Current.Lang = "en";
                Core.I18n.Apply(panel);
                bool translated = tb.Text == "To-dos" && (btn.Content as string) == "Save alarm";

                App.Settings.Current.Lang = "zh";
                Core.I18n.Restore(panel);
                bool restored = tb.Text == "待办" && (btn.Content as string) == "保存闹钟";

                Assert("i18n：界面元素翻译成英文", translated);
                Assert("i18n：切回中文能还原原文", restored);

                // 贴图窗口：橙色边框必须在，且不遮挡鼠标操作
                try
                {
                    var px = new byte[4 * 4 * 4];
                    var bmp = System.Windows.Media.Imaging.BitmapSource.Create(4, 4, 96, 96,
                        System.Windows.Media.PixelFormats.Bgra32, null, px, 4 * 4);
                    var pin = new UI.PinWindow(bmp, new System.Windows.Point(0, 0), 1.0);
                    var frame = pin.FindName("Frame") as System.Windows.Controls.Border;
                    bool okBorder = frame != null
                                    && frame.BorderThickness.Left >= 2
                                    && frame.IsHitTestVisible == false;
                    var brush = frame != null ? frame.BorderBrush as System.Windows.Media.SolidColorBrush : null;
                    bool okColor = brush != null && brush.Color == (System.Windows.Media.Color)
                        System.Windows.Media.ColorConverter.ConvertFromString("#FF8A65");
                    pin.Close();
                    Assert("贴图：有橙色边框且不拦截鼠标", okBorder);
                    Assert("贴图：边框是主题橙色", okColor);
                }
                catch (Exception ex)
                {
                    Assert("贴图：橙色边框可用", false);
                    Log.Warn("贴图边框检查失败: " + ex.Message);
                }

                App.Settings.Current.Lang = old ?? "zh";
            }
            catch (Exception ex)
            {
                Assert("i18n 流程", false);
                Line("    异常: " + ex.Message);
            }
        }

        private static bool IsAscii(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (var ch in s) if (ch > 127) return false;
            return true;
        }

        /// <summary>开机自启：命令拼接、StartupApproved 禁用标记清理、Run 项增删（只在临时注册表键里演练）。</summary>
        private static void CheckAutoStart()
        {
            try
            {
                string exe = @"C:\Program Files\GuluPet\GuluPet.exe";
                string cmd = SettingsService.BuildAutoStartCommand(exe);
                string quoted = SettingsService.BuildAutoStartCommand("  \"" + exe + "\"  ");
                Assert("自启：命令行带引号与 --startup", cmd == "\"" + exe + "\" --startup" && quoted == cmd);

                Assert("自启：StartupApproved 02/06 视为启用，03 视为禁用",
                    !SettingsService.IsStartupApprovedBlocked(new byte[] { 0x02, 0, 0, 0 }) &&
                    !SettingsService.IsStartupApprovedBlocked(new byte[] { 0x06, 0, 0, 0 }) &&
                    SettingsService.IsStartupApprovedBlocked(new byte[] { 0x03, 0, 0, 0 }));

                string actualExe = AppPaths.ExePath;
                Assert("自启：当前 ExePath 指向 GuluPet.exe 且存在",
                    string.Equals(Path.GetFileName(actualExe), "GuluPet.exe", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(actualExe));
            }
            catch (Exception ex) { Assert("自启：命令/路径", false); Line("    异常: " + ex.Message); }

            string root = @"Software\GuluPetSelfTest\" + Guid.NewGuid().ToString("N");
            string runKey = root + @"\Run";
            string approvedKey = root + @"\Approved\Run";
            string approved32Key = root + @"\Approved\Run32";
            string valueName = "GuluPet";
            string exePath = @"C:\Program Files\GuluPet\GuluPet.exe";
            string expected = SettingsService.BuildAutoStartCommand(exePath);
            byte[] disabledMark = { 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            try
            {
                // 模拟：Run 里是旧路径，StartupApproved 里还留着被任务管理器/清理软件禁用的标记
                using (var k = Registry.CurrentUser.CreateSubKey(runKey))
                    k.SetValue(valueName, "\"C:\\Old\\GuluPet.exe\" --startup");
                using (var k = Registry.CurrentUser.CreateSubKey(approvedKey))
                    k.SetValue(valueName, disabledMark, RegistryValueKind.Binary);
                using (var k = Registry.CurrentUser.CreateSubKey(approved32Key))
                    k.SetValue(valueName, disabledMark, RegistryValueKind.Binary);

                Assert("自启：旧路径或被禁用标记存在时判定为未启用",
                    !SettingsService.IsAutoStartEnabledAt(runKey, approvedKey, approved32Key, valueName, expected));

                SettingsService.ApplyAutoStartRegistry(true, exePath, runKey, approvedKey, approved32Key, valueName);
                bool approvalCleared;
                using (var k = Registry.CurrentUser.OpenSubKey(approvedKey, false))
                    approvalCleared = k == null || k.GetValue(valueName) == null;
                using (var k = Registry.CurrentUser.OpenSubKey(approved32Key, false))
                    approvalCleared = approvalCleared && (k == null || k.GetValue(valueName) == null);
                Assert("自启：启用后写入当前 exe 并清掉两处 StartupApproved 禁用标记",
                    SettingsService.IsAutoStartEnabledAt(runKey, approvedKey, approved32Key, valueName, expected) &&
                    approvalCleared);

                // 再被外部标记禁用一次，重新启用仍应清掉
                using (var k = Registry.CurrentUser.OpenSubKey(approvedKey, true))
                    k.SetValue(valueName, disabledMark, RegistryValueKind.Binary);
                bool blockedAgain = !SettingsService.IsAutoStartEnabledAt(runKey, approvedKey, approved32Key, valueName, expected);
                SettingsService.ApplyAutoStartRegistry(true, exePath, runKey, approvedKey, approved32Key, valueName);
                Assert("自启：被外部禁用后重新启用可恢复",
                    blockedAgain &&
                    SettingsService.IsAutoStartEnabledAt(runKey, approvedKey, approved32Key, valueName, expected));

                SettingsService.ApplyAutoStartRegistry(false, exePath, runKey, approvedKey, approved32Key, valueName);
                bool valueGone;
                using (var k = Registry.CurrentUser.OpenSubKey(runKey, false))
                    valueGone = k == null || k.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) == null;
                Assert("自启：关闭后移除 Run 值并判定为未启用",
                    valueGone &&
                    !SettingsService.IsAutoStartEnabledAt(runKey, approvedKey, approved32Key, valueName, expected));
            }
            catch (Exception ex)
            {
                Assert("自启：注册表演练", false);
                Line("    异常: " + ex.Message);
            }
            finally
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(root, false); } catch { }
            }
        }

        /// <summary>收尾阶段的补充校验：模板生成、ICS 折行/UTC、备份版本守卫、CSV 列数、i18n 完整性。</summary>
        private static void CheckFinalExtras()
        {
            // 1) 形象包模板
            var tpl = Path.Combine(Path.GetTempPath(), "gulu-tpl-" + Guid.NewGuid().ToString("N"));
            try
            {
                var msg = Pet.SkinTemplate.Create(tpl);
                int pngs = Directory.Exists(tpl) ? Directory.GetFiles(tpl, "*.png").Length : 0;
                Assert("模板：生成 20 张占位图与 skin.json",
                    pngs == 20 && File.Exists(Path.Combine(tpl, "skin.json")) && File.Exists(Path.Combine(tpl, "README.txt")));
            }
            catch (Exception ex) { Assert("模板生成", false); Line("    异常: " + ex.Message); }
            finally { try { if (Directory.Exists(tpl)) Directory.Delete(tpl, true); } catch { } }

            // 2) ICS 折行 + UTC
            try
            {
                string ics = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nSUMMARY:折行测试的\r\n 长标题\r\n" +
                             "DTSTART:20261220T060000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
                var ev = Calendar.IcsImporter.Parse(ics);
                Assert("ICS：折行标题会拼回一整行", ev.Count == 1 && ev[0].Summary.Contains("长标题"));
                Assert("ICS：UTC 时间会换算成本地时间",
                    ev.Count == 1 && ev[0].StartLocal.ToUniversalTime().Hour == 6);
            }
            catch (Exception ex) { Assert("ICS 折行/UTC", false); Line("    异常: " + ex.Message); }

            // 3) 备份版本守卫：schemaVersion 更高的包必须拒绝
            var zip = Path.Combine(Path.GetTempPath(), "gulu-ver-" + Guid.NewGuid().ToString("N") + ".gpbak");
            try
            {
                using (var fs = File.Create(zip))
                using (var zipfs = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var e = zipfs.CreateEntry("manifest.json");
                    using (var w = new StreamWriter(e.Open())) w.Write("{\"app\":\"GuluPet\",\"schemaVersion\":2}");
                }
                var res = Data.BackupService.Import(zip, "", Path.GetTempPath(), false);
                Assert("备份：更高版本的数据包被拒绝", !res.Ok && res.Message.Contains("版本"));
            }
            catch (Exception ex) { Assert("备份版本守卫", false); Line("    异常: " + ex.Message); }
            finally { try { if (File.Exists(zip)) File.Delete(zip); } catch { } }

            // 4) 压测 CSV 列数
            try
            {
                var line = Core.Perf.CsvLine(7);
                Assert("压测：CSV 每行 8 列且含运行分钟", line.Split(',').Length == 8 && line.Contains(",7,"));
            }
            catch (Exception ex) { Assert("压测 CSV", false); Line("    异常: " + ex.Message); }

            // 5) i18n 词条完整性（抽样 6 个 key，两种语言都不能空）
            try
            {
                string old = App.Settings.Current.Lang;
                string[] keys = { "menu.settings", "menu.quit", "menu.todo", "toast.water", "menu.hide_pet", "status.working" };
                bool zhOk = true, enOk = true;
                App.Settings.Current.Lang = "zh";
                foreach (var k in keys) if (string.IsNullOrWhiteSpace(Core.I18n.T(k))) zhOk = false;
                App.Settings.Current.Lang = "en";
                foreach (var k in keys) if (string.IsNullOrWhiteSpace(Core.I18n.T(k))) enOk = false;
                App.Settings.Current.Lang = old;
                Assert("i18n：词条两种语言都不为空", zhOk && enOk);
            }
            catch (Exception ex) { Assert("i18n 完整性", false); Line("    异常: " + ex.Message); }
        }

        private static void Assert(string name, bool ok)
        {
            if (ok) { _pass++; Line("  [PASS] " + name); }
            else { _fail++; Line("  [FAIL] " + name); }
        }

        private static void Line(string s) { Sb.AppendLine(s); }
    }
}
