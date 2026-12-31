<p align="center">
  <img src="docs/images/promo/taskbarlyrics-dual-mode-showcase.png" alt="TaskbarLyrics — 播放控制与任务栏歌词效果展示" width="100%">
</p>

<h1 align="center">TaskbarLyrics</h1>

<p align="center">
  将同步歌词自然融入 Windows 任务栏，让音乐与工作安静相伴。
</p>

<p align="center">
  <a href="https://github.com/ANYNC/TaskbarLyrics/releases/latest"><img src="https://img.shields.io/github/v/release/ANYNC/TaskbarLyrics?style=flat&amp;label=release&amp;labelColor=202124&amp;color=58a6ff" alt="最新版本"></a>
  <a href="https://github.com/ANYNC/TaskbarLyrics/releases"><img src="https://img.shields.io/github/downloads/ANYNC/TaskbarLyrics/total?style=flat&amp;label=downloads&amp;labelColor=202124&amp;color=3fb950" alt="总下载量"></a>
  <a href="https://github.com/ANYNC/TaskbarLyrics"><img src="https://img.shields.io/badge/language-C%23-a371f7?style=flat&amp;labelColor=202124" alt="language: C#"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/ANYNC/TaskbarLyrics?style=flat&amp;labelColor=202124&amp;color=d29922" alt="MIT 许可证"></a>
</p>

<p align="center">
  <strong>简体中文</strong> · <a href="README.en.md">English</a>
</p>

<p align="center">
  <a href="#效果演示">效果演示</a> ·
  <a href="#核心特性">核心特性</a> ·
  <a href="#下载与上手">下载与上手</a> ·
  <a href="#播放器支持">播放器支持</a> ·
  <a href="#常见问题">常见问题</a> ·
  <a href="#支持项目">赞赏鸣谢</a>
</p>

---

## 效果演示

<p align="center">
  <img src="docs/images/preview/Taskbar embedded.gif" alt="任务栏嵌入模式：同步歌词、翻译与实时频谱" width="49%">
  <img src="docs/images/preview/Floating window.gif" alt="独立悬浮窗模式：自由拖拽与外观定制" width="49%">
</p>

<p align="center">
  <sub>左：任务栏嵌入模式 · 右：独立悬浮窗模式（内置 Source Han Sans SC 字体，开箱即用）</sub>
</p>

## 核心特性

- 🎵 **双显示模式**：支持原生**任务栏嵌入**与**独立悬浮窗**两种形态，多显示器环境下可自由指定显示屏幕与位置。
- ✨ **歌词翻译与实时频谱**：内置双语翻译排版、顺滑滚动动效，以及随音频实时律动的轻量频谱（可按需设在纯音乐或无歌词时显示）。
- 🔍 **在线多源 + 本地歌词**：自动检索并评分匹配在线歌词，支持手动挑选「本次使用」或「使用并记住」；同时支持本地 `.lrc` / `.qrc` / `.krc` 及音频内嵌 LRC 歌词。
- 🎛️ **精细时间轴校准**：支持按播放器全局偏移与单曲独立偏移，轻松修正不同音源的歌词提前或延后。
- 🎶 **[播放队列](docs/播放队列.md)**：从任务栏或悬浮窗扩展侧栏查看和搜索网易云音乐、QQ 音乐的当前队列，定位正在播放的歌曲。
- 🎨 **即改即看的外观与引导**：内置思源黑体无需另装字体；首次启动提供兼容性指标引导，颜色、字号、封面、对齐与播放源优先级均可即时生效。
- 📦 **开箱即用与平滑更新**：独立安装包与便携 ZIP 均内置 .NET 10 运行时，支持应用内检查并完成更新。

## 下载与上手

**[立即下载最新版本 →](https://github.com/ANYNC/TaskbarLyrics/releases/latest)** · [查看全部历史版本](https://github.com/ANYNC/TaskbarLyrics/releases)

1. **安装或解压**：下载 `TaskbarLyrics-<版本>-Setup.exe` 按向导安装（默认优先 `D:\Program Files\TaskbarLyrics`，无 D 盘时使用 `%LOCALAPPDATA%\Programs\TaskbarLyrics`），或下载 ZIP 完整解压到任意目录。
2. **启动运行**：从开始菜单打开，或双击目录中的 `TaskbarLyrics.exe`（程序将常驻系统托盘）。
3. **开始播放**：打开支持的音乐播放器播放歌曲，歌词会自动同步呈现；首次打开可跟着「开始使用」引导快速确认播放器兼容状态。

> [!TIP]
> 使用便携 ZIP 时请保留目录内的 `Assets`、`Web` 等完整文件，不要单独复制或运行 `.exe`。

### 常用个性化入口

- **外观与位置**：`设置 → 显示与外观` 中调整字体、颜色、封面、悬浮/嵌入布局与多显示器位置。
- **播放源优先级**：`设置 → 播放源` 中启用常用播放器，并支持拖动调整识别顺序（也可一键重看「开始使用」引导）。
- **歌词校准**：多首歌整体偏差调「播放器偏移」，单首歌不同步在 `设置 → 单曲偏移` 微调。

### 系统要求

- Windows x64（运行时支持范围见 [.NET 10 Windows 支持说明](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows)）
- 安装包与 ZIP 均已自带 .NET 10 运行时，无需单独安装
- 需要 Microsoft Edge WebView2 Runtime（Windows 11 默认自带；如设置页或歌词窗口空白，请补充安装该运行时）

## 播放器支持

> [!IMPORTANT]
> 网易云音乐与 foobar2000 默认不提供完整播放进度，需要安装对应开源插件后才能正常滚动歌词（应用内每个播放器的设置项也附有配置步骤）。

| 播放器 | 支持状态 | 说明 |
| --- | --- | --- |
| QQ 音乐 | ✅ 开箱即用 | 原生支持歌曲识别与时间轴同步 |
| Spotify | ✅ 开箱即用 | 原生支持歌曲识别与时间轴同步 |
| Apple Music | ✅ 开箱即用 | 已内置在播放源列表中，启用即可 |
| 汽水音乐 | ✅ 开箱即用 | 已内置在播放源列表中，启用即可 |
| 网易云音乐 | 🔌 需配插件 | 需配置 [inflink-rs](https://github.com/apoint123/inflink-rs) 补全识别与时间轴同步 |
| foobar2000 | 🔌 需配插件 | 需安装 [ungive/foo_mediacontrol](https://github.com/ungive/foo_mediacontrol) 补全时间轴信息 |
| 酷狗音乐 | ⚠️ 有限支持 | 需开启酷狗「系统播放控件」；缺少进度时可估算；支持扩展面板显示与快捷键收藏 |
| 其他播放器 | ⚠️ 视情况而定 | 只要向 Windows SMTC 提供有效的歌曲信息与进度即可 |

> 歌词与翻译的可用性取决于具体曲目与歌词源。

<details>
<summary><strong>酷狗音乐扩展面板与收藏快捷键说明</strong></summary>

酷狗扩展面板可打开主窗口，通过本地文件显示当前歌曲的收藏状态，并用全局快捷键添加喜欢。在酷狗播放源的齿轮设置中，将收藏快捷键设为与酷狗全局收藏快捷键一致即可；取消喜欢请在酷狗音乐客户端内确认。

</details>

## 常见问题

- **歌词没有显示？** 检查托盘菜单的「显示歌词」开关，并在 `设置 → 播放源` 确认当前播放器已启用；如果只显示不滚动，请对照上方「播放器支持」核对插件配置。
- **匹配到了错误的歌词？** 在 `设置 → 歌词匹配` 查找候选，选择「本次使用」立即替换，或「使用并记住」永久保存映射。
- **歌词提前或延后？** 多首歌普遍偏移请调播放器偏移，仅单首歌偏差请调单曲偏移。

更多排查步骤请查阅 **[常见问题与故障排查](docs/常见问题与故障排查.md)**。

<details>
<summary><strong>本地歌词、实时频谱、数据目录与网络说明</strong></summary>

- **本地歌词**：在 `设置 → 播放源` 开启「优先使用本地歌词」并添加目录，支持 `.lrc`、`.qrc`、`.krc` 及含 LRC 标签的内嵌歌词（建议歌词与音频文件名一致，排查见[本地歌词说明](docs/常见问题与故障排查.md#4-本地歌词没有被识别)）。
- **实时频谱**：可在 `设置 → 歌词` 或托盘菜单切换为关闭、仅纯音乐、纯音乐或无歌词、始终显示；无反应时请检查当前默认音频输出设备。
- **数据与日志**：配置、歌词缓存、歌曲映射与单曲偏移保存在 `%APPDATA%\TaskbarLyrics`，日志在程序目录 `Logs` 下。清理缓存会一并清空「使用并记住」记录，但保留应用设置与单曲偏移。卸载方式见[如何彻底卸载](docs/常见问题与故障排查.md#7-如何彻底卸载)。
- **网络访问**：在线匹配会向歌词服务发送曲名、歌手、专辑或时长；自动检查更新会访问 GitHub Releases。

</details>

<details>
<summary><strong>开发、从源码运行与打包发布（面向开发者）</strong></summary>

### 从源码启动

准备 Git、.NET 10 SDK 和 Windows 11 SDK `10.0.22621`（Windows x64 环境）：

```powershell
git clone https://github.com/ANYNC/TaskbarLyrics.git
cd TaskbarLyrics
dotnet restore
dotnet run --project TaskbarLyrics.App
```

也可直接构建解决方案：

```powershell
dotnet build TaskbarLyrics.sln
```

### 发布打包

生成独立发布包需要 Visual Studio 2022+（或对应 Build Tools）中的「使用 C++ 的桌面开发」工作负载，用于构建 Native AOT 更新器：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish-release.ps1
```

安装 [Inno Setup 7](https://jrsoftware.org/inno-setup/downloads) 后，追加 `-Installer` 可同时产出便携 ZIP 与安装程序（支持通过 `-InnoSetupCompiler <ISCC.exe 路径>` 指定编译器）：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish-release.ps1 -Installer
```

安装版同样通过 ZIP 包完成应用内更新，安装时可按提示关闭运行中的实例；卸载前建议先从托盘退出（卸载默认保留用户设置、偏移与缓存）。

</details>

## 致谢

- [BetterLyrics](https://github.com/jayfunc/BetterLyrics)：歌词检索与匹配思路参考
- [Lyricify Lyrics Helper](https://github.com/WXRIW/Lyricify-Lyrics-Helper)：在线歌词搜索、解密与解析能力

## 支持项目

喜欢 TaskbarLyrics，欢迎 [Star 项目](https://github.com/ANYNC/TaskbarLyrics)、[提交问题或建议](https://github.com/ANYNC/TaskbarLyrics/issues)，或扫码赞赏支持持续开发。

<a href="https://anync.github.io/TaskbarLyrics/sponsors/">
  <img src="site/sponsors/banner.svg" alt="查看 TaskbarLyrics 赞赏鸣谢与微信支付宝收款码" width="100%">
</a>

## 许可证

本项目基于 [MIT License](LICENSE) 开源。
