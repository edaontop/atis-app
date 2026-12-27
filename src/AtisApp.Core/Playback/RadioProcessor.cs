namespace AtisApp.Core.Playback;

/// <summary>Turns clean speech into aircraft VHF radio sound, one sample at a time.</summary>
public class RadioProcessor(int rate, double noise)
{
    readonly Random random = new(1);
    // Aviation voice channels carry roughly 300-3000 Hz
    readonly Filter[] filters = [new(rate, 320, true), new(rate, 2900, false), new(rate, 320, true), new(rate, 2900, false)];
    double fading;

    /// <param name="voice">Speech from -1 to 1, or 0 during a pause.</param>
    /// <param name="signal">1 = clear, 0 = out of range (see <see cref="RadioRange"/>).</param>
    public double Process(double voice, double signal)
    {
        double lost = 1 - signal;
        fading += (random.NextDouble() * 2 - 1 - fading) * 6.0 / rate;          // slow random flutter
        double level = Math.Clamp(signal * 2.5 + fading * 25 * lost, 0, 1);
        double hiss = noise * 2.5 + lost * lost * 0.7;
        double squelch = Math.Min(1, signal / 0.06);                            // the receiver mutes when nothing is left
        double x = (Math.Tanh(voice * 2.2) * 0.8 * level + (random.NextDouble() * 2 - 1) * hiss) * squelch;
        foreach (var f in filters) x = f.Next(x);
        return x;
    }

    // Second-order Butterworth filter
    class Filter
    {
        readonly double b0, b1, a1, a2;
        double x1, x2, y1, y2;

        public Filter(int rate, double hz, bool high)
        {
            double w = 2 * Math.PI * hz / rate, c = Math.Cos(w), a = Math.Sin(w) / Math.Sqrt(2), n = 1 + a;
            b1 = (high ? -(1 + c) : 1 - c) / n;
            b0 = Math.Abs(b1) / 2;
            a1 = -2 * c / n;
            a2 = (1 - a) / n;
        }

        public double Next(double x)
        {
            double y = b0 * x + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
            (x2, x1, y2, y1) = (x1, x, y1, y);
            return y;
        }
    }
}
