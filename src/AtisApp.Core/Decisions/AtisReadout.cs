using System.Text.RegularExpressions;

namespace AtisApp.Core.Decisions;

/// <summary>The values a pilot writes down. Null when the text has none, or several different ones.</summary>
public partial record AtisReadout(
    string? Letter, string? Runway, string? Wind, string? Pressure, bool Inches, string? Temperature, string? Visibility)
{
    public static AtisReadout From(string text)
    {
        string? altimeter = Only(Altimeter(), text, m => $"{m.Groups[1].Value}.{m.Groups[2].Value}");
        return new(
            Letter: Only(Info(), text, m => m.Groups[1].Value),
            Runway: FindRunway(text),
            Wind: Only(WindGroup(), text, ShowWind),
            Pressure: altimeter ?? Only(Qnh(), text, m => m.Groups[1].Value),
            Inches: altimeter != null,
            Temperature: Only(Temperatures(), text, m => $"{Degrees(m.Groups[1].Value)} / {Degrees(m.Groups[2].Value)} °C"),
            Visibility: Only(Visibilities(), text, m => ShowVisibility(m.Value)));
    }

    static string? FindRunway(string text)
    {
        // The closed one could be taken for the one in use
        if (Closed().IsMatch(text)) return null;
        var runways = RunwayPicker.FindInText(text).Union(Separate().Matches(text).Select(m => m.Groups[1].Value)).ToList();
        if (InUse().Match(text) is { Success: true } use && runways.All(use.Value.Contains)) return use.Groups[1].Value.Replace(" AND ", ", ");
        return runways.Count == 1 ? runways[0] : null;
    }

    static string ShowWind(Match m)
    {
        int speed = int.Parse(m.Groups[2].Value);
        if (speed == 0) return "Calm";
        string direction = m.Groups[1].Value == "VRB" ? "Variable" : m.Groups[1].Value + "°";
        string gusts = m.Groups[3].Success ? $" gusts {int.Parse(m.Groups[3].Value)}" : "";
        return $"{direction} {speed}{gusts} {(m.Groups[4].Value == "KT" ? "kt" : "m/s")}";
    }

    static string ShowVisibility(string code)
    {
        if (code == "CAVOK") return code;
        if (code == "9999") return "10 km";
        if (code.EndsWith("SM")) return code[..^2].Replace("M", "under ") + " SM";
        return code.EndsWith("KM") ? code[4..^2] + " km" : code[4..^1] + " m";
    }

    static string? Only(Regex pattern, string text, Func<Match, string> show) =>
        pattern.Matches(text).Select(show).Distinct().ToList() is [var one] ? one : null;

    static string Degrees(string value) => (value[0] == 'M' ? "-" : "") + int.Parse(value.TrimStart('M'));

    // "ILS RWY 27, DEP 33L" in Boston
    [GeneratedRegex(@"\b(?:DEP|DEPS|DEPG|DEPARTING|DEPARTURES?|TKOF|TAKEOFF|LDG|LNDG|LANDING|ARR|ARRIVALS?)(?: RWYS?| RUNWAYS?)?:? (\d\d[LRC]?)\b")]
    private static partial Regex Separate();
    [GeneratedRegex(@"\b(?:CLSD|CLOSED)\b")]
    private static partial Regex Closed();
    [GeneratedRegex(@"\bINFO(?:RMATION)? ([A-Z])\b")]
    private static partial Regex Info();
    [GeneratedRegex(@"\b(?:RWY|RUNWAY) IN USE (\d\d[LRC]?(?: AND \d\d[LRC]?)*)\b")]
    private static partial Regex InUse();
    [GeneratedRegex(@"(?<!\S)(\d{3}|VRB)(\d{2,3})(?:G(\d{2,3}))?(KT|MPS)\b")]
    private static partial Regex WindGroup();
    [GeneratedRegex(@"(?<!\S)A(2[89]|3[01])(\d\d)\b")]
    private static partial Regex Altimeter();
    [GeneratedRegex(@"(?<!\S)Q((?:09|10)\d\d)\b")]
    private static partial Regex Qnh();
    [GeneratedRegex(@"(?<!\S)(M?\d\d)/(M?\d\d)(?=[\s.]|$)")]
    private static partial Regex Temperatures();
    [GeneratedRegex(@"(?<!\S)(?:CAVOK|9999|M?(?:\d+ )?\d+(?:/\d+)?SM|VIS \d+(?:KM|M))\b")]
    private static partial Regex Visibilities();
}
