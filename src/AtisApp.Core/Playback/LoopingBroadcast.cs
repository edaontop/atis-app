namespace AtisApp.Core.Playback;

/// <summary>An endless ATIS broadcast: speech, a pause, speech again. New information starts with the next round.</summary>
public class LoopingBroadcast(int rate, double noise)
{
    static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);

    readonly object gate = new();
    readonly RadioProcessor radio = new(rate, noise);
    float[]? current, next;
    int position;
    double signal, volume;

    /// <summary>1 = clear, 0 = out of range.</summary>
    public double Signal { get; set; } = 1;
    public double Volume { get; set; } = 1;
    public bool IsPlaying { get { lock (gate) return current != null; } }

    /// <param name="startAt">Where to join, 0 to 1. A real broadcast is usually already running when you tune in.</param>
    public void Play(float[] speech, double startAt = 0)
    {
        float peak = speech.Length == 0 ? 0 : speech.Max(Math.Abs);
        var level = peak == 0 ? speech : speech.Select(s => s / peak).ToArray();
        lock (gate)
        {
            if (current != null) { next = level; return; }
            current = level;
            position = (int)(level.Length * Math.Clamp(startAt, 0, 1));
        }
    }

    public void Stop()
    {
        lock (gate) (current, next) = (null, null);
    }

    public void Read(Span<float> output)
    {
        lock (gate)
        {
            int pause = (int)(rate * Pause.TotalSeconds);
            for (int i = 0; i < output.Length; i++)
            {
                // Move smoothly to new values, otherwise the sound clicks
                volume += (Volume - volume) * 0.002;
                signal += (Signal - signal) * 0.0005;
                if (current == null) { output[i] = 0; continue; }
                double voice = position < current.Length ? current[position] : 0;
                output[i] = (float)Math.Clamp(radio.Process(voice, signal) * volume, -1, 1);
                if (++position < current.Length + pause) continue;
                position = 0;
                if (next != null) (current, next) = (next, null);
            }
        }
    }
}
