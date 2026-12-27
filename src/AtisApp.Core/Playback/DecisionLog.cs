using System.Globalization;
using System.Text;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Playback;

/// <summary>A diary of decisions, so that a person can check them against the sources. Stays on this computer.</summary>
public class DecisionLog(string folder)
{
    const int LongestAnswer = 5000;

    public string Folder => folder;

    /// <summary>Adds the decision to the file of the day.</summary>
    /// <param name="scenario">Null for live data.</param>
    public void Add(AirportReport report, AtisDecision decision, DateTime now, TestScenario? scenario = null)
    {
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder, now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt"), Format(report, decision, now, scenario));
    }

    public static string Format(AirportReport report, AtisDecision decision, DateTime now, TestScenario? scenario = null)
    {
        var s = new StringBuilder();
        void Line(FormattableString text) => s.AppendLine(FormattableString.Invariant(text));
        Line($"{new string('=', 100)}");
        Line($"{now:yyyy-MM-dd HH:mm:ss}Z  {report.Airport.Icao}  {report.Airport.Name}");
        Line($"DATA      {(scenario == null ? "live" : $"TEST, made up: {scenario.Name}")}");
        Line($"DECISION  {decision.Outcome.ToString().ToUpperInvariant()}: {decision.Reason}");
        if (scenario != null) Line($"EXPECTED  {scenario.Outcome.ToString().ToUpperInvariant()}: {scenario.Expected}  -> {(scenario.Outcome == decision.Outcome ? "OK" : "WRONG")}");
        if (decision.Text.Length > 0) Line($"TEXT      {decision.Text}");
        Line($"\nCHECKS");
        foreach (var c in decision.Checks) Line($"  {c.Result,-8} {c.Name,-34} {c.Detail}");
        Line($"\nWHAT THE APP READ FROM THE SOURCES");
        Line($"  Network ATIS   {Stations(report.Online?.Atis)}");
        Line($"  Controllers    {Stations(report.Online?.Controllers)}");
        Line($"  METAR          {(report.Metar is { } m ? FormattableString.Invariant($"{m.Time:HH:mm}Z {m.Text} ({m.Source})") : "none")}");
        foreach (var a in report.RealAtis ?? []) Line($"  Real ATIS      {a.Kind} {a.Letter} {a.Time:HH:mm}Z {a.Text} ({a.Source})");
        if (report.RealAtis is not { Count: > 0 }) Line($"  Real ATIS      none");
        foreach (var l in report.Landings ?? []) Line($"  Landing now    {l.Runway.Name}: {l.Aircraft.Callsign} ({l.Aircraft.Id}) {l.DistanceNm:F1} NM out, {l.Aircraft.AltitudeFeet:F0} ft, at {l.Aircraft.Lat:F4} {l.Aircraft.Lon:F4}");
        if (report.Landings is not { Count: > 0 }) Line($"  Landing now    none");
        foreach (string p in report.Problems) Line($"  PROBLEM        {p}");
        Line($"\nORIGINAL ANSWERS{(scenario == null ? "" : " (made up, the links show something else)")}");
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
