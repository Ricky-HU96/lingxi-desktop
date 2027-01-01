# 在 Windows PowerShell 中只对刚刚启动的隔离测试进程验证安装包退出流程。
$ErrorActionPreference='Stop'
$root=(Get-Item "$PSScriptRoot\..").FullName
$build=(Get-Item "$root\build").FullName
$setup=(Get-Item "$root\dist\LingxiDesk-0.7.2-x64-Setup.exe").FullName
$fixture=(Get-Item "$build\LayoutTest.exe").FullName
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($setup))
$request=$assembly.GetType("LingxiDesk.Setup.SetupEngine",$true).GetMethod('TryExitPanel',[Reflection.BindingFlags]'Static,NonPublic')
if (!$request) { throw '找不到正常退出入口' }
$mock=Start-Process -FilePath $fixture -ArgumentList @(('"{0}"' -f $build),'--exit-preview') -WindowStyle Hidden -PassThru
try {
    for ($i=0;$i -lt 24;$i++) {
        Start-Sleep -Milliseconds 300
        if ($mock.HasExited -or $mock.MainModule.FileName -ne $fixture) { throw '测试面板不可用' }
        if ($request.Invoke($null,@([int]$mock.Id))) {
            if (!$mock.WaitForExit(6000) -or $mock.ExitCode -ne 0) { throw '未完成退出或保存' }
            Write-Output '通过：安装器唤起独立面板的退出按钮，保存布局并正常关闭测试进程。'
            return
        }
    }
    throw '没有找到隔离测试窗口'
} finally {
    $mock.Dispose()
}
