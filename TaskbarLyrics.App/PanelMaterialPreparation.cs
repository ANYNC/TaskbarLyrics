using System.Runtime.InteropServices;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal static class PanelMaterialPreparation
{
    internal enum Result { Ready, Failed, TimedOut }

    internal static void DisableInput(IFloatingPanelMaterial material) => EnableWindow(material.Handle, false);

    internal static async Task<Result> PrepareAsync(IFloatingPanelMaterial material, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(250));
        try
        {
            await material.PrepareAsync(deadline.Token).WaitAsync(deadline.Token);
            token.ThrowIfCancellationRequested();
            return Result.Ready;
        }
        catch (Exception ex) when (ex is OperationCanceledException or COMException or InvalidOperationException or NotSupportedException)
        {
            token.ThrowIfCancellationRequested();
            Log.Diagnostic("CONTROL_PANEL", $"Material preparation unavailable; using themed fallback: {ex.GetType().Name}");
            return ex is OperationCanceledException ? Result.TimedOut : Result.Failed;
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnableWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool enabled);
}
