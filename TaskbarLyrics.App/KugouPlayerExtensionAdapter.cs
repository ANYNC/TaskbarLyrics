namespace TaskbarLyrics.App;

internal sealed class KugouPlayerExtensionAdapter : IPlayerExtensionAdapter
{
    internal const string DefaultFavoriteShortcut = "Ctrl+Alt+L";
    public string SourceApp => "Kugou";
    public string SettingsSourceId => "kugou";
    public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp { get; } = new(_ => new OpenPlayer());
    public PlayerExtensionCapability<IPlaybackOrderCapability>? PlaybackOrder => null;
    public PlayerExtensionCapability<IFavoriteCapability>? Favorite { get; }

    internal KugouPlayerExtensionAdapter()
    {
        var index = new Lazy<KugouFavoriteIndex>(KugouFavoriteIndex.CreateDefault);
        Favorite = new(provider => new FavoritePlayer(provider, index.Value));
    }

    public PlayerExtensionShortcut? FavoriteShortcut { get; } = new(
        "kugouFavoriteShortcut", DefaultFavoriteShortcut, "UI_KugouFavoriteRequirement",
        settings => settings.KugouFavoriteShortcut, (settings, value) => settings.KugouFavoriteShortcut = value);

    private sealed class OpenPlayer : IOpenPlayerCapability
    {
        public Task<bool> OpenAsync(CancellationToken cancellationToken) =>
            Task.Run(() => KugouPlayerWindow.TryOpen(cancellationToken), cancellationToken);
    }

    private sealed class FavoritePlayer(SmtcMusicSessionProvider? provider, KugouFavoriteIndex index) : IFavoriteCapability
    {
        private static readonly TimeSpan ConfirmationVerificationAge = TimeSpan.FromSeconds(1);
        private long? _observedAccount;
        private long? _commandAccount;
        private bool _hasCheckedConfirmation;

        public bool RequiresKnownStatus => true;

        public bool TryPeek(PlayerExtensionContext context, out FavoriteStatus status)
        {
            KugouFavoriteReading reading = default;
            var found = context.NativeTrackId is { } id && index.TryPeek(id, out reading);
            _observedAccount = reading.AccountId;
            status = reading.Status;
            return found;
        }

        public async Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, CancellationToken cancellationToken)
        {
            var reading = context.NativeTrackId is { } id ? await ReadIndexAsync(id, cancellationToken) : default;
            cancellationToken.ThrowIfCancellationRequested();
            _observedAccount = reading.AccountId;
            return reading.Status;
        }

        public async Task<FavoriteStatus?> ReadConfirmationAsync(PlayerExtensionContext context, FavoriteStatus expected,
            CancellationToken cancellationToken)
        {
            if (provider is null || context.NativeTrackId is not { } id || _commandAccount is not { } account) return null;
            var reading = await ReadIndexAsync(id, cancellationToken,
                _hasCheckedConfirmation ? ConfirmationVerificationAge : TimeSpan.Zero);
            cancellationToken.ThrowIfCancellationRequested();
            _hasCheckedConfirmation = true;
            if (reading.AccountId is { } actual && actual != account) return null;
            if (reading.Status != expected) return reading.Status;

            var activeId = await provider.ReadCurrentKugouTrackIdAsync(context, cancellationToken);
            if (activeId is null) return FavoriteStatus.Unknown;
            return activeId == id ? reading.Status : null;
        }

        public async Task<bool> ToggleAsync(PlayerExtensionContext context, FavoriteStatus expected,
            MediaHotkeyBinding? shortcut, CancellationToken cancellationToken)
        {
            if (provider is null || context.NativeTrackId is not { } expectedTrackId || shortcut is not { } binding ||
                _observedAccount is not { } account) return false;
            var current = await ReadIndexAsync(expectedTrackId, cancellationToken, TimeSpan.Zero);
            if (current.Status == FavoriteStatus.Unknown || current.AccountId != account ||
                await provider.ReadCurrentKugouTrackIdAsync(context, cancellationToken) != expectedTrackId) return false;
            cancellationToken.ThrowIfCancellationRequested();
            _commandAccount = account;
            _hasCheckedConfirmation = false;
            return current.Status == expected || PlayerFavoriteShortcutSender.TrySendFavoriteShortcut(binding);
        }

        private Task<KugouFavoriteReading> ReadIndexAsync(uint id, CancellationToken cancellationToken, TimeSpan? maximumVerificationAge = null) =>
            Task.Run(() => index.Read(id, cancellationToken, maximumVerificationAge), cancellationToken);
    }
}
