using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TaskbarLyrics.App;

namespace TaskbarLyrics.Diagnostics;

internal static class SpectrumPreviewServer
{
    private const int DefaultPort = 18492;
    private const string EmbeddedPageResourceName = "TaskbarLyrics.Diagnostics.SpectrumPreviewPage.html";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static async Task<int> RunAsync(string[] args)
    {
        var requestedPort = DefaultPort;
        var openBrowser = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port" when i + 1 < args.Length && int.TryParse(args[++i], out var parsed) && parsed >= 0 && parsed <= 65535:
                    requestedPort = parsed;
                    break;
                case "--open":
                    openBrowser = true;
                    break;
                default:
                    Console.Error.WriteLine($"Unknown option '{args[i]}'. Usage: --spectrum-preview [--port 18492] [--open]");
                    return 2;
            }
        }

        var htmlBytes = LoadPreviewHtml();
        var baselineSettings = SpectrumTuningSettings.CreateDefault();
        var candidateLock = new object();
        var candidateSettings = SpectrumTuningSettings.CreateDefault();

        using var baselineService = new SystemAudioSpectrumService();
        using var candidateService = new SystemAudioSpectrumService();
        baselineService.ApplyTuning(baselineSettings);
        candidateService.ApplyTuning(candidateSettings);
        baselineService.Start();
        candidateService.Start();

        using var listener = StartListener(requestedPort, out var boundPort);
        var url = $"http://127.0.0.1:{boundPort}/";

        using var shutdown = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
            try { listener.Stop(); } catch { }
        };
        Console.CancelKeyPress += cancelHandler;

        var clients = new ConcurrentDictionary<Guid, SseClient>();
        var samplerTask = RunSamplerLoopAsync(
            baselineService,
            candidateService,
            baselineSettings,
            () =>
            {
                lock (candidateLock)
                {
                    return candidateSettings.Clone();
                }
            },
            clients,
            shutdown.Token);

        Console.WriteLine($"SPECTRUM_PREVIEW_URL={url}");
        Console.WriteLine($"Spectrum preview server listening at {url} (Ctrl+C to stop).");

        if (openBrowser)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Could not launch browser automatically: {ex.Message}");
            }
        }

        try
        {
            while (!shutdown.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync();
                }
                catch (HttpListenerException) when (shutdown.IsCancellationRequested)
                {
                    break;
                }
                catch (ObjectDisposedException) when (shutdown.IsCancellationRequested)
                {
                    break;
                }

                _ = Task.Run(() => HandleRequestAsync(
                    context,
                    htmlBytes,
                    baselineSettings,
                    () =>
                    {
                        lock (candidateLock)
                        {
                            return candidateSettings.Clone();
                        }
                    },
                    next =>
                    {
                        var normalized = NormalizeTuning(next);
                        lock (candidateLock)
                        {
                            candidateSettings = normalized;
                        }
                        candidateService.ApplyTuning(normalized);
                        return normalized.Clone();
                    },
                    baselineService,
                    candidateService,
                    clients,
                    shutdown.Token));
            }
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            shutdown.Cancel();
            foreach (var client in clients.Values)
            {
                client.Dispose();
            }
            clients.Clear();
            try { await samplerTask; } catch (OperationCanceledException) { }
            baselineService.Stop();
            candidateService.Stop();
        }

        return 0;
    }

    private static HttpListener StartListener(int requestedPort, out int boundPort)
    {
        var candidatePorts = requestedPort == 0
            ? new[] { FindFreePort() }
            : new[] { requestedPort, FindFreePort() };

        Exception? lastError = null;
        foreach (var port in candidatePorts)
        {
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
                boundPort = port;
                return listener;
            }
            catch (HttpListenerException ex)
            {
                lastError = ex;
                listener.Close();
            }
        }

        throw new InvalidOperationException("Failed to bind local preview HTTP listener.", lastError);
    }

    private static int FindFreePort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
        tcp.Stop();
        return port;
    }

    private static byte[] LoadPreviewHtml()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(EmbeddedPageResourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource '{EmbeddedPageResourceName}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Encoding.UTF8.GetBytes(reader.ReadToEnd());
    }

    private static async Task RunSamplerLoopAsync(
        SystemAudioSpectrumService baselineService,
        SystemAudioSpectrumService candidateService,
        SpectrumTuningSettings baselineSettings,
        Func<SpectrumTuningSettings> getCandidateSettings,
        ConcurrentDictionary<Guid, SseClient> clients,
        CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            var baselineBars = baselineService.GetSpectrum();
            var candidateBars = candidateService.GetSpectrum();
            if (clients.IsEmpty)
            {
                continue;
            }

            var diagnostics = candidateService.GetDiagnostics();
            var baselinePeak = ComputePeak(baselineBars);
            var candidatePeak = ComputePeak(candidateBars);
            var payload = JsonSerializer.Serialize(new
            {
                ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                baselineBars,
                candidateBars,
                baselinePeak,
                candidatePeak,
                candidateSettings = getCandidateSettings(),
                baselineSettings,
                diagnostics = new
                {
                    diagnostics.IsAvailable,
                    diagnostics.SampleRate,
                    diagnostics.Channels,
                    diagnostics.Format,
                    diagnostics.InputPeak,
                    diagnostics.LastError
                }
            }, JsonOptions);

            var frameBytes = Encoding.UTF8.GetBytes($"data: {payload}\n\n");
            foreach (var (id, client) in clients)
            {
                if (!client.TryEnqueue(frameBytes))
                {
                    if (clients.TryRemove(id, out var removed))
                    {
                        removed.Dispose();
                    }
                }
            }
        }
    }

    private static float ComputePeak(float[] bars)
    {
        var peak = 0f;
        for (var i = 0; i < bars.Length; i++)
        {
            if (bars[i] > peak)
            {
                peak = bars[i];
            }
        }
        return peak;
    }

    private static async Task HandleRequestAsync(
        HttpListenerContext context,
        byte[] htmlBytes,
        SpectrumTuningSettings baselineSettings,
        Func<SpectrumTuningSettings> getCandidateSettings,
        Func<SpectrumTuningSettings, SpectrumTuningSettings> applyCandidateSettings,
        SystemAudioSpectrumService baselineService,
        SystemAudioSpectrumService candidateService,
        ConcurrentDictionary<Guid, SseClient> clients,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        var response = context.Response;
        var path = request.Url?.AbsolutePath ?? "/";

        try
        {
            if (request.HttpMethod == "GET" && (path == "/" || path == "/index.html"))
            {
                response.StatusCode = 200;
                response.ContentType = "text/html; charset=utf-8";
                response.Headers["Cache-Control"] = "no-store";
                response.ContentLength64 = htmlBytes.Length;
                await response.OutputStream.WriteAsync(htmlBytes, cancellationToken);
                response.Close();
                return;
            }

            if (request.HttpMethod == "GET" && path == "/api/state")
            {
                var diagnostics = candidateService.GetDiagnostics();
                await WriteJsonAsync(response, 200, new
                {
                    baselineSettings,
                    candidateSettings = getCandidateSettings(),
                    diagnostics = new
                    {
                        diagnostics.IsAvailable,
                        diagnostics.SampleRate,
                        diagnostics.Channels,
                        diagnostics.Format,
                        diagnostics.InputPeak,
                        diagnostics.LastError
                    }
                }, cancellationToken);
                return;
            }

            if (request.HttpMethod == "POST" && path == "/api/tuning")
            {
                using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
                var body = await reader.ReadToEndAsync(cancellationToken);
                var incoming = JsonSerializer.Deserialize<SpectrumTuningSettings>(body, JsonOptions);
                if (incoming is null)
                {
                    await WriteJsonAsync(response, 400, new { error = "Invalid tuning payload." }, cancellationToken);
                    return;
                }

                var applied = applyCandidateSettings(incoming);
                await WriteJsonAsync(response, 200, new { candidateSettings = applied }, cancellationToken);
                return;
            }

            if (request.HttpMethod == "POST" && path == "/api/reset")
            {
                var applied = applyCandidateSettings(SpectrumTuningSettings.CreateDefault());
                await WriteJsonAsync(response, 200, new { candidateSettings = applied }, cancellationToken);
                return;
            }

            if (request.HttpMethod == "POST" && path == "/api/retry-capture")
            {
                baselineService.Stop();
                candidateService.Stop();
                baselineService.Start();
                candidateService.Start();
                await WriteJsonAsync(response, 200, new { ok = true }, cancellationToken);
                return;
            }

            if (request.HttpMethod == "GET" && path == "/api/stream")
            {
                response.StatusCode = 200;
                response.ContentType = "text/event-stream; charset=utf-8";
                response.Headers["Cache-Control"] = "no-cache";
                response.Headers["Connection"] = "keep-alive";
                response.SendChunked = true;

                var id = Guid.NewGuid();
                var client = new SseClient(response);
                clients[id] = client;
                try
                {
                    await client.RunWriterAsync(cancellationToken);
                }
                finally
                {
                    if (clients.TryRemove(id, out var removed))
                    {
                        removed.Dispose();
                    }
                }
                return;
            }

            response.StatusCode = 404;
            response.Close();
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            try { response.Abort(); } catch { }
        }
        catch (HttpListenerException)
        {
            try { response.Abort(); } catch { }
        }
        catch (IOException)
        {
            try { response.Abort(); } catch { }
        }
        catch (Exception ex)
        {
            try
            {
                await WriteJsonAsync(response, 500, new { error = ex.Message }, CancellationToken.None);
            }
            catch
            {
                try { response.Abort(); } catch { }
            }
        }
    }

    private static SpectrumTuningSettings NormalizeTuning(SpectrumTuningSettings raw)
    {
        var next = raw.Clone();
        next.SampleWindow = next.SampleWindow <= 768 ? 512 : next.SampleWindow <= 1536 ? 1024 : 2048;
        next.UpdateIntervalMs = Math.Clamp(next.UpdateIntervalMs, 16, 100);
        next.BarCount = Math.Clamp(next.BarCount, SpectrumTuningSettings.MinBarCount, SpectrumTuningSettings.MaxBarCount);
        next.MinFrequency = Math.Clamp(next.MinFrequency, SpectrumTuningSettings.MinimumFrequency, SpectrumTuningSettings.MaximumFrequency - SpectrumTuningSettings.MinimumFrequencySpan);
        next.MaxFrequency = Math.Clamp(next.MaxFrequency, next.MinFrequency + SpectrumTuningSettings.MinimumFrequencySpan, SpectrumTuningSettings.MaximumFrequency);
        next.FrequencyDistributionBias = Math.Clamp(next.FrequencyDistributionBias, -1, 1);
        next.PeakInitial = Math.Clamp(next.PeakInitial, 0.004, 0.2);
        next.PeakDecay = Math.Clamp(next.PeakDecay, 0.85, 0.995);
        next.PeakFloor = Math.Clamp(next.PeakFloor, 0.003, 0.08);
        next.PeakCeiling = Math.Clamp(next.PeakCeiling, next.PeakFloor, 1.0);
        next.NoiseFloor = Math.Clamp(next.NoiseFloor, 0, 0.25);
        next.OutputCurve = Math.Clamp(next.OutputCurve, 0.25, 1.5);
        next.LowBandGain = Math.Clamp(next.LowBandGain, 0.2, 4.0);
        next.BandGainStep = Math.Clamp(next.BandGainStep, -0.05, 0.12);
        next.FrequencyWeightBase = Math.Clamp(next.FrequencyWeightBase, 0.2, 2.5);
        next.FrequencyWeightSlope = Math.Clamp(next.FrequencyWeightSlope, -0.1, 0.2);
        next.BackendAttack = Math.Clamp(next.BackendAttack, 0.05, 1.0);
        next.BackendRelease = Math.Clamp(next.BackendRelease, 0.02, 1.0);
        next.FrontendRise = Math.Clamp(next.FrontendRise, 0.02, 1.0);
        next.FrontendFall = Math.Clamp(next.FrontendFall, 0.02, 1.0);
        next.MinBarHeight = Math.Clamp(next.MinBarHeight, 1, 18);
        next.BarHeightRange = Math.Clamp(next.BarHeightRange, 2, 40);
        next.BarOpacity = Math.Clamp(next.BarOpacity, 0.2, 1.0);
        return next;
    }

    private static async Task WriteJsonAsync(
        HttpListenerResponse response,
        int statusCode,
        object payload,
        CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        response.StatusCode = statusCode;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers["Cache-Control"] = "no-store";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, cancellationToken);
        response.Close();
    }

    private sealed class SseClient : IDisposable
    {
        private readonly HttpListenerResponse _response;
        private readonly SemaphoreSlim _signal = new(0, 1);
        private byte[]? _latestFrame;
        private volatile bool _disposed;

        public SseClient(HttpListenerResponse response)
        {
            _response = response;
        }

        public bool TryEnqueue(byte[] frame)
        {
            if (_disposed)
            {
                return false;
            }

            Interlocked.Exchange(ref _latestFrame, frame);
            if (_signal.CurrentCount == 0)
            {
                try { _signal.Release(); } catch (SemaphoreFullException) { } catch (ObjectDisposedException) { return false; }
            }
            return true;
        }

        public async Task RunWriterAsync(CancellationToken cancellationToken)
        {
            while (!_disposed && !cancellationToken.IsCancellationRequested)
            {
                await _signal.WaitAsync(cancellationToken);
                var frame = Interlocked.Exchange(ref _latestFrame, null);
                if (frame is null)
                {
                    continue;
                }

                await _response.OutputStream.WriteAsync(frame, cancellationToken);
                await _response.OutputStream.FlushAsync(cancellationToken);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try { _response.OutputStream.Close(); } catch { }
            try { _response.Close(); } catch { }
            _signal.Dispose();
        }
    }
}
