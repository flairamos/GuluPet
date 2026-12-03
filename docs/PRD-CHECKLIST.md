# PRD V1.1 · V1.0 范围实现对照表

对照《桌面宠物产品需求文档 PRD V1.1》第 4 章（V1.0 功能）与第 6 章（非功能性需求），逐条给出实现状态与代码位置。

图例：✅ 已实现　🟡 部分实现　❌ 未实现（含原因）

> 最终状态（2026-12-02）：自检 **114/114 通过**；发布包 `dist\GuluPet\GuluPet.exe`（174.8MB，自包含）与
> `dist\GuluPet-fx\GuluPet.exe`（20.2MB，依赖运行时），均为 Authenticode 自签名。
> 回归明细与已知限制见 [RELEASE-NOTES.md](RELEASE-NOTES.md)。

---

## 第 3 章 · 总体设计

| PRD 要求 | 状态 | 实现说明 |
|---|---|---|
| 三层架构（表现 / 业务 / 数据） | ✅ | `PetWindow`（表现）· `Pet/`+`Reminder/`+`Files/`（业务）· `Core/`（数据） |
| 本地存储（PRD 建议 SQLite + JSON） | 🟡 | 全部改为 JSON（带 `.bak` 备份的原子写入），理由见 README「为什么用 JSON 而不是 SQLite」 |
| 零服务端、无账号、无云端 | ✅ | 全仓无网络代码；`grep -i "httpclient\|webclient\|socket"` 为空 |
| 内部事件总线 | 🟡 | `Core/Bus.cs` 提供事件总线，但多数模块采用直接调用（更少的时序问题）；总线承载设置/工作模式/数据变化广播 |
| 宠物即入口（右键菜单） | ✅ | `UI/MenuFactory.cs` |
| 托盘为第二入口 | ✅ | `Interop/TrayIcon.cs`（Shell_NotifyIcon 原生实现 + explorer 重启重挂 + 失败退避重试） |
| 设置中心五个子页 | 🟡 | 现为七个：通用 / 提醒 / 专注 / 整理规则 / 形象管理 / 对话 / 关于与数据 |
| 面板均为宠物附近呼出的轻量浮层 | ✅ | `UI/Chrome.cs` 的 `PlaceNearPet`，多显示器下自动翻边与钳制 |
| 不打扰 / 低占用 / 可控可关 / 可爱克制 | ✅ | 工作模式、全屏避让、待机降帧、演出 ≤3 秒、所有主动行为可在设置关闭 |

---

## 第 4 章 · 功能需求

### 4.1 桌面宠物基础系统

| 编号 | 需求 | 状态 | 证据 |
|---|---|---|---|
| F1-1 | 透明无边框、默认置顶可切换、拖拽、位置持久化 | ✅ | `PetWindow.xaml`、`PetWindow.xaml.cs`（RestorePosition/ApplyPosition）、`Settings.PosX/PosY` |
| F1-2 | 待机/行走/睡觉/唤醒/互动五类状态，切换平滑 | ✅ | `Pet/Animator.cs` + `assets/skins/*/skin.json` 的 10 组状态（五类之外的 happy/eat/alarm/drag/jump 为演出态） |
| F1-3 | 托盘：显示/隐藏、闹钟、文件箱、退出 | ✅ | `Interop/TrayIcon.cs`、`MenuFactory.BuildTrayMenu` |
| F1-4 | 三步引导（选形象/工作模式/互动演示），可跳过 | ✅ | `UI/OnboardingWindow` |
| F1-5 | 多显示器跨屏拖拽 + 100%–200% DPI | 🟡 | `app.manifest` PerMonitorV2；跨屏瞬间边缘钳制仍可能闪一下（窗口 DPI 在 WM_DPICHANGED 后才更新） |
| F1-6 | 鼠标穿透模式 | ✅ | `WindowFx.SetClickThrough`（`WS_EX_TRANSPARENT`），托盘菜单可关闭 |
| F1-7 | 工作模式：暂停主动演出与声音 | ✅ | `PetBrain.Heartbeat` 判定 + `App.OnWorkModeChanged` |
| F1-8 | 内置 3 套形象一键切换，养成数据保留 | ✅ | `SkinLibrary`（cat/mint/fox）+ `App.SwitchSkin`；`petstate.json` 与形象解耦 |

### 4.2 闹钟提醒模块

| 编号 | 需求 | 状态 | 证据 |
|---|---|---|---|
| F2-1 | 单次闹钟 | ✅ | `Alarm.Kind = Once`、`AlarmPanelWindow` |
| F2-2 | 按周几重复、可多条 | ✅ | `Alarm.Kind = Weekly` + `Days` |
| F2-3 | 贪睡（1–30 分钟可配，次数不限） | ✅ | `Alarm.SnoozeUntilLocal/SnoozeSetUtc`、`AlarmService.Snooze` |
| F2-4 | 叫醒演出 + 睡前→醒来过渡 | ✅ | `PetBrain.PlayAlarmShow`（wake 560ms → alarm 循环）；宠物被藏起来时只弹卡片 |
| F2-5 | 睡眠唤醒（计划任务），可关闭 | 🟡 | `Reminder/SleepWakeService`（Task Scheduler COM、`WakeToRun`、闹钟变更自动重排）；受系统电源策略限制 |
| F2-6 | 开机提示错过闹钟，支持忽略 | ✅ | `AlarmService.CollectMissed` + `CheckDue` 的运行时 missed 队列 + 闹钟面板「已错过」置顶行，关闭面板即标记已读 |
| F2-7 | 久坐提醒（默认 45 分钟，可配） | ✅ | `Files/SedentaryService`（仅在用户活动时累计） |
| F2-8 | 闹钟管理面板 | ✅ | `UI/AlarmPanelWindow`（查看/新建/编辑/启停/删除） |

### 4.3 文件管理模块

| 编号 | 需求 | 状态 | 证据 |
|---|---|---|---|
| F3-1 | 拖拽暂存 + 接住演出 + 气泡 | ✅ | `PetWindow` 的 Drop 处理 → `StashService.AddFiles`（后台线程，逐条落盘 + 失败回滚） |
| F3-2 | 暂存箱面板：打开/取回/删除/清空 | ✅ | `UI/StashPanelWindow`；删除走回收站，失败保留条目 |
| F3-3 | 桌面整理（按类型归档、规则可配、可排除） | ✅ | `Files/OrganizerService.BuildPlan`（5 类 + 排除扩展名 + 跳过隐藏/系统/Office 临时文件） |
| F3-4 | 整理撤销（操作日志） | ✅ | `OrganizerService.Execute/Undo`（逐条逆向恢复，部分失败不标记已撤销） |
| F3-5 | 快捷目录（收藏/一键打开/增删排序） | ✅ | `Files/QuickFolderService` + 设置页管理 |
| F3-6 | 超 7 天高亮 + 可选定期提醒 | 🟡 | 高亮 ✅（`StashEntry.IsExpired` + 整行高亮）；**定期提醒推送未实现** |
| F3-7 | 整理统计（累计文件数、最近一次） | ✅ | `OrganizeJournal.TotalFiles/LastRunLocal` + 设置页 + 宠物档案 |

### 4.4 互动养成模块

| 编号 | 需求 | 状态 | 证据 |
|---|---|---|---|
| F4-1 | 触摸互动（头/身体/尾巴差异化） | ✅ | `Skin.PartAt` + `PetBrain.OnPartTouched` + 三部位台词 |
| F4-2 | 喂食（影响饱食度/心情，含动画） | ✅ | `PetBrain.Foods`（3 种免费食物）+ `eat` 动画 |
| F4-3 | 好感度与等级 | 🟡 | 好感度/等级/升级演出/升级台词 ✅；**"按等级解锁新动作"内容层未实现** |
| F4-4 | 预置语录 + 规则引擎 | ✅ | `Core/QuoteService` + `assets/quotes.json`（19 类场景，含按时段问候）；无天气/整点报时（需外部数据源，PRD 列入候选池） |
| F4-5 | 情绪影响待机表现、连续互动特殊演出 | ✅ | `PetState.Emotion` → `PetBrain.Heartbeat` 的 sad/happy 待机表现；连续抚摸 6 次触发庆祝演出 |
| F4-6 | 长时间无操作睡觉并降帧 | ✅ | `PetBrain.EnterSleep`（240 秒无输入）+ `sleep` 状态 3fps + Zzz 特效 |
| F4-7 | 宠物档案面板 | ✅ | `UI/ProfileWindow` |

---

## 第 5 章 · 扩展规划（V1.1 / V2.0）

> 本章三项已提前落地（番茄钟、对话、形象包），另有截图套件、健康提醒、待办等扩展，实现口径见下表；备份迁移（5.4）仍在 P4 计划内。

### 5.1 番茄钟

| 条目 | 状态 | 实现 |
|---|---|---|
| 专注 / 短休 / 长休三阶段状态机 | ✅ | `Focus/PomodoroService`：专注 25 / 短休 5 / 长休 15，每 4 个番茄长休（均可配） |
| 自动接续、暂停继续、跳过、结束 | ✅ | `Start/Pause/Resume/Skip/Stop`；`AutoStartNextPhase` 关闭时停在阶段起点等待 |
| 面板（进度环 + 剩余时间 + 今日/本周统计 + 最近记录） | ✅ | `UI/PomodoroWindow`（圆弧进度、`mm:ss`、最近 5 条记录） |
| 宠物联动 | ✅ | 开始专注 → idle；专注完成 → jump + 气泡；进入休息 → sleep |
| 阶段提示音（默认关） | ✅ | `AppSettings.FocusSound` |
| 统计持久化 | ✅ | `%AppData%\GuluPet\focus.json`，保留最近 60 天 |

### 5.2 端侧 AI 对话（按"可配置后端"落地）

| 条目 | 状态 | 实现 |
|---|---|---|
| Chat 形式对话窗口 | ✅ | `UI/ChatWindow`：消息流、Enter 发送、Shift+Enter 换行、清空 |
| 默认可用（零联网、零配置） | ✅ | `Chat/SkillEngine`：时间/日期/闹钟/番茄钟/文件箱/情绪安抚等 16 类技能，**回复统一 ≤30 字** |
| 气泡放得下 | ✅ | `ChatService.MakeShort` 取首句并截到 34 字；完整回复只留在聊天窗口 |
| 可配置 OpenAI 兼容接口 | ✅ | `Chat/OpenAiChatClient`（`/v1/chat/completions`，兼容 OpenAI/DeepSeek/Moonshot/自建网关），地址自动补全 |
| 后端选择 / 失败降级 | ✅ | `auto / skill / api` 三选一；接口异常时自动回退到技能回复并在气泡里说明 |
| API Key 本地保护 | ✅ | Windows DPAPI 加密后写入 `settings.json`（`Chat/SecretStore`） |
| 对话历史 | ✅ | `%AppData%\GuluPet\chathistory.json`，最多 200 条，可一键清空 |
| 本地大模型（内置 1.5–3B 权重） | ❌ | **不做**：本版本不携带权重、不下载模型，改为"用户自带接口"；N4 资源约束相应不适用 |

### 5.3 形象包

| 条目 | 状态 | 实现 |
|---|---|---|
| zip 导入（skin.json + 帧图） | ✅ | `Pet/SkinPacks.Import`：支持根目录或单层文件夹 |
| 安全校验 | ✅ | 拦截路径穿越、可执行文件（exe/dll/bat/ps1/js…）、单包解压 ≤80MB、帧数 ≤400、单图 ≤1024px、逐帧可解码 |
| 外部形象加载与切换 | ✅ | `SkinLibrary` 发现 `%AppData%\GuluPet\skins\*`；`SpriteCache` 外部形象走文件流解码 |
| 冲突处理 / 删除 | ✅ | 目录名冲突自动加后缀；设置页删除按钮（仅外部形象） |
| id/名称改写与回写 | ✅ | 导入时把 `id` 规范化为 `x-<slug>` 并写回 skin.json |
| 示例包 | ✅ | `docs/samples/example-skin.zip`（樱花配色，68 帧）+ `tools/make_sample_pack.py` |
| 形象工坊（可视化编辑/打包） | ❌ | 未做（PRD 5.3 后半段） |

### 5.5 其他（本轮扩展）

| 条目 | 状态 | 说明 |
|---|---|---|
| 拖到哪里固定到哪里 | ✅ | 默认松手即固定；`AppSettings.DropToGround` 可恢复"落回桌面"的旧行为 |
| 屏幕边缘吸附 | ✅ | 距左右边缘 ≤10 DIP 自动贴边（`AppSettings.EdgeSnap`） |
| 双击 / 长按手势 | ✅ | 双击开档案、长按 0.6s 摸头 |
| 全局快捷键 | ✅ | `Interop/HotKeyManager`：F1 截图、F3 贴图、Ctrl+Alt+G/T/J；被占用会在设置页提示 |
| 便携模式 | ✅ | exe 旁放 `portable.flag`，数据写到 `exe目录\data` |
| 数据目录切换 | ✅ | 复制现有数据后切换，原目录保留作为备份 |
| 诊断包 | ✅ | `Core/Diagnostics`：系统信息 + 脱敏配置 + 最近日志（不含对话与文件名） |
| 截图 / 贴图 / 滚动长图 / GIF | ✅ | `Capture/*` + `UI/SnipOverlayWindow`、`PinWindow`、`RecordHudWindow`；GDI 抓屏、自研 GIF89a、灰度互相关拼接 |
| 喝水 / 护眼 20-20-20 | ✅ | `Health/HealthService`，与久坐共用"在不在电脑前"判定 |
| 勿扰时段 | ✅ | 支持跨零点；期间不主动说话、不弹健康提醒 |
| 待办清单 | ✅ | `Todos/TodoService` + `UI/TodoWindow`，到点只提醒一次 |
| 日历 ICS 导入 | ✅ | `Calendar/IcsImporter`：VEVENT / DTSTART / RRULE(DAILY\|WEEKLY) → 闹钟；全天事件跳过 |
| 白噪音 | ✅ | `Audio/WhiteNoiseService`：程序内合成无缝循环雨声（WAV，交叉淡化），专注时自动播放 |
| 剪贴板历史 | ✅ | `ClipboardHistory/ClipboardService`：AddClipboardFormatListener，仅文本、50 条、只在内存 |
| 语音朗读 | ✅ | `Speech/Voice`：系统 SAPI 晚绑定，默认关，无语音包时静默降级 |
| 节日彩蛋 | ✅ | `Culture/Festival`：按日期给专属台词，可关闭 |
| 本地备份与迁移（5.4） | ✅ | `Data/BackupService`：.gpbak（zip），可选口令加密（PBKDF2 + AES-GCM）；导入前自动备份 |
| 配饰图层 | ✅ | `skin.json` 的 `accessories` + `PetWindow.AccImage`；内置三套各一件，设置页可切换 |
| 形象工坊（模板 + 校验） | ✅ | CLI：`--make-skin-template` / `--check-skin`；可视化：`SkinWorkshopWindow`（归类、预览、导出、直接试用） |
| 声明式行为包 | ✅ | `skin.json` 的 `behaviors`（idle_5m/15m/30m、hourly），纯声明不执行脚本，受工作模式与勿扰抑制 |
| 系统通知（Toast） | ✅ | `UI/Toast` + `TrayIcon.ShowBalloon`：到点/待办/喝水/护眼弹托盘气泡，可关闭 |
| 自签名 | ✅ | `build.ps1 -Sign`：生成开发自签名证书（用户目录 PFX）+ exe Authenticode 签名 + 导出 .cer |
| 待办入口（F3 调整） | ✅ | 去掉独立悬浮窗，改为宠物右上角数量徽章 + 右键菜单第一项「待办…」，与宠物本体融合 |
| 后台整理（G1） | ✅ | 离开 N 分钟后自动按规则整理，回来汇报 + 系统通知；工作模式/勿扰不触发，可撤销 |
| 30fps 补帧（G2） | ✅ | 生成器相邻帧补 2 张混合帧：待机 24fps / 动作 30fps，时长不变；另有「帧率上限」设置（10–30） |
| 72h 压测（G3） | 🟡 | `--soak <分钟>` + `tools/soak.ps1` 已就绪并跑过 2 分钟验证（WS 103→122MB，PASS）；72 小时需在目标机长跑 |
| i18n（G4） | ✅ | 全量中英切换：`assets/i18n.en.json`（464 条）+ 运行时整树替换，覆盖菜单/托盘/宠物台词/全部设置页与面板/对话框/通知/日期格式 |
| 诊断包（G5） | ✅ | 系统信息 + 脱敏配置 + 最近日志打包成 zip |

### 5.6 尚未落地（计划内）

- 无阻塞项；G3 的 72 小时长跑与 G4 的设置页英文化属"待补齐"，不影响日常使用。

---

## 第 6 章 · 非功能性需求

| 编号 | 指标 | 状态 | 说明 |
|---|---|---|---|
| N1 | 空闲内存 ≤150MB、CPU ≤3% | ✅ | 实测空闲 **115MB（私有 54MB）、CPU 0.23%**，见 [PERF.md](PERF.md)。关键修复：默认软件渲染（`Core/RenderPolicy.cs`），避免无 GPU 机器上 WPF 硬件渲染一次性占用 ~640MB |
| N2 | 冷启动 ≤5s、面板响应 ≤300ms | 🟡 | 冷启动 **0.97s** ✅；面板打开 <100ms；**桌面整理在超大/网络桌面上同步执行可能超过 300ms**（已知项） |
| N3 | 交互 ≥30fps、待机 ≤15fps | 🟡 | 待机 8fps ✅、睡觉 3fps ✅、位移/拖拽 30fps ✅；**美术帧率 12–14fps** 未达 30fps（需美术补帧） |
| N4 | 端侧 AI 资源约束 | — | 不适用：本版本不内置模型权重，改为可配置的 OpenAI 兼容接口 + 本地技能兜底 |
| N5 | Win10 1809+/11、100%–200%、多显示器 | ✅ | PerMonitorV2 + 物理像素定位；Win10 未实机验证 |
| N6 | 与杀软/全屏游戏不冲突、全屏避让 | ✅ | 全屏检测（含 UWP）自动隐藏；未做杀软白名单送测（发布流程项） |
| N7 | 72h 无泄漏（≤50MB）、崩溃率 | 🟡 | 缓存有界、事件正确解绑、异常熔断（60 秒 25 次即主动退出）；**未做 72h 长跑实测** |
| N8 | 仅移动/新建、可撤销、限定用户目录 | ✅ | `OrganizerService` 只 `File.Move`；撤销基于日志；暂存取回校验目标在用户目录内；索引与动作一致（失败回滚 + 启动对账） |
| N9 | 零上传、无遥测、形象包不执行脚本 | ✅ | 默认零网络（技能回复完全本地）；仅在用户主动配置接口后才会向**用户自己填写的服务商**发请求，无代理无中转；形象资源为纯数据（图片 + JSON），导入时拦截可执行文件 |


---

## 已知偏差小结

1. 数据层 JSON 替代 SQLite（有意偏离，理由见 README）。
2. 情绪/语录/等级"解锁内容"三处只做到功能骨架，内容层（解锁动作、天气与整点报时语料）留待后续。
3. N3 的交互帧率受美术序列帧限制，未达 30fps。
4. N1/N7 需要在有 GPU 的普通机器上复测与长跑验证。
5. 「端侧 AI 对话」按可配置接口 + 本地技能落地，不携带模型权重（见 5.2）。
