<div align="center">

# Dockly

### Your Windows Desktop, Alive at the Edge.

**A razor-fast, native Windows 11 Liquid Glass Edge Dock & Folder-Synced Launcher** — built from scratch in pure C# / WPF with custom HLSL pixel shaders, spring physics, and 5 sculpted visual themes.

[![Windows 11](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows11&logoColor=white)](https://github.com)
[![.NET 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com)
[![HLSL Shaders](https://img.shields.io/badge/HLSL-Pixel%20Shaders-FF6B00?style=for-the-badge)](https://github.com)
[![License: MIT](https://img.shields.io/badge/License-MIT-22C55E?style=for-the-badge)](LICENSE)

<br/>

<img src="docs/screenshots/glass-dock.jpg" alt="Dockly Liquid Glass Edge Dock" width="380"/>

</div>

---

## Why Dockly?

Most Windows docks feel heavy, bloated, or stuck in 2012. **Dockly** stays completely invisible until you glide your cursor to the right edge of your screen — then stretches out like real liquid glass with **zero Electron, zero Node.js, and sub-second startup**.

- **Liquid Glass Edge Reveal** — Custom `WaterDroplet.ps` HLSL pixel shader with real-time refraction, organic cursor-following bulge, and spring-physics stretch reveal (100% visible in OBS & screen recordings).
- **5 Instant Visual Themes** — Switch live between **Glass**, **Frost**, **Stone**, **Crystal**, and **Brass** — complete with contour-following specular glint sweeps on Frost, Crystal, and Brass.
- **Folder-Synced Architecture** — Drop folders or shortcuts into `%USERPROFILE%\Dockly_Desktop` and Dockly maps every category and item automatically, reloading live on any file change.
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

1. Download **`Dockly-Shareable.zip`** from the [**Latest Release**](../../releases/latest).
2. Extract the folder anywhere and launch **`Dockly.exe`**.
3. Move your cursor to the **middle-right edge** of your screen to reveal the dock, or double-click the tray icon to open the **Control Center**.

---

## Build from Source

Requires Windows 10/11 (`.NET Framework 4.8` `csc.exe` is built into Windows — no Visual Studio required):

```powershell
git clone https://github.com/abdalla-1000/Dockly.git
cd Dockly
.\build.ps1
```

`build.ps1` compiles `WaterDroplet.hlsl` (if `fxc.exe` is present, otherwise uses the bundled `WaterDroplet.ps`), builds `Dockly.exe`, syncs `themes\`, and packages `Dockly-Shareable\`.

---

## License

MIT License — free to use, customize, and share. See [LICENSE](LICENSE).
