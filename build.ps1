# Compila o Lume com o compilador que ja vem no Windows. Feche o Lume antes de recompilar.
param([string]$Out = $PSScriptRoot)
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /unsafe /codepage:65001 /platform:x64 `
    "/out:$Out\Lume.exe" "/lib:$fw\WPF" `
    /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll `
    /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/win32icon:$PSScriptRoot\src\Lume.ico" `
    "/resource:$PSScriptRoot\src\Theme.xaml,Theme.xaml" `
    "/resource:$PSScriptRoot\src\AMDFamily17.bin,AMDFamily17.bin" "/resource:$PSScriptRoot\src\IntelMSR.bin,IntelMSR.bin" `
    "$PSScriptRoot\src\*.cs"
$code = $LASTEXITCODE
# Coleta de lixo sem thread extra e com area de objetos novos de 1 MB (0x100000): menos memoria num programa que quase nao aloca.
'<configuration><runtime><gcConcurrent enabled="false"/><GCgen0size enabled="100000"/></runtime></configuration>' | Set-Content "$Out\Lume.exe.config" -Encoding ascii
exit $code
