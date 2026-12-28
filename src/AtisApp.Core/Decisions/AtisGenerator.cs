using System.Text.RegularExpressions;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

/// <summary>Writes an ATIS from a METAR. Weather is copied, never estimated; anything it does not understand is left out.
/// The order follows FAA JO 7110.65 paragraph 2-9-3 in the US style and ICAO Annex 11 (in Europe SERA.9010) elsewhere.</summary>
public partial class AtisGenerator
{
    readonly Dictionary<string, (DateTime MetarTime, char Letter)> letters = [];

    /// <param name="approach">"ILS" and similar, null when it is not known.</param>
    /// <param name="askToReport">False when a controller is online: our letter would only confuse them.</param>
    public string Write(Metar metar, RunwayChoice runway, string? approach = null, double variation = 0, bool askToReport = true)
    {
        char letter = NextLetter(metar);
        string runways = string.Join(" AND ", runway.Runways);
        string start = $"{metar.Icao} ATIS INFO {letter} {metar.Time:HHmm}Z. ", weather = Weather(metar.Text, variation) + ". ";
        bool known = runway.Basis != RunwayBasis.None;
        if (IsAmerican(metar.Text))
        {
            string storms = string.Concat(Storms(metar.Text).Select(s => s + ". "));
            string use = !known ? "" : approach != null ? $"{approach} RWY {runways} APCH IN USE. LDG RWY {runways}. " : $"RWY IN USE {runways}. ";
            return $"{start}{weather}{storms}{use}{(askToReport ? $"ADVS ON INITIAL CTC YOU HAVE INFO {letter}." : "")}".TrimEnd();
        }
        return $"{start}{(known ? (approach != null ? approach + " APCH. " : "") + $"RWY IN USE {runways}. " : "")}{weather}{(askToReport ? $"ACK INFO {letter} ON FIRST CTC." : "")}".TrimEnd();
    }

    /// <summary>The US, Canada and Mexico report miles and inches.</summary>
    static bool IsAmerican(string metar) => American().IsMatch(CurrentWeather(metar));

    /// <summary>Lightning and storm clouds from the remarks. The FAA wants them in every ATIS.</summary>
    public static IEnumerable<string> Storms(string metar) =>
        metar.Split(" RMK ") is [_, var remarks, ..] ? StormRemark().Matches(remarks).Select(m => LightningType().Replace(m.Value, "LTG")).Distinct() : [];

    /// <summary>To the nearest ten degrees, the way it is spoken. North is 360.</summary>
    static string ToMagnetic(string direction, double variation) =>
        (((int)Math.Round((int.Parse(direction) - variation) / 10, MidpointRounding.AwayFromZero) + 71) % 36 * 10 + 10).ToString("000");

    /// <summary>Codes in the report that mean something but are not read, for example a misspelled cloud.</summary>
    public static IEnumerable<string> NotUnderstood(string metar) => CurrentWeather(metar).Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(t => !Harmless().IsMatch(t) && (VariableDirection().IsMatch(t) ? !Weather(metar).Contains(t) : Weather(t).Length == 0));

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

    /// <param name="variation">Turns the wind from true to magnetic directions.</param>
    public static string Weather(string metar, double variation = 0)
    {
        var result = new List<string>();
        string[] tokens = CurrentWeather(metar).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            string t = tokens[i].TrimEnd('/', '=', ':');
            if (VariableDirection().IsMatch(t) && (result.Count == 0 || !result[^1].EndsWith("KT") && !result[^1].EndsWith("MPS"))) continue;   // means nothing without the wind
            if (t.Length == 1 && char.IsDigit(t[0]) && i + 1 < tokens.Length && Fraction().IsMatch(tokens[i + 1])) result.Add($"{t} {tokens[++i]}");
            else if (Direction().Match(t) is { Success: true } d && variation != 0) result.Add(ToMagnetic(d.Groups[1].Value, variation) + (d.Groups[2].Value is ['V', ..] v2 ? "V" + ToMagnetic(v2[1..], variation) : d.Groups[2].Value));
            else if (Copied().IsMatch(t)) result.Add(t);
            else if (Meters().Match(t) is { Success: true } v) result.Add(v.Groups[1].Value == "9999" ? "VIS 10KM" : $"VIS {int.Parse(v.Groups[1].Value)}M");
            else if (Kilometers().IsMatch(t)) result.Add("VIS " + t);
            else if (Rvr().Match(t) is { Success: true } r)
                result.Add($"RVR RWY {r.Groups[1].Value} {(r.Groups[2].Value == "P" ? "MORE THAN " : r.Groups[2].Value == "M" ? "LESS THAN " : "")}{int.Parse(r.Groups[3].Value)}{(r.Groups[4].Success ? "FT" : "M")}");
            else if (AtisSpeech.WeatherWords(t) != null) result.Add(t);
        }
        return string.Join(" ", result);
    }

    // A wind that is not calm, or "200V270"
    [GeneratedRegex(@"^(\d{3})(V\d{3}|(?!00+(?:KT|MPS))\d{2,3}(?:G\d{2,3})?(?:KT|MPS))$")]
    private static partial Regex Direction();
    [GeneratedRegex(@"\dSM\b|\bA\d{4}\b(?!.*\bQ\d{4})(?<!\bQ\d{4}.*)")]
    private static partial Regex American();
    [GeneratedRegex(@"\b(?:(?:(?:OCNL|FRQ|CONS) )?LTG(?:IC|CC|CG|CA)*|CB|TCU) (?:DSNT|OHD|VC)(?: (?:ALQDS|(?:N|NE|E|SE|S|SW|W|NW)(?:-(?:N|NE|E|SE|S|SW|W|NW))?(?: AND (?:N|NE|E|SE|S|SW|W|NW)(?:-(?:N|NE|E|SE|S|SW|W|NW))?)*))?\b")]
    private static partial Regex StormRemark();
    [GeneratedRegex(@"LTG(?:IC|CC|CG|CA)+")]
    private static partial Regex LightningType();
    // Automatic, corrected, military colours, missing values, whole miles before a fraction
    [GeneratedRegex(@"^(?:AUTO|COR|RTD|CC[A-Z]|NIL|[/Q=$.]+|\d|(?:BLU|WHT|GRN|YLO|AMB|RED)\+?.*)$")]
    private static partial Regex Harmless();
    [GeneratedRegex(@"\b(?:RMK|TEMPO|BECMG|INTER|PROB\d\d)\b")]
    private static partial Regex Forecast();
    [GeneratedRegex(@"^(?:(?:\d{3}|VRB)\d{2,3}(?:G\d{2,3})?(?:KT|MPS)|\d{3}V\d{3}|CAVOK|(?:FEW|SCT|BKN|OVC|VV)\d{3}(?:CB|TCU)?|CLR|SKC|NSC|NCD|M?\d{2}/M?\d{2}|[AQ]\d{4}|NOSIG|M?\d{1,2}(?:/\d{1,2})?SM)$")]
    private static partial Regex Copied();
    [GeneratedRegex(@"^\d/\d{1,2}SM$")]
    private static partial Regex Fraction();
    [GeneratedRegex(@"^(\d{4})(?:NDV)?$")]
    private static partial Regex Meters();
    [GeneratedRegex(@"^\d{3}V\d{3}$")]
    private static partial Regex VariableDirection();
    [GeneratedRegex(@"^\d{1,2}KM$")]
    private static partial Regex Kilometers();
    [GeneratedRegex(@"^R(\d{2}[LRC]?)/([PM]?)(\d{4})(?:V[PM]?\d{4})?(FT)?/?[UDN]?$")]
    private static partial Regex Rvr();
}
