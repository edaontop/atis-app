using System.Text.RegularExpressions;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

/// <summary>Writes an ATIS from a METAR. Weather is copied, never estimated; anything it does not understand is left out.</summary>
public partial class AtisGenerator
{
    readonly Dictionary<string, (DateTime MetarTime, char Letter)> letters = [];

    /// <param name="approach">"ILS" and similar, null when it is not known.</param>
    public string Write(Metar metar, RunwayChoice runway, string? approach = null)
    {
        char letter = NextLetter(metar);
        string runways = string.Join(" AND ", runway.Runways);
        string runwayText = runway.Basis == RunwayBasis.None ? "" : $"RWY IN USE {runways}. {(approach != null ? approach + " APCH. " : "")}";
        return $"{metar.Icao} ATIS INFO {letter} {metar.Time:HHmm}Z. {runwayText}{Weather(metar.Text)}. ADVS YOU HAVE INFO {letter}.";
    }

    public static char LetterIn(string text) => text.Split(" INFO ")[1][0];

    // The letter moves by one with every new METAR
    char NextLetter(Metar metar)
    {
        if (!letters.TryGetValue(metar.Icao, out var last))
            last = (metar.Time, (char)('A' + (int)(metar.Time.TimeOfDay.TotalMinutes / 30) % 26));
        else if (metar.Time > last.MetarTime)
            last = (metar.Time, last.Letter == 'Z' ? 'A' : (char)(last.Letter + 1));
        letters[metar.Icao] = last;
        return last.Letter;
    }

    /// <summary>The report without the forecast and the remarks.</summary>
    public static string CurrentWeather(string metar) => Forecast().Split(metar)[0];

    public static string Weather(string metar)
    {
        var result = new List<string>();
        string[] tokens = CurrentWeather(metar).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            string t = tokens[i].TrimEnd('/', '=');
            if (t.Length == 1 && char.IsDigit(t[0]) && i + 1 < tokens.Length && Fraction().IsMatch(tokens[i + 1])) result.Add($"{t} {tokens[++i]}");
            else if (Copied().IsMatch(t)) result.Add(t);
            else if (Meters().Match(t) is { Success: true } v) result.Add(v.Groups[1].Value == "9999" ? "VIS 10KM" : $"VIS {int.Parse(v.Groups[1].Value)}M");
            else if (Rvr().Match(t) is { Success: true } r)
                result.Add($"RVR RWY {r.Groups[1].Value} {(r.Groups[2].Value == "P" ? "MORE THAN " : r.Groups[2].Value == "M" ? "LESS THAN " : "")}{int.Parse(r.Groups[3].Value)}{(r.Groups[4].Success ? "FT" : "M")}");
            else if (AtisSpeech.WeatherWords(t) != null) result.Add(t);
        }
        return string.Join(" ", result);
    }

    [GeneratedRegex(@"\b(?:RMK|TEMPO|BECMG|INTER|PROB\d\d)\b")]
    private static partial Regex Forecast();
    [GeneratedRegex(@"^(?:(?:\d{3}|VRB)\d{2,3}(?:G\d{2,3})?(?:KT|MPS)|\d{3}V\d{3}|CAVOK|(?:FEW|SCT|BKN|OVC|VV)\d{3}(?:CB|TCU)?|CLR|SKC|NSC|NCD|M?\d{2}/M?\d{2}|[AQ]\d{4}|NOSIG|M?\d{1,2}(?:/\d{1,2})?SM)$")]
    private static partial Regex Copied();
    [GeneratedRegex(@"^\d/\d{1,2}SM$")]
    private static partial Regex Fraction();
    [GeneratedRegex(@"^(\d{4})(?:NDV)?$")]
    private static partial Regex Meters();
    [GeneratedRegex(@"^R(\d{2}[LRC]?)/([PM]?)(\d{4})(?:V[PM]?\d{4})?(FT)?/?[UDN]?$")]
    private static partial Regex Rvr();
}
