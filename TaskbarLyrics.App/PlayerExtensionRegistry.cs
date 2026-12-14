using System.Text.Json;
using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

internal sealed record PlayerExtensionContext(
    TrackInfo? Track, string SessionSourceId, long SessionRevision,
    PlaybackOrder? Order, bool CanChangeOrder, bool CanChangeShuffle, uint? NativeTrackId = null);

internal interface IOpenPlayerCapability
{
    Task<bool> OpenAsync(CancellationToken cancellationToken);
}

internal interface IPlaybackOrderCapability
{
    Task<bool> SetPlaybackOrderAsync(PlayerExtensionContext context, PlaybackOrder order, CancellationToken cancellationToken);
}

internal interface IFavoriteCapability
{
    bool SupportsToggle => true;
    bool RequiresKnownStatus => false;
    bool TryPeek(PlayerExtensionContext context, out FavoriteStatus status);
    Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, CancellationToken cancellationToken);
    // A null result ends confirmation because the original command target has changed.
    async Task<FavoriteStatus?> ReadConfirmationAsync(PlayerExtensionContext context,
        CancellationToken cancellationToken) => await ReadAsync(context, cancellationToken);
    Task<bool> ToggleAsync(PlayerExtensionContext context, FavoriteStatus expected, MediaHotkeyBinding? shortcut, CancellationToken cancellationToken);
}

internal sealed record PlayerExtensionSwitch(string Key, Func<AppSettings, bool> Read, Action<AppSettings, bool> Write);

internal sealed record PlayerExtensionShortcut(
    string Key, string DefaultValue, string HintKey, Func<AppSettings, string?> Read, Action<AppSettings, string> Write,
    bool AddOnly = false);

internal sealed record PlayerExtensionCapability<T>(
    Func<SmtcMusicSessionProvider?, T> Create, PlayerExtensionSwitch? Setting = null) where T : class;

internal interface IPlayerExtensionAdapter
{
    string SourceApp { get; }
    string SettingsSourceId { get; }
    PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp { get; }
    PlayerExtensionCapability<IPlaybackOrderCapability>? PlaybackOrder { get; }
    PlayerExtensionCapability<IFavoriteCapability>? Favorite { get; }
    PlayerExtensionShortcut? FavoriteShortcut { get; }
}

internal sealed record PlayerExtensionShortcutProfile(string SettingKey, string DefaultValue, string HintKey, bool AddOnly);
internal sealed record PlayerExtensionCapabilityProfile(string Id, string? SettingKey, PlayerExtensionShortcutProfile? Shortcut = null);
internal sealed record PlayerExtensionProfile(string SourceApp, string SettingsSourceId, IReadOnlyList<PlayerExtensionCapabilityProfile> Capabilities);

internal sealed class PlayerExtensionRegistry
{
    internal static PlayerExtensionRegistry Empty { get; } = new([]);

    private readonly Dictionary<string, IPlayerExtensionAdapter> _adapters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Action<AppSettings, JsonElement>> _settingsUpdates = new(StringComparer.Ordinal);

    internal IReadOnlyList<PlayerExtensionProfile> Profiles { get; }

    internal PlayerExtensionRegistry(IEnumerable<IPlayerExtensionAdapter> adapters)
    {
        var profiles = new List<PlayerExtensionProfile>();
        var cardIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var adapter in adapters)
        {
            _adapters.Add(adapter.SourceApp, adapter);
            if (!cardIds.Add(adapter.SettingsSourceId))
                throw new ArgumentException($"Duplicate player settings ID: {adapter.SettingsSourceId}.", nameof(adapters));
            var capabilities = new List<PlayerExtensionCapabilityProfile>();
            if (adapter.OpenApp is { } openApp) RegisterCapability(capabilities, "openApp", openApp.Setting);
            if (adapter.PlaybackOrder is { } order) RegisterCapability(capabilities, "playbackOrder", order.Setting);
            if (adapter.Favorite is { } favorite) RegisterCapability(capabilities, "favorite", favorite.Setting, adapter.FavoriteShortcut);
            if (capabilities.Count > 0)
                profiles.Add(new(adapter.SourceApp, adapter.SettingsSourceId, capabilities.AsReadOnly()));
        }

        Profiles = profiles.AsReadOnly();
    }

    internal IPlayerExtensionAdapter? Find(string? sourceApp) =>
        sourceApp is null ? null : _adapters.GetValueOrDefault(sourceApp);

    internal bool VisibilityChanged(AppSettings before, AppSettings after) =>
        before.GetShowPlayerExtensions() != after.GetShowPlayerExtensions() ||
        _adapters.Values.Any(adapter => Changed(adapter.OpenApp?.Setting, before, after) ||
            Changed(adapter.PlaybackOrder?.Setting, before, after) || Changed(adapter.Favorite?.Setting, before, after));

    internal bool SettingsChanged(AppSettings before, AppSettings after) =>
        VisibilityChanged(before, after) || _adapters.Values.Any(adapter => adapter.FavoriteShortcut is { } shortcut &&
            !string.Equals(shortcut.Read(before), shortcut.Read(after), StringComparison.Ordinal));

    internal bool TryUpdateSetting(AppSettings settings, string key, JsonElement value)
    {
        if (!_settingsUpdates.TryGetValue(key, out var update)) return false;
        update(settings, value);
        return true;
    }

    private void RegisterCapability(List<PlayerExtensionCapabilityProfile> capabilities, string id,
        PlayerExtensionSwitch? setting, PlayerExtensionShortcut? shortcut = null)
    {
        if (setting is not null)
            _settingsUpdates.Add(setting.Key, (settings, value) =>
            {
                if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) setting.Write(settings, value.GetBoolean());
                else if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var parsed)) setting.Write(settings, parsed);
            });

        if (shortcut is not null)
            _settingsUpdates.Add(shortcut.Key, (settings, value) =>
            {
                if (value.ValueKind != JsonValueKind.String || value.GetString()?.Trim() is not { } text) return;
                if (text.Length == 0) shortcut.Write(settings, string.Empty);
                else if (PlayerFavoriteShortcut.TryParse(text, out var binding))
                    shortcut.Write(settings, PlayerFavoriteShortcut.Format(binding));
            });

        capabilities.Add(new(id, setting?.Key, shortcut is null ? null :
            new(shortcut.Key, shortcut.DefaultValue, shortcut.HintKey, shortcut.AddOnly)));
    }

    private static bool Changed(PlayerExtensionSwitch? setting, AppSettings before, AppSettings after) =>
        setting is not null && setting.Read(before) != setting.Read(after);
}
