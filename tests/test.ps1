# Checks the text clean-up. Exits with 1 if something is not as expected.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$exe = "$([IO.Path]::GetTempPath())TextFixTest-$PID.exe"
& $csc /nologo "/out:$exe" "$PSScriptRoot\TextFixTest.cs" "$PSScriptRoot\..\src\TextFix.cs"
if ($LASTEXITCODE -ne 0) { exit 1 }
& $exe
$code = $LASTEXITCODE
Remove-Item $exe -ErrorAction SilentlyContinue
exit $code
