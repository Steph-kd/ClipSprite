<div align="center">

<img src="docs/images/logo.png" width="96" alt="ClipSprite Logo" />

# ClipSprite

**A lightweight, local-only Windows tool for visual copy feedback: instantly visualize every copy with halos and animations, alongside local clipboard management**

<p>
  <img alt="Platform" src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-4FA9EB?style=flat-square" />
  <img alt="Framework" src="https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square" />
  <img alt="Release" src="https://img.shields.io/badge/Release-1.0.1-19B394?style=flat-square" />
  <img alt="License" src="https://img.shields.io/badge/License-MIT-64748B?style=flat-square" />
</p>

<p>
  <a href="README.md">简体中文</a> · <b>English</b>
</p>

</div>

---

## Overview

ClipSprite draws its visual feedback inspiration from Kevin Gosse's open-source project [ClipPing](https://github.com/kevingosse/ClipPing). Built for everyday Windows workflows, it extends that idea with local clipboard history management, live-preview halo and sprite animations, dual-mode themes, and self-contained portable storage.

## Preview

### Live Copy Feedback

When content is copied inside a browser or any desktop app, a soft halo highlights the target area while the animated sprite pops up next to the selection:

<p align="center">
  <img src="docs/images/demo-live-feedback.png" alt="ClipSprite live copy feedback with window halo and Red Panda sprite" width="100%" />
</p>

### Settings Window

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/settings-halo.png" alt="Halo settings page" /><br />
      <sub><b>Halo Settings</b>: Live preview of scope, style, and custom palette</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/settings-sprite.png" alt="Sprite settings page" /><br />
      <sub><b>Sprite Settings</b>: Built-in emojis, illustrated sprites, and custom uploads</sub>
    </td>
  </tr>
</table>

### Themes

<p align="center">
  <img src="docs/images/themes-overview.png" alt="ClipSprite themes overview" width="100%" />
</p>

### Built-in Illustrated Sprites

<p align="center">
  <img src="docs/images/sprites-showcase.png" alt="Built-in sprites: Red Panda and Cheering Puppy" width="100%" />
</p>

> **Artwork Credits**:
> - **Red Panda (`小熊猫`)**: Artwork by Xiaohongshu creator **「小布的画本」** (*可爱小熊猫头像*), included for non-commercial open-source display only. Please open an Issue if there are any copyright concerns.
> - **Cheering Puppy (`欢呼小狗`)**: Original creator currently unknown. If you know the source or are the author, please open an Issue so proper credit or removal can be handled promptly.

## Features

- **Halo & Sprite Feedback**: Highlight the selected text or the active window with Soft, Inner, or Solid halos (customizable color, intensity, spread, thickness, and built-in screen eyedropper). Pair it with an animated sprite anchored to either the selection or the cursor, with adjustable direction, size (`2–336 px`), gap, opacity, motion preset, and duration.
- **Built-in & Custom Sprites**: Ships with 14 system emojis and 2 illustrated sprites (**Red Panda** and **Cheering Puppy**). Supports uploading custom PNG, GIF, and WebP images with hover-to-delete management.
- **Local Clipboard History**: Stores text, images, and file lists in a local SQLite database. Open the popup from the system tray or via a customizable global hotkey (default: `Win+Alt+V`) with search, pinned preview, and quick re-copy.
- **4 Themes × Light / Dark**: Each visual style supports independent light/dark modes and customizable accent colors.

  | Theme | Style |
  | :--- | :--- |
  | Mica Sky (`晴空云母`) | Clean, airy frosted-glass look |
  | Mecha Gauge (`机能仪表`) | Crisp corners with industrial orange accents |
  | Playful Pop (`灵动波普`) | Rounded shapes with vibrant contrast colors |
  | Cyber Terminal (`赛博终端`) | Sharp edges in electric cyan and neon magenta |

- **Privacy Protection Toggle**: Configurable under **Capture & Privacy** (enabled by default). When enabled, clipboard entries carrying system privacy markers (from password managers, banking apps, etc.) are skipped for both history storage and visual feedback without affecting normal copy and paste.
- **Portable Single-Folder Setup**: Choose a folder on first launch; `ClipSprite.exe`, `portable.json`, and `data/` all live inside that directory. To uninstall, exit the app and delete the folder (no registry entries are written, so it does not appear in Windows *Installed apps*).
- **Resizable Window & Recovery**: The settings window resizes freely (down to `320×200`) with responsive layouts on every page. Includes an optional auto-restart watchdog for UI stalls.

## Getting Started

1. Download `ClipSprite-1.0.1-win-x64.exe` from [Releases](../../releases).
2. Run the executable, choose an installation folder, and optionally create a desktop shortcut or launch immediately.
3. Once running, ClipSprite stays in the system tray:
   - **Left-click the tray icon** or press `Win+Alt+V` to open clipboard history.
   - **Right-click the tray icon** to open Settings or exit.

**Requirements**: Windows 10 / 11 (x64). Published as a self-contained single file; no separate .NET runtime installation is required.

## Optional Tooling: `picture/` Sprite Helper

The [`picture/`](picture/README.md) directory includes Python scripts powered by [VTracer](https://github.com/visioncortex/vtracer) for image vectorization, along with an [`AGENTS.md`](picture/AGENTS.md) guide for AI agents to prepare SVG or transparent PNG sprites ready for import into ClipSprite.

## Building from Source

Requirements: Windows 10 / 11 x64 and [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (see `global.json` for the pinned version).

```powershell
dotnet restore ClipSprite.sln -r win-x64
dotnet build ClipSprite.sln -c Release
dotnet test ClipSprite.sln -c Release
```

Publish a single-file executable:

```powershell
dotnet publish src\ClipSprite.App\ClipSprite.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:Version=1.0.1 `
  -p:PublishSingleFile=true `
  -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o dist\ClipSprite-1.0.1-single-exe
```

## Project Structure

```text
ClipSprite/
├── assets/brand/                    # App icon and wordmark source assets
├── docs/images/                     # README preview images
├── picture/                         # Optional sprite vectorization tools
├── src/
│   ├── ClipSprite.App/              # WPF app, themes, tray, and feedback overlays
│   ├── ClipSprite.Capture/          # Clipboard listener and capture pipeline
│   ├── ClipSprite.Core/             # Core models, policies, and watchdog logic
│   ├── ClipSprite.Platform.Windows/ # Win32 / UIA selection and clipboard interop
│   ├── ClipSprite.Shell/            # Settings store, hotkeys, and coordination
│   ├── ClipSprite.Sprites/          # Sprite catalog, embedded assets, rendering
│   ├── ClipSprite.Storage/          # Local SQLite history storage
│   └── ClipSprite.Supervisor/       # Supervisor host project
└── tests/                           # Unit tests
```

## Data & Privacy

- ClipSprite runs strictly offline with no network requests, telemetry, or cloud sync.
- All configuration, clipboard history, and uploaded sprites remain inside the `data/` subfolder under the directory you chose.

## Acknowledgements

- Inspired by [kevingosse/ClipPing](https://github.com/kevingosse/ClipPing)
- Thanks to **DeepSeek**, **Claude Code**, and **Gemini** for assistance throughout design and development
- Thanks to Xiaohongshu creator **「小布的画本」** for the Red Panda illustration
- Third-party open-source notices are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

## License

The source code is licensed under the [MIT License](LICENSE). Copyright for the bundled illustration assets remains with their respective creators.
