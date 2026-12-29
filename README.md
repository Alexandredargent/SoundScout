[![SoundScout — What made that sound? Full Windows app preview with simulated audio sessions](docs/share.png)](https://alexandredargent.github.io/SoundScout/)

# SoundScout

Find the Windows app that just made a sound. See playback levels across your headphones, speakers and other outputs, then mute the specific session you choose.

**[Download SoundScout.exe](https://github.com/Alexandredargent/SoundScout/releases/latest/download/SoundScout.exe)** · [Website and quick guide](https://alexandredargent.github.io/SoundScout/) · [Release notes and checksums](https://github.com/Alexandredargent/SoundScout/releases/latest)

Run `SoundScout.exe` on 64-bit Windows 10 or 11 with .NET Framework 4.8 or later. The application is portable and unsigned. Windows may show a warning. The icon is built into the executable.

*The preview uses fictional apps and simulated readings. The live window shows your own Windows playback sessions.*

## Find a sound

1. Open SoundScout and leave it running. When you hear something, select **Recent** to see sessions heard in the last minute.
2. Hover over the graph to identify the loudest unmuted session at that point. The graph covers all outputs. The output picker filters the list below it.
3. Use **Mute** on a row to silence that session. Windows may remember the mute after SoundScout closes. The **Muted** tab lets you find it again.
4. Click an app name to copy its executable path when available. The **…** menu also offers the process ID, output name and an output filter.

An app can have multiple sessions. Some protected or exclusive streams may have limited metadata or may be missing. Very short sounds can fall between readings. The graph shows sampled digital peaks in dBFS, independent of the physical loudness of a speaker.

## Keyboard shortcuts

| Keys | Action |
| --- | --- |
| Ctrl + 1 / 2 / 3 / 4 | All, Playing, Recent or Muted |
| Ctrl + F | Search all sessions on the selected output by app, process ID or device |
| Esc | Close search |
| Ctrl + M | Toggle compact view |
| Ctrl + T | Keep the window on top or release it |
| F5 | Refresh playback devices |

![Compact SoundScout window with example readings](docs/compact.png)

## Privacy

SoundScout reads Windows playback session metadata and peak meters locally. It never requests microphone input, saves audio, or uploads session data. The graph keeps up to a minute of peak levels and app names in memory. Closing the window clears the history. Clipboard actions are manual.

## Build and test

On 64-bit Windows, open PowerShell in this folder and run

```powershell
.\build.ps1
.\build.ps1 -Test
```

The build uses the installed .NET Framework C# compiler and WPF. The executable is written to `bin\SoundScout.exe`. The test suite checks the history, session states, icon sizes, filters and window layouts. It uses a simulated mute control and reads real playback levels without changing them. Test screenshots in `bin` use synthetic data only.

Start with `SoundScout.exe --compact` for the small window. The optional `--check` flag runs a short local diagnostic that prints process names, IDs and levels to standard output. Review it before sharing.

### Icon artwork

The original SVG, PNG and 11-size Windows ICO are in [assets](assets). Regenerating the icon is optional and requires Node.js and the `sharp` package.

```powershell
npm install --no-save --package-lock=false sharp
node tools/icon.cjs
```
