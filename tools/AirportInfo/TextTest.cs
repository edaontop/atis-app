using System.Text.RegularExpressions;
using AtisApp.Core;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

/// <summary>Writes an ATIS, looks for anything odd in it, then breaks it on purpose to see that the guard notices.</summary>
class TextTest(AtisDecider decider)
{
    readonly Random random = new(1);
    readonly Dictionary<string, int> refused = [], ignored = [], words = [], missed = [];
    readonly Dictionary<string, string> examples = [];
    int broken, caught;

    public int Written { get; private set; }
    public int Silent { get; private set; }
    /// <summary>Refusals by the guard and odd words. Broken reports are not our problem.</summary>
    public List<string> Problems { get; } = [];

    /// <returns>What would be said, null when silent.</returns>
    public string? Run(Airport airport, Metar metar, DateTime now)
    {
        var report = new AirportReport(airport, new NetworkAirport([], []), metar, [], null, []);
        var d = decider.Decide(report, AtisKind.Combined, new DecisionOptions(), now);
        if (d.Outcome == Outcome.Silent)
        {
            Silent++;
            string reason = Regex.Replace(d.Reason, @"-?\d+|""[^""]*""", "#");
            Count(refused, reason, metar);
            if (d.Reason.Contains("safety check")) Problems.Add($"{airport.Icao} {d.Reason} {metar.Text}");
            return null;
        }
        Written++;
        foreach (string token in AtisGenerator.CurrentWeather(metar.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (AtisGenerator.Weather(token).Length == 0 && token.Any(char.IsLetterOrDigit)) Count(ignored, Regex.Replace(token, @"\d", "#"), metar);
        string speech = AtisSpeech.ToSpeech(d.Text, "airport");
        foreach (string word in Regex.Split(speech.ToLowerInvariant(), "[^a-z0-9-]+")) if (word.Length > 0) Count(words, word, metar);
        foreach (string odd in Odd(speech)) Problems.Add($"{airport.Icao} \"{odd}\" {metar.Text}");

        // Change one digit of the finished text
        int start = d.Text.IndexOf(" INFO ");
        var digits = Enumerable.Range(start, d.Text.Length - start).Where(i => char.IsDigit(d.Text[i])).ToList();
        int at = digits[random.Next(digits.Count)];
        string bad = d.Text[..at] + (char)('0' + (d.Text[at] - '0' + random.Next(1, 10)) % 10) + d.Text[(at + 1)..];
        var runways = Regex.Match(d.Text, @"(?:RWY IN USE|LDG RWY) ([^.]+)\.") is { Success: true } used ? used.Groups[1].Value.Split(" AND ") : [];
        broken++;
        if (AtisGuard.CheckGenerated(bad, AtisSpeech.ToSpeech(bad, ""), metar, airport, runways) != null) caught++;
        else if (Problems.Count < 200) Problems.Add($"NOT CAUGHT {d.Text} -> {bad}");
        return speech;
    }

    /// <summary>Digits, or abbreviations that would be spelled letter by letter.</summary>
    public static IEnumerable<string> Odd(string speech)
    {
        const string Known = "i l s|r n p|q n h|a t c|v o r|d m e|m s l|a g l|g l s|n d b|v f r|i f r|u t c|g p s|p r m";
        string plain = Regex.Replace(speech, $@"\b(?:{Known})\b", " ", RegexOptions.IgnoreCase);
        return Regex.Matches(plain, @"\S*\d\S*|\b[a-z](?: [a-z]\b)+").Select(m => m.Value).Distinct();
    }

    void Count(Dictionary<string, int> list, string key, Metar metar)
    {
        list[key] = list.GetValueOrDefault(key) + 1;
        examples.TryAdd(key, $"{metar.Icao} {metar.Text}");
    }

    public void Print()
    {
        Console.WriteLine($"\n{Written} texts written, {Silent} reports refused");
        foreach (var r in refused.OrderByDescending(r => r.Value).Take(12)) Console.WriteLine($"{r.Value,8}  {r.Key}   e.g. {examples[r.Key]}");
        Console.WriteLine($"Broken on purpose: {broken}, stopped by the guard: {caught}");
        Console.WriteLine($"Problems: {Problems.Count}");
        foreach (string p in Problems.Take(25)) Console.WriteLine("  " + p);
        Console.WriteLine("Left out, not understood:");
        foreach (var i in ignored.OrderByDescending(i => i.Value).Take(40)) Console.WriteLine($"{i.Value,8}  {i.Key,-16} {examples[i.Key]}");
        Console.WriteLine($"All {words.Count} words said: {string.Join(' ', words.OrderByDescending(w => w.Value).Select(w => w.Key))}");
    }
}
