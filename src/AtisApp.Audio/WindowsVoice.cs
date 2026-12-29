using System.Speech.AudioFormat;
using System.Speech.Synthesis;

namespace AtisApp.Audio;

/// <summary>Speech from the voices installed in Windows. Works offline.</summary>
public static class WindowsVoice
{
    public const int Rate = 22050;

    /// <param name="icao">US airports get an American voice, others a British one, when installed.</param>
    public static float[] Speak(string text, string icao)
    {
        bool american = icao.StartsWith('K') || icao.StartsWith('P');
        using var s = new SpeechSynthesizer { Rate = american ? 1 : 0 };
        var voices = s.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo).OfType<VoiceInfo>()
            .Where(v => v.Culture?.TwoLetterISOLanguageName == "en").ToList();
        if (voices.Count == 0) throw new InvalidOperationException("Windows has no English voice installed.");
        string accent = american ? "en-US" : "en-GB";
        s.SelectVoice((voices.FirstOrDefault(v => v.Culture?.Name == accent) ?? voices[0]).Name!);
        using var data = new MemoryStream();
        s.SetOutputToAudioStream(data, new SpeechAudioFormatInfo(Rate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
        s.Speak(text);
        var bytes = data.ToArray();
        var samples = new float[bytes.Length / 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
        return samples;
    }
}
