using System.IO;
using System.IO.Pipes;
using System.Diagnostics;

namespace EXPC.IPBanManager.App;

// The existing global mutex owns operations; this pipe only requests activation, never mutation.
public sealed class ActivationRelay : IDisposable
{
    private static string PipeName => "EXPC.IPBanManager.Activate." + Process.GetCurrentProcess().SessionId;
    private readonly CancellationTokenSource lifetime = new();
    public ActivationRelay(Action activate) => _ = ListenAsync(activate);
    private async Task ListenAsync(Action activate)
    {
        while (!lifetime.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(lifetime.Token);
                byte[] payload = new byte[1];
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); timeout.CancelAfter(TimeSpan.FromSeconds(2));
                if (await pipe.ReadAsync(payload, timeout.Token) == 1 && payload[0] == 1) activate();
            }
            catch (OperationCanceledException) { }
            catch (IOException) { if (!lifetime.IsCancellationRequested) await Task.Delay(250); }
            catch (UnauthorizedAccessException) { return; }
        }
    }
    public static bool ActivateExisting()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(1500); pipe.WriteByte(1); pipe.Flush(); return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }
    public void Dispose() => lifetime.Cancel();
}
