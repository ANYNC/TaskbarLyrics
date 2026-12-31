using System.IO;

namespace TaskbarLyrics.App;

internal sealed record PluginReport(string Stage, BetterNcmEnvironment? Environment, bool Busy)
{
    public string MessageKey => Stage switch
    {
        "checked" => Environment?.Summary ?? "UI_PluginFailed",
        "checking" or "preparing" => "UI_PluginChecking",
        "download" => "UI_PluginDownload",
        "waiting" => "UI_PluginWaiting",
        "queue" => "UI_PluginInstallingQueue",
        "infLink" => "UI_PluginInfLink",
        "restart" => "UI_PluginRestart",
        "cancelled" => "UI_PluginCancelled",
        "planChanged" => "UI_PluginPlanChanged",
        "incomplete" => "UI_PluginIncomplete",
        "network" => "UI_PluginNetwork",
        "access" => "UI_PluginAccess",
        "integrity" => "UI_PluginIntegrity",
        _ => "UI_PluginFailed"
    };
}

// Commands are serialized on the settings dispatcher. File access and installer work run off it.
internal sealed class BetterNcmSetup
{
    private CancellationTokenSource? _active;
    private bool _installing;
    private BetterNcmEnvironment? _lastCheck;

    internal void Cancel() => _active?.Cancel();

    internal async Task RunAsync(bool install, Action<PluginReport> publish)
    {
        if (_installing) return;
        Cancel();
        // Only execute the same plan the user saw, especially before opening an external installer.
        var previous = _lastCheck;
        var approved = install ? previous : null;
        _lastCheck = null;
        using var operation = new CancellationTokenSource();
        _active = operation;
        _installing = install;
        var token = operation.Token;
        BetterNcmEnvironment? state = null;
        IProgress<PluginReport> progress = new Progress<PluginReport>(report =>
        {
            if (ReferenceEquals(_active, operation) && !token.IsCancellationRequested) publish(report);
        });
        try
        {
            publish(new(install ? "preparing" : "checking", previous, true));
            var result = await Task.Run(async () =>
            {
                var paths = BetterNcmPaths.Discover();
                state = BetterNcmEnvironment.Inspect(paths);
                var changes = state.MatchesPlan(approved);
                if (changes)
                {
                    await BetterNcmInstaller.InstallAsync(paths, state,
                        stage => progress.Report(new(stage, state, true)), token);
                    state = BetterNcmEnvironment.Inspect(paths);
                }
                if (state.Ready && state.Queue == "1.2.0" && BetterNcmPaths.LocalPath(paths.Queue))
                    state = state with { QueueOnline = await NeteaseQueueBridge.PingAsync(paths.Queue, token) };
                var stage = changes ? "restart" : install && state.CanInstall ? "planChanged" : "checked";
                return new PluginReport(stage, state, false);
            }, token);
            if (!ReferenceEquals(_active, operation)) return;
            if (token.IsCancellationRequested)
            {
                var retained = state ?? previous;
                _lastCheck = retained;
                publish(new("cancelled", retained, false));
            }
            else
            {
                _lastCheck = state;
                publish(result);
            }
        }
        catch (Exception e)
        {
            var stage = token.IsCancellationRequested ? "cancelled" : e switch
            {
                TimeoutException => "incomplete",
                InvalidDataException => "integrity",
                UnauthorizedAccessException => "access",
                System.Net.Http.HttpRequestException or OperationCanceledException => "network",
                _ => "failed"
            };
            if (ReferenceEquals(_active, operation))
            {
                var retained = state ?? previous;
                _lastCheck = retained;
                publish(new(stage, retained, false));
            }
        }
        finally
        {
            if (ReferenceEquals(_active, operation))
            {
                _active = null;
                _installing = false;
            }
        }
    }
}
