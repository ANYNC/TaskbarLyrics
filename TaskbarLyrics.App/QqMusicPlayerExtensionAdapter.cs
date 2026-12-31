namespace TaskbarLyrics.App;

internal sealed class QqMusicPlayerExtensionAdapter : IPlayerExtensionAdapter
{
    internal const string DefaultFavoriteShortcut = "Ctrl+Alt+V";

    public string SourceApp => "QQMusic";
    public string SettingsSourceId => "qqmusic";
    public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp { get; } = new(_ => new QqMusicPlayerWindow());
    public PlayerExtensionCapability<IPlaybackQueueCapability> PlaybackQueue { get; }
    public PlayerExtensionCapability<IFavoriteCapability> Favorite { get; }

    internal QqMusicPlayerExtensionAdapter()
    {
        var index = new Lazy<QqMusicPlaylistIndex>(QqMusicPlaylistIndex.CreateDefault);
        PlaybackQueue = new(provider => new QqMusicPlaybackQueue(provider, index.Value));
        Favorite = new(provider => new QqMusicFavoriteReader(provider, index.Value));
    }

    public PlayerExtensionShortcut? FavoriteShortcut { get; } = new(
        "qqMusicFavoriteShortcut", DefaultFavoriteShortcut, "UI_QqMusicFavoriteRequirement",
        settings => settings.QqMusicFavoriteShortcut, (settings, value) => settings.QqMusicFavoriteShortcut = value, AddOnly: true);
}
