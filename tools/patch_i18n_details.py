# -*- coding: utf-8 -*-
"""i18n 细节修正：日期格式按语言切换、动态拼接文案改成整句模板。

只做精确字符串替换，替换前会确认目标存在，避免误改。
"""
import io
import os
import sys

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8", errors="replace")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def patch(rel, pairs):
    p = os.path.join(ROOT, rel)
    txt = open(p, encoding="utf-8").read()
    changed = 0
    for old, new in pairs:
        if old in txt:
            txt = txt.replace(old, new)
            changed += 1
        else:
            print("  ! 未找到（%s）: %s" % (rel, old[:50]))
    open(p, "w", encoding="utf-8", newline="").write(txt)
    print("%s: 改动 %d 处" % (rel, changed))


# 1) 日期格式统一走 I18n.DateFmt
patch("src/GuluPet/UI/AlarmPanelWindow.xaml.cs", [
    ('next.Value.ToString("M月d日 HH:mm")', 'next.Value.ToString(Core.I18n.DateFmt("M月d日 HH:mm"))'),
    ('NameBox.Text = "提醒";', 'NameBox.Text = Core.I18n.Translate("提醒");'),
])
patch("src/GuluPet/UI/ProfileWindow.xaml.cs", [
    ('st.FirstMetUtc.ToLocalTime().ToString("yyyy年M月d日")',
     'st.FirstMetUtc.ToLocalTime().ToString(Core.I18n.DateFmt("yyyy年M月d日"))'),
])
patch("src/GuluPet/UI/ReminderWindow.xaml.cs", [
    ('alarm.OnceAtLocal.ToString("M月d日 HH:mm")', 'alarm.OnceAtLocal.ToString(Core.I18n.DateFmt("M月d日 HH:mm"))'),
])
patch("src/GuluPet/UI/SettingsWindow.xaml.cs", [
    ('org.LastRunLocal.Value.ToString("M月d日 HH:mm")',
     'org.LastRunLocal.Value.ToString(Core.I18n.DateFmt("M月d日 HH:mm"))'),
])
patch("src/GuluPet/Core/Models.cs", [
    ('OnceAtLocal.ToString("M月d日 HH:mm")', 'OnceAtLocal.ToString(I18n.DateFmt("M月d日 HH:mm"))'),
])
patch("src/GuluPet/Todos/TodoService.cs", [
    ('return d.ToString("M月d日 HH:mm");', 'return d.ToString(Core.I18n.DateFmt("M月d日 HH:mm"));'),
])
patch("src/GuluPet/Chat/SkillEngine.cs", [
    ('DateTime.Now.ToString("M月d日")', 'DateTime.Now.ToString(Core.I18n.DateFmt("M月d日"))'),
    ('next.Value.ToString(next.Value.Date == DateTime.Today ? "HH:mm" : "M月d日 HH:mm")',
     'next.Value.ToString(next.Value.Date == DateTime.Today ? "HH:mm" : Core.I18n.DateFmt("M月d日 HH:mm"))'),
])

# 2) 番茄钟副标题改成整句模板
patch("src/GuluPet/UI/PomodoroWindow.xaml.cs", [
    ('return "专注 " + focus + " 分钟，休息 " + shortBreak + " 分钟，每 " + every + " 轮长休 " + longBreak + " 分钟";',
     'return string.Format(Core.I18n.Translate("专注 {0} 分钟，休息 {1} 分钟，每 {2} 轮长休 {3} 分钟"), '
     'focus, shortBreak, every, longBreak);'),
])
