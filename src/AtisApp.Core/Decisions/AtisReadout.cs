using System.Text.RegularExpressions;

namespace AtisApp.Core.Decisions;

/// <summary>The values a pilot writes down, taken from the text that is being read.
/// A value is null when the text does not have it, or has several different ones: then only the text itself is right.</summary>
public partial record AtisReadout(string? Letter, string? Runway, string? Wind, string? Pressure, bool Inches, string? Temperature, string? Visibility)
{
    public static AtisReadout From(string text)
    {
        // A closed runway must never look like the one in use
        var runways = Closed().IsMatch(text) ? [] : RunwayPicker.FindInText(text).Concat(Separate().Matches(text).Select(m => m.Groups[1].Value)).Distinct().ToList();
        string? altimeter = Only(Altimeter(), text, m => $"{m.Groups[1].Value}.{m.Groups[2].Value}");
        return new(
            Only(Info(), text, m => m.Groups[1].Value),
            InUse().Match(text) is { Success: true } use && !Closed().IsMatch(text) && runways.All(r => use.Value.Contains(r)) ? use.Groups[1].Value.Replace(" AND ", ", ")
                : runways.Count == 1 ? runways[0] : null,
            Only(WindGroup(), text, m => int.Parse(m.Groups[2].Value) == 0 ? "Calm"
                : $"{(m.Groups[1].Value == "VRB" ? "Variable" : m.Groups[1].Value + "°")} {int.Parse(m.Groups[2].Value)}{(m.Groups[3].Success ? $" gusts {int.Parse(m.Groups[3].Value)}" : "")} {(m.Groups[4].Value == "KT" ? "kt" : "m/s")}"),
            altimeter ?? Only(Qnh(), text, m => m.Groups[1].Value),
            altimeter != null,
            Only(Temperatures(), text, m => $"{Degrees(m.Groups[1].Value)} / {Degrees(m.Groups[2].Value)} °C"),
            Only(Visibilities(), text, m => m.Value switch
            {
                "CAVOK" => "CAVOK",
                "9999" => "10 km",
                var v when v.EndsWith("SM") => v[..^2].Replace("M", "under ") + " SM",
                var v when v.EndsWith("KM") => v[4..^2] + " km",
                var v => v[4..^1] + " m"
            }));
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
