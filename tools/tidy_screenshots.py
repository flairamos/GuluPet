# -*- coding: utf-8 -*-
"""整理 docs/screenshots：删掉过时截图，剩下的按 01..NN 重新编号。"""
import os
import glob

D = "docs/screenshots"

# 删除：被新版本取代的（旧菜单、旧设置页、旧英文版、压力测试图）
DELETE = [
    "06-settings-general.png",     # 旧通用设置（语言还是下拉框）
    "13-context-menu.png",         # 旧菜单（待办不在第一位、还有任务栏挂件）
    "14-bubble-long-text.png",     # 长文本压测图，不是功能展示
    "34-menu-en.png",              # 旧英文菜单
    "35-settings-general.png",     # 旧通用设置
    "36-settings-en-general.png",  # 旧英文通用设置（下拉框）
    "37-settings-en-hotkeys.png",
    "38-settings-en-about.png",
    "39-onboarding-en.png",
    "40-menu-en.png",              # 旧英文菜单（有待办置顶前的顺序）
    "41-alarm-en.png",
    "42-pomodoro-en.png",
    "43-profile-en.png",
    "44-stash-en.png",
]

# 改名：旧文件名 -> 新文件名
RENAME = {
    "_new-menu-zh.png":        "21-menu-zh.png",
    "_new-menu-en.png":        "22-menu-en.png",
    "29-accessory.png":        "05-accessory.png",
    "09-alarm-panel.png":      "06-alarm-panel.png",
    "05-alarm-reminder.png":   "07-alarm-reminder.png",
    "15-pomodoro.png":         "08-pomodoro.png",
    "16-chat.png":             "09-chat.png",
    "24-todo.png":             "10-todo.png",
    "10-file-stash.png":       "11-file-stash.png",
    "11-organize-preview.png": "12-organize-preview.png",
    "12-pet-profile.png":      "13-profile.png",
    "22-snip-overlay.png":     "14-snip-overlay.png",
    "49-longshot-frame.png":   "15-longshot-frame.png",
    "25-pin.png":              "16-pin.png",
    "27-clipboard.png":        "17-clipboard.png",
    "30-workshop.png":         "18-workshop.png",
    "31-workshop-skin.png":    "19-workshop-skin.png",
    "20-external-skin.png":    "20-external-skin.png",
    "47-language-switch.png":  "30-settings-zh.png",
    "07-settings-reminder.png": "31-settings-reminder.png",
    "08-settings-files.png":   "32-settings-files.png",
    "23-settings-health.png":  "33-settings-health.png",
    "17-settings-focus.png":   "34-settings-focus.png",
    "18-settings-chat.png":    "35-settings-chat.png",
    "19-settings-skin.png":    "36-settings-skin.png",
    "26-settings-extra.png":   "37-settings-extra.png",
    "28-settings-backup.png":  "38-settings-backup.png",
}

for name in DELETE:
    p = os.path.join(D, name)
    if os.path.exists(p):
        os.remove(p)
        print("删除", name)

# 先全部改成临时名，避免互相覆盖
tmp = {}
for old, new in RENAME.items():
    src = os.path.join(D, old)
    if not os.path.exists(src):
        print("跳过（不存在）", old)
        continue
    if old == new:
        continue
    t = os.path.join(D, "__tmp__" + new)
    os.rename(src, t)
    tmp[t] = new

for t, new in tmp.items():
    os.rename(t, os.path.join(D, new))
    print("改名 ->", new)

# 保留原名的（新文件名和旧的一样）
KEEP = ["01-pet-bubble.png", "02-skin-mint.png", "03-skin-fox.png", "04-onboarding.png"]

files = sorted(glob.glob(os.path.join(D, "*.png")))
print("\n最终 %d 张：" % len(files))
for f in files:
    print("  ", os.path.basename(f))
