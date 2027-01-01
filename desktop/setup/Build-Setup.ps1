[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$AppExe,
    [Parameter(Mandatory = $true)][string]$OutputExe,
    [Parameter(Mandatory = $true)][string]$Icon,
    [string]$SigningThumbprint,[string]$TimestampServer
)

$ErrorActionPreference = 'Stop'
foreach ($file in @($AppExe, $OutputExe, $Icon)) {
    if ($file -notmatch '^(?:[a-zA-Z]:[\\/]|\\\\)') {
        throw "打包需要绝对路径，收到 $file"
    }
}
$AppExe = (Get-Item -LiteralPath $AppExe).FullName
$Icon = (Get-Item -LiteralPath $Icon).FullName
$OutputExe = [IO.Path]::GetFullPath($OutputExe)
if ($OutputExe -eq $AppExe -or $OutputExe -eq $Icon -or [IO.Path]::GetExtension($OutputExe) -ne '.exe') {
    throw '安装包输出路径必须单独指定为一个可执行文件。'
}
function Set-DeskReleaseSignature([string]$File) {
    if (!$SigningThumbprint) { return }
    if ($SigningThumbprint -notmatch '^[a-fA-F0-9]{40}$' -or $TimestampServer -notmatch '^https?://') {
        throw '签名需提供证书指纹和签发机构的时间戳地址。'
    }
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.Thumbprint -eq $SigningThumbprint -and $_.HasPrivateKey }
    if (!$cert) { throw '找不到指定的代码签名证书。' }
    $result = Set-AuthenticodeSignature -FilePath $File -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $TimestampServer
    if ($result.Status -ne 'Valid' -or !(Get-AuthenticodeSignature -LiteralPath $File).TimeStamperCertificate) {
        throw '签名或时间戳校验失败，已中止打包。'
    }
}

$app = [Diagnostics.FileVersionInfo]::GetVersionInfo($AppExe)
if ($app.ProductName -ne '灵犀桌面管家' -or $app.CompanyName -ne 'Ricky-HU96' -or $app.FileVersion -ne '0.7.2.0') {
    throw '主程序的产品名称、发布者或版本与安装包不一致。'
}
if ([IO.File]::Exists($OutputExe)) {
    $previous = [Diagnostics.FileVersionInfo]::GetVersionInfo($OutputExe)
    if ($previous.FileDescription -ne '灵犀桌面整理安装程序' -or $previous.CompanyName -ne 'Ricky-HU96' -or
        $previous.FileVersion -ne $app.FileVersion) {
        throw '输出路径已被其他文件或不同版本的安装包占用，请选择新的安装包路径。'
    }
}

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not [IO.File]::Exists($compiler)) {
    throw '请在装有 .NET Framework 4.8 的 64 位系统上打包。'
}
$outputFolder = [IO.Path]::GetDirectoryName($OutputExe)
[void][IO.Directory]::CreateDirectory($outputFolder)
$work = Join-Path $outputFolder ('.setup-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
$uninstaller = Join-Path $work 'Uninstall.exe'
$installer = Join-Path $work 'Setup.exe'
$previousInstaller = Join-Path $work 'Previous.exe'
$options = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/langversion:5',
    '/codepage:65001', '/warnaserror+', '/utf8output',
    "/win32icon:$Icon", "/win32manifest:$PSScriptRoot\setup.manifest",
    "/resource:$PSScriptRoot\Setup.xaml,Setup.xaml", "/resource:$Icon,Setup.ico", "/resource:$PSScriptRoot\..\LICENSE,LICENSE",
    "/reference:$framework\WPF\UIAutomationClient.dll",
    "/reference:$framework\WPF\UIAutomationTypes.dll",
    "/reference:$framework\WPF\WindowsBase.dll",
    "/reference:$framework\WPF\PresentationCore.dll",
    "/reference:$framework\WPF\PresentationFramework.dll",
    '/reference:System.Xaml.dll', '/reference:Microsoft.CSharp.dll'
)
$sources = @("$PSScriptRoot\Setup.cs", "$PSScriptRoot\SetupEngine.cs", "$PSScriptRoot\..\src\ReminderJob.cs")
try {
    Set-DeskReleaseSignature $AppExe
    & $compiler @options '/define:UNINSTALL' "/out:$uninstaller" @sources
    if ($LASTEXITCODE -ne 0) { throw '卸载程序编译失败。' }
    Set-DeskReleaseSignature $uninstaller
    & $compiler @options "/resource:$AppExe,LingxiDesk.exe" "/resource:$uninstaller,Uninstall.exe" "/out:$installer" @sources
    if ($LASTEXITCODE -ne 0) { throw '安装程序编译失败。' }
    Set-DeskReleaseSignature $installer
    if ([IO.File]::Exists($OutputExe)) {
        [IO.File]::Replace($installer, $OutputExe, $previousInstaller)
    } else {
        [IO.File]::Move($installer, $OutputExe)
    }
    Write-Output "已生成离线安装包 $OutputExe"
} finally {
    foreach ($artifact in @($installer, $uninstaller, $previousInstaller)) {
        if ([IO.File]::Exists($artifact)) { [IO.File]::Delete($artifact) }
    }
    [IO.Directory]::Delete($work, $false)
}
