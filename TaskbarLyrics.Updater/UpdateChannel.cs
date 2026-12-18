using System.Diagnostics;
using System.IO.Pipes;
using System.Text;

namespace TaskbarLyrics.Updates;

// Separate, authenticated sessions for preparation and first startup. Fixed-length
// frames make a partial write, unexpected version or closed peer a failed handoff.
public static class UpdateChannel
{
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    public static NamedPipeServerStream Listen(string session, string phase) =>
        new($"TaskbarLyrics.Update.{phase}.{session}", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, Options);

    public static async Task AcceptAsync(NamedPipeServerStream server, Process peer, CancellationToken token)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        var exited = peer.WaitForExitAsync(wait.Token);
        var connected = server.WaitForConnectionAsync(wait.Token);
        try
        {
            if (await Task.WhenAny(exited, connected).ConfigureAwait(false) == exited)
                throw new IOException("Update peer exited before connecting.");
            await connected.ConfigureAwait(false);
            UpdatePipeIdentity.RequireClient(server, peer.Id);
        }
        finally
        {
            await wait.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(exited, connected).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public static async Task<NamedPipeClientStream> ConnectAsync(string session, string phase, int pid, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", $"TaskbarLyrics.Update.{phase}.{session}", PipeDirection.InOut, Options);
        try
        {
            await pipe.ConnectAsync(10000, token).ConfigureAwait(false);
            UpdatePipeIdentity.RequireServer(pipe, pid);
            return pipe;
        }
        catch { pipe.Dispose(); throw; }
    }

    public static ValueTask SendAsync(Stream stream, string message, CancellationToken token) =>
        stream.WriteAsync(Encoding.UTF8.GetBytes(message + "\n"), token);

    public static async Task WaitUntilPreparedAsync(Stream stream, CancellationToken token)
    {
        var reply = new byte["prepared\n"u8.Length];
        await stream.ReadExactlyAsync(reply, token).ConfigureAwait(false);
        if (reply.AsSpan().SequenceEqual("no-space\n"u8))
            throw new IOException("Insufficient space for update.", unchecked((int)0x80070070));
        if (!reply.AsSpan().SequenceEqual("prepared\n"u8))
            throw new InvalidDataException("Invalid preparation result.");
    }

    public static async Task ExpectAsync(Stream stream, string message, CancellationToken token)
    {
        var expected = Encoding.UTF8.GetBytes(message + "\n");
        var actual = new byte[expected.Length];
        await stream.ReadExactlyAsync(actual, token).ConfigureAwait(false);
        if (!expected.AsSpan().SequenceEqual(actual)) throw new InvalidDataException("Unexpected update response.");
    }
}
