# GuluPet v1.0.0 · Release Notes

> 复制「--- 正文开始 ---」到「--- 正文结束 ---」之间的内容，粘贴到 GitHub「Draft a new release」的说明框里。

Tag：`v1.0.0` 　Target：`main` 　Title：`GuluPet v1.0.0 · 咕噜桌宠首发`

上传附件（3 个）：

| 本地路径 | 大小 |
|---|---|
| `dist/GuluPet.msi` | 68.77 MB |
| `dist/GuluPet-fx/GuluPet.exe` | 20.28 MB |
| `dist/GuluPet-fx/GuluPet-Dev.cer` | 740 字节 |

--- 正文开始 ---

一个**完全离线、零服务端、无账号**的 Windows 桌面宠物。它常驻桌面卖萌，同时是个能用的效率工具：闹钟、番茄钟、待办、文件暂存与整理、截图套件、形象工坊。

## 下载

| 文件 | 说明 |
|---|---|
| **GuluPet.msi** | **推荐**。按用户安装到 `%LocalAppData%\Programs\GuluPet`，不弹 UAC，自动创建开始菜单与桌面快捷方式，**无需安装 .NET** |
| **GuluPet.exe** | 免安装版（20 MB），双击即用，**需要 [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0)** |
| GuluPet-Dev.cer | 自签名公钥。导入「受信任的根证书颁发机构」后，Windows 不再提示"未知发布者" |

> 安装包与 exe 使用自签名证书（`CN=GuluPet Dev`）签名，首次运行 SmartScreen 可能弹提示——未购买商业代码签名证书时的正常现象。
> 卸载：设置 → 应用 → 咕噜桌宠，或 `msiexec /x GuluPet.msi`。

## 这一版有什么

**形象与养成**
- 三套内置形象：奶油布丁（默认）/ 薄荷团子 / 星尘小狐，可随时切换，养成数据不丢
- 配饰系统（跟随宠物缩放）、等级 / 好感 / 共同天数、按部位互动的差异化反应与台词
- 形象工坊：选文件夹 → 自动归类 → 预览 → 打包导出；支持导入别人做的形象包
- 多显示器与 Per-Monitor DPI、边缘吸附、拖动固定（松手不回弹）

**提醒与专注**
- 闹钟：到点宠物演出 + 气泡 + 系统通知，支持稍后提醒 / 重复
- 番茄钟：专注 / 短休 / 长休，自动轮转
- 待办清单：宠物**右上角徽章**实时显示未完成条数，右键菜单第一项直接进清单
- 喝水 / 护眼 / 久坐提醒，勿扰时段，日历 ICS 导入
- 白噪音、语音朗读

**文件管理**
- 把文件拖到宠物身上 → 收进「文件箱」，可打开 / 取回原处 / 删除
- 桌面整理：预览后执行、可撤销；快捷目录；后台空闲自动整理

**截图套件**
- 选区截图：冻结屏幕 + 放大镜 + 工具条，支持标注
- 贴图置顶、复制、保存
- **滚动长图**：选区外侧显示区域框，滚动即拼接，到底自动完成（也可回车手动结束）
- GIF 录制

**其它**
- 中英**全量**切换：464 条词表，设置里点一下，当前界面立刻整块生效，无需重启
- 加密备份与迁移、便携模式、数据目录迁移、诊断包
- 剪贴板历史、节日彩蛋、单实例、托盘常驻

## 轻量

| 指标 | 实测 |
|---|---|
| 空闲内存 | ≈ 115 MB（私有 ≈ 54 MB） |
| 空闲 CPU | ≈ 0.23%（30fps 动画常驻） |
| 运行时依赖 | 无第三方 NuGet 包、零网络请求、不装服务 |

默认**软件渲染**：没有独显、远程桌面、虚拟机里都稳；需要更顺滑可在设置里开硬件加速。

## 质量

- 自检 **116 项全部通过**（`GuluPet.exe --selftest`）
- 滚动长图端到端实测：1000×2860 无错位、无边框残留
- MSI 安装 / 启动 / 卸载三流程均验证通过
- 发布物 SHA256：

```
862fce61fa2ba75b13ee1d7df99f152cf5f1760de0163cfdd91ecc5a488a5ae6  GuluPet.msi
ce2b6e6c7e39219df16e63c7b5fc6b4e0f39b702e6e77e0effd2a2087ca9a73f  GuluPet.exe
```

## 系统要求

Windows 10 1809+ / Windows 11，x64

## 已知限制

- 滚动长图依赖滚轮事件；用拖动滚动条 / PageDown 滚动时不会抓帧
- 长图选区若含固定工具栏，会用下半部分做兜底匹配，但仍建议把选区框在真正滚动的内容上
- 只提供 x64 构建

---

咕噜桌宠**免费开源、无广告、无内购**，所有功能都不收费。如果它帮到你，[赞助](https://github.com/flairamos/GuluPet#赞助支持完全自愿)完全自愿，不捐也照样全功能。

- 完整说明：[README](https://github.com/flairamos/GuluPet#readme)
- 逐条 PRD 对照：[docs/PRD-CHECKLIST.md](https://github.com/flairamos/GuluPet/blob/main/docs/PRD-CHECKLIST.md)
- 界面截图：[docs/screenshots](https://github.com/flairamos/GuluPet/tree/main/docs/screenshots)

--- 正文结束 ---
