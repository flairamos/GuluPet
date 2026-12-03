# -*- coding: utf-8 -*-
"""i18n 英文词条（第四批：截图后补齐的碎片、心情、番茄钟模板、闹钟副标题）。

原则：只放"界面固定文案"，绝不放「，」「。」这类通用标点或单字——
否则待办、聊天、文件名等用户内容也会被改写。
"""
PAIRS = [
    # 待办/档案拼接（片段按英文语序设计）
    ("条，", "items, "),
    (" 天", " days"),
    ("天", " days"),

    # 闹钟副标题：整段优先匹配，避免拆成 sound + 默认 + 关闭
    (" 个闹钟已开启 · 声音已开启", " alarms on · sound on"),
    (" 个闹钟已开启 · 声音默认关闭", " alarms on · sound off"),

    # 番茄钟副标题模板
    ("专注 {0} 分钟，休息 {1} 分钟，每 {2} 轮长休 {3} 分钟",
     "Focus {0} min, break {1} min, long break {3} min every {2} rounds"),

    # 心情（ProfileWindow 的三档）
    ("开心", "Happy"),
    ("有点低落", "A bit down"),
    ("平静", "Calm"),
    ("心情：", "Mood: "),
    ("　·　", "  ·  "),

    # 闹钟默认名（只影响新建闹钟的占位文案）
    ("提醒", "Reminder"),

    # 宠物状态
    ("饿了", "Hungry"),
    ("困了", "Sleepy"),
    ("满级", "max level"),
    ("好感度 ", "Affection "),

    # 内置技能的固定句式
    ("现在是 ", "It is "),
    ("今天是 ", "Today is "),
    ("下一个闹钟是 ", "The next alarm is "),

    # 其它界面碎片
    ("共 ", "Total "),
    ("大约 ", "about "),
    ("还没有 ", "No "),
]

PAIRS += [
    ('奶油布丁', 'Pudding'),
    ('薄荷团子', 'Mint Puff'),
    ('星尘小狐', 'Stardust Fox'),
    ('软乎乎的奶油猫，最喜欢趴在屏幕角落晒太阳。', 'A soft cream cat that loves sunbathing in the corner of the screen.'),
    ('凉丝丝的薄荷小团子，头顶的小嫩芽一晒太阳就精神。', 'A cool little mint puff whose sprout perks up in the sun.'),
    ('会冒星尘的小狐狸，尾巴一摇就有星星掉下来。', 'A little fox that scatters stardust whenever it wags its tail.'),
    ('红围巾徽章', 'Red scarf badge'),
    ('薄荷叶徽章', 'Mint leaf badge'),
    ('星星徽章', 'Star badge'),
]
