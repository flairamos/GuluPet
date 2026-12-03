# 开发用截图工具：以 PerMonitorV2 DPI 感知方式截取整个虚拟桌面
# 用法: powershell -File tools/dev_shot.ps1 -Out _shots/shot.png [-Crop x,y,w,h]
param(
    [string]$Out = "_shots/shot.png",
    [string]$Crop = ""
)

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class DpiFix {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
}
"@ -ErrorAction SilentlyContinue

try { [DpiFix]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null } catch { }
try { [DpiFix]::SetProcessDpiAwarenessContext([IntPtr](-3)) | Out-Null } catch { }

Add-Type -AssemblyName System.Drawing

$vx = [DpiFix]::GetSystemMetrics(76)   # SM_XVIRTUALSCREEN
$vy = [DpiFix]::GetSystemMetrics(77)   # SM_YVIRTUALSCREEN
$vw = [DpiFix]::GetSystemMetrics(78)   # SM_CXVIRTUALSCREEN
$vh = [DpiFix]::GetSystemMetrics(79)   # SM_CYVIRTUALSCREEN
if ($vw -le 0) { $vx = 0; $vy = 0; $vw = 1440; $vh = 960 }

Write-Output ("virtual screen: x=$vx y=$vy w=$vw h=$vh")

$bmp = New-Object System.Drawing.Bitmap($vw, $vh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($vx, $vy, 0, 0, (New-Object System.Drawing.Size($vw, $vh)))
$g.Dispose()

if ($Crop -ne "") {
    $parts = $Crop.Split(',')
    $cx = [int]$parts[0]; $cy = [int]$parts[1]; $cw = [int]$parts[2]; $ch = [int]$parts[3]
    $cx = [Math]::Max(0, [Math]::Min($cx, $bmp.Width - 1))
    $cy = [Math]::Max(0, [Math]::Min($cy, $bmp.Height - 1))
    $cw = [Math]::Max(1, [Math]::Min($cw, $bmp.Width - $cx))
    $ch = [Math]::Max(1, [Math]::Min($ch, $bmp.Height - $cy))
    $crop = New-Object System.Drawing.Bitmap($cw, $ch)
    $gc = [System.Drawing.Graphics]::FromImage($crop)
    $gc.DrawImage($bmp, (New-Object System.Drawing.Rectangle(0,0,$cw,$ch)), (New-Object System.Drawing.Rectangle($cx,$cy,$cw,$ch)), [System.Drawing.GraphicsUnit]::Pixel)
    $gc.Dispose()
    $bmp.Dispose()
    $bmp = $crop
}

$dir = Split-Path -Parent $Out
if ($dir -and !(Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$bmp.Save((Resolve-Path -LiteralPath ".").Path + "\" + $Out, [System.Drawing.Imaging.ImageFormat]::Png)
$w = $bmp.Width; $h = $bmp.Height
$bmp.Dispose()
Write-Output ("saved {$Out} ${w}x${h}")
