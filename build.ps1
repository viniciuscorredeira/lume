# Compila o Lume com o compilador que ja vem no Windows. Feche o Lume antes de recompilar.
param([string]$Out = $PSScriptRoot)
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /unsafe /codepage:65001 /platform:x64 `
    "/out:$Out\Lume.exe" "/lib:$fw\WPF" `
    /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll `
    /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/win32icon:$PSScriptRoot\src\Lume.ico" `
    "/resource:$PSScriptRoot\src\Theme.xaml,Theme.xaml" `
    "$PSScriptRoot\src\*.cs"
$code = $LASTEXITCODE
# Coleta de lixo sem thread extra: menos memoria num programa que quase nao aloca.
'<configuration><runtime><gcConcurrent enabled="false"/></runtime></configuration>' | Set-Content "$Out\Lume.exe.config" -Encoding ascii
exit $code
