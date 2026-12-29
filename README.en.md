<p align="center">
  <img src="docs/images/promo/taskbarlyrics-dual-mode-showcase.png" alt="TaskbarLyrics — Playback Controls and Taskbar Lyrics Showcase" width="100%">
</p>

<h1 align="center">TaskbarLyrics</h1>

<p align="center">
  Seamlessly blend synced lyrics into your Windows taskbar so music flows naturally alongside your work.
</p>

<p align="center">
  <a href="https://github.com/ANYNC/TaskbarLyrics/releases/latest"><img src="https://img.shields.io/github/v/release/ANYNC/TaskbarLyrics?style=flat&amp;label=release&amp;labelColor=202124&amp;color=58a6ff" alt="Latest Release"></a>
  <a href="https://github.com/ANYNC/TaskbarLyrics/releases"><img src="https://img.shields.io/github/downloads/ANYNC/TaskbarLyrics/total?style=flat&amp;label=downloads&amp;labelColor=202124&amp;color=3fb950" alt="Total Downloads"></a>
  <a href="https://github.com/ANYNC/TaskbarLyrics"><img src="https://img.shields.io/badge/language-C%23-a371f7?style=flat&amp;labelColor=202124" alt="language: C#"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/ANYNC/TaskbarLyrics?style=flat&amp;labelColor=202124&amp;color=d29922" alt="MIT License"></a>
</p>

<p align="center">
  <a href="README.md">简体中文</a> · <strong>English</strong>
</p>

<p align="center">
  <a href="#preview">Preview</a> ·
  <a href="#highlights">Highlights</a> ·
  <a href="#quick-start">Quick Start</a> ·
  <a href="#player-support">Player Support</a> ·
  <a href="#faq">FAQ</a> ·
  <a href="#support-the-project">Support</a>
</p>

---

## Preview

<p align="center">
  <img src="docs/images/preview/Taskbar embedded.gif" alt="Taskbar embedded mode with synced lyrics, translation, and live spectrum" width="49%">
  <img src="docs/images/preview/Floating window.gif" alt="Floating window mode with free placement and styling" width="49%">
</p>

<p align="center">
  <sub>Left: Taskbar Embedded Mode · Right: Floating Window Mode (bundled with Source Han Sans SC — no extra fonts needed)</sub>
</p>

## Highlights

- 🎵 **Dual Display Modes**: Choose between native **Taskbar Embedded** mode and a free-moving **Floating Window**, with multi-monitor targeting and automatic taskbar alignment.
- ✨ **Translations & Live Spectrum**: Smooth scrolling lyrics with bilingual translation layout plus an optional real-time audio spectrum (always on, instrumental-only, or when lyrics are unavailable).
- 🔍 **Online Multi-Source + Local Lyrics**: Automatic search and scored matching with one-click candidate override (*Use Once* or *Use & Remember*), plus local `.lrc` / `.qrc` / `.krc` files and embedded LRC tags.
- 🎛️ **Precision Timing Calibration**: Fine-tune lyrics sync with both per-player global offsets and per-track offsets.
- 🎨 **Instant Customization & Guided Setup**: Built-in compatibility indicators on first launch, live preview for typography, colors, cover art, alignment, and drag-to-reorder media source priority.
- 📦 **Self-Contained & In-App Updates**: Both the installer and portable ZIP bundle the .NET 10 runtime and support smooth in-app updates.

## Quick Start

**[Download Latest Release →](https://github.com/ANYNC/TaskbarLyrics/releases/latest)** · [All Releases](https://github.com/ANYNC/TaskbarLyrics/releases)

1. **Install or Extract**: Run `TaskbarLyrics-<version>-Setup.exe` (defaults to `D:\Program Files\TaskbarLyrics`, or `%LOCALAPPDATA%\Programs\TaskbarLyrics` if drive `D:` is unavailable), or extract the portable ZIP into any folder.
2. **Launch**: Open from the Start Menu or run `TaskbarLyrics.exe` (lives quietly in the system tray).
3. **Play Music**: Start playing in any supported player and synced lyrics appear automatically. On first launch, the *Get Started* guide helps verify player compatibility at a glance.

> [!TIP]
> When using the portable ZIP, keep `Assets`, `Web`, and all bundled folders next to `TaskbarLyrics.exe` — do not copy or run the `.exe` alone.

### Personalizing TaskbarLyrics

- **Appearance & Placement**: Open `Settings → Display & Appearance` to customize fonts, colors, album cover, embedded/floating layout, and target monitor.
- **Media Sources**: Enable active players and drag to reorder priority in `Settings → Sources` (you can also reopen the *Get Started* guide here).
- **Lyrics Sync**: Adjust per-player offset for consistent drift across songs, or `Settings → Track Offset` for a single track.

### System Requirements

- Windows x64 (see [.NET 10 supported Windows versions](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows))
- .NET 10 runtime is bundled in both the installer and portable ZIP
- Microsoft Edge WebView2 Runtime (pre-installed on Windows 11; install it if Settings or the lyrics view appears blank)

## Player Support

> [!IMPORTANT]
> NetEase Cloud Music and foobar2000 do not expose full timeline progress by default. Install their companion open-source plugins below for smooth scrolling (step-by-step guides are also built into each player's settings page).

| Player | Status | Notes |
| --- | --- | --- |
| QQ Music | ✅ Ready | Native metadata and timeline sync |
| Spotify | ✅ Ready | Native metadata and timeline sync |
| Apple Music | ✅ Ready | Built into the Sources list — enable to use |
| Soda Music (汽水音乐) | ✅ Ready | Built into the Sources list — enable to use |
| NetEase Cloud Music | 🔌 Plugin Required | Configure [inflink-rs](https://github.com/apoint123/inflink-rs) for track recognition and timeline sync |
| foobar2000 | 🔌 Plugin Required | Install [ungive/foo_mediacontrol](https://github.com/ungive/foo_mediacontrol) for timeline progress |
| KuGou Music | ⚠️ Limited | Enable KuGou's *System Media Controls*; estimates progress if missing; supports extended panel & favorite hotkey |
| Other Players | ⚠️ Varies | Works if the player publishes valid metadata and timeline progress to Windows SMTC |

> Availability of lyrics and translations depends on the specific track and upstream lyric sources.

<details>
<summary><strong>KuGou Extended Panel & Favorite Hotkey Notes</strong></summary>

The KuGou extended panel can open the main player window, read local state to reflect whether the current track is liked, and trigger a global hotkey to like a song. In KuGou's source settings, set the favorite shortcut to match KuGou's global favorite shortcut. Unliking a track should be confirmed inside the KuGou app.

</details>

## FAQ

- **Lyrics not showing up?** Check *Show Lyrics* in the tray menu and make sure your player is enabled under `Settings → Sources`. If lyrics appear but don't scroll, check the plugin notes in *Player Support* above.
- **Wrong lyrics matched?** Open `Settings → Lyrics Match` to pick another candidate with *Use Once* or *Use & Remember*.
- **Lyrics out of sync?** Adjust player offset if many songs share the same offset; use *Track Offset* for an individual song.

See the full troubleshooting guide in **[FAQ & Troubleshooting (Chinese)](docs/常见问题与故障排查.md)**.

<details>
<summary><strong>Local Lyrics, Live Spectrum, Data Location & Privacy</strong></summary>

- **Local Lyrics**: Enable *Prefer Local Lyrics* and add music folders under `Settings → Sources`. Supports `.lrc`, `.qrc`, `.krc`, and embedded LRC tags (matching filenames recommended; see [local lyrics troubleshooting](docs/常见问题与故障排查.md#4-本地歌词没有被识别)).
- **Live Spectrum**: Toggle between Off, Instrumental Only, Instrumental or No Lyrics, and Always On via `Settings → Lyrics` or the tray menu. Check your active audio output device if the spectrum doesn't react.
- **Data & Logs**: Settings, lyric cache, song mappings, and track offsets live in `%APPDATA%\TaskbarLyrics`; logs live in the `Logs` folder beside the app. Clearing the lyric cache resets *Use & Remember* entries while preserving settings and track offsets.
- **Network Usage**: Online matching sends track title, artist, album, or duration to lyric providers; update checks query GitHub Releases.

</details>

<details>
<summary><strong>Build from Source & Release Packaging (Developers)</strong></summary>

### Run from Source

Requires Windows x64, Git, .NET 10 SDK, and Windows 11 SDK `10.0.22621`:

```powershell
git clone https://github.com/ANYNC/TaskbarLyrics.git
cd TaskbarLyrics
dotnet restore
dotnet run --project TaskbarLyrics.App
```

Build the full solution:

```powershell
dotnet build TaskbarLyrics.sln
```

### Release Packaging

Building a standalone release requires the *Desktop development with C++* workload (Visual Studio 2022+ or Build Tools) for the Native AOT updater:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish-release.ps1
```

With [Inno Setup 7](https://jrsoftware.org/inno-setup/downloads) installed, add `-Installer` to produce both the portable ZIP and Windows installer (optionally pass `-InnoSetupCompiler <path-to-ISCC.exe>`):

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish-release.ps1 -Installer
```

Installed builds use the same ZIP archive for in-app updates. Exit from the tray before uninstalling; uninstalling preserves user settings, offsets, and cache.

</details>

## Acknowledgements

- [BetterLyrics](https://github.com/jayfunc/BetterLyrics) — Inspiration for lyric retrieval and matching strategies
- [Lyricify Lyrics Helper](https://github.com/WXRIW/Lyricify-Lyrics-Helper) — Online lyric search, decryption, and parsing support

## Support the Project

If you enjoy TaskbarLyrics, feel free to [Star the repository](https://github.com/ANYNC/TaskbarLyrics), [open an issue or suggestion](https://github.com/ANYNC/TaskbarLyrics/issues), or scan below to support ongoing development.

<a href="https://anync.github.io/TaskbarLyrics/sponsors/">
  <img src="site/sponsors/banner.svg" alt="View TaskbarLyrics Sponsor Credits and WeChat / Alipay QR Codes" width="100%">
</a>

## License

Released under the [MIT License](LICENSE).
