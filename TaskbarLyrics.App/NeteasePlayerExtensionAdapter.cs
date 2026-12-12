using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

internal sealed class NeteasePlayerExtensionAdapter : IPlayerExtensionAdapter
{
    public string SourceApp => "Netease";
    public string SettingsSourceId => "netease";

    public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp { get; } = new(
        _ => new OpenPlayer(),
        new("neteaseOpenPlayerEnabled", settings => settings.NeteaseOpenPlayerEnabled,
            (settings, value) => settings.NeteaseOpenPlayerEnabled = value));

    public PlayerExtensionCapability<IPlaybackOrderCapability>? PlaybackOrder { get; } = new(
        provider => new SmtcPlaybackOrderCapability(provider),
        new("neteasePlaybackOrderEnabled", settings => settings.NeteasePlaybackOrderEnabled,
            (settings, value) => settings.NeteasePlaybackOrderEnabled = value));

    public PlayerExtensionCapability<IFavoriteCapability>? Favorite { get; }

    internal NeteasePlayerExtensionAdapter()
    {
        var index = new Lazy<NeteaseFavoriteIndex>(NeteaseFavoriteIndex.CreateDefault);
        Favorite = new(provider => new FavoritePlayer(provider, index.Value),
            new("neteaseFavoriteShortcutEnabled", settings => settings.NeteaseFavoriteShortcutEnabled,
                (settings, value) => settings.NeteaseFavoriteShortcutEnabled = value));
    }

    public PlayerExtensionShortcut? FavoriteShortcut { get; } = new(
        "neteaseFavoriteShortcut", NeteasePlayerExtension.DefaultFavoriteShortcut, "UI_NeteaseFavoriteRequirement",
        settings => settings.NeteaseFavoriteShortcut, (settings, value) => settings.NeteaseFavoriteShortcut = value);

    internal static bool IsSameTrack(string? title, string? artist, IEnumerable<string>? genres, TrackInfo track)
    {
        if (!string.Equals(SmtcMusicSessionProvider.NormalizeMediaTitle(title), track.Title, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(SmtcMusicSessionProvider.NormalizeMediaArtist(artist), track.Artist, StringComparison.OrdinalIgnoreCase))
            return false;

        var actualId = SmtcMusicSessionProvider.ExtractTaggedSongId(genres, "NCM-");
        return string.IsNullOrEmpty(track.SongId) || string.IsNullOrEmpty(actualId) ||
            string.Equals(actualId, track.SongId, StringComparison.Ordinal);
    }

    private sealed class OpenPlayer : IOpenPlayerCapability
    {
        public Task<bool> OpenAsync(CancellationToken cancellationToken) =>
            Task.Run(() => NeteasePlayerExtension.TryOpenWindow(cancellationToken), cancellationToken);
    }

    private sealed class FavoritePlayer(SmtcMusicSessionProvider? provider, NeteaseFavoriteIndex index) : IFavoriteCapability
    {
        public bool TryPeek(PlayerExtensionContext context, out FavoriteStatus status)
        {
            status = FavoriteStatus.Unknown;
            return long.TryParse(context.Track?.SongId, out var id) && id > 0 && index.TryPeek(id, out status);
        }

        public Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, CancellationToken cancellationToken) =>
            long.TryParse(context.Track?.SongId, out var id) && id > 0
                ? Task.Run(() => index.Read(id), cancellationToken)
                : Task.FromResult(FavoriteStatus.Unknown);

        public async Task<bool> ToggleAsync(PlayerExtensionContext context, FavoriteStatus expected,
            MediaHotkeyBinding? shortcut, CancellationToken cancellationToken)
        {
            if (provider is null || context.Track is not { } track || shortcut is not { } binding) return false;
            var session = await provider.FindExtensionSessionAsync(context, cancellationToken);
            if (session is null) return false;
            var media = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
            if (media is null || !IsSameTrack(media.Title, media.Artist, media.Genres, track) ||
                !provider.IsCurrentExtensionSession(context, session)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            return PlayerFavoriteShortcutSender.TrySendFavoriteShortcut(binding);
        }
    }
}

internal sealed class SmtcPlaybackOrderCapability(SmtcMusicSessionProvider? provider) : IPlaybackOrderCapability
{
    public Task<bool> SetPlaybackOrderAsync(PlayerExtensionContext context, PlaybackOrder order, CancellationToken cancellationToken) =>
        provider?.SetPlaybackOrderAsync(context, order, cancellationToken) ?? Task.FromResult(false);
}
