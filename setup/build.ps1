# Compila o Lume e o instalador, que leva o programa dentro. Resultado: Instalar-Lume.exe na pasta escolhida.
param([string]$Out = "$PSScriptRoot\..\dist")
$root = (Resolve-Path "$PSScriptRoot\..").Path
$fw   = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$app  = "$Out\programa"
New-Item -ItemType Directory -Force $app | Out-Null
& "$root\build.ps1" -Out $app
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /platform:x64 `
    "/out:$Out\Instalar-Lume.exe" "/lib:$fw\WPF" `
    /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll `
    "/win32icon:$root\src\Lume.ico" "/win32manifest:$PSScriptRoot\app.manifest" `
    "/resource:$root\src\Theme.xaml,Theme.xaml" `
    "/resource:$app\Lume.exe,Lume.exe" "/resource:$app\Lume.exe.config,Lume.exe.config" `
    "/resource:$root\LICENSE,LICENSE.txt" "/resource:$root\THIRD-PARTY.md,THIRD-PARTY.md" `
    "$PSScriptRoot\Installer.cs" "$root\src\Setup.cs" "$root\src\SetupWindow.cs" "$root\src\Palette.cs" "$root\src\AssemblyInfo.cs"
exit $LASTEXITCODE
