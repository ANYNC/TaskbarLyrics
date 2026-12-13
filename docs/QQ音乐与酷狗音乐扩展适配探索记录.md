# QQ 音乐与酷狗音乐扩展适配探索记录

记录时间为 2026 年 12 月 13 日晚至 14 日凌晨（北京时间）。实测客户端为 Windows QQ 音乐 `22.90`（安装目录 `QQMusic2290.21.37.36`）和酷狗音乐 `20.1.71.28046`。实现提交为 `d680a9b`「接入 QQ 音乐扩展并将酷狗适配切换到本地文件」。

## 当前结果

| 能力 | QQ 音乐 | 酷狗音乐 |
| --- | --- | --- |
| 打开播放器窗口 | 已接入 | 已接入。滚动标题仍需留意，旧主窗口识别曾依赖固定尾缀 |
| 播放进度 | 本机 SMTC 提供有效位置和时长 | 优先使用有效 SMTC。缺失时从本地保存位置估算，跟随拖动可能延迟 |
| 当前曲目与收藏状态 | 本地 `qmlist64.db`。用歌曲 ID 或唯一匹配的曲目信息确认 | 用 `KuGou.ini` 和 `KGMusicV3.db` 确认 `MixSongID`，再查 `playlistV3.db` |
| 添加喜欢 | 全局快捷键，读回本地歌单确认 | 全局快捷键，读回本地歌单确认 |
| 取消喜欢 | 在 QQ 音乐里操作 | 新版客户端需要确认，在酷狗里操作 |
| 播放模式 | 已验证本地配置可读。扩展面板当前声明不支持 | 扩展面板当前声明不支持 |

两个已接入的收藏读取链路均使用本地文件。已喜欢的歌曲显示只读红心，曲目或歌单归属无法确认时显示未知。

## 从内存布局到本地文件

最初的读取失败有两层原因。客户端升级后模块指纹不同，旧代码先在版本校验处返回。放开指纹校验以后，实际读取仍然失败，说明已有入口也发生了变化。下面是当时通过只读探针定位的变化，保留作诊断参考。

| 播放器 | 旧版入口 → 本机新版入口 | 实测 |
| --- | --- | --- |
| QQ 音乐 | 播放服务指针 `QQMusicCommon.dll + 0x12B814 → +0x12C82C`；收藏管理器指针 `QQMusic.dll + 0xC7D4A4 → +0xCFE418` | 播放宿主仍从服务对象的 `+0x20` 取得。当前歌曲记录和收藏树仍能用已有字段布局读取 |
| 酷狗 | `kugou.dll` 的时长链入口 `+0x24363D8 → +0x2457698` | 解引用后沿 `+0x30` 找到曲目对象，`+0x118` 为毫秒时长，`+0x128` 为 `MixSongID`。同一 `kgplayer.dll` 的进度偏移 `+0x3949F8` 仍读到 `52.604` 秒 |

AF Media Bar 的 `v1.8.0` 和当时查阅的主分支只登记到酷狗 `28014`。旧版按 DLL 文件版本匹配，`28014` 按两份 DLL 的 PE 指纹匹配。该方案可作为布局对照。另一个独立问题是酷狗主窗口标题滚动时，品牌名可能出现在标题中间，固定尾缀匹配曾挡住进程识别。当前时间轴文件路径通过 SMTC 曲目信息校验，已经脱离窗口标题筛选。 [AF Media Bar 构建表](https://github.com/af-desktop/AF-Media-Bar/blob/v1.8.0/src/AFMediaBar/Classes/Services/Media/Sources/KuGou/KuGouBuildProfile.cs)

## QQ 音乐

### 收藏读取

本机 SMTC 能提供位置和时长，但实测样本的 `Genres` 为空，无法直接从该字段获得歌曲 ID。

开始用普通 SQLite 打开 `%APPDATA%\Tencent\QQMusic\qmlist64.db` 和备份时均返回 `SQLITE_NOTADB`。单独调用安装目录下的 `Sqlite.dll` 同样读不到表。随后追踪到 `QQMusic_DataBaseMgr.dll` 内置的数据库读取路径，在副本上成功读出表结构。独立验证确认本机文件按 **1024 字节一页做 XXTEA 解码**，可以在解码后的快照上用普通 SQLite 查询。TL 已接入独立解码，运行时无需加载 QQ 音乐的 DLL 或读取其进程内存。

`Cat` 表的「我喜欢」记录通过 `Cat_textSongs` 保存本地歌曲编号。把这些编号关联到 `SongInfo.dwSigID`，就能取得 `SongInfo.nWebID`。主库和备份均通过完整性检查，380 条收藏都能关联到歌曲 ID。《Run Away With Me》的本地编号为 `1792`，歌曲 ID 为 `8822205819`，与先前内存探针一致。

TL 优先用 SMTC 提供的歌曲 ID 匹配。缺少 ID 时，用歌名、歌手以及可用的专辑和时长做唯一匹配，随后读取收藏状态。本机 `22.90` 已经过正常面板读取链路确认该曲为已收藏。文件读取验证未实际发送收藏快捷键。其他客户端版本尚未验证。

[本地索引实现](../TaskbarLyrics.App/QqMusicPlaylistIndex.cs) · [文件解码](../TaskbarLyrics.App/QqMusicPlaylistDatabase.cs)

### 播放模式

旧版只读原型通过三个内存位置识别模式，已移除，细节保留在适配指南。对 `22.90` 的静态追踪发现普通列表模式由 XML 的 `List.nPlayMode` 保存。客户端把名为 `QQMO3.dat` 的配置项放在 `%APPDATA%\Tencent\QQMusic\ConfigInfoXML1.dat` 的 `DOMAIN_GLOBAL` 里，本机没有找到独立的同名文件。

在客户端保持运行时，从顺序播放切到单曲循环，再恢复顺序播放。两次切换都触发 `ConfigInfoXML1.dat` 改写，歌单数据库没有变化。用客户端的配置读取函数及独立脚本解码两份副本，分别得到以下结果。

| 界面模式 | 配置里的 `List.nPlayMode` |
| --- | --- |
| 单曲循环 | `1` |
| 顺序播放 | `2` |

列表循环 `3` 和随机播放 `4` 来自旧版原型的实测，本次未重新验证这两项。原来的顺序播放已经恢复。读取结果证明文件可用于观察本机模式的持久化变化，尚未接入 TL。直接改写加密配置后，运行中的客户端是否重读，以及下次启动是否接受改动，均未测试。

[旧版只读原型](播放器扩展面板适配指南.md#qq-音乐只读播放模式原型)

## 酷狗音乐

### 收藏、曲目 ID 与时长

本机先前的 SMTC 暂停快照有歌名，但进度、时长均为零。Lyricard 提供了从酷狗状态文件读歌曲哈希的线索。核对本机数据库后验证了完整的离线关联。

1. 读取 `%APPDATA%\KuGou8\KuGou.ini` 的 `[PlaybackState]`，提取 `LastPlayingSongHash` 和保存的曲目标题。
2. 在 `KGMusicV3.db` 的歌曲版本记录等表中按哈希找候选。再用本地播放队列或最近播放记录中的歌名和歌手核对当前 SMTC 曲目，取得唯一的 `MixSongID` 和可确认的时长。
3. 在 `playlistV3.db` 中按当前账号的「我喜欢」歌单查询该 `MixSongID`。未确认到曲目或歌单时，收藏状态显示未知。

本机使用纯文件链路读到《红色高跟鞋》的 `MixSongID = 32204446`、时长 `206.628` 秒且已收藏，均与早先只读探针的测量一致。已在 TL 的正常读取链路复测。新版酷狗取消喜欢需要确认，因此 TL 当前仅添加喜欢。

[Lyricard 的酷狗状态文件记录](https://github.com/Liangpige/Lyricard/blob/main/docs/clock-and-position.md) · [曲目匹配](../TaskbarLyrics.App/KugouTrackCatalog.cs) · [收藏查询](../TaskbarLyrics.App/KugouFavoriteIndex.cs)

### 进度估算和继续探索的位置

TL 优先使用有效 SMTC 时间轴。当位置缺失时，`KuGou.ini` 的 `LastPlayingSongPos` 提供毫秒快照。播放时从快照向前估算，首次读取播放中的快照有 40 秒时效校验。一次对照中，文件保存的是 `50.534` 秒，而暂停时的内存实测是 `52.604` 秒。文件刷新和拖动跟随都受客户端写入时机影响。诊断页用 `KugouLocalFileTimeline` 标识该来源。 [进度读取](../TaskbarLyrics.App/KugouTimelineReader.cs) · [时间轴选择](../TaskbarLyrics.App/SmtcMusicSessionProvider.cs)

更精准的进度还没有找到可直接接入的替代来源。最后一轮只确认本机仍运行 `28046`，有 CEF 渲染进程，进程命令行未见远程调试启动参数。以下方向尚未在本机联通验证。

- **酷狗内嵌网页接口**。kugo-mcp 在允许调试的客户端上从内嵌页面读位置并做短时推算。先验证 `28046` 能否提供该页面，再对照暂停、连续播放和前后拖动的采样结果。 [kugo-mcp](https://github.com/shenruyang123456/kugo-mcp)
- **进程音频采集与音频指纹对齐**。Windows 可按进程采集音频。与同版本参考曲目对齐有机会得到真实播放位置，包括拖动后的重新定位。参考音频覆盖、校准延迟、静音和暂停表现待验证。 [Windows Application Loopback](https://github.com/microsoft/Windows-classic-samples/tree/main/Samples/ApplicationLoopback) · [SoundFingerprinting](https://github.com/AddictedCS/soundfingerprinting)

## 生命周期与验证边界

QQ 音乐和酷狗的数据库快照在读取结束后解除固定并清零，SQLite 连接随查询释放。面板会在会话或曲目变化时取消相关操作并重置显示状态，酷狗时间轴缓存也随会话重置。当前实现无需增加通用的扩展面板内存回收接口。 [数据库快照](../TaskbarLyrics.App/PlayerPlaylistSnapshot.cs) · [面板生命周期](../TaskbarLyrics.App/PlayerExtensionController.cs)

实现阶段的解决方案构建通过，零警告、零错误。QQ 音乐本地收藏验证通过 48 项相关 App 测试、334 项 Core 测试和 155 项 Web 测试。酷狗仅添加喜欢的最后一轮验证通过 44 项相关测试。配置文件和内存探针均用于诊断，临时副本已清理。播放模式和更精确进度的探索结果没有进入该提交。
