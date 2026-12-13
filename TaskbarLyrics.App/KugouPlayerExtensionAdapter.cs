namespace TaskbarLyrics.App;

internal sealed class KugouPlayerExtensionAdapter : IPlayerExtensionAdapter
{
    internal const string DefaultFavoriteShortcut = "Ctrl+Alt+L";
    public string SourceApp => "Kugou";
    public string SettingsSourceId => "kugou";
    public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp { get; } = new(_ => new OpenPlayer());
    public PlayerExtensionCapability<IPlaybackOrderCapability>? PlaybackOrder => null;
    public PlayerExtensionCapability<IFavoriteCapability>? Favorite { get; } = new(
        provider => new FavoritePlayer(provider, KugouFavoriteIndex.CreateDefault()));

    public PlayerExtensionShortcut? FavoriteShortcut { get; } = new(
        "kugouFavoriteShortcut", DefaultFavoriteShortcut, "UI_KugouFavoriteRequirement",
        settings => settings.KugouFavoriteShortcut, (settings, value) => settings.KugouFavoriteShortcut = value, AddOnly: true);

    private sealed class OpenPlayer : IOpenPlayerCapability
    {
        public Task<bool> OpenAsync(CancellationToken cancellationToken) =>
            Task.Run(() => KugouPlayerWindow.TryOpen(cancellationToken), cancellationToken);
    }

    private sealed class FavoritePlayer(SmtcMusicSessionProvider? provider, KugouFavoriteIndex index) : IFavoriteCapability
    {
        public bool RequiresKnownStatus => true;

        public bool TryPeek(PlayerExtensionContext context, out FavoriteStatus status)
        {
            status = FavoriteStatus.Unknown;
            return false;
        }

        public Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, CancellationToken cancellationToken) =>
            context.NativeTrackId is { } id
                ? Task.Run(() => index.Read(id, cancellationToken), cancellationToken)
                : Task.FromResult(FavoriteStatus.Unknown);

        public async Task<bool> ToggleAsync(PlayerExtensionContext context, FavoriteStatus expected,
            MediaHotkeyBinding? shortcut, CancellationToken cancellationToken)
        {
            if (provider is null || shortcut is not { } binding || expected != FavoriteStatus.Liked) return false;
            var current = await ReadAsync(context, cancellationToken);
            if (current == FavoriteStatus.Unknown || !await provider.IsCurrentKugouTrackAsync(context, cancellationToken)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            return current == FavoriteStatus.Liked || PlayerFavoriteShortcutSender.TrySendFavoriteShortcut(binding);
        }
    }
}
