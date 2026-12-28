using System.Net.Sockets;

namespace AtisApp.Core.Playback;

/// <summary>Reads both COM radios from a running flight simulator. Connects by itself and again after the simulator restarts.</summary>
public abstract class SimulatorLink : IDisposable
{
    readonly CancellationTokenSource stop = new();
    volatile IReadOnlyList<RadioState> radios = [];
    volatile string problem = "";
    Task run = Task.CompletedTask;

    public abstract string Name { get; }
    /// <summary>COM1 and COM2, or nothing while the simulator is not running.</summary>
    public IReadOnlyList<RadioState> Radios => radios;
    /// <summary>Why the simulator is running but cannot be read.</summary>
    public string Problem => problem;
    protected virtual TimeSpan RetryAfter => TimeSpan.FromSeconds(3);

    public void Start() => run = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            try { await ReadAsync(r => { radios = r; problem = ""; }, stop.Token); }
            catch (UnauthorizedAccessException) { problem = Name + " runs as administrator, so this app must too."; }
            catch (Exception e) when (e is IOException or SocketException or TimeoutException or OperationCanceledException) { }
            catch (InvalidDataException e) { problem = Name + ": " + e.Message; }
            radios = [];
            try { await Task.Delay(RetryAfter, stop.Token); } catch (OperationCanceledException) { }
        }
    });

    /// <summary>Connects and reports the radios until the connection ends.</summary>
    protected abstract Task ReadAsync(Action<IReadOnlyList<RadioState>> report, CancellationToken cancel);

    /// <summary>Simulators write 118.275 MHz also as 118275 kHz or 118275000 Hz.</summary>
    protected static double ToMhz(double value)
    {
        while (value > 1000) value /= 10;
        return Math.Round(value, 4);
    }

    public void Dispose()
    {
        stop.Cancel();
        run.Wait(TimeSpan.FromSeconds(2));
        GC.SuppressFinalize(this);
    }
}
