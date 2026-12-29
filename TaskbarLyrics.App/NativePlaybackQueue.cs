using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using Condition = System.Windows.Automation.Condition;
using Element = System.Windows.Automation.AutomationElement;
using Point = System.Windows.Point;
using NativePoint = TaskbarLyrics.App.TaskbarNativeMethods.NativePoint;

namespace TaskbarLyrics.App;

// Explicit 'Locate in player' only. Queue edits never call this adapter.
internal static class NativePlaybackQueue
{
    private static readonly string[] QueueNames = ["播放列表", "播放队列", "播放佇列", "播放隊列", "Play queue"];
    private static readonly string[] ClearNames = ["清空", "清空列表", "清空播放队列", "清空播放列表", "清空佇列", "Clear queue"];
    private static readonly char[] Separators = ['/', '、', ',', '，'];

    internal static bool CanTarget(PlaybackQueue original, QueueSong target, PlaybackQueue? current)
    {
        if (original.Source is not ("QQMusic" or "Netease") || current is not { } live ||
            live.Source != original.Source || !original.Songs.SequenceEqual(live.Songs) ||
            string.IsNullOrWhiteSpace(target.Title) || string.IsNullOrWhiteSpace(target.Artist) ||
            target.Seconds <= 0 || !original.Songs.Contains(target)) return false;
        return original.Songs.Count(s =>
            (s.Id.Length > 0 && s.Id == target.Id) ||
            (s.Title.Trim().Equals(target.Title.Trim(), StringComparison.OrdinalIgnoreCase) &&
             QqMusicPlaylistIndex.ArtistsMatch(s.Artist, target.Artist) &&
             Math.Abs((long)s.Seconds - target.Seconds) <= 2)) == 1;
    }

    internal static bool MatchesRow(string name, QueueSong song)
    {
        var title = song.Title.Trim();
        var text = name.Trim();
        if (title.Length == 0 || song.Seconds is <= 0 or > 86400 || text.Length <= title.Length ||
            !text.StartsWith(title, StringComparison.OrdinalIgnoreCase) ||
            !(char.IsWhiteSpace(text[title.Length]) || text[title.Length] is '(' or '（')) return false;
        var rest = text[title.Length..];
        var artists = song.Artist.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (artists.Length == 0 || artists.Any(artist => !ContainsArtist(rest, artist))) return false;
        for (int duration = song.Seconds - 1; duration <= song.Seconds + 1; duration++)
            if (rest.EndsWith($" {duration / 60:00}:{duration % 60:00}", StringComparison.Ordinal) ||
                rest.EndsWith($" {duration / 60}:{duration % 60:00}", StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool ContainsArtist(string text, string artist)
    {
        var start = 0;
        while ((start = text.IndexOf(artist, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var end = start + artist.Length;
            if ((start == 0 || !char.IsLetterOrDigit(text[start - 1])) &&
                (end == text.Length || !char.IsLetterOrDigit(text[end]))) return true;
            start = end;
        }
        return false;
    }

    internal static async Task<QueueActionResult> LocateAsync(PlaybackQueue original, QueueSong song,
        PlaybackQueueReader reader)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var token = deadline.Token;
        try
        {
            return await Task.Run(async () =>
            {
                if (!CanTarget(original, song, reader.Read(original.Source, token))) return QueueActionResult.Changed;
                var opened = original.Source == "Netease"
                    ? NeteasePlayerExtension.TryOpenWindow(token)
                    : await new QqMusicPlayerWindow().OpenAsync(token);
                if (!opened) return QueueActionResult.Manual;
                await Task.Delay(220, token);
                var main = GetForegroundWindow();
                var process = original.Source == "Netease" ? "cloudmusic" : "QQMusic";
                if (!BelongsTo(main, process)) return QueueActionResult.Manual;
                var root = Element.FromHandle(main);
                var drawer = FindDrawer(root);
                if (drawer is null)
                {
                    var buttons = Find(root, Named(["playlist", "播放列表", "播放队列", "播放佇列"]))
                        .Where(e => e.Current.ControlType == ControlType.MenuItem || e.Current.ControlType == ControlType.Button)
                        .Where(e => Visible(e) && e.Current.BoundingRectangle.Top > root.Current.BoundingRectangle.Bottom -
                            root.Current.BoundingRectangle.Height * 0.30).ToArray();
                    if (buttons.Length != 1 || !Press(buttons[0], main, token)) return QueueActionResult.Manual;
                    for (int i = 0; i < 6 && drawer is null; i++)
                    {
                        await Task.Delay(120, token);
                        if (GetForegroundWindow() != main) return QueueActionResult.Manual;
                        drawer = FindDrawer(root);
                    }
                }
                if (drawer is null || GetForegroundWindow() != main) return QueueActionResult.Manual;
                var row = FindRow(drawer, song);
                if (row is null)
                {
                    var scrollable = drawer.TryGetCurrentPattern(ScrollPattern.Pattern, out _) ? drawer :
                        Find(drawer, new PropertyCondition(Element.IsScrollPatternAvailableProperty, true))
                            .FirstOrDefault(e => e.Current.BoundingRectangle.Height > 90);
                    if (scrollable?.GetCurrentPattern(ScrollPattern.Pattern) is ScrollPattern scroll &&
                        scroll.Current.VerticallyScrollable)
                    {
                        var visible = scroll.Current.VerticalViewSize;
                        var center = 100.0 * (Array.IndexOf(original.Songs, song) + 0.5) / original.Songs.Length;
                        var percent = Math.Clamp(100 * (center - visible / 2) / Math.Max(1, 100 - visible), 0, 100);
                        token.ThrowIfCancellationRequested();
                        scroll.SetScrollPercent(ScrollPattern.NoScroll, percent);
                        await Task.Delay(260, token);
                        row = FindRow(drawer, song);
                    }
                }
                if (row is null || GetForegroundWindow() != main) return QueueActionResult.Manual;
                if (row.Current.IsKeyboardFocusable) row.SetFocus();
                return QueueActionResult.Located;
            }, token).WaitAsync(token);
        }
        catch (Exception e) when (e is OperationCanceledException or COMException or InvalidOperationException
            or ArgumentException or ElementNotAvailableException or ElementNotEnabledException or
            System.ComponentModel.Win32Exception or NotSupportedException or UnauthorizedAccessException or TimeoutException)
        {
            return QueueActionResult.Manual;
        }
    }

    private static Element? FindDrawer(Element root)
    {
        foreach (var title in Find(root, Named(QueueNames)).Where(e => Visible(e) && e.Current.ControlType == ControlType.Text))
        {
            var parent = TreeWalker.ControlViewWalker.GetParent(title);
            for (var depth = 0; depth < 5 && parent is not null && !Element.Equals(parent, root); depth++)
            {
                var rect = parent.Current.BoundingRectangle;
                if (rect.Height > 100 && Find(parent, Named(ClearNames)).Any(Visible))
                {
                    if (rect.Width < root.Current.BoundingRectangle.Width * 0.80) return parent;
                    // Some builds use a full-window dialog with a narrow queue table.
                    var header = title.Current.BoundingRectangle;
                    var tables = Find(parent, new OrCondition(
                        new PropertyCondition(Element.ControlTypeProperty, ControlType.Table),
                        new PropertyCondition(Element.ControlTypeProperty, ControlType.List)))
                        .Where(Visible).Where(table =>
                        {
                            var r = table.Current.BoundingRectangle;
                            return r.Left <= header.Left && r.Right >= header.Right && r.Top >= header.Bottom - 3 &&
                                   r.Height > 90 && r.Width < rect.Width * 0.80;
                        }).Take(2).ToArray();
                    if (tables.Length == 1) return tables[0];
                }
                parent = TreeWalker.ControlViewWalker.GetParent(parent);
            }
        }
        return null;
    }

    private static Element? FindRow(Element drawer, QueueSong song)
    {
        var area = drawer.Current.BoundingRectangle;
        var matches = Find(drawer, new OrCondition(
                new PropertyCondition(Element.ControlTypeProperty, ControlType.Group),
                new PropertyCondition(Element.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(Element.ControlTypeProperty, ControlType.DataItem)))
            .Where(Visible).Where(e => MatchesRow(e.Current.Name, song))
            .Where(e =>
            {
                var r = e.Current.BoundingRectangle;
                return r.Width >= area.Width * 0.5 && r.Height > 12 && r.Height < area.Height / 2 &&
                       r.Top > area.Top + 15 && r.Bottom <= area.Bottom + 2;
            }).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool Visible(Element e) => !e.Current.IsOffscreen && !e.Current.BoundingRectangle.IsEmpty &&
        e.Current.BoundingRectangle.Width > 0 && e.Current.BoundingRectangle.Height > 0;

    private static OrCondition Named(string[] names) => new(names.Select(s =>
        (Condition)new PropertyCondition(Element.NameProperty, s)).ToArray());

    private static IEnumerable<Element> Find(Element root, Condition condition) =>
        root.FindAll(TreeScope.Descendants, condition).Cast<Element>();

    private static bool Press(Element button, nint owner, CancellationToken token)
    {
        if (!Visible(button) || !button.Current.IsEnabled || GetForegroundWindow() != owner) return false;
        var rect = button.Current.BoundingRectangle;
        var pt = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        token.ThrowIfCancellationRequested();
        if (button.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
        {
            ((InvokePattern)invoke).Invoke();
            return true;
        }
        return ClickInWindow(owner, pt, token);
    }

    private static bool ClickInWindow(nint owner, Point target, CancellationToken token)
    {
        var point = new NativePoint((int)Math.Round(target.X), (int)Math.Round(target.Y));
        var child = WindowFromPoint(point);
        if (child == 0 || GetAncestor(child, 2) != owner || !ScreenToClient(child, ref point) ||
            point.X is < 0 or > 32767 || point.Y is < 0 or > 32767) return false;
        var xy = (nint)(point.X | (point.Y << 16));
        token.ThrowIfCancellationRequested();
        if (SendMessageTimeout(child, 0x0201u, 1u, xy, 2, 300, out _) == 0)
            return false;
        return SendMessageTimeout(child, 0x0202u, 0, xy, 2, 300, out _) != 0;
    }

    private static bool BelongsTo(nint hwnd, string player)
    {
        if (hwnd == 0 || GetWindowThreadProcessId(hwnd, out var pid) == 0) return false;
        using var process = Process.GetProcessById(pid);
        return string.Equals(player, process.ProcessName, StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint hwnd, ref NativePoint point);
    [DllImport("user32.dll")]
    private static extern nint SendMessageTimeout(nint hwnd, uint message, nuint wParam,
        nint lParam, uint flags, uint timeout, out nuint result);
}
