using System.Globalization;
using System.Text;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Playback;

/// <summary>Writes decisions with all their sources to a text file for each day.</summary>
public class DecisionLog(string folder)
{
    const int LongestAnswer = 5000;

    public string Folder => folder;

    /// <summary>Adds the decision to the file of the day.</summary>
    public void Add(AirportReport report, AtisDecision decision, DateTime now)
    {
        Directory.CreateDirectory(folder);
        string file = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt";
        File.AppendAllText(Path.Combine(folder, file), Format(report, decision, now));
    }

    public static string Format(AirportReport report, AtisDecision decision, DateTime now)
    {
        var s = new StringBuilder();
        void Line(FormattableString text) => s.AppendLine(FormattableString.Invariant(text));
        Line($"{new string('=', 100)}");
        Line($"{now:yyyy-MM-dd HH:mm:ss}Z  {report.Airport.Icao}  {report.Airport.Name}");
        Line($"DECISION  {decision.Outcome.ToString().ToUpperInvariant()}: {decision.Reason}");
        if (decision.Text.Length > 0) Line($"TEXT      {decision.Text}");
        Line($"\nWHERE EACH PART COMES FROM");
        foreach (var p in decision.Parts) Line($"  {p.Origin,-10} {p.Name,-24} {p.Detail}");
        Line($"\nCHECKS");
        foreach (var c in decision.Checks) Line($"  {c.Result,-8} {c.Name,-34} {c.Detail}");
        Line($"\nWHAT THE APP READ FROM THE SOURCES");
        Line($"  Network ATIS   {Stations(report.Online?.Atis)}");
        Line($"  Controllers    {Stations(report.Online?.Controllers)}");
        if (report.Metar is { } m) Line($"  METAR          {m.Time:HH:mm}Z {m.Text} ({m.Source})");
        else Line($"  METAR          none");
        foreach (var a in report.RealAtis ?? []) Line($"  Real ATIS      {a.Kind} {a.Letter} {a.Time:HH:mm}Z {a.Text} ({a.Source})");
        if (report.RealAtis is not { Count: > 0 }) Line($"  Real ATIS      none");
        foreach (var (a, runway, distance) in report.Landings ?? [])
            Line($"  Landing now    {runway.Name}: {a.Callsign} ({a.Id}) {distance:F1} NM out, {a.AltitudeFeet:F0} ft, at {a.Lat:F4} {a.Lon:F4}");
        if (report.Landings is not { Count: > 0 }) Line($"  Landing now    none");
        foreach (string p in report.Problems) Line($"  PROBLEM        {p}");
        Line($"\nORIGINAL ANSWERS");
        foreach (var a in report.Answers)
        {
            Line($"  {a.Time:HH:mm:ss}Z  {a.Url}");
            string text = a.Text.Length == 0 ? "(empty)" : a.Text.Length > LongestAnswer
                ? FormattableString.Invariant($"({a.Text.Length / 1024} kB, too long to keep, see the summary above)") : a.Text.Trim();
            Line($"    {text.ReplaceLineEndings("\n    ")}");
        }
        s.AppendLine();
        return s.ToString().ReplaceLineEndings();
    }

    static string Stations(IReadOnlyList<Station>? stations) => stations == null ? "source failed" : stations.Count == 0 ? "none"
        : string.Join(", ", stations.Select(x => FormattableString.Invariant($"{x.Callsign} {x.Mhz:F3}")));
}
