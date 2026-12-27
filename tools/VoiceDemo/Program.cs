using System.Globalization;
using AtisApp.Audio;
using AtisApp.Core;
using AtisApp.Core.Playback;
using NAudio.Wave;

// VoiceDemo <atis.txt> <ICAO> <airport name> [out.wav] [signal from] [signal to]
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string text = AtisSpeech.ToSpeech(File.ReadAllText(args[0]), args[2]);
Console.WriteLine(text);
if (args.Length < 4) return;

double from = args.Length > 4 ? double.Parse(args[4]) : 1, to = args.Length > 5 ? double.Parse(args[5]) : from;
var speech = WindowsVoice.Speak(text, args[1]);
var broadcast = new LoopingBroadcast(WindowsVoice.Rate, 0.025) { Signal = from };
broadcast.Play(speech);
using var file = new WaveFileWriter(args[3], new WaveFormat(WindowsVoice.Rate, 16, 1));
var block = new float[WindowsVoice.Rate / 10];
for (int done = 0; done < speech.Length + WindowsVoice.Rate; done += block.Length)
{
    broadcast.Signal = from + (to - from) * Math.Min(1, done / (double)speech.Length);
    broadcast.Read(block);
    file.WriteSamples(block, 0, block.Length);
}
