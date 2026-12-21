# DC Clipper

**Clip the last few seconds of your Discord calls and turn them into soundboard sounds.**

DC Clipper sits in your tray and keeps the last 10–120 seconds of Discord's audio in memory. When someone says something worth keeping, press the hotkey and it's saved. Then trim it down and export an MP3 that's ready for the Discord soundboard.

It records audio only, so it stays light enough to run next to your game and your video clipper.

![DC Clipper](docs/screenshot.png)

## Features

- **Records only Discord**, not your game or music. You can switch to **Everything** (all PC audio) or **any other app** with one click.
- **Rolling buffer**: keeps the last 10–120 s. Nothing is written to disk until you clip.
- **Global hotkey** (Ctrl+Alt+C by default) works even while you're in a game. Click the hotkey under the Clip button to change it.
- **Include your mic** (optional): your mic is saved as its own track, so each clip can have your voice turned up, down or off.
- **Waveform editor**: drag to select, drag the edges to trim, scroll to zoom, click to play from a spot.
- **Made for the soundboard**: it shows whether your selection fits Discord's limits (5.2 s, 512 KB), with **Cap to 5 s** and **Trim silence** buttons.
- **Speed up to fit**: just over the limit, like 5.3 s? **Fit to 5 s** speeds the whole selection up just enough (6% there) instead of cutting the end off. **Keep pitch** keeps voices sounding normal; turn it off for chipmunk mode. There's also a Speed slider from 50% to 200%.
- **Export MP3 or WAV**, with auto volume, fades and a mono option.
- **Organized clip list**: clips are split into **To do** and **Completed**, with a divider for each day. Exporting a sound moves its clip to Completed. You can also click **Mark done**, and click a section title to fold it away.
- **Tiny**: one ~200 KB exe with no installer and no extra runtime to download.

## Download

1. Grab `DCClipper.exe` from the [Releases](../../releases) page.
2. Run it. There's no installer. You can put the exe anywhere.

Windows may show **"Windows protected your PC"** because the exe isn't code-signed. Click **More info → Run anyway**. The full source is here if you'd rather build it yourself (see below).

## How to use

1. Leave DC Clipper running. Closing the window keeps it recording in the tray.
2. When something funny happens, press **Ctrl+Alt+C** (or click **Clip last 30 s**).
3. Open the clip, select the part you want and press **Space** to listen.
4. Click **Export MP3**, then upload the file in Discord: *Server Settings → Soundboard → Upload Sound*.

Keyboard shortcuts in the editor: **Space** play/stop, **Ctrl+A** select all, **Ctrl+E** export, **F2** rename, **Ctrl+D** mark done / not done, **Delete** delete clip, **Esc** stop.

## Privacy

- DC Clipper **never connects to the internet**.
- Audio stays in memory and is overwritten as time passes. It's only saved when you clip.
- Clips are saved to `Documents\DC Clipper\Clips`, and exported sounds to `Documents\DC Clipper\Soundboard Sounds`. Settings are in `%AppData%\DC Clipper`. Which clips are completed is kept in a small hidden `.dcclipper` file in the Clips folder.
- **About the mic option:** it records your microphone directly, so it hears you even when you're muted in Discord. It's off by default. While it's on, Windows shows its "microphone in use" icon.
- Be considerate: let your friends know you clip, and follow your local laws on recording conversations.

## Performance

Measured on a gaming PC while recording a Discord call:

| | CPU | RAM |
|---|---|---|
| In the tray | ~0.2% of one core | ~40 MB |
| Window open | ~0.2% of one core | ~45 MB |
| With mic on | ~0.4% of one core | ~45 MB |

There's no video and no GPU use, and nothing touches your disk until you clip.

## Requirements

- Windows 10 version 2004 (May 2020) or newer, or Windows 11. Per-app audio capture needs this version.
- .NET Framework 4.8, which is already built into Windows 10 and 11.

## Building from source

You need the C# compiler that comes with Visual Studio or the free [Build Tools for Visual Studio](https://visualstudio.microsoft.com/downloads/#build-tools-for-visual-studio-2022) (C# workload). Then run:

```powershell
.\build.ps1
```

That produces `DCClipper.exe` in the repo folder. No NuGet packages or other dependencies are used.

How it works, briefly:

- **Capture:** WASAPI process loopback (`ActivateAudioInterfaceAsync` with `VAD\Process_Loopback`) records just Discord's process tree. The mic uses a regular WASAPI capture client.
- **MP3 encoding:** Windows' built-in Media Foundation encoder.
- **UI:** plain WinForms with custom-drawn controls.

| File | What's in it |
|---|---|
| `src/Capture.cs` | Rolling buffer, app and mic capture |
| `src/Audio.cs` | WAV reading/writing, effects, playback |
| `src/Mp3Encoder.cs` | MP3 export |
| `src/MainForm.cs` | Main window |
| `src/WaveformView.cs` | Waveform editor |
| `src/Hotkeys.cs` | Hotkey picker |
| `src/Native.cs` | Windows API declarations |
| `tests/SelfTest.cs` | Console self-test for the capture engine |

## Not affiliated with Discord

DC Clipper is an independent project. It is not made by, endorsed by or affiliated with Discord Inc. "Discord" is a trademark of Discord Inc.

## License

[MIT](LICENSE)
