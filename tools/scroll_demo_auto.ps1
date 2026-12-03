# 长图端到端测试用的"可滚动窗口"：自己按定时器滚动，不依赖鼠标注入。
# 用法：powershell -File tools\scroll_demo_auto.ps1 -DelaySeconds 6 -ScrollPx 30 -IntervalMs 350
param(
    [int]$DelaySeconds = 6,
    [int]$ScrollPx = 30,
    [int]$IntervalMs = 350,
    [int]$TotalHeight = 3000
)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing

$form = New-Object System.Windows.Forms.Form
$form.Text = "Scroll Demo (auto)"
$form.StartPosition = "Manual"
$form.Location = New-Object System.Drawing.Point(200, 200)
$form.Size = New-Object System.Drawing.Size(900, 600)
$form.FormBorderStyle = "None"
$form.TopMost = $true

$panel = New-Object System.Windows.Forms.Panel
$panel.Location = New-Object System.Drawing.Point(0, 0)
$panel.Size = New-Object System.Drawing.Size(900, $TotalHeight)
$panel.AutoScroll = $false

# 画一堆条纹 + 行号，保证每行都不一样（避免纯色导致匹配无特征）
$panel.Add_Paint({
    param($s, $e)
    $g = $e.Graphics
    for ($y = 0; $y -lt $TotalHeight; $y += 60) {
        $c = if ((($y / 60) % 2) -eq 0) { [System.Drawing.Color]::FromArgb(250, 246, 238) } else { [System.Drawing.Color]::FromArgb(232, 240, 250) }
        $g.FillRectangle((New-Object System.Drawing.SolidBrush $c), 0, $y, 900, 60)
        $g.DrawString(("Line {0}" -f ($y / 60)), (New-Object System.Drawing.Font("Consolas", 20)), [System.Drawing.Brushes]::Black, 40, ($y + 12))
        $g.DrawLine([System.Drawing.Pens]::Gray, 0, $y, 900, $y)
    }
})

$host2 = New-Object System.Windows.Forms.Panel
$host2.Location = New-Object System.Drawing.Point(0, 0)
$host2.Size = New-Object System.Drawing.Size(900, 600)
$host2.Controls.Add($panel)
$form.Controls.Add($host2)

$form.Show()
$form.Activate()

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = $IntervalMs
$timer.Add_Tick({
    if ($panel.Top -gt -(($TotalHeight) - 600)) {
        $panel.Top -= $ScrollPx
        $panel.Refresh()
    }
})

$startTimer = New-Object System.Windows.Forms.Timer
$startTimer.Interval = $DelaySeconds * 1000
$startTimer.Add_Tick({
    $startTimer.Stop()
    $timer.Start()
})

$startTimer.Start()

$close = New-Object System.Windows.Forms.Timer
$close.Interval = ($DelaySeconds + 40) * 1000
$close.Add_Tick({ $close.Stop(); $timer.Stop(); $form.Close() })
$close.Start()

[System.Windows.Forms.Application]::Run($form)
