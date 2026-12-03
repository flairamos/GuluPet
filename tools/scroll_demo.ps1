# 起一个带真实消息循环的滚动窗口，用于验证"滚动长图"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$form = New-Object System.Windows.Forms.Form
$form.Text = "GULU-SCROLL-DEMO"
$form.FormBorderStyle = 'None'
$form.StartPosition = 'Manual'
$form.Bounds = New-Object System.Drawing.Rectangle(100, 100, 1200, 900)
$form.BackColor = [System.Drawing.Color]::White

$tb = New-Object System.Windows.Forms.TextBox
$tb.Multiline = $true
$tb.ScrollBars = 'Vertical'
$tb.Dock = 'Fill'
$tb.Font = New-Object System.Drawing.Font("Consolas", 14)
$tb.BackColor = [System.Drawing.Color]::White
$lines = 1..600 | ForEach-Object { "行 {0:D3}  {1}" -f $_, ([guid]::NewGuid().ToString("N").Substring(0,24)) }
$tb.Lines = $lines
$form.Controls.Add($tb)

$form.Add_Shown({
    $form.Activate()
    $tb.Focus()
})

[System.Windows.Forms.Application]::Run($form)
