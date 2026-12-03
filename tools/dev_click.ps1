# 开发用输入模拟：点击 / 右键 / 拖拽
# 用法: powershell -File tools/dev_click.ps1 -X 2628 -Y 1560 -Button left
#       powershell -File tools/dev_click.ps1 -X 100 -Y 100 -Button left -DragTo "2000,1500"
param(
    [int]$X, [int]$Y,
    [string]$Button = "left",
    [string]$DragTo = "",
    [int]$Wait = 120
)

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class Inp {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, IntPtr dwExtraInfo);
    public static void Click(int x, int y, uint down, uint up, int wait) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(60);
        mouse_event(down, 0, 0, 0, IntPtr.Zero);
        System.Threading.Thread.Sleep(wait);
        mouse_event(up, 0, 0, 0, IntPtr.Zero);
    }
    public static void Drag(int x1, int y1, int x2, int y2) {
        SetCursorPos(x1, y1);
        System.Threading.Thread.Sleep(150);
        mouse_event(2, 0, 0, 0, IntPtr.Zero);
        System.Threading.Thread.Sleep(150);
        int steps = 24;
        for (int i = 1; i <= steps; i++) {
            int x = x1 + (x2 - x1) * i / steps;
            int y = y1 + (y2 - y1) * i / steps;
            SetCursorPos(x, y);
            System.Threading.Thread.Sleep(35);
        }
        System.Threading.Thread.Sleep(150);
        mouse_event(4, 0, 0, 0, IntPtr.Zero);
    }
}
"@

# 关键：先声明 DPI 感知，否则 SetCursorPos 的坐标会被系统按缩放虚拟化
try { [Inp]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null } catch { }
try { [Inp]::SetProcessDpiAwarenessContext([IntPtr](-3)) | Out-Null } catch { }

$down = 2; $up = 4
if ($Button -eq "right") { $down = 8; $up = 16 }

if ($DragTo -ne "") {
    $p = $DragTo.Split(',')
    [Inp]::Drag($X, $Y, [int]$p[0], [int]$p[1])
    Write-Output "dragged $X,$Y -> $($p[0]),$($p[1])"
} else {
    [Inp]::Click($X, $Y, [uint32]$down, [uint32]$up, $Wait)
    Write-Output "clicked $Button at $X,$Y"
}
