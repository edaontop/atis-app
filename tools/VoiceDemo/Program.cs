using AtisApp.Core;
using System;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;

// VoiceDemo <atis.txt> <airport name>                              prints the spoken text
// VoiceDemo <atis.txt> <airport name> <out.wav> <voice> <rate> <noise> [signal from] [signal to]   also records it
static class VoiceDemo
{
    static void Main(string[] a)
    {
        string text = AtisSpeech.ToSpeech(File.ReadAllText(a[0]), a[1]);
        Console.WriteLine(text);
        if (a.Length < 6) return;
        string clean = Path.GetTempFileName();
        using (var s = new SpeechSynthesizer())
        {
            s.SelectVoice(a[3]);
            s.Rate = int.Parse(a[4]);
            s.SetOutputToWaveFile(clean, new SpeechAudioFormatInfo(22050, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            s.Speak(text);
        }
        RadioEffect.Apply(clean, a[2], Number(a, 5), Number(a, 6), Number(a, 7));
        File.Delete(clean);
    }

    static double Number(string[] a, int i)
    {
        return a.Length > i ? double.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture) : 1;
    }
}
