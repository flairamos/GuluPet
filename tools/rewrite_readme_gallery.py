# -*- coding: utf-8 -*-
"""重写 README 的「界面速览」区块，改用重新编号后的截图。"""
import io
import re

PATH = "README.md"
text = io.open(PATH, encoding="utf-8").read()

start = text.index("## 界面速览")
end = text.index("## 快速开始")

NEW = """## 界面速览

### 三套内置形象（随时切换，养成数据不丢）

| 奶油布丁（默认） | 薄荷团子 | 星尘小狐 |
|---|---|---|
| <img src="docs/screenshots/01-pet-bubble.png" width="240"> | <img src="docs/screenshots/02-skin-mint.png" width="240"> | <img src="docs/screenshots/03-skin-fox.png" width="240"> |

### 右键菜单：待办排第一，数量和状态一眼可见

| 中文 | English |
|---|---|
| <img src="docs/screenshots/21-menu-zh.png" width="300"> | <img src="docs/screenshots/22-menu-en.png" width="300"> |

### 核心功能

| 闹钟面板 | 番茄钟 | 待办清单（宠物右上角徽章同步） |
|---|---|---|
| <img src="docs/screenshots/06-alarm-panel.png" width="260"> | <img src="docs/screenshots/08-pomodoro.png" width="200"> | <img src="docs/screenshots/10-todo.png" width="260"> |

| 拖文件到宠物身上 → 文件箱 | 桌面整理预览 | 宠物档案（等级 / 好感 / 共同天数） |
|---|---|---|
| <img src="docs/screenshots/11-file-stash.png" width="260"> | <img src="docs/screenshots/12-organize-preview.png" width="260"> | <img src="docs/screenshots/13-profile.png" width="200"> |

### 截图套件（Snipaste 向）

| 选区截图（冻结屏 + 放大镜 + 工具条） | 滚动长图的区域框 | 贴图置顶 |
|---|---|---|
| <img src="docs/screenshots/14-snip-overlay.png" width="300"> | <img src="docs/screenshots/15-longshot-frame.png" width="300"> | <img src="docs/screenshots/16-pin.png" width="300"> |

### 形象工坊与配饰

| 选文件夹 → 自动归类 → 预览 → 导出/试用 | 配饰（跟着宠物缩放） |
|---|---|
| <img src="docs/screenshots/18-workshop.png" width="420"> | <img src="docs/screenshots/05-accessory.png" width="220"> |

### 设置中心与中英切换

| 十个分页：通用 / 快捷键 / 提醒 / 健康 / 专注 / 整理规则 / 形象管理 / 对话 / 扩展 / 关于与数据 | 顶部「中文 / English」点一下，整界面立即生效 |
|---|---|
| <img src="docs/screenshots/30-settings-zh.png" width="420"> | <img src="docs/screenshots/30-settings-zh.png" width="420"> |

### 首次引导

| 选形象 → 起名字 → 试一试 |
|---|
| <img src="docs/screenshots/04-onboarding.png" width="520"> |

### 其它界面

| 闹钟提醒（演 + 气泡 + 系统通知） | 对话 | 剪贴板历史 |
|---|---|---|
| <img src="docs/screenshots/07-alarm-reminder.png" width="260"> | <img src="docs/screenshots/09-chat.png" width="200"> | <img src="docs/screenshots/17-clipboard.png" width="260"> |

| 提醒设置 | 健康提醒 | 专注设置 |
|---|---|---|
| <img src="docs/screenshots/31-settings-reminder.png" width="260"> | <img src="docs/screenshots/33-settings-health.png" width="260"> | <img src="docs/screenshots/34-settings-focus.png" width="260"> |

| 整理规则 | 形象管理 | 扩展 |
|---|---|---|
| <img src="docs/screenshots/32-settings-files.png" width="260"> | <img src="docs/screenshots/36-settings-skin.png" width="260"> | <img src="docs/screenshots/37-settings-extra.png" width="260"> |

| 对话设置 | 备份迁移 |
|---|---|
| <img src="docs/screenshots/35-settings-chat.png" width="260"> | <img src="docs/screenshots/38-settings-backup.png" width="260"> |

> 全部截图都是当前版本（v1.0.0）实拍，按界面重新编号；中文版为主，英文界面可通过设置里的语言按钮随时切换。

---

"""

io.open(PATH, "w", encoding="utf-8", newline="").write(text[:start] + NEW + text[end:])
print("README 界面速览已重写")

# 校验引用
txt = io.open(PATH, encoding="utf-8").read()
refs = re.findall(r"docs/screenshots/([\w\-.]+\.png)", txt)
missing = [r for r in set(refs) if not __import__("os").path.exists("docs/screenshots/" + r)]
print("引用张数:", len(set(refs)), " 缺失:", missing if missing else "无")
