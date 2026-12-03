<p align="center">
  <img src="docs/assets/screenpilot-hero.en.png" alt="ScreenPilot — your displays' input and brightness, in one click, a shortcut or a command" width="100%">
</p>

<p align="center">
  <a href="https://github.com/lfpoulain/ScreenPilot/actions/workflows/ci.yml"><img src="https://github.com/lfpoulain/ScreenPilot/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://github.com/lfpoulain/ScreenPilot/releases/latest"><img src="https://img.shields.io/github/v/release/lfpoulain/ScreenPilot?display_name=tag&amp;sort=semver&amp;label=version" alt="Latest version"></a>
  <img src="https://img.shields.io/badge/Windows-11-0078D4" alt="Windows 11">
  <img src="https://img.shields.io/badge/.NET-8-512BD4" alt=".NET 8">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-PolyForm%20Noncommercial%201.0.0-6f42c1" alt="PolyForm Noncommercial 1.0.0 license"></a>
</p>

<p align="center">
  <a href="README.md">Version française</a> · <strong>English</strong>
</p>

**Switch your display from the PC to the Mac, dim every display in the
evening: with one click in the tray, a keyboard shortcut, a turn of the mouse
wheel or a command.**

ScreenPilot is a Windows app that controls your external displays over
**DDC/CI**, the protocol displays understand on their HDMI, DisplayPort or
USB-C cable. No more fumbling for buttons under the screen or digging through
its menu: input and brightness are set from Windows.

[Installation](#installation) · [Features](#features) ·
[Shortcuts](#default-shortcuts) · [Command line](#command-line) ·
[Compatible displays](#compatible-displays) · [Privacy](#privacy) ·
[Development](#development) · [License](#license)

## Why ScreenPilot

- **One display, several machines.** PC on DisplayPort, Mac on HDMI, console
  on another port: one chip per input, named the way you like, and a shortcut
  per input if you want one.
- **Brightness at your fingertips.** `Ctrl+Alt+Up/Down`, or `Ctrl+Alt` + wheel
  anywhere: the display under the mouse follows, with a Windows-style OSD.
- **Profiles.** “Day”, “Evening”, “Mac on ProArt”: input and brightness of
  several displays in one go, picked from a `Win+P`-style picker.
- **Safe.** If the new input shows nothing, ScreenPilot switches back after a
  few seconds, like a Windows resolution change.
- **Light.** One executable, no service, no administrator rights, 0 % CPU and a
  few MB of memory when idle.

## How it works

1. **Click** the ScreenPilot icon in the tray: one card per display, with a
   brightness slider and the available inputs.
2. **Pick** an input or a profile, or drag the brightness.
3. **Go faster** with shortcuts, the wheel, or the `screenpilot` command in a
   terminal.

The interface is in French or English (Settings > General).

## Features

<p align="center">
  <img src="docs/assets/flyout-light.png" alt="Flyout, light theme" width="32%">
  <img src="docs/assets/picker-dark.png" alt="Profile picker" width="32%">
</p>

### In the tray

- **Windows 11-style flyout**: one card per display, brightness slider, input
  chips, an “all displays” slider (same value or proportional).
- **Wheel over a card**: brightness of that display.
- **Displays without DDC/CI** shown greyed out, with the reason.
- **Right-click menu**: profiles, settings, refresh, logs.

### Keyboard and wheel brightness

- `Ctrl+Alt+Up/Down` ±5, with `Shift` ±1. Held key or fast wheel: double step.
- `Ctrl+Alt` + wheel anywhere (modifier of your choice), without scrolling the
  window below. Wheel over the tray icon.
- Target: display under the cursor, display of the active window, all, or a
  fixed display.
- Floor and ceiling per display (5 % by default, never black).
- A laptop's built-in display through Windows (WMI).

### Inputs, profiles and safety

- Inputs can be renamed and hidden; non-standard codes (LG, Dell…) added by hand.
- Profiles (input + brightness per display) created from the current state.
- Profile picker (`Ctrl+Alt+P`): arrows or press again to choose, `Enter` or
  `1`-`9` to apply.
- Automatic switch-back per display, with a confirmation window and countdown.
- A display that vanishes from Windows when switching input keeps its card,
  with a button to bring it back.

### Settings

<p align="center">
  <img src="docs/assets/profiles-dark.png" alt="Settings: profiles" width="49%">
  <img src="docs/assets/shortcuts-dark.png" alt="Settings: shortcuts" width="49%">
</p>

Displays (names, inputs, floor and ceiling, switch-back, capabilities),
Brightness, Profiles, Shortcuts (typed on the keyboard; `F1` to `F24` alone
accepted for a macro pad or Stream Deck), Advanced (read and write any VCP
code), General (start with Windows, language, terminal command, updates).

## Installation

All files are on the
[Releases](https://github.com/lfpoulain/ScreenPilot/releases/latest) page.

| File | For |
|---|---|
| `ScreenPilot-win-Setup.exe` | **Recommended.** Installs ScreenPilot for your account (no administrator rights) and starts it. Automatic updates. |
| `ScreenPilot-win-Portable.zip` | No installation: unzip and run `screenpilot.exe`. Also updates itself. |

You need **Windows 11** 64-bit (Windows 10 is untested) and displays with
**DDC/CI enabled** in their menu (often the default).

> [!NOTE]
> The files are not signed with an Authenticode certificate. Windows
> SmartScreen may show “Windows protected your PC”: click **More info**, then
> **Run anyway**.

To start ScreenPilot when you sign in: Settings > General > **Start with
Windows**.

### Updates

ScreenPilot checks for new versions one minute after starting, then every
6 hours, downloads them in the background (delta packages) and installs them
when you quit. An OSD tells you; **Restart to install** (Settings > General)
applies it right away. Only GitHub is contacted.

## Default shortcuts

| Action | Shortcut |
|---|---|
| Brightness +5 / −5 (display under the cursor) | `Ctrl+Alt+Up` / `Ctrl+Alt+Down` |
| Brightness +1 / −1 | `Ctrl+Alt+Shift+Up` / `Ctrl+Alt+Shift+Down` |
| Brightness with the wheel | `Ctrl+Alt` + wheel, or wheel over the tray icon |
| Profile picker | `Ctrl+Alt+P` |
| Switch input, apply a specific profile | set in Settings > Shortcuts |

A shortcut already taken by another application is flagged in the settings.

## Command line

Turn on **screenpilot command in terminals** (Settings > General), then open a
new terminal:

```powershell
screenpilot list                         # displays, key, input, brightness, available inputs
screenpilot input ProArt Mac             # display name, key or index; input by name, MCCS name or hex code
screenpilot input 0 0x11
screenpilot brightness ProArt 70         # or +10 / -10; no value: read
screenpilot profile "Mac on ProArt"
screenpilot vcp ProArt get 0x60          # advanced mode
screenpilot caps ProArt                  # raw capabilities string
```

`--json` works everywhere. Exit codes: `0` OK, `1` display not found, `2` no
DDC response, `3` invalid argument. When the app is running, the command is
passed to it (named pipe restricted to your session) so it goes through its
DDC queue and switch-back; otherwise the command drives the displays itself.
Command-line messages are in French.

## Compatible displays

ScreenPilot controls displays that answer over DDC/CI, on HDMI, DisplayPort or
USB-C. Tested with an ASUS ProArt PA27A and a ViewSonic VX3276-QHD.

- **No DDC/CI**: most TVs, DisplayLink adapters, many docks, MST hubs and
  KVMs. The display is shown greyed out.
- **Non-standard input codes** (LG, some Dell): add the code in Settings >
  Displays; Advanced mode helps find it.
- **Display that stops listening after leaving an input**: ScreenPilot says so
  (“cannot switch back from this PC”); use its own menu.
- **Window run as administrator in the foreground**: Windows does not pass the
  wheel (UIPI); keyboard shortcuts still work.

## Privacy

- **Nothing leaves your PC**, except the update check with GitHub. No account,
  no telemetry.
- **Settings**: `%APPDATA%\ScreenPilot\config.json`, readable and editable
  (an unreadable file is set aside, never overwritten).
- **Logs and cache**: `%LOCALAPPDATA%\ScreenPilot\`; they describe DDC commands
  (display, code, value, duration), nothing else.

## Development

You need the .NET 8 SDK. The `screenpilot.com` console launcher is compiled
with NativeAOT and also needs the Visual Studio C++ tools (Build Tools).

```powershell
git clone https://github.com/lfpoulain/ScreenPilot.git
cd ScreenPilot
dotnet test
dotnet run --project src/ScreenPilot.App                     # the tray app
dotnet run --project src/ScreenPilot.App -- --fake-monitors  # no hardware, three simulated displays
dotnet run --project src/ScreenPilot.App -- list --fake-monitors
```

A release is built with `./build/release.ps1 -Version 1.2.0` (local packages in
`artifacts/releases`). Pushing a `vX.Y.Z` tag runs the **Release** workflow,
which publishes the installer, the portable version and the update packages on
GitHub.

```text
ScreenPilot/
├── src/
│   ├── ScreenPilot.Core/     # DDC/CI (dxva2, WMI), per-display queue, registry, config, profiles, translation
│   ├── ScreenPilot.App/      # WPF: tray, flyout, OSD, settings, shortcuts, wheel, CLI, pipe
│   └── ScreenPilot.Shim/     # screenpilot.com: native console launcher
├── tests/                    # xUnit, simulated DDC backend, real capabilities as fixtures
├── build/release.ps1         # publish + Velopack
├── docs/                     # test guide, images
└── .github/workflows/        # CI, Release
```

## Documentation

| Document | Content (in French) |
|---|---|
| [Test guide](docs/TESTING.md) | manual checks before a release |
| [Decisions](DECISIONS.md) | technical choices and their reasons |
| [Changelog](CHANGELOG.md) | what's new in each version |
| [Contributing](CONTRIBUTING.md) | environment, tests, style, pull requests |
| [Security](SECURITY.md) | private vulnerability reporting |
| [Third-party components](THIRD_PARTY_NOTICES.md) | bundled libraries and their licenses |

## License

ScreenPilot is distributed under the
**[PolyForm Noncommercial 1.0.0](LICENSE)** license. In short (the license
text prevails): **allowed** for any noncommercial use, personal or within a
nonprofit, educational or public organization, including studying, modifying
and redistributing the code with the license terms and the `Required Notice:`
line; **not allowed** without a separate agreement: any commercial use,
sublicensing or license transfer.

The software is provided as is, without warranty. ASUS, ProArt, ViewSonic, LG
and Dell are trademarks of their respective owners; ScreenPilot is not
affiliated with any of them.
