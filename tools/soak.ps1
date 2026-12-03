# 咕噜桌宠 · 长稳压测脚本（G3）
#
#   powershell -File tools\soak.ps1 -Minutes 30        # 跑 30 分钟
#   powershell -File tools\soak.ps1 -Minutes 4320      # 72 小时
#
# 程序自带采样：--soak <分钟> 会每分钟往 %AppData%\GuluPet\soak.csv 追加一行，
# 到时间自动退出。本脚本负责启动、等它退出、然后把 CSV 汇总成一张表。
param(
    [int]$Minutes = 30,
    [string]$Exe = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

if (-not $Exe) {
    $candidates = @(
        (Join-Path $root "dist\GuluPet\GuluPet.exe"),
        (Join-Path $root "dist\GuluPet-fx\GuluPet.exe"),
        (Join-Path $root "src\GuluPet\bin\Debug\net8.0-windows\GuluPet.exe")
    )
    $Exe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Exe -or -not (Test-Path $Exe)) { Write-Output "找不到 GuluPet.exe，请先用 build.ps1 构建"; exit 1 }

$csv = Join-Path $env:APPDATA "GuluPet\soak.csv"
if (Test-Path $csv) { Remove-Item $csv -Force }

Write-Output ("压测开始: " + $Exe + "  时长 " + $Minutes + " 分钟")
Write-Output ("采样文件: " + $csv)

if ($Exe -like "*.dll") {
    $dotnet = "C:\Users\flair\.dotnet\dotnet.exe"
    if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }
    $p = Start-Process -FilePath $dotnet -ArgumentList @($Exe, "--soak", "$Minutes") -PassThru
} else {
    $p = Start-Process -FilePath $Exe -ArgumentList @("--soak", "$Minutes") -PassThru
}
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while (-not $p.HasExited) {
        Start-Sleep -Seconds 10
        if ($sw.Elapsed.TotalMinutes -gt ($Minutes + 5)) { Write-Output "超时，强制结束"; try { $p.Kill() } catch { }; break }
    }
} finally {
    if (-not $p.HasExited) { try { $p.Kill() } catch { } }
}

if (-not (Test-Path $csv)) { Write-Output "没有采到数据"; exit 1 }

$rows = Import-Csv $csv -Encoding UTF8
if ($rows.Count -eq 0) { Write-Output "采样为空"; exit 1 }

$ws = $rows | ForEach-Object { [int]$_.'WS(MB)' }
$priv = $rows | ForEach-Object { [int]$_.'私有(MB)' }
$man = $rows | ForEach-Object { [int]$_.'托管(MB)' }
$handles = $rows | ForEach-Object { [int]$_.'句柄' }
$threads = $rows | ForEach-Object { [int]$_.'线程' }

function Stat($arr, $name) {
    $min = ($arr | Measure-Object -Minimum).Minimum
    $max = ($arr | Measure-Object -Maximum).Maximum
    $avg = [math]::Round((($arr | Measure-Object -Average).Average), 1)
    Write-Output ("  {0,-8} 最小 {1,5}  最大 {2,5}  平均 {3,6}" -f $name, $min, $max, $avg)
}

Write-Output ""
Write-Output ("==> 采样 " + $rows.Count + " 次，覆盖 " + $Minutes + " 分钟")
Stat $ws "WS(MB)"
Stat $priv "私有(MB)"
Stat $man "托管(MB)"
Stat $threads "线程"
Stat $handles "句柄"

$first = $ws[0]; $last = $ws[$ws.Count - 1]
$drift = $last - $first
Write-Output ""
Write-Output ("内存漂移: " + $first + "MB → " + $last + "MB （" + $(if ($drift -ge 0) { "+" } else { "" }) + $drift + "MB）")
$handleDrift = $handles[$handles.Count - 1] - $handles[0]
Write-Output ("句柄漂移: " + $handleDrift + "（持续为正说明有泄漏嫌疑）")

$verdict = "PASS"
if ($last -gt 400) { $verdict = "FAIL(内存过高)" }
elseif ($drift -gt 60) { $verdict = "FAIL(持续增长)" }
elseif ($handleDrift -gt 500) { $verdict = "FAIL(句柄增长)" }
Write-Output ("结论: " + $verdict)
Write-Output ("明细: " + $csv)
