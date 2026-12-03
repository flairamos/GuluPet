using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GuluPet.Core;
using GuluPet.Pet;

namespace GuluPet.UI
{
    /// <summary>宠物右键菜单 / 托盘菜单的构建（统一走主题样式）。</summary>
    public static class MenuFactory
    {
        public static ContextMenu BuildPetMenu()
        {
            var menu = NewMenu();

            // 待办放在最前面：宠物右上角有数量徽章，右键第一项就是清单
            menu.Items.Add(Item(I18n.T("menu.todo"), Geo("IcoCheck"), () => App.OpenPanel("todo"),
                App.Todos == null || App.Todos.OpenCount == 0 ? "" : App.Todos.OpenCount + I18n.T("unit.open_tasks")));

            // 闹钟
            var next = App.Alarms.NextUpcoming();
            menu.Items.Add(Item(I18n.T("menu.alarm"), Geo("IcoClock"), () => App.OpenPanel("alarm"),
                next.HasValue ? next.Value.ToString(I18n.IsEnglish ? "MMM d HH:mm" : "M月d日 HH:mm") : I18n.T("menu.not_set")));

            // 文件箱
            int stashCount = App.Stash.Count;
            menu.Items.Add(Item(I18n.T("menu.stash"), Geo("IcoFolder"), () => App.OpenPanel("stash"),
                stashCount > 0 ? stashCount + I18n.T("unit.items") : ""));

            // 番茄钟
            menu.Items.Add(Item(I18n.T("menu.focus"), Geo("IcoClock"), () => App.OpenPanel("pomodoro"), FocusGesture()));

            // 聊天
            menu.Items.Add(Item(I18n.T("menu.chat"), Geo("IcoHeart"), () => App.OpenPanel("chat"), null));


            // 剪贴板
            menu.Items.Add(Item(I18n.T("menu.clipboard"), Geo("IcoFolder"), () => App.OpenPanel("clipboard"),
                App.Settings.Current.ClipboardHistoryEnabled ? "" : I18n.T("status.open")));


            // 白噪音
            menu.Items.Add(Item(Audio.WhiteNoiseService.IsPlaying ? I18n.T("menu.noise_stop") : I18n.T("menu.noise_play"),
                Geo("IcoClock"), () => Audio.WhiteNoiseService.Toggle(App.Settings.Current.WhiteNoiseVolume / 100.0),
                Audio.WhiteNoiseService.IsPlaying ? I18n.T("status.working") : ""));

            // 桌面整理
            var organizeRoot = SubMenu(I18n.T("menu.organize"), null);
            organizeRoot.Items.Add(Item(I18n.T("menu.organize_now"), null, () => App.RunOrganize(false), null));
            var undo = Item(I18n.T("menu.organize_undo"), null, () => App.UndoOrganize(), null);
            undo.IsEnabled = App.Organizer.LastUndoableBatch != null;
            organizeRoot.Items.Add(undo);
            organizeRoot.Items.Add(new Separator());
            organizeRoot.Items.Add(Item(I18n.T("menu.organize_rule"), null, () => App.OpenPanel("settings"), null));
            menu.Items.Add(organizeRoot);

            // 互动
            var interact = SubMenu(I18n.T("menu.interact"), Geo("IcoHeart"));
            interact.Items.Add(Item(I18n.T("menu.pat"), null, () => App.Brain.PatHead(), null));
            var feed = SubMenu(I18n.T("menu.feed"));
            foreach (var food in PetBrain.Foods)
            {
                var f = food;
                feed.Items.Add(Item(food.Name, null, () => App.Brain.Feed(f.Id), food.Desc));
            }
            interact.Items.Add(feed);
            menu.Items.Add(interact);

            // 装扮
            var skins = SubMenu(I18n.T("menu.skins"), Geo("IcoShirt"));
            var currentId = App.Settings.Current.SkinId;
            foreach (var s in SkinLibrary.All())
            {
                var id = s.Id;
                var label = s.Id == currentId ? "✓  " + s.Name : "     " + s.Name;
                skins.Items.Add(Item(label, null, () => App.SwitchSkin(id), null));
            }
            skins.Items.Add(new Separator());
            skins.Items.Add(Item(I18n.T("menu.skin_manage"), null, () => App.OpenPanel("settings"), null));
            menu.Items.Add(skins);

            // 快捷目录
            var quick = SubMenu(I18n.T("menu.quick"), Geo("IcoFolder"));
            foreach (var f in App.QuickFolders.Items)
            {
                var folder = f;
                quick.Items.Add(Item(folder.Name, null, () => App.OpenFolder(folder.Path), null));
            }
            if (quick.Items.Count == 0) quick.Items.Add(Item(I18n.T("menu.quick_empty"), null, (Action)null, null));
            quick.Items.Add(new Separator());
            quick.Items.Add(Item(I18n.T("menu.quick_manage"), null, () => App.OpenPanel("settings"), null));
            menu.Items.Add(quick);

            menu.Items.Add(new Separator());

            bool work = App.Settings.Current.WorkMode;
            menu.Items.Add(Item((work ? "✓  " : "     ") + I18n.T("menu.workmode"), null, () => App.ToggleWorkMode(), null));

            menu.Items.Add(Item(I18n.T("menu.settings"), Geo("IcoGear"), () => App.OpenPanel("settings"), null));
            menu.Items.Add(Item(I18n.T("menu.profile2"), Geo("IcoStar"), () => App.OpenPanel("profile"), null));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(I18n.T("menu.hide_pet"), Geo("IcoMin"), () => App.HidePetToTray(), I18n.T("menu.in_tray")));
            menu.Items.Add(Item(I18n.T("menu.quit"), Geo("IcoPower"), () => App.ShutdownApp(), null));

            return menu;
        }

        public static ContextMenu BuildTrayMenu()
        {
            var menu = NewMenu();

            // 待办放在最前面：宠物右上角有数量徽章，右键第一项就是清单
            menu.Items.Add(Item(I18n.T("menu.todo"), Geo("IcoCheck"), () => App.OpenPanel("todo"),
                App.Todos == null || App.Todos.OpenCount == 0 ? "" : App.Todos.OpenCount + I18n.T("unit.open_tasks")));
            bool visible = App.Pet != null && App.Pet.IsVisible;
            menu.Items.Add(Item(visible ? I18n.T("menu.hide_pet") : I18n.T("menu.show_pet"), null,
                () => { if (App.Pet != null && App.Pet.IsVisible) App.HidePetToTray(); else App.ShowPetFromTray(); }, null));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(I18n.T("menu.alarm"), Geo("IcoClock"), () => { App.ShowPetQuietly(); App.OpenPanel("alarm"); }, null));
            menu.Items.Add(Item(I18n.T("menu.stash"), Geo("IcoFolder"), () => { App.ShowPetQuietly(); App.OpenPanel("stash"); }, null));
            menu.Items.Add(Item(I18n.T("menu.focus"), Geo("IcoClock"), () => { App.ShowPetQuietly(); App.OpenPanel("pomodoro"); }, FocusGesture()));
            menu.Items.Add(Item(I18n.T("menu.chat"), Geo("IcoHeart"), () => { App.ShowPetQuietly(); App.OpenPanel("chat"); }, null));
            menu.Items.Add(Item("桌面整理…", null, () => App.RunOrganize(false), null));
            menu.Items.Add(new Separator());
            bool work = App.Settings.Current.WorkMode;
            menu.Items.Add(Item((work ? "✓  " : "     ") + I18n.T("menu.workmode"), null, () => App.ToggleWorkMode(), null));
            menu.Items.Add(Item(I18n.T("menu.clickthrough_off"), null, () =>
            {
                if (App.Settings.Current.ClickThrough)
                {
                    App.Settings.Update(c => c.ClickThrough = false);
                    if (App.Pet != null) App.Pet.SetClickThrough(false);
                    App.Pet.Say("鼠标穿透已关闭", 2400);
                }
                else if (App.Pet != null) App.Pet.Say("鼠标穿透当前没有开启", 2200);
            }, null));
            menu.Items.Add(Item(I18n.T("menu.settings"), Geo("IcoGear"), () => App.OpenPanel("settings"), null));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(I18n.T("menu.quit"), Geo("IcoPower"), () => App.ShutdownApp(), null));
            return menu;
        }

        // ------------------------------------------------------------------
        private static string FocusGesture()
        {
            var f = App.Focus;
            if (f == null) return "";
            if (f.Phase == GuluPet.Focus.PomodoroPhase.Idle)
                return App.Settings.Current.FocusMinutes + I18n.T("unit.min");
            var t = f.Remaining;
            var prefix = f.Phase == GuluPet.Focus.PomodoroPhase.Focus ? (I18n.IsEnglish ? "Focus " : "专注 ") : (I18n.IsEnglish ? "Break " : "休息 ");
            return (f.IsPaused ? (I18n.IsEnglish ? "Paused " : "暂停 ") : prefix) + ((int)t.TotalMinutes).ToString("00") + ":" + t.Seconds.ToString("00");
        }

        private static ContextMenu NewMenu()
        {
            return new ContextMenu
            {
                Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint,
                StaysOpen = false
            };
        }

        private static Geometry Geo(string key)
        {
            try { return Application.Current.TryFindResource(key) as Geometry; }
            catch { return null; }
        }

        private static MenuItem Item(string header, Geometry icon, Action click, string gesture)
        {
            var mi = new MenuItem { Header = header };
            if (icon != null)
            {
                var path = new System.Windows.Shapes.Path
                {
                    Data = icon,
                    Fill = icon == Geo("IcoPower") ? (Brush)Application.Current.FindResource("Danger")
                                                   : (Brush)Application.Current.FindResource("TextSub"),
                    Stretch = Stretch.Uniform,
                    Width = 13,
                    Height = 13,
                    VerticalAlignment = VerticalAlignment.Center
                };
                mi.Icon = path;
            }
            if (!string.IsNullOrEmpty(gesture)) mi.InputGestureText = gesture;
            if (click != null) mi.Click += (s, e) => { try { click(); } catch (Exception ex) { Log.Warn("菜单动作失败: " + ex.Message); } };
            else mi.IsEnabled = false;
            return mi;
        }

        private static MenuItem SubMenu(string header, Geometry icon = null)
        {
            var mi = new MenuItem { Header = header };
            if (icon != null)
            {
                mi.Icon = new System.Windows.Shapes.Path
                {
                    Data = icon,
                    Fill = (Brush)Application.Current.FindResource("TextSub"),
                    Stretch = Stretch.Uniform,
                    Width = 13,
                    Height = 13,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            return mi;
        }
    }
}
