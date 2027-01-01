[CmdletBinding()]
param([switch]$Patch72, [switch]$Tests, [switch]$SkipSetup, [switch]$LiveWeather,[string]$SigningThumbprint,[string]$TimestampServer)
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'dist'
$build = Join-Path $PSScriptRoot 'build'
foreach ($dir in @($out,$build)) { [void][IO.Directory]::CreateDirectory($dir) }
$fw = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $fw 'csc.exe'
$icon = Join-Path $build 'Desk.ico'
$app = Join-Path $build 'LingxiDesk.exe'
$package = Join-Path $out 'LingxiDesk-0.7.2-x64-Setup.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 /reference:System.Drawing.dll "/out:$build\MakeIcon.exe" "$PSScriptRoot\tools\MakeIcon.cs"
if ($LASTEXITCODE) { throw '图标工具编译失败' }
& "$build\MakeIcon.exe" $icon
if ($LASTEXITCODE) { throw '图标生成失败' }
$options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/utf8output','/langversion:5','/warnaserror+',
    '/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll','/reference:System.Xaml.dll',
    '/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll','/reference:Microsoft.CSharp.dll','/reference:System.Net.Http.dll','/reference:System.Web.Extensions.dll',
    "/reference:$fw\WPF\ReachFramework.dll","/reference:$fw\WPF\System.Printing.dll","/reference:$fw\WPF\PresentationCore.dll","/reference:$fw\WPF\PresentationFramework.dll","/reference:$fw\WPF\WindowsBase.dll",
    "/win32manifest:$PSScriptRoot\app.manifest","/win32icon:$icon","/resource:$icon,Desk.ico","/resource:$PSScriptRoot\LICENSE,LICENSE")
foreach ($asset in @('rough_linen','dark_rock','Mountain')) {
    $options += "/resource:$PSScriptRoot\tools\$asset.jpg,$asset.jpg"
}
$options += '/reference:System.Runtime.dll'
foreach ($lib in @('Foundation','Media','Globalization','Graphics','Storage')) {
    $options += "/reference:$env:SystemRoot\System32\WinMetadata\Windows.$lib.winmd"
}
$sources = @(Get-ChildItem -LiteralPath "$PSScriptRoot\src" -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
& $compiler @options /target:winexe "/out:$app" @sources
if ($LASTEXITCODE) { throw '桌面程序编译失败' }
if ($Tests -or $LiveWeather -or $Patch72) {
    $cases = @('LayoutTest','PhaseTwo','PhaseThree','WeatherServiceTest','BasicWidgetsTest','GlassTest','OcrTest','ConversationTest','ClientTest','PhaseFour','ParcelTest','PhaseFive','Patch51','PhaseSix','AgendaTest','Patch62','Patch63','Patch64','Patch65','Patch66','Patch68','Patch70','Patch71','Patch72','Acceptance72') | ForEach-Object { "$PSScriptRoot\tests\$_.cs" }
    & $compiler @options /target:exe /main:LingxiDesk.LayoutTest "/out:$build\LayoutTest.exe" @sources @cases
    if ($LASTEXITCODE) { throw '布局测试编译失败' }
    if ($Patch72) { & "$build\LayoutTest.exe" $build --patch72; if ($LASTEXITCODE) {throw '桌面新功能验证失败'}; return }
    $mode = if ($LiveWeather) { '--live-weather' } else { '--offline' }
    & "$build\LayoutTest.exe" $build $mode
    if ($LASTEXITCODE) { throw '布局测试失败' }
    & $compiler @options /target:exe "/out:$build\DeskItemsTest.exe" "$PSScriptRoot\src\DeskItems.cs" "$PSScriptRoot\tests\DeskItemsTest.cs"
    if ($LASTEXITCODE) { throw '枚举测试编译失败' }
    & "$build\DeskItemsTest.exe"
    if ($LASTEXITCODE) { throw '枚举测试失败' }
    & $compiler @options /target:exe /define:NATIVE_DESK_TEST "/out:$build\GuardSmoke.exe" "$PSScriptRoot\src\NativeDesk.cs" "$PSScriptRoot\tests\GuardSmoke.cs"
    if ($LASTEXITCODE) { throw '守护测试编译失败' }
    & "$build\GuardSmoke.exe"
    if ($LASTEXITCODE) { throw "守护进程模拟测试失败 $LASTEXITCODE" }
}
if (!$SkipSetup) {
    & "$PSScriptRoot\setup\Build-Setup.ps1" -AppExe $app -OutputExe $package -Icon $icon -SigningThumbprint $SigningThumbprint -TimestampServer $TimestampServer
    if ($Tests -or $LiveWeather -or $Patch72) {
        & $package --self-test | Out-String
        if ($LASTEXITCODE) { throw '安装器隔离测试失败' }
        foreach ($ver in @('0.1.0','0.2.0','0.3.0','0.4.0','0.5.0','0.5.1','0.6.0','0.6.1','0.6.2','0.6.3','0.6.4','0.6.5','0.6.6','0.6.7','0.6.8','0.7.0','0.7.1')) {
            $old = Join-Path $out "LingxiDesk-$ver-x64-Setup.exe"
            if (!(Test-Path -LiteralPath $old)) { Write-Warning "缺少 $ver 原包，未做该版升级验证"; continue }
            & $package --upgrade-test $old | Out-String
            if ($LASTEXITCODE) { throw "$ver 升级验证失败" }
        }
    }
    $hash = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash
    [IO.File]::WriteAllText("$package.sha256", "$hash  $([IO.Path]::GetFileName($package))", [Text.Encoding]::ASCII)
    Write-Output $hash
}
