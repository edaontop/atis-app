using System.Text.RegularExpressions;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

/// <summary>Writes an ATIS from a METAR, in the order of FAA JO 7110.65 2-9-3 or ICAO Annex 11 (SERA.9010).
/// Codes it does not know are left out.</summary>
public partial class AtisGenerator
{
    readonly Dictionary<string, (DateTime MetarTime, char Letter)> letters = [];

    /// <param name="approach">"ILS" and similar, null when it is not known.</param>
    /// <param name="askToReport">False when a controller is online, who does not know our letter.</param>
    public string Write(Metar metar, RunwayChoice runway, string? approach = null, double variation = 0, bool askToReport = true)
    {
        char letter = NextLetter(metar);
        string runways = string.Join(" AND ", runway.Runways);
        bool runwayKnown = runway.Basis != RunwayBasis.None;

        var sentences = new List<string> { $"{metar.Icao} ATIS INFO {letter} {metar.Time:HHmm}Z" };
        if (IsAmerican(metar.Text))
        {
            sentences.Add(Weather(metar.Text, variation));
            sentences.AddRange(Storms(metar.Text));
            if (runwayKnown && approach != null) sentences.AddRange([$"{approach} RWY {runways} APCH IN USE", $"LDG RWY {runways}"]);
            else if (runwayKnown) sentences.Add($"RWY IN USE {runways}");
            if (askToReport) sentences.Add($"ADVS ON INITIAL CTC YOU HAVE INFO {letter}");
        }
        else
        {
            if (runwayKnown && approach != null) sentences.Add($"{approach} APCH");
            if (runwayKnown) sentences.Add($"RWY IN USE {runways}");
            sentences.Add(Weather(metar.Text, variation));
            if (askToReport) sentences.Add($"ACK INFO {letter} ON FIRST CTC");
        }
        return string.Join(". ", sentences) + ".";
    }

    /// <summary>The US, Canada and Mexico report miles and inches.</summary>
    static bool IsAmerican(string metar) => American().IsMatch(CurrentWeather(metar));

    /// <summary>Lightning and storm clouds from the remarks. The FAA wants them in every ATIS.</summary>
    public static IEnumerable<string> Storms(string metar)
    {
        if (metar.Split(" RMK ") is not [_, var remarks, ..]) return [];
        return StormRemark().Matches(remarks).Select(m => LightningType().Replace(m.Value, "LTG")).Distinct();
    }

    /// <summary>Rounded to ten degrees, north is 360.</summary>
    static string ToMagnetic(string direction, double variation)
    {
        int tens = (int)Math.Round((int.Parse(direction) - variation) / 10, MidpointRounding.AwayFromZero);
        return ((tens + 71) % 36 * 10 + 10).ToString("000");
    }

    /// <summary>Codes in the report that mean something but are not read, for example a misspelled cloud.</summary>
    public static IEnumerable<string> NotUnderstood(string metar)
    {
        bool IsRead(string token) => VariableDirection().IsMatch(token) ? Weather(metar).Contains(token) : Weather(token).Length > 0;
        return CurrentWeather(metar).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => !Harmless().IsMatch(t) && !IsRead(t));
    }

    public static char LetterIn(string text) => text.Split(" INFO ")[1][0];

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
            bool afterWind = result.Count > 0 && (result[^1].EndsWith("KT") || result[^1].EndsWith("MPS"));
            if (VariableDirection().IsMatch(t) && !afterWind) continue;

            bool wholeMiles = t.Length == 1 && char.IsDigit(t[0]) && i + 1 < tokens.Length && Fraction().IsMatch(tokens[i + 1]);
            if (wholeMiles) result.Add($"{t} {tokens[++i]}");
            else if (Translate(t, variation) is { } code) result.Add(code);
        }
        return string.Join(" ", result);
    }

    /// <returns>The METAR code as an ATIS writes it, or null when it is not weather.</returns>
    static string? Translate(string code, double variation)
    {
        if (variation != 0 && Direction().Match(code) is { Success: true } wind)
        {
            string rest = wind.Groups[2].Value;
            if (rest[0] == 'V') rest = "V" + ToMagnetic(rest[1..], variation);
            return ToMagnetic(wind.Groups[1].Value, variation) + rest;
        }
        if (Copied().IsMatch(code)) return code;
        if (Meters().Match(code) is { Success: true } visibility)
        {
            string meters = visibility.Groups[1].Value;
            return meters == "9999" ? "VIS 10KM" : $"VIS {int.Parse(meters)}M";
        }
        if (Kilometers().IsMatch(code)) return "VIS " + code;
        if (Rvr().Match(code) is { Success: true } rvr)
        {
            string limit = rvr.Groups[2].Value switch { "P" => "MORE THAN ", "M" => "LESS THAN ", _ => "" };
            string unit = rvr.Groups[4].Success ? "FT" : "M";
            return $"RVR RWY {rvr.Groups[1].Value} {limit}{int.Parse(rvr.Groups[3].Value)}{unit}";
        }
        return AtisSpeech.WeatherWords(code) != null ? code : null;
    }

    // "24015KT" unless calm, or "200V270"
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
