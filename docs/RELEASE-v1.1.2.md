# GuluPet v1.1.2 · Release Notes

> Tag：`v1.1.2`　Target：`main`　Title：`GuluPet v1.1.2 · 修复 F3 贴图误触发截图`

## 这一版修了什么

### `F3` 贴图不再误触发截图

- 以前 `F3` 在没有「最近一次截图」缓存时（例如刚启动程序、或还没截过图）会回退成 `StartCapture()`，
  看起来就像 `F3` 也是截图键。现在 `F3` 没有可贴的图时只会气泡提示「先按 F1 截一张」，不会打开截图浮层。
- `F1` 只负责截图；`F3` 只负责贴图：把最近一次截图钉在桌面上（拖动移动、滚轮缩放、`Ctrl+滚轮` 透明度、
  双击复原、右键菜单、`Esc` 关闭），在 `F1` 截图后复制 / 保存 / 贴图都会更新这份缓存。
- 如果把「贴图」快捷键改成了别的键位，也按同样规则工作。

### 顺手修复

- 自检里的 ICS 用例原来把日期写死为 `2026-12-20`，过期后会被 `ToAlarms` 当成过去事件过滤，导致自检误报；
  改为按今天动态生成未来日期。
- 自检新增一项默认键位校验（F1 截图 / F3 贴图不串键），共 **126 项全部通过**。
- MSI 静默安装 / 卸载复测通过，版本 `1.1.2`。

## 下载

| 文件 | 说明 |
|---|---|
| **GuluPet.msi** | **推荐**。按用户安装，**安装时可自选目录**，不弹 UAC，自动创建开始菜单/桌面快捷方式，**无需安装 .NET** |
| **GuluPet.exe** | 免安装版（20.3 MB），双击即用，**需要 .NET 8 桌面运行时** |
| GuluPet-Dev.cer | 自签名公钥。导入「受信任的根证书颁发机构」后，Windows 不再提示“未知发布者” |

> 安装包与 exe 使用自签名证书（`CN=GuluPet Dev`）签名，首次运行 SmartScreen 可能弹提示——未购买商业代码签名证书时的正常现象。
> 卸载：设置 → 应用 → 已安装的应用 → GuluPet，或 `msiexec /x <ProductCode>`。

## 发布文件 SHA256

```text
C80C7679F77FD931637F6ACA9F99EAA29F62EB6AB4AD37E4D33EE52A6A106320  GuluPet.msi
26E77425A85FFCD14C2B59D4C20F5343DB6E30EDAC125EB963B0C04ACDADC9B0  GuluPet.exe
EC0E20AB01AD6C9369D5361C67137C35D28985D9AF0C0DB7E20867ACD905FAD0  GuluPet-Dev.cer
```

## 系统要求

Windows 10 1809+ / Windows 11，x64

## 升级说明

直接安装新版即可覆盖旧版（MSI 带 MajorUpgrade）；数据保存在 `%AppData%\GuluPet`，升级不受影响。
之前 `F3` 误触发截图是旧逻辑的主动回退，不是快捷键被系统占用或键位配置错误；
升级后无需重新设置快捷键。

---

咕噜桌宠**免费开源、无广告、无内购**，所有功能都不收费。如果它帮到你，[赞助](https://github.com/flairamos/GuluPet#赞助支持完全自愿)完全自愿，不捐也照样全功能。

- 完整说明：[README](https://github.com/flairamos/GuluPet#readme)
- 逐条更新记录：[docs/RELEASE-NOTES.md](https://github.com/flairamos/GuluPet/blob/main/docs/RELEASE-NOTES.md)
- 界面截图：[docs/screenshots](https://github.com/flairamos/GuluPet/tree/main/docs/screenshots)
