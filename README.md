<div align="center">

# Dockly

### Your Windows Desktop, Alive at the Edge.

**A razor-fast, native Windows 10 / 11 Liquid Glass Edge Dock & Folder-Synced Launcher** — built from scratch in pure C# / WPF with custom HLSL pixel shaders, spring physics, and 5 sculpted visual themes.

[![Public Beta](https://img.shields.io/badge/Release-v1.0.0--beta%20(Public%20Beta)-F59E0B?style=for-the-badge)](https://github.com/abdalla-1000/Dockly/releases)
[![Windows 11](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows11&logoColor=white)](https://www.microsoft.com/windows/windows-11)
[![.NET 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com)
[![HLSL Shaders](https://img.shields.io/badge/HLSL-Pixel%20Shaders-FF6B00?style=for-the-badge)](WaterDroplet.hlsl)
[![License: MIT](https://img.shields.io/badge/License-MIT-22C55E?style=for-the-badge)](LICENSE)

> **Public Beta (`v1.0.0-beta`):** This is an early public beta release. If you encounter any issues or have suggestions, please report them on [**GitHub Issues**](https://github.com/abdalla-1000/Dockly/issues).

<br/>

<img src="docs/screenshots/glass-dock.jpg" alt="Dockly Liquid Glass Edge Dock" width="380"/>

</div>

---

## Why Dockly?

Most Windows docks feel heavy, bloated, or stuck in 2012. **Dockly** stays completely invisible until you glide your cursor to the right edge of your screen — then stretches out like real liquid glass with **zero Electron, zero Node.js, and sub-second startup**.

- **Liquid Glass Edge Reveal** — Custom `WaterDroplet.ps` HLSL pixel shader with real-time refraction, organic cursor-following bulge, and spring-physics stretch reveal (100% visible in OBS & screen recordings).
- **5 Instant Visual Themes** — Switch live between **Glass**, **Frost**, **Stone**, **Crystal**, and **Brass** — complete with contour-following specular glint sweeps on Frost, Crystal, and Brass.
- **Folder-Synced Architecture** — Drop folders or shortcuts into `%USERPROFILE%\Dockly_Desktop` and Dockly maps every category and item automatically, reloading live on any file change. If Dockly is run from a read-only folder (such as `Program Files`), settings fall back automatically to `%LOCALAPPDATA%\Dockly`.
- **Custom Category Icons** — Assign any `.png`, `.jpg`, `.jpeg`, `.bmp`, or `.ico` icon; Dockly updates both the dock and Windows Explorer (`desktop.ini`).
- **Long-Press Drag Reordering** — Press and hold (`260ms`) any category or item directly on the dock to rearrange on the fly.
- **Explorer Right-Click Integration** — *Send to Dockly* (moves item into a category) and *Make a shortcut in Dockly* (creates a clean `.lnk` without duplicating large files).
- **Obsidian Control Center** — Sleek two-pane command hub for managing categories, icons, theme switching, fast Windows startup, and context menu integration.

---

## 5 Switchable Themes

Switch themes on the fly from the Control Center header (`Glass` · `Frost` · `Stone` · `Crystal` · `Brass`):

<div align="center">
  <img src="docs/screenshots/themes-showcase.png" alt="Dockly Sculpted Themes: Frost, Stone, Crystal, Brass" width="880"/>
</div>

| Theme | Aesthetic | Highlight Effect |
| :--- | :--- | :--- |
| **Glass** | Translucent liquid-glass droplet | Real-time HLSL refraction + cursor bulge |
| **Frost** | Sculpted glacial ice capsule | Contour-following icy specular shimmer |
| **Stone** | Carved moss & ancient root monolith | Natural textured stone frame |
| **Crystal** | Faceted amethyst crystal cluster | Traveling violet-white prism glint |
| **Brass** | Precision astrolabe & optical filigree | Warm metallic gold glint sweep |

---

## Quick Start (Zero Setup)

1. Download **`Dockly-Shareable.zip`** from the [**Releases page**](https://github.com/abdalla-1000/Dockly/releases) (`v1.0.0-beta`).
2. Extract the folder to a **permanent location** (for example, `C:\Dockly\`) before your first run so Windows startup and Explorer right-click integration paths stay valid.
3. Launch **`Dockly.exe`**.
   - **Windows SmartScreen note:** Because this public beta binary is not code-signed, Windows Defender SmartScreen may display a prompt on first launch. Click **More info → Run anyway**, or build directly from source below.
4. Move your cursor to the **middle-right edge** of your screen to reveal the dock, or double-click the tray icon to open the **Control Center**.

---

## Uninstall

To cleanly stop Dockly and remove its Windows Scheduled Task, Run registry entry, and Explorer right-click context menu keys before deleting the folder, run **`uninstall.ps1`** (included inside the extracted folder) in PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

Your synced shortcuts and folders in `%USERPROFILE%\Dockly_Desktop` are preserved on uninstall so no personal files are deleted. If you installed Dockly into a read-only location, its fallback state folder is in `%LOCALAPPDATA%\Dockly`.

---

## Build from Source

Requires Windows 10/11 (`.NET Framework 4.8` `csc.exe` is built into Windows — no Visual Studio required):

```powershell
git clone https://github.com/abdalla-1000/Dockly.git
cd Dockly
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

`build.ps1` compiles `WaterDroplet.hlsl` (`ps_2_0`) using Windows' built-in `d3dcompiler_47.dll`, builds `Dockly.exe`, syncs `icons\` and `themes\`, generates `README.txt` and `uninstall.ps1`, and packages `Dockly-Shareable.zip`.

---

## License

MIT License — free to use, customize, and share. See [LICENSE](LICENSE).
