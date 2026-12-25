[CmdletBinding()]
param([switch]$Tests, [switch]$SkipSetup)
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'dist'
$build = Join-Path $PSScriptRoot 'build'
foreach ($dir in @($out,$build)) { [void][IO.Directory]::CreateDirectory($dir) }
$fw = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $fw 'csc.exe'
$icon = Join-Path $build 'Desk.ico'
$app = Join-Path $build 'LingxiDesk.exe'
$package = Join-Path $out 'LingxiDesk-0.2.0-x64-Setup.exe'
$old = Join-Path $out 'LingxiDesk-0.1.0-x64-Setup.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 /reference:System.Drawing.dll "/out:$build\MakeIcon.exe" "$PSScriptRoot\tools\MakeIcon.cs"
if ($LASTEXITCODE) { throw '图标工具编译失败' }
& "$build\MakeIcon.exe" $icon
if ($LASTEXITCODE) { throw '图标生成失败' }
$options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/langversion:5','/warnaserror+',
    '/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll','/reference:System.Xaml.dll',
    "/reference:$fw\WPF\PresentationCore.dll","/reference:$fw\WPF\PresentationFramework.dll","/reference:$fw\WPF\WindowsBase.dll",
    "/win32manifest:$PSScriptRoot\app.manifest","/win32icon:$icon","/resource:$icon,Desk.ico")
$sources = @(Get-ChildItem -LiteralPath "$PSScriptRoot\src" -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
& $compiler @options /target:winexe "/out:$app" @sources
if ($LASTEXITCODE) { throw '桌面程序编译失败' }
if ($Tests) {
    & $compiler @options /target:exe /main:LingxiDesk.LayoutTest "/out:$build\LayoutTest.exe" @sources "$PSScriptRoot\tests\LayoutTest.cs" "$PSScriptRoot\tests\PhaseTwo.cs"
    if ($LASTEXITCODE) { throw '布局测试编译失败' }
    & "$build\LayoutTest.exe" $build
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
    & "$PSScriptRoot\setup\Build-Setup.ps1" -AppExe $app -OutputExe $package -Icon $icon
    if ($Tests) {
        & $package --self-test | Out-String
        if ($LASTEXITCODE) { throw '安装器隔离测试失败' }
        if (Test-Path -LiteralPath $old) {
            & $package --upgrade-test $old | Out-String
            if ($LASTEXITCODE) { throw '原版到第二版升级验证失败' }
        }
    }
    $hash = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash
    [IO.File]::WriteAllText("$package.sha256", "$hash  $([IO.Path]::GetFileName($package))", [Text.Encoding]::ASCII)
    Write-Output $hash
}
