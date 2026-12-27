using System;
using System.IO;

namespace AtisApp.Core;

/// <summary>Makes clean speech sound like an aircraft VHF AM radio. Works on 16-bit mono WAV files.</summary>
public static class RadioEffect
{
    /// <param name="noise">Hiss level, 0 = none, 0.02 = clean signal, 0.05 = weak signal.</param>
    /// <param name="from">Signal at the start, 1 = clear, 0 = out of range (see RadioRange).</param>
    /// <param name="to">Signal at the end.</param>
    public static void Apply(string input, string output, double noise, double from = 1, double to = 1)
    {
        int rate;
        double[] voice = Read(input, out rate);
        int lead = (int)(rate * 0.35), tail = (int)(rate * 0.6);
        var x = new double[lead + voice.Length + tail];
        double peak = 1e-9;
        foreach (double v in voice) peak = Math.Max(peak, Math.Abs(v));

        var random = new Random(1);
        double fading = 0;
        for (int i = 0; i < x.Length; i++)
        {
            int j = i - lead;
            double v = j >= 0 && j < voice.Length ? voice[j] / peak : 0;
            v = Math.Tanh(v * 2.2) * 0.8;                              // overdriven transmitter
            double signal = from + (to - from) * i / x.Length, lost = 1 - signal;
            fading += (random.NextDouble() * 2 - 1 - fading) * 6.0 / rate;   // slow random flutter
            double voiceLevel = Math.Max(0, Math.Min(1, signal * 2.5 + fading * 25 * lost));
            double hiss = noise * 2.5 + lost * lost * 0.7;
            double squelch = Math.Min(1, signal / 0.06);               // the receiver mutes when nothing is left
            x[i] = (v * voiceLevel + (random.NextDouble() * 2 - 1) * hiss) * squelch;
        }
        // Aviation voice channels carry roughly 300-3000 Hz
        for (int pass = 0; pass < 2; pass++) { Filter(x, rate, 320, true); Filter(x, rate, 2900, false); }

        double max = 1e-9;
        foreach (double v in x) max = Math.Max(max, Math.Abs(v));
        int fade = rate / 200;
        for (int i = 0; i < x.Length; i++)
        {
            double edge = Math.Min(1.0, Math.Min(i, x.Length - 1 - i) / (double)fade);
            x[i] = x[i] / max * 0.85 * edge;
        }
        Write(output, x, rate);
    }

    // Second-order Butterworth filter
    static void Filter(double[] x, int rate, double hz, bool high)
    {
        double w = 2 * Math.PI * hz / rate, c = Math.Cos(w), a = Math.Sin(w) / Math.Sqrt(2), n = 1 + a;
        double b1 = (high ? -(1 + c) : 1 - c) / n, b0 = Math.Abs(b1) / 2, a1 = -2 * c / n, a2 = (1 - a) / n;
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double y = b0 * x[i] + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x[i]; y2 = y1; y1 = y; x[i] = y;
        }
    }

    static double[] Read(string path, out int rate)
    {
        using (var r = new BinaryReader(File.OpenRead(path)))
        {
            r.ReadBytes(12);
            rate = 0;
            while (true)
            {
                string id = new string(r.ReadChars(4));
                int size = r.ReadInt32();
                if (id == "fmt ")
                {
                    short format = r.ReadInt16(), channels = r.ReadInt16();
                    rate = r.ReadInt32(); r.ReadBytes(6);
                    if (format != 1 || channels != 1 || r.ReadInt16() != 16) throw new InvalidDataException("Expected 16-bit mono PCM");
                    r.ReadBytes(size - 16);
                }
                else if (id == "data")
                {
                    var d = new double[size / 2];
                    for (int i = 0; i < d.Length; i++) d[i] = r.ReadInt16() / 32768.0;
                    return d;
                }
                else r.ReadBytes(size);
            }
        }
    }

    static void Write(string path, double[] x, int rate)
    {
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write("RIFF".ToCharArray()); w.Write(36 + x.Length * 2); w.Write("WAVEfmt ".ToCharArray());
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(x.Length * 2);
            foreach (double v in x) w.Write((short)(Math.Max(-1, Math.Min(1, v)) * 32767));
        }
    }
}
