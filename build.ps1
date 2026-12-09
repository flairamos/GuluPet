# 咕噜桌宠 · 一键构建脚本
#
#   powershell -File build.ps1                  # 默认：自包含单文件、不压缩、ReadyToRun -> dist\GuluPet\GuluPet.exe
#   powershell -File build.ps1 -RunSelfTest     # 构建后运行自检
#   powershell -File build.ps1 -Framework       # 依赖本机 .NET 8 桌面运行时（22MB，常驻内存最低）-> dist\GuluPet-fx\
#   powershell -File build.ps1 -Compress        # 压缩单文件（体积小一半，但运行时常驻内存多约 100MB，不推荐）
#   powershell -File build.ps1 -NoReadyToRun    # 不预编译（体积小 15MB，冷启动慢一些）
#   powershell -File build.ps1 -Sign            # 用自签名证书给 exe 签名（同时导出 .cer 供信任）
#   powershell -File build.ps1 -Msi             # 额外打一个 MSI 安装包（需要 wix 工具：dotnet tool install -g wix --version 5.0.2）
#
param(
    [switch]$RunSelfTest,
    [switch]$Framework,
    [switch]$Compress,
    [switch]$NoReadyToRun,
    [switch]$Sign,
    [switch]$Msi
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dotnet = "C:\Users\flair\.dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

$proj = Join-Path $root "src\GuluPet\GuluPet.csproj"

# 版本号只认 csproj，避免 exe / MSI / 发布说明各写各的
$version = ((Select-String -Path $proj -Pattern '<Version>([^<]+)</Version>').Matches[0].Groups[1].Value).Trim()
if (-not $version) { Write-Output "未从 csproj 读到 Version"; exit 1 }
Write-Output "==> 版本: $version"

# 结束正在运行的实例，避免输出文件被占用
Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -like "*GuluPet.dll*" } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-Process -Name GuluPet -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 400

$common = @("publish", $proj, "-c", "Release", "-r", "win-x64", "-p:DebugType=none")

if ($Framework) {
    $out = Join-Path $root "dist\GuluPet-fx"
    $args = $common + @("--self-contained", "false", "-p:PublishSingleFile=true", "-o", $out)
} else {
    $out = Join-Path $root "dist\GuluPet"
    $args = $common + @("--self-contained", "true", "-p:PublishSingleFile=true",
                        "-p:IncludeNativeLibrariesForSelfExtract=true", "-o", $out)
    if (-not $NoReadyToRun) { $args += "-p:PublishReadyToRun=true" } else { $args += "-p:PublishReadyToRun=false" }
    # 压缩会让运行时把整个包解到内存里，实测常驻内存 +100MB，默认关闭
    if ($Compress) { $args += "-p:EnableCompressionInSingleFile=true" }
}

Write-Output "==> 构建: $($args -join ' ')"
& $dotnet @args
if ($LASTEXITCODE -ne 0) { Write-Output "构建失败"; exit 1 }

$exe = Join-Path $out "GuluPet.exe"
if (-not (Test-Path $exe)) { Write-Output "未找到输出 exe"; exit 1 }
$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Output "==> 完成: $exe ($size MB)"

# 自签名：开发期验证签名流程用，正式分发请换成正规代码签名证书。
# 证书生成在用户目录（不需要管理员权限，不写系统证书库），公钥 .cer 放在 exe 旁边。
if ($Sign) {
    Write-Output "==> 自签名"
    $signDir = Join-Path $env:LOCALAPPDATA "GuluPet"
    $pfxPath = Join-Path $signDir "dev-sign.pfx"
    $cerPath = Join-Path $out "GuluPet-Dev.cer"
    $devPwd = "gulupet-dev"

    if (-not (Test-Path $pfxPath)) {
        New-Item -ItemType Directory -Force -Path $signDir | Out-Null
        Write-Output "    没有现成证书，生成一张自签名证书（3 年有效）"
        $rsa = [System.Security.Cryptography.RSA]::Create(2048)
        $req = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=GuluPet Dev", $rsa,
            [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $req.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension($false, $false, 0, $false)))
        $req.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509KeyUsageExtension([System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature, $true)))
        $eku = New-Object System.Security.Cryptography.OidCollection
        $eku.Add((New-Object System.Security.Cryptography.Oid("1.3.6.1.5.5.7.3.3"))) | Out-Null
        $req.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension($eku, $false)))
        $newCert = $req.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddYears(3))
        [System.IO.File]::WriteAllBytes($pfxPath, $newCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $devPwd))
        [System.IO.File]::WriteAllBytes($cerPath, $newCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
    }

    $signCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($pfxPath, $devPwd)
    $sig = Set-AuthenticodeSignature -FilePath $exe -Certificate $signCert -HashAlgorithm SHA256
    if (-not (Test-Path $cerPath)) {
        [System.IO.File]::WriteAllBytes($cerPath, $signCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
    }
    $check = Get-AuthenticodeSignature -FilePath $exe
    Write-Output ("    签名者: " + $signCert.Subject + "  Thumbprint: " + $signCert.Thumbprint)
    Write-Output ("    签名状态: " + $check.Status + "（自签名证书未导入信任根时显示 UnknownError 属正常）")
    Write-Output ("    公钥证书: " + $cerPath + "  导入「受信任的根证书颁发机构」后安全提示会消失")
}

# MSI 安装包：需要 WiX 5（dotnet tool install --global wix --version 5.0.2）
if ($Msi) {
    Write-Output "==> 打包 MSI"
    $wix = Join-Path $env:USERPROFILE ".dotnet\tools\wix.exe"
    if (-not (Test-Path $wix)) {
        $cmd = Get-Command wix -ErrorAction SilentlyContinue
        if ($cmd) { $wix = $cmd.Source }
    }
    if (-not (Test-Path $wix)) {
        Write-Output "    未找到 wix 工具，跳过 MSI。安装方式： dotnet tool install --global wix --version 5.0.2"
    } else {
        $msiOut = Join-Path $root ("dist\" + $(if ($Framework) { "GuluPet-fx" } else { "GuluPet" }) + ".msi")

        # WixUI_InstallDir 需要 UI 扩展；装到当前用户的全局缓存，避免在仓库里生成 .wix 目录
        $exts = (& $wix extension list -g 2>&1 | Out-String)
        if ($exts -notmatch "WixToolset\.UI\.wixext") {
            Write-Output "    安装 WiX UI 扩展（首次需要联网）..."
            & $wix extension add -g WixToolset.UI.wixext/5.0.2 | Out-Null
        }

        & $wix build (Join-Path $root "installer\GuluPet.wxs") `
            -ext WixToolset.UI.wixext -arch x64 -culture zh-CN `
            -d SourceDir="$out" -d ProductVersion="$version" -o "$msiOut"
        if ($LASTEXITCODE -eq 0 -and (Test-Path $msiOut)) {
            $msiSize = [math]::Round((Get-Item $msiOut).Length / 1MB, 1)
            Write-Output "    MSI: $msiOut ($msiSize MB)"
        } else {
            Write-Output "    MSI 构建失败"
        }
    }
}

if ($RunSelfTest) {
    Write-Output "==> 运行自检"
    $p = Start-Process -FilePath $exe -ArgumentList "--selftest" -PassThru -Wait
    $report = Join-Path $env:APPDATA "GuluPet\selftest.txt"
    if (Test-Path $report) {
        Get-Content $report -Encoding UTF8 | Select-Object -Last 4
    }
    Write-Output ("自检退出码: " + $p.ExitCode)
}
