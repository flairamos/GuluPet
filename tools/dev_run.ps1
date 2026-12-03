# 开发用：构建并重启应用
# 用法: powershell -File tools/dev_run.ps1 [-Build] [-Wait 5] [-Args "--startup"]
param(
    [switch]$Build,
    [int]$Wait = 5,
    [string]$AppArgs = ""
)

$root = Split-Path -Parent $PSScriptRoot
$dotnet = "C:\Users\flair\.dotnet\dotnet.exe"

function Stop-App {
    Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -like "*GuluPet.dll*" } |
        ForEach-Object {
            Write-Output ("stop pid " + $_.ProcessId)
            Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
        }
    Get-Process -Name GuluPet -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Output ("stop exe " + $_.Id)
        Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
    }
}

Stop-App
Start-Sleep -Milliseconds 400

if ($Build) {
    Push-Location $root
    & $dotnet build "src\GuluPet\GuluPet.csproj" -c Debug -v q 2>&1 | Select-String -Pattern "error|错误" | ForEach-Object { $_.Line }
    Pop-Location
    if ($LASTEXITCODE -ne 0) { Write-Output "BUILD FAILED"; exit 1 }
    Write-Output "build ok"
}

$exeDir = Join-Path $root "src\GuluPet\bin\Debug\net8.0-windows"
Push-Location $exeDir
$argList = "GuluPet.dll"
if ($AppArgs -ne "") { $argList = "GuluPet.dll " + $AppArgs }
Start-Process -FilePath $dotnet -ArgumentList $argList -WorkingDirectory $exeDir | Out-Null
Pop-Location
Write-Output "started, waiting $Wait s"
Start-Sleep -Seconds $Wait

$log = Get-ChildItem "$env:APPDATA\GuluPet\logs" -Filter "*.log" -ErrorAction SilentlyContinue |
       Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($log) {
    Write-Output "--- log tail ---"
    Get-Content $log.FullName -Encoding UTF8 -Tail 8
}
