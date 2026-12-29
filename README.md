# ScreenFit

ScreenFit is for screens with a dead (black) strip. It reserves that strip so windows, the mouse and the taskbar stay in the part of the screen that still works.

**Website:** https://xrenes.github.io/screenfit/ · **Download:** [ScreenFit.exe](https://github.com/Xrenes/screenfit/releases/latest/download/ScreenFit.exe)

**Quick install:** press Win+R, paste this and press Enter:
```
powershell -ep bypass -c "irm https://xrenes.github.io/screenfit/install.ps1 | iex"
```

**Uninstall:** the same way, with:
```
powershell -ep bypass -c "irm https://xrenes.github.io/screenfit/uninstall.ps1 | iex"
```

## Features
- Measure the strip in centimetres, or draw a box over it.
- Works in landscape or portrait, and on the main or a second screen.
- Puts the taskbar on any side. On Windows 11 this uses the free [ExplorerPatcher](https://github.com/valinet/ExplorerPatcher), which ScreenFit can install for you.
- Keeps the mouse out of the strip, and moves windows back out if they slide in (`Ctrl+Alt+R`).
- Starts with Windows and sits near the clock.

## Platforms
| Platform | Status |
|---|---|
| Windows 11 | Ready (taskbar moves with the free ExplorerPatcher) |
| Windows 10 (1703 or newer) | Ready (nothing extra needed) |
| Linux | Planned |

## Build
Windows only, no extra tools needed: run `build.cmd`. It uses the C# compiler that comes with .NET Framework 4.

## Layout
- `src/`: the app (C#, WinForms)
- `assets/`: the icon
- `tools/`: the icon generator
- `docs/`: the website (GitHub Pages; can be installed as an app)
