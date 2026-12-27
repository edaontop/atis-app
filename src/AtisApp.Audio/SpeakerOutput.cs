using AtisApp.Core.Playback;
using NAudio.Wave;

namespace AtisApp.Audio;

/// <summary>Plays the broadcast on the default sound device.</summary>
public sealed class SpeakerOutput(Func<double> startAt) : IBroadcastOutput, ISampleProvider, IDisposable
{
    readonly LoopingBroadcast broadcast = new(WindowsVoice.Rate, noise: 0.025);
    WaveOut? device;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(WindowsVoice.Rate, 1);
    public double Signal { set => broadcast.Signal = value; }
    public double Volume { set => broadcast.Volume = value; }

    public async Task PlayAsync(string speech, string icao, CancellationToken cancel)
    {
        var samples = await Task.Run(() => WindowsVoice.Speak(speech, icao), cancel);
        cancel.ThrowIfCancellationRequested();
        broadcast.Play(samples, startAt());
        if (device != null) return;
        device = new WaveOut();
        device.Init(this);
        device.Play();
    }

    public void Stop() => broadcast.Stop();

    public int Read(Span<float> buffer)
    {
        broadcast.Read(buffer);
        return buffer.Length;
    }

    public void Dispose() => device?.Dispose();
}
