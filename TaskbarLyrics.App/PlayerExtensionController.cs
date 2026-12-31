using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Services;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal sealed record PlayerExtensionViewState(
    string? SettingsSourceId, bool ShowOpenApp, bool ShowPlaybackQueue, bool ShowFavorite,
    bool OpenAppSupported, bool PlaybackQueueSupported, bool FavoriteSupported,
    bool CanOpenApp, bool CanOpenQueue, bool CanToggleFavorite, bool MissingFavoriteShortcut,
    bool QueueOpen,
    FavoriteStatus Favorite, bool FavoritePending, string? FavoriteFeedbackKey, bool IsFavoriteReadOnly = false)
{
    internal bool IsVisible => ShowOpenApp || ShowPlaybackQueue || ShowFavorite;
}

// The lyrics STA owns this controller. Capability I/O returns through its captured context.
internal sealed class PlayerExtensionController(
    PlayerExtensionRegistry registry, SmtcMusicSessionProvider? provider = null, TimeProvider? clock = null) : IDisposable
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly FavoriteFeedback _favorite = new();
    private AppSettings _settings = new();
    private PlayerExtensionContext? _context;
    private IPlayerExtensionAdapter? _adapter;
    private IFavoriteCapability? _favoriteCapability;
    private IOpenPlayerCapability? _openCapability;
    private IdleQueue? _idleQueue;
    private bool _showOpen;
    private bool _showQueue;
    private bool _showFavorite;
    private bool _visible;
    private bool _disposed;
    private MediaHotkeyBinding? _shortcut;
    private string? _trackIdentity;
    private DateTimeOffset _nextFavoriteRead;
    private string? _favoriteFeedbackKey;
    private CancellationTokenSource? _favoriteCommand;
    private CancellationTokenSource? _favoriteRead;
    private CancellationTokenSource? _openCommand;

    internal PlayerExtensionViewState State { get; private set; } = new(
        null, false, false, false, false, false, false, false, false, false, false, false, FavoriteStatus.Unknown, false, null);

    internal bool IsPanelVisible => _visible;

    internal event Action? Changed;

    internal void Configure(AppSettings settings)
    {
        if (_disposed) return;
        _settings = settings;
        UpdateCapabilities();
        Refresh();
    }

    internal void Update(PlayerExtensionContext? context)
    {
        if (_disposed) return;
        var track = context?.Track;
        var adapter = registry.Find(track?.SourceApp);
        var identity = track is null ? null : LyricSyncService.BuildStableTrackIdentity(track);
        var adapterChanged = !ReferenceEquals(adapter, _adapter);
        var sessionChanged = adapterChanged || _context?.SessionRevision != context?.SessionRevision ||
            !string.Equals(_context?.SessionSourceId, context?.SessionSourceId, StringComparison.OrdinalIgnoreCase);
        if (sessionChanged)
        {
            CloseQueue(retain: false);
            Cancel(ref _openCommand);
        }
        var trackChanged = identity != _trackIdentity ||
            _context?.NativeTrackId != context?.NativeTrackId ||
            !string.Equals(_context?.Track?.SongId, track?.SongId, StringComparison.Ordinal);
        if (sessionChanged || trackChanged) ResetFavorite();

        _context = context;
        if (context is not null) Queue?.Update(context);
        _trackIdentity = identity;
        _adapter = adapter;
        if (adapterChanged)
        {
            _favoriteCapability = null;
            _openCapability = null;
            UpdateCapabilities();
        }

        if (_visible && (sessionChanged || trackChanged)) PeekFavorite();
        Refresh();
    }

    internal void SetVisible(bool visible)
    {
        _visible = visible;
        if (!visible)
        {
            CloseQueue();
            Cancel(ref _openCommand);
            if (_favoriteCapability?.SupportsToggle == false) ResetFavorite();
            else if (!_favorite.IsPending)
            {
                Cancel(ref _favoriteRead);
                _nextFavoriteRead = default;
            }
        }
        else if (!_favorite.IsPending)
        {
            PeekFavorite();
        }
        Refresh();
    }

    internal async Task<bool?> OpenAppAsync()
    {
        if (!_visible || !State.CanOpenApp || _adapter?.OpenApp is not { } capability) return null;
        _openCapability ??= capability.Create(provider);
        using var command = new CancellationTokenSource();
        _openCommand = command;
        Publish();
        try
        {
            var opened = await _openCapability.OpenAsync(command.Token);
            return ReferenceEquals(_openCommand, command) ? opened : null;
        }
        catch (OperationCanceledException) when (command.IsCancellationRequested) { return null; }
        catch (Exception ex)
        {
            Log.Warn($"Open player command failed: {ex}");
            return ReferenceEquals(_openCommand, command) ? false : null;
        }
        finally
        {
            if (ReferenceEquals(_openCommand, command))
            {
                _openCommand = null;
                Publish();
            }
        }
    }

    internal PlaybackQueueController? Queue { get; private set; }

    internal PlaybackQueueController? OpenQueue()
    {
        if (_disposed || !_visible || !State.CanOpenQueue || _context is null || _adapter?.PlaybackQueue is not { } capability)
            return null;
        if (Queue is not null) return Queue;
        var reader = _idleQueue?.Take() ?? capability.Create(provider);
        _idleQueue = null;
        Queue = new PlaybackQueueController(reader, _context);
        Publish();
        return Queue;
    }

    internal void CloseQueue(bool retain = true)
    {
        if (!retain)
        {
            _idleQueue?.Dispose();
            _idleQueue = null;
        }
        if (Queue is not { } closing) return;
        Queue = null;
        if (retain && !closing.Busy && closing.Capability is { } reader)
            _idleQueue = new IdleQueue(reader, _clock);
        closing.Dispose();
        Publish();
    }

    // The one-shot timer owns only a detached reader, never a window, dispatcher or controller.
    // A callback already queued for an earlier close cannot expire a newly opened session.
    private sealed class IdleQueue : IDisposable
    {
        private IPlaybackQueueCapability? _reader;
        private readonly ITimer _expiry;

        internal IdleQueue(IPlaybackQueueCapability reader, TimeProvider clock)
        {
            _reader = reader;
            _expiry = clock.CreateTimer(static state => ((IdleQueue)state!).Dispose(), this,
                TimeSpan.FromSeconds(60), Timeout.InfiniteTimeSpan);
        }

        internal IPlaybackQueueCapability? Take()
        {
            _expiry.Dispose();
            return Interlocked.Exchange(ref _reader, null);
        }

        public void Dispose() => Take();
    }

    internal async Task ToggleFavoriteAsync(Func<MediaHotkeyBinding?, CancellationToken, Task> beforeSend)
    {
        if (!_visible || !State.CanToggleFavorite || _context is not { Track: not null } context ||
            GetFavoriteCapability() is not { } capability || !_favorite.TryBegin()) return;
        Cancel(ref _favoriteRead);
        var expected = _favorite.Displayed;
        var shortcut = _shortcut;
        using var command = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        _favoriteCommand = command;
        _favoriteFeedbackKey = null;
        Publish();

        var accepted = false;
        try
        {
            await beforeSend(shortcut, command.Token);
            command.Token.ThrowIfCancellationRequested();
            accepted = await capability.ToggleAsync(context, expected, shortcut, command.Token);
        }
        catch (OperationCanceledException) when (command.IsCancellationRequested) { }
        catch (Exception ex) { Log.Warn($"Favorite command failed: {ex}"); }
        finally
        {
            if (ReferenceEquals(_favoriteCommand, command))
            {
                _favoriteCommand = null;
                if (accepted)
                {
                    var now = _clock.GetUtcNow();
                    _favorite.MarkSent(now);
                    _nextFavoriteRead = now.AddMilliseconds(250);
                }
                else
                {
                    _favorite.Cancel();
                    _nextFavoriteRead = default;
                    _favoriteFeedbackKey = "UI_PlayerFavoriteFailed";
                }
                Publish();
            }
        }
    }

    private void UpdateCapabilities()
    {
        var enabled = _settings.GetShowPlayerExtensions() && (!_settings.UseFloatingWindow || _settings.EnableFloatingControlPanel);
        var showOpen = enabled && IsEnabled(_adapter?.OpenApp);
        var showQueue = enabled && IsEnabled(_adapter?.PlaybackQueue);
        var showFavorite = enabled && IsEnabled(_adapter?.Favorite);
        MediaHotkeyBinding? shortcut = showFavorite && _adapter?.FavoriteShortcut is { } binding &&
            PlayerFavoriteShortcut.TryParse(binding.Read(_settings) ?? binding.DefaultValue, out var parsed) ? parsed : null;

        if (_showOpen && !showOpen) Cancel(ref _openCommand);
        if (_showQueue && !showQueue) CloseQueue(retain: false);
        if (showFavorite != _showFavorite || shortcut != _shortcut) ResetFavorite();
        _showOpen = showOpen;
        _showQueue = showQueue;
        _showFavorite = showFavorite;
        _shortcut = shortcut;
    }

    private bool IsEnabled<T>(PlayerExtensionCapability<T>? capability) where T : class =>
        capability is not null && (capability.Setting?.Read(_settings) ?? true);

    private IFavoriteCapability? GetFavoriteCapability() =>
        _showFavorite && _adapter?.Favorite is { } favorite ? _favoriteCapability ??= favorite.Create(provider) : null;

    private void PeekFavorite()
    {
        if (_context is { Track: not null } context && GetFavoriteCapability() is { } capability && capability.TryPeek(context, out var status))
            ObserveFavorite(status);
    }

    private void Refresh()
    {
        if (_disposed) return;
        var now = _clock.GetUtcNow();
        if (_favorite.Expire(now))
        {
            Cancel(ref _favoriteRead);
            _favoriteFeedbackKey = "UI_PlayerFavoriteUnconfirmed";
        }
        Publish();
        if ((!_visible && !_favorite.IsPending) || _favoriteRead is not null || _favorite.IsSending ||
            now < _nextFavoriteRead || _context is not { Track: not null } context || GetFavoriteCapability() is not { } capability) return;

        _nextFavoriteRead = now.AddMilliseconds(_favorite.IsPending ? 150 : 1500);
        TaskObserver.Observe(ReadFavoriteAsync(context, capability), "player favorite status");
    }

    private async Task ReadFavoriteAsync(PlayerExtensionContext context, IFavoriteCapability capability)
    {
        using var read = new CancellationTokenSource();
        _favoriteRead = read;
        try
        {
            var status = _favorite.IsPending
                ? await capability.ReadConfirmationAsync(context, read.Token)
                : await capability.ReadAsync(context, read.Token);
            if (!ReferenceEquals(_favoriteRead, read)) return;
            if (status is { } result) ObserveFavorite(result);
            else
            {
                ResetFavorite();
                Publish();
            }
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_favoriteRead, read)) _favoriteRead = null;
        }
    }

    private void ObserveFavorite(FavoriteStatus status)
    {
        if (!_favorite.Observe(status)) return;
        _favoriteFeedbackKey = null;
        Publish();
    }

    private void ResetFavorite()
    {
        Cancel(ref _favoriteRead);
        Cancel(ref _favoriteCommand);
        _nextFavoriteRead = default;
        _favoriteFeedbackKey = null;
        _favorite.Reset();
    }

    private static void Cancel(ref CancellationTokenSource? source)
    {
        var previous = source;
        source = null;
        previous?.Cancel();
    }

    private void Publish()
    {
        if (_disposed) return;
        var hasSession = !string.IsNullOrEmpty(_context?.SessionSourceId);
        var missingShortcut = _showFavorite && _adapter?.FavoriteShortcut is not null && _shortcut is null;
        var favorite = _visible ? GetFavoriteCapability() : _showFavorite ? _favoriteCapability : null;
        var favoriteReady = _favorite.Displayed switch
        {
            FavoriteStatus.Unknown => favorite?.RequiresKnownStatus != true,
            FavoriteStatus.Liked => _adapter?.FavoriteShortcut?.AddOnly != true,
            _ => true
        };
        var next = new PlayerExtensionViewState(_adapter?.SettingsSourceId, _showOpen, _showQueue, _showFavorite,
            _adapter?.OpenApp is not null, _adapter?.PlaybackQueue is not null, _adapter?.Favorite is not null,
            _showOpen && _openCommand is null,
            _showQueue && hasSession,
            _visible && favorite?.SupportsToggle == true && hasSession && !missingShortcut && !_favorite.IsPending && favoriteReady,
            missingShortcut, Queue is not null,
            _favorite.Displayed, _favorite.IsPending, _favoriteFeedbackKey, favorite?.SupportsToggle == false);

        if (State == next) return;
        State = next;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Cancel(ref _openCommand);
        CloseQueue(retain: false);
        ResetFavorite();
        Changed = null;
    }
}
