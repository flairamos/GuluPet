# GuluPet v1.1.1 · Release Notes

> Tag：`v1.1.1`　Target：`main`　Title：`GuluPet v1.1.1 · 修复开机自启不生效`

## 这一版修了什么

### 修复「开机自动启动」开关点了不生效

- 常见原因：任务管理器、Windows「启动应用」或优化/清理软件把 GuluPet 的启动项标成了「已禁用」。
  Windows 会把禁用状态记在 `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run`
  （旧版程序还可能在 `Run32`）里，只重写 `Run` 值的话系统重启后仍会跳过它。
- 现在打开「开机自启」时会同时清掉 `StartupApproved\Run` 和 `StartupApproved\Run32` 里的禁用标记，
  并回读 `Run` 值与 `StartupApproved` 状态校验；关闭开关时也会清理这两处标记和 `Run` 值。
- 打开设置页会核对实际注册表状态：如果发现启动项被外部删除、指向旧路径或被禁用，
  会按当前 `GuluPet.exe` 自动修复；UI 上的开关状态不再只信 `settings.json`。
- 写入启动项失败（例如安全软件拦截或策略限制）时，会弹窗说明具体错误并把开关退回原状态，
  不再静默失败后还显示为「已开启」。
- 修复以 `dotnet GuluPet.dll` 方式运行时，`Environment.ProcessPath` 可能指向 `dotnet.exe` 的问题；
  现在启动项始终写入 `GuluPet.exe` 的完整路径并带 `--startup` 参数。

### 质量

- 自检新增 7 项开机自启检查：命令行拼接与引号清理、`StartupApproved` 状态识别、
  当前 `ExePath` 解析，以及临时注册表键里的启用 / 外部禁用后恢复 / 关闭清理全流程。
- 自检 **125 项全部通过**（`GuluPet.exe --selftest`）。
- 实机验证：先向 `StartupApproved\Run` 写入 `03` 禁用标记，再启动新版程序，
  启动项路径自动更新为当前 exe 且禁用标记被清除；随后已恢复测试前的用户注册表状态。
- MSI 静默安装 / 卸载复测通过：版本 `1.1.1`，默认/自定义目录、开始菜单与桌面快捷方式、
  「应用和功能」卸载项均正常创建与清理。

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
0B32388554FDCA73E464DB94FA263251A306D63BCD8CD3F25D1ECC9C7A2AA9E9  GuluPet.msi
A197E12720E16230D2BD071823CA327CB7D1AAEE9CE1E1373BB20F92CE876792  GuluPet.exe
EC0E20AB01AD6C9369D5361C67137C35D28985D9AF0C0DB7E20867ACD905FAD0  GuluPet-Dev.cer
```

## 系统要求

Windows 10 1809+ / Windows 11，x64

## 升级说明

直接安装新版即可覆盖旧版（MSI 带 MajorUpgrade）；数据保存在 `%AppData%\GuluPet`，升级不受影响。
如果之前开关一直开着但重启没有自启，升级后启动一次新版程序（或打开一次设置页），
旧的启动项会被自动修正；也可以把开关关掉再重新打开一次。

---

咕噜桌宠**免费开源、无广告、无内购**，所有功能都不收费。如果它帮到你，[赞助](https://github.com/flairamos/GuluPet#赞助支持完全自愿)完全自愿，不捐也照样全功能。

- 完整说明：[README](https://github.com/flairamos/GuluPet#readme)
- 逐条更新记录：[docs/RELEASE-NOTES.md](https://github.com/flairamos/GuluPet/blob/main/docs/RELEASE-NOTES.md)
- 界面截图：[docs/screenshots](https://github.com/flairamos/GuluPet/tree/main/docs/screenshots)
