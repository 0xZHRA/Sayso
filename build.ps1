# Builds Sayso.exe with the C# compiler that ships with Windows.
param([string]$Out = "$PSScriptRoot\Sayso.exe")
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /optimize+ /platform:x64 /target:winexe `
    "/win32manifest:$PSScriptRoot\src\app.manifest" "/win32icon:$PSScriptRoot\assets\sayso.ico" `
    "/resource:$PSScriptRoot\assets\sayso.ico,sayso.ico" `
    "/out:$Out" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\src\*.cs"
exit $LASTEXITCODE
