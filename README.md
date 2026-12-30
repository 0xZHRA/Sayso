<p align="center"><img src="assets/logo.png" width="112" alt="Sayso logo: a voice wave that ends in a text cursor"></p>
<h1 align="center">Sayso</h1>
<p align="center"><b>You say so. It's typed.</b><br>Dictation for Windows that works in any text box, fully offline.</p>
<p align="center"><img src="assets/demo.png" width="664" alt="The Sayso island above a text box, with live words and a line that vibrates with your voice"></p>

Press **Ctrl+Space** and talk. Your words slide through a small island above the text box, over a string that vibrates with your voice. Press **Ctrl+Space** again and the text goes in.

- **Private.** Speech is recognised on your own computer. Nothing is recorded to disk or sent anywhere.
- **Leaves your clipboard alone.** It is never used, so your clipboard history stays as it was.
- **Minimal.** No account, no main window, and only two settings. English only.

## Install

You need 64-bit Windows, about 700 MB of disk space and about 1 GB of free memory while you talk. Sayso was tested on Windows 11.

1. Download this repository (**Code → Download ZIP**) and unzip it where you want to keep it.
2. Open PowerShell in that folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File setup.ps1 -StartWithWindows
```

This downloads the speech engine and model (about 500 MB), checks both files, builds `Sayso.exe` with the compiler that comes with Windows, and starts it. Leave out `-StartWithWindows` if you don't want it to start by itself.

To update, download the new version over the same folder and run `setup.ps1` again. Your microphone and startup choices are kept, and if the build fails the old version stays.

To remove Sayso, right-click its tray icon, choose **Quit**, and delete the folder and the Sayso entry in the Start menu. If you used `-StartWithWindows`, also run:

```powershell
Remove-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run Sayso
```

## Use

| Key | What it does |
|---|---|
| **Ctrl+Space** | Start talking. Press again to insert the text. |
| **Esc** | Cancel. Ctrl+Space within 5 seconds brings the words back. |
| **Ctrl+Alt+V** | Insert the last text again, for when it went to the wrong place. It is kept in memory only, until Sayso quits. |

- After 30 seconds without words, Sayso stops listening. Your words wait in the island until you press Ctrl+Space.
- The same happens if there is no text box to type in or the microphone is unplugged, so your words aren't lost.
- "Um" and "uh" are left out, and spaces and capitals are fitted to the text around the cursor. Your other words stay as you said them.
- Click the tray icon, or open Sayso from the Start menu, to choose a microphone, with a live level next to it, or to turn **Start with Windows** on or off. If the chosen microphone isn't connected, Sayso uses the Windows default.

## How well it works

Measured on a laptop with an Intel Core i7-12700H, using recorded audiobook speech. Your voice and microphone will give different results.

| | |
|---|---|
| Wrong words, 12 dictations of 28 to 125 seconds | 2.2% |
| Delay until a spoken word shows up, typical | 0.1 s |
| From the last key press to the inserted text | 0.7 to 1.1 s |

Tested in Notepad, Microsoft Word, Microsoft Edge, Brave and the Claude app.

**Good to know**

- Standard Windows text boxes get the whole text at once. Browsers and most modern apps only accept it as very fast key presses, roughly 0.1 to 0.2 seconds per 100 letters.
- Windows doesn't let Sayso type into apps that run as administrator. Sayso notices, and keeps your words in the island so you can put them somewhere else.
- Ctrl+Alt+V is also Paste Special in Word, Excel and PowerPoint, and types @ or another character on a few keyboard layouts, such as Hungarian and Czech. Sayso takes it over while it runs. If another app already has it, Sayso works without it.
- Windows needs about 0.2 seconds to open the microphone. It is on by the time the island appears, so start talking when you see it.
- The speech model sometimes leaves out a full stop or comma.
- The processor is busy while Sayso listens, and idle otherwise.

## How it's made

Plain C# for the .NET Framework that comes with Windows, with no other libraries than the speech engine.

| File | Job |
|---|---|
| [App.cs](src/App.cs) | Keys, and what happens when |
| [Session.cs](src/Session.cs) | Turns a stream of audio into text while you talk |
| [Asr.cs](src/Asr.cs) | Talks to the speech engine |
| [Mic.cs](src/Mic.cs) | Microphones |
| [Panel.cs](src/Panel.cs) | The small panel above the tray icon |
| [Settings.cs](src/Settings.cs) | Remembers the microphone and the startup choice |
| [Wave.cs](src/Wave.cs) | The island and the voice string |
| [TextBoxFinder.cs](src/TextBoxFinder.cs) | Finds the text box and the text around the cursor |
| [TextFix.cs](src/TextFix.cs) | Spaces, capitals, "um" and "uh" |
| [KeyTyper.cs](src/KeyTyper.cs) | Puts the text in |

`tests\test.ps1` checks the text clean-up. GitHub builds Sayso and runs it on every change. `pack.ps1` makes `Sayso.zip`, a ready-made download that needs no PowerShell window.

## Credits and licences

Sayso's own code is under the [MIT licence](LICENSE). The setup script downloads these separately, under their own terms (see [licences](licences)):

- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx), the speech engine (Apache 2.0), which includes [ONNX Runtime](https://github.com/microsoft/onnxruntime) (MIT)
- [Parakeet unified 0.6B](https://huggingface.co/nvidia/parakeet-unified-en-0.6b) by NVIDIA, the speech model ([NVIDIA Open Model License](https://www.nvidia.com/en-us/agreements/enterprise-software/nvidia-open-model-license/))
