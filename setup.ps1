# Gets everything Sayso needs and builds it. Nothing is installed: it all stays in this folder.
# Run it again to update: the microphone and startup choices are kept.
#   powershell -ExecutionPolicy Bypass -File setup.ps1
#   powershell -ExecutionPolicy Bypass -File setup.ps1 -StartWithWindows
param([switch]$StartWithWindows)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$base = 'https://github.com/k2-fsa/sherpa-onnx/releases/download'
$engine = 'sherpa-onnx-v2.0.4-win-x64-shared-MT-Release-no-tts'
$model = 'sherpa-onnx-nemo-parakeet-unified-en-0.6b-int8-non-streaming'

# Downloads and unpacks one archive, after checking that it is exactly the expected file.
function Get-Part($name, $url, $sha256) {
    $folder = "$here\download"
    $file = "$folder\$name.tar.bz2"
    New-Item -ItemType Directory -Force $folder | Out-Null
    if (-not (Test-Path $file)) {
        Write-Host "Downloading $name ..."
        & curl.exe -L --fail --retry 5 -o "$file.part" $url
        if ($LASTEXITCODE -ne 0) { throw "Could not download $url" }
        Move-Item "$file.part" $file
    }
    if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $sha256) {
        throw "$file is not the expected file. Delete it and run setup again."
    }
    & "$env:WINDIR\System32\tar.exe" -xf $file -C $folder
    if ($LASTEXITCODE -ne 0) { throw "Could not unpack $file" }
    "$folder\$name"
}

if (-not (Test-Path "$here\sherpa-onnx-c-api.dll")) {
    $from = Get-Part $engine "$base/v2.0.4/$engine.tar.bz2" '156C0BC9D11C2E487988AF145B1884E52B407930E4FBE5F0FF16FB65C7A639A8'
    foreach ($dll in 'onnxruntime.dll', 'onnxruntime_providers_shared.dll', 'sherpa-onnx-c-api.dll') {
        Copy-Item "$from\lib\$dll" $here
    }
}
if (-not (Test-Path "$here\model\tokens.txt")) {
    $from = Get-Part $model "$base/asr-models/$model.tar.bz2" 'B27B56CAA981AB573C6768BA1FB54A00775B34634AC69D8950059F0B3F790EEB'
    New-Item -ItemType Directory -Force "$here\model" | Out-Null
    # tokens.txt last: it marks the model as complete.
    foreach ($part in 'encoder.int8.onnx', 'encoder.int8.weights', 'decoder.int8.onnx', 'joiner.int8.onnx', 'tokens.txt') {
        Move-Item "$from\$part" "$here\model" -Force
    }
}

$exe = "$here\Sayso.exe"
$old = "$here\Sayso.old.exe"
$new = "$here\new\Sayso.exe"

function Get-Running { Get-Process Sayso -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } }

function Stop-Running {
    foreach ($p in Get-Running) {
        Stop-Process $p -Force
        if (-not $p.WaitForExit(10000)) { throw 'Sayso did not stop.' }
    }
}

# Starts Sayso and watches it for a moment, in case it cannot run.
function Start-Sayso {
    $p = Start-Process $exe -WorkingDirectory $here -PassThru
    $null = $p.Handle       # without this the exit code is lost
    if ($p.WaitForExit(3000)) {
        if ($p.ExitCode -ne 0) { throw "Sayso stopped right after it started (code $($p.ExitCode))." }
        Write-Warning 'Another Sayso is already running. Quit it from its tray icon, then open Sayso from the Start menu.'
    }
}

# The ready-made download has no source: its Sayso.exe is used as it is.
if (Test-Path "$here\src") {
    # The old version keeps running until the new one is built.
    New-Item -ItemType Directory -Force "$here\new" | Out-Null
    & "$here\build.ps1" -Out $new
    if ($LASTEXITCODE -ne 0) {
        Remove-Item "$here\new" -Recurse -Force
        throw 'The build failed. Your present Sayso was not changed.'
    }
    $wasRunning = [bool](Get-Running)
    $moved = $false
    try {
        Stop-Running
        if (Test-Path $exe) { Move-Item $exe $old -Force; $moved = $true }
        Move-Item $new $exe
        Start-Sayso
    }
    catch {
        $problem = $_
        if ($moved) { Move-Item $old $exe -Force }
        if ($wasRunning -and -not (Get-Running)) { Start-Process $exe -WorkingDirectory $here }
        throw "The new version did not start, so nothing was changed. $problem"
    }
    finally { Remove-Item "$here\new" -Recurse -Force -ErrorAction SilentlyContinue }
    if ($moved) { Remove-Item $old -Force -ErrorAction SilentlyContinue }
}
elseif (-not (Get-Running)) { Start-Sayso }
if (Test-Path "$here\download") { Remove-Item "$here\download" -Recurse -Force }

# The Start menu entry is what makes Windows search find Sayso.
$link = (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('Programs'))\Sayso.lnk")
$link.TargetPath = $exe
$link.WorkingDirectory = $here
$link.Description = 'Dictation: press Ctrl+Space and talk'
$link.Save()

if ($StartWithWindows) {
    Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' Sayso "`"$exe`""
}
Write-Host 'Sayso is running. Click into a text box, press Ctrl+Space and talk.'
