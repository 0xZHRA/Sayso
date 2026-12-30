# Makes Sayso.zip, the ready-made download for a GitHub release. Run setup.ps1 first: it gets the engine and model.
#   powershell -ExecutionPolicy Bypass -File pack.ps1
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$zip = "$here\Sayso.zip"
$stage = "$env:TEMP\Sayso-pack-$PID"

# Only these files go in, each with its SHA-256 if it was downloaded.
$files = [ordered]@{
    'setup.ps1' = ''
    'Install.cmd' = ''
    'LICENSE' = ''
    'licences\Notice.txt' = ''
    'licences\NVIDIA-Open-Model-License.pdf' = ''
    'licences\Apache-2.0.txt' = ''
    'licences\MPL-2.0.txt' = ''
    'licences\onnxruntime-LICENSE.txt' = ''
    'licences\onnxruntime-ThirdPartyNotices.txt' = ''
    'licences\sherpa-onnx-libraries.txt' = ''
    'onnxruntime.dll' = '7F66F939A881BAF4F46A2216496798EDF4A1429878B646D12674AA62F27D8A25'
    'onnxruntime_providers_shared.dll' = '551D0E1FE4C227D8542314BA718D52F4379E0C7BFE729A37C59833A884E27B4D'
    'sherpa-onnx-c-api.dll' = '7040C4DF0B2EF8ACEED05E63E5ED97FC23377122B84A6B86798695F879DAC57E'
    'model\encoder.int8.onnx' = '8BC29BBA33AF21AABBFB181A1E256BF70AF9E0865294653B6BEB2623BB711E4C'
    'model\encoder.int8.weights' = 'F1CF4CAAB697AAA20988A590F8C85F9AD9F45858F5F80A5715E1AED758198523'
    'model\decoder.int8.onnx' = 'A5E223392C90E75F8144CDB5EB95AF7625DB389E39EDEF2BD1A9C872B3298FE6'
    'model\joiner.int8.onnx' = '869F43F7D24595C55581AD3BF249A935FB8A71389FBDAA7504B9F46F93140F8A'
    'model\tokens.txt' = 'DC0B4584AB2E4DDBF888425C076C61B736E7356A015250DB7D307E6F1A8188FF'
}
$readMe = @'
Sayso: dictation for Windows

1. Unzip this whole folder to where you want to keep it.
2. Open Install.cmd.
3. Click into a text box, press Ctrl+Space and talk. Press it again to insert the text.

Windows may warn that it does not know this app, because it is not signed.
Updating: quit Sayso from its tray icon, unzip the new version over this folder, open Install.cmd.
More: https://github.com/0xZHRA/Sayso
'@

foreach ($file in $files.Keys) {
    if (-not (Test-Path "$here\$file")) { throw "$file is missing. Run setup.ps1 first." }
    if ($files[$file] -and (Get-FileHash "$here\$file" -Algorithm SHA256).Hash -ne $files[$file]) {
        throw "$file is not the expected file."
    }
}

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
New-Item -ItemType Directory -Force $stage | Out-Null
try {
    & "$here\build.ps1" -Out "$stage\Sayso.exe"
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
    $readMe | Set-Content "$stage\Read me.txt" -Encoding ascii

    $archive = [IO.Compression.ZipFile]::Open("$stage\Sayso.zip", 'Create')
    try {
        foreach ($file in @('Sayso.exe', 'Read me.txt') + $files.Keys) {
            $from = if ($files.Contains($file)) { "$here\$file" } else { "$stage\$file" }
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $from, $file.Replace('\', '/'))
        }
    }
    finally { $archive.Dispose() }
    Move-Item "$stage\Sayso.zip" $zip -Force
}
finally { Remove-Item $stage -Recurse -Force }
Write-Host "$zip, $([math]::Round((Get-Item $zip).Length / 1MB)) MB"
Write-Host "SHA-256 $((Get-FileHash $zip -Algorithm SHA256).Hash)"
