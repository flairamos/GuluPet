# GuluPet v1.1.0 · Release Notes

> Tag：`v1.1.0`　Target：`main`　Title：`GuluPet v1.1.0 · 截图标注更顺手，安装目录自己选`

## 这一版有什么

### 截图标注：马赛克 + 序号（新）

- 框选后的工具条在矩形 / 箭头 / 文字之外，新增 **马赛克** 和 **序号**，快捷键 `M` / `N`。
- **马赛克**：拖出区域即可打码，按块取平均色生成真正的色块（不是模糊），预览和导出完全一致。
- **序号**：点一下自动递增；撤销后剩余序号自动重排（1、2、3…），不用手动改。
- 所有标注都会合成进 **复制 / 保存 / 贴图** 的结果；`Ctrl+Z` / `Ctrl+Y` 撤销重做照旧。
- 顺手修了两个浮层问题：导出合成时标注被错误裁剪；全局热键唤起的浮层没有强制抢前台，导致 R/A/T 等快捷键落空。

### 安装包：可选目录 + 能正常卸载

- 安装向导改为 `WixUI_InstallDir`：**「目标文件夹」页可以点「更改」自选安装目录**，默认仍是
  `%LocalAppData%\Programs\GuluPet`，不需要管理员权限，不弹 UAC。
- 向导、按钮、进度和错误提示全部为**中文**，并跳过了 WiX 自带、内容为占位 Lorem ipsum 的许可证页。
- 卸载信息补全：安装位置写入「应用和功能」，`UninstallString` 是标准 `MsiExec.exe /X{ProductCode}`；
  在「设置 → 应用」里直接卸载，安装目录、开始菜单/桌面快捷方式和卸载项会一起清掉。
- 修复旧包的提权问题：显式写 `<SummaryInformation>` 会覆盖 per-user 的「无需提升权限」标记，
  导致 MSI 变成必须提权、`MSIINSTALLPERUSER` 被忽略；现在交给 WiX 自动生成摘要信息。
- MSI 改为 x64 包；版本号统一从 `GuluPet.csproj` 读取，exe / MSI / 发布说明不再各写各的。

### 还包含 v1.0.1 的跨屏与 DPI 修复

v1.0.1 的修复没有单独发版，这里一并带上：

- **截图浮层覆盖整个虚拟桌面**：以前只抓鼠标所在那块屏；现在一次铺满所有显示器，跨屏框选坐标按物理像素计算。
- **选区界面字号恢复正常**：工具条、尺寸提示、提示条不再跟着 200% 缩放一起缩成一半大。
- **顶部提示条跟随光标所在屏**，长图 / GIF 的提示条贴选区右下角，不再被拉回主屏。
- **贴图常驻 2px 橙色边框**（主题色 `#FF8A65`），浅色背景上不再糊在一起。
- **去掉选区的像素放大镜**，只保留两条细十字参考线。
- 语言切换即时生效、英文右键菜单首帧不再全黑。
- 安全与数据：备份导入防路径穿越、导入后重启不再写回旧数据、暂存箱目录离线时不清空索引、
  诊断包 API Key 真正打码、暂存箱支持跨盘移动。
- 稳定性：饥饿台词改为 25–45 分钟一次并遵守勿扰时段；确认框居中到宠物所在屏；
  工坊定时器、托盘图标句柄、静态事件订阅等泄漏修复。

## 下载

| 文件 | 说明 |
|---|---|
| **GuluPet.msi** | **推荐**。按用户安装，**安装时可自选目录**，不弹 UAC，自动创建开始菜单/桌面快捷方式，**无需安装 .NET** |
| **GuluPet.exe** | 免安装版（20 MB），双击即用，**需要 .NET 8 桌面运行时** |
| GuluPet-Dev.cer | 自签名公钥。导入「受信任的根证书颁发机构」后，Windows 不再提示“未知发布者” |

> 安装包与 exe 使用自签名证书（`CN=GuluPet Dev`）签名，首次运行 SmartScreen 可能弹提示——未购买商业代码签名证书时的正常现象。
> 卸载：设置 → 应用 → 已安装的应用 → GuluPet，或 `msiexec /x <ProductCode>`。

## 质量

- 自检 **118 项全部通过**（`GuluPet.exe --selftest`）。
- MSI 完整向导实测：跳过许可证页 → 目标文件夹可「更改」→ 取消退出，界面全中文。
- MSI 静默安装 / 卸载实测：默认目录、ARP 卸载项、开始菜单/桌面快捷方式都能正确创建和清除。
- 发布文件 SHA256：

```text
DFE0C06A2E75A79640EC04445C1350BFD4C50992009CDE688D71B53664EDD558  GuluPet.msi
49CBB9D9FAFB44FB4C1A7AA76DFC814A42486BA5894DA133B186500AF7FAEED5  GuluPet.exe
EC0E20AB01AD6C9369D5361C67137C35D28985D9AF0C0DB7E20867ACD905FAD0  GuluPet-Dev.cer
```

## 系统要求

Windows 10 1809+ / Windows 11，x64

## 升级说明

直接安装新版即可覆盖旧版（MSI 带 MajorUpgrade，本版版本号已修正为 `1.1.0`）；
数据保存在 `%AppData%\GuluPet`，升级不受影响。

如果之前在「设置 → 应用」看到过无法卸载的旧条目，本版安装包会正常注册卸载入口；
旧条目已不存在的机器直接安装即可。

---

咕噜桌宠**免费开源、无广告、无内购**，所有功能都不收费。如果它帮到你，[赞助](https://github.com/flairamos/GuluPet#赞助支持完全自愿)完全自愿，不捐也照样全功能。

- 完整说明：[README](https://github.com/flairamos/GuluPet#readme)
- 逐条更新记录：[docs/RELEASE-NOTES.md](https://github.com/flairamos/GuluPet/blob/main/docs/RELEASE-NOTES.md)
- 界面截图：[docs/screenshots](https://github.com/flairamos/GuluPet/tree/main/docs/screenshots)
