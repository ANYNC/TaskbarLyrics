namespace TaskbarLyrics.App;

internal sealed class QqMusicPlayerExtensionAdapter : IPlayerExtensionAdapter
{
    internal const string DefaultFavoriteShortcut = "Ctrl+Alt+V";

    public string SourceApp => "QQMusic";
    public string SettingsSourceId => "qqmusic";
    public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp { get; } = new(_ => new QqMusicPlayerWindow());
    public PlayerExtensionCapability<IPlaybackOrderCapability>? PlaybackOrder => null;
    public PlayerExtensionCapability<IFavoriteCapability>? Favorite { get; } = new(provider => new QqMusicFavoriteReader(provider));
    public PlayerExtensionShortcut? FavoriteShortcut { get; } = new(
        "qqMusicFavoriteShortcut", DefaultFavoriteShortcut, "UI_QqMusicFavoriteRequirement",
        settings => settings.QqMusicFavoriteShortcut, (settings, value) => settings.QqMusicFavoriteShortcut = value, AddOnly: true);
}
