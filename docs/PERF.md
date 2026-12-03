# 性能测试与内存优化记录

本文记录「咕噜桌宠」的内存/CPU 实测数据、根因分析与优化手段，供后续回归对比。

测试机：Windows 11 · 18 逻辑核 · **无独立 GPU 的虚拟显示**（VMware 风格虚拟显卡）·
虚拟桌面 4800×1920（主屏 2880×1920 @200% 缩放，副屏 1920×1080 @100%）· 无独显加速。

---

## 一、优化前后对比（发布版单文件 exe，空闲待机）

| 指标 | 优化前 | 优化后 | 变化 |
|---|---|---|---|
| 工作集（WS） | 774–940 MB | **115–116 MB** | ↓ 约 7× |
| 私有内存 | 738 MB | **54 MB** | ↓ 约 13× |
| 线程数 | 64 | **20** | ↓ |
| 空闲 CPU（单核） | 1.56 % | **0.23 %** | ↓ 约 7× |
| 冷启动到首帧 | 1.22 s | **0.97 s** | 略升（仍远低于 5 s 目标） |
| 打开设置面板时 | 1 GB+ | **169 MB**（私有 85 MB） | ↓ |
| 托管堆 | 3–4 MB | 3–4 MB | — |
| 精灵帧缓存 | ≤20 帧 ≈ 14 MB | ≤20 帧 ≈ 14 MB | — |

---

## 二、根因定位

用最小复现程序逐层剥离，同一台机器上测得的进程工作集：

| 场景 | WS | 说明 |
|---|---|---|
| 进程刚起（.NET 已加载，无窗口） | 28 MB | 运行时基线 |
| 纯 Win32 窗口 + `WS_EX_LAYERED` + DIB，连续 30 帧 `UpdateLayeredWindow` | **29 MB** | 原生绘制几乎不花钱 |
| WPF `HwndSource` + `DrawingVisual` 内容，连续 20 次换视觉 | **71 MB** | 不用 `Window` 类就很便宜 |
| WPF `Window`（默认样式，含一个 TextBlock） | **709 MB** | ← 元凶 |
| WPF `Window`（`AllowsTransparency` 分层） | 697 MB | 与透明无关 |
| 同一进程内开第二个 `Window` | +14 MB | 成本主要来自"第一次硬件渲染初始化" |
| WPF `Window` + `RenderOptions.ProcessRenderMode = SoftwareOnly` | **85 MB** | ← 解法 |

结论：**开启硬件渲染时，WPF 在创建第一个窗口时会一次性提交约 640 MB 的显存/表面**，
在这台没有真实 GPU 的机器上（虚拟显卡 / 远程桌面 / Microsoft Basic Display 同类环境）尤其严重。
这与本程序的资源量无关——一个只有 `TextBlock` 的空白窗口同样要 700 MB。

> 附加发现：单文件发布的 **`EnableCompressionInSingleFile` 会额外多占约 100 MB**：
> 运行时会把压缩包内容解到内存里。实测同一份代码：
> 压缩单文件 212 MB / 不压缩 115 MB / 依赖运行时 105 MB。

---

## 三、优化手段

1. **默认软件渲染**（`Core/RenderPolicy.cs`）
   启动时设置 `RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly`。
   本程序画面复杂度极低（一张精灵图 + 少量圆角面板 + 8–14 fps 序列帧），
   软件渲染的 CPU 开销实测只有 **0.23%**，换来 7 倍内存下降与完全稳定的表现。
   - 设置 → 通用 → 「硬件加速渲染（显存换流畅，默认关闭）」可切回硬件路径（重启生效）；
   - 命令行 `--render hardware|software` 可临时覆盖。
2. **单文件发布默认不压缩**（`build.ps1`）
   压缩只省下载体积，却让常驻内存 +100 MB，与产品目标冲突。`-Compress` 改成显式选项。
3. **按显示尺寸解码精灵帧**（`Pet/Skin.cs`）
   `DecodePixelWidth = 显示宽度 × 2`（416 px），200% DPI 下刚好 1:1；
   单帧从 1.0 MB 降到 0.69 MB，帧缓存上限 20 帧 ≈ 14 MB。
4. **写入节流**（`Core/PetStateService.cs`）
   养成数据的落盘从"每 4 秒无条件"改为"数值变化 ≥0.5 且 60 秒粒度"，
   避免整天持续小额写盘。
5. **空闲降频**（`PetWindow.ApplyTickInterval`）
   待机 8 fps、睡觉 3 fps、位移/拖拽 30 fps；隐藏/全屏/暂停时停表。

---

## 四、回归测试方法

```powershell
# 1) 启动并采样（应用会把内存快照写进日志）
dist\GuluPet\GuluPet.exe --skip-onboarding --perf

# 2) 读取日志里的周期采样
Get-Content "$env:APPDATA\GuluPet\logs\app-$(Get-Date -Format yyyyMMdd).log" -Encoding UTF8 |
  Select-String "周期采样|S1|S2|S3|S4" | Select-Object -Last 10

# 3) 外部观测（无需改代码）
Get-Process GuluPet | Select-Object Id, @{n='WS(MB)';e={[math]::Round($_.WorkingSet64/1MB)}},
                                        @{n='私有(MB)';e={[math]::Round($_.PrivateMemorySize64/1MB)}}, Threads
```

日志里的 `S1`（服务就绪、未建窗口）/ `S2`（宠物窗口已显示）/ `S3`（托盘）/ `S4`（计时器就绪）
可用于快速判断内存是在哪一步涨上去的。

---

## 五、后续可继续压缩的空间（如需）

| 项 | 预估收益 | 代价 |
|---|---|---|
| 把 25 MB 精灵资源从程序集搬到 exe 旁边的 `assets\` 目录 | −25 MB 安装包、少量常驻 | 不再是"单文件" |
| 帧缓存从 20 帧降到 12 帧 | −5 MB | 状态切换时更多 PNG 解码（偶发 2–5 ms） |
| 精灵改为 256²（牺牲 200% DPI 清晰度） | −8 MB | 高清屏发虚，不建议 |
| 采用依赖运行时的发布（需用户装 .NET 8） | −10 MB 常驻、−154 MB 体积 | 需要预装运行时 |

当前 115 MB 已满足 PRD N1「空闲内存 ≤150MB」与 N2「冷启动 ≤5s」。
