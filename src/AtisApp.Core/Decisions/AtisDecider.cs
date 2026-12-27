using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

public enum Outcome { Silent, Real, Generated }
public enum CheckResult { Passed, Failed, Unknown }

public record Check(string Name, CheckResult Result, string Detail);

/// <param name="Reason">One sentence for the pilot.</param>
/// <param name="Text">What to read, empty when silent.</param>
/// <param name="Time">When the ATIS or the METAR behind it was issued.</param>
public record AtisDecision(Outcome Outcome, string Reason, string Text, DateTime? Time, string Source, IReadOnlyList<Check> Checks);

public record DecisionOptions
{
    /// <summary>Play even when a controller broadcasts an ATIS on the network.</summary>
    public bool PlayOverNetworkAtis { get; init; }
}

/// <summary>Compares the sources and decides what the pilot hears. The rules are listed in PLAN.md.</summary>
public class AtisDecider(LandingHistory history, AtisGenerator generator)
{
    static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(90);

    /// <param name="kind">Which ATIS the tuned frequency carries.</param>
    public AtisDecision Decide(AirportReport report, AtisKind kind, DecisionOptions options, DateTime now)
    {
        var checks = new List<Check>();
        bool Add(string name, bool? ok, string detail)
        {
            checks.Add(new Check(name, ok switch { true => CheckResult.Passed, false => CheckResult.Failed, null => CheckResult.Unknown }, detail));
            return ok != false;
        }
        AtisDecision Silent(string reason) => new(Outcome.Silent, reason, "", null, "", checks);

        var airport = report.Airport;
        if (!airport.Frequencies.Any(f => f.Kind == BroadcastKind.Atis)) return Silent("This airport has no ATIS.");
        if (report.Landings != null) history.Add(airport.Icao, report.Landings, now);
        var landings = history.Count(airport.Icao, now);

        // 1. The network comes first
        bool networkAtis = report.Online?.Atis.Count > 0;
        Add("No ATIS on the network", report.Online == null ? null : !networkAtis, networkAtis ? string.Join(", ", report.Online!.Atis.Select(a => a.Callsign)) : "");
        if (networkAtis && !options.PlayOverNetworkAtis) return Silent("A controller is broadcasting this ATIS on the network.");
        bool controllerDecides = !networkAtis && report.Online?.Controllers.Count > 0;

        // 2. An airport without a current METAR is not served
        var metar = report.Metar;
        if (metar == null) { Add("METAR available", false, "none"); return Silent("No METAR is available."); }
        if (!Add("METAR is recent", now - metar.Time <= MaxAge, Age(metar.Time, now))) return Silent("The METAR is too old.");
        var wind = WeatherValues.FindWind(metar.Text);

        // 3. The real ATIS, when it passes everything
        string network = networkAtis ? " On the network, the controller's ATIS applies." : "";
        var real = report.RealAtis?.FirstOrDefault(a => a.Kind == kind) ?? report.RealAtis?.FirstOrDefault(a => a.Kind == AtisKind.Combined)
            ?? (kind == AtisKind.Combined ? report.RealAtis?.FirstOrDefault(a => a.Kind == AtisKind.Arrival) : null);
        if (real != null && CheckReal(real, metar, wind, airport, landings, now, Add))
        {
            if (Add("No controller without ATIS", !controllerDecides, controllerDecides ? string.Join(", ", report.Online!.Controllers.Select(c => c.Callsign)) : ""))
                return new(Outcome.Real, "Real-world ATIS, all checks passed." + network, real.Text, real.Time, real.Source, checks);
        }

        // 4. Otherwise write one
        var runway = controllerDecides
            ? new RunwayChoice([], RunwayBasis.None, "a controller is online and will assign it")
            : RunwayPicker.Pick(airport, landings, wind);
        string runwayText = runway.Basis == RunwayBasis.None ? $"Runway left out: {runway.Reason}." : $"Runway {string.Join(", ", runway.Runways)} from {runway.Reason}.";
        return new(Outcome.Generated, $"Made from the METAR. {runwayText}{network}", generator.Write(metar, runway), metar.Time, metar.Source, checks);
    }

    static bool CheckReal(RealAtis atis, Metar metar, Wind? metarWind, Airport airport, IReadOnlyDictionary<string, int> landings, DateTime now, Func<string, bool?, string, bool> add)
    {
        bool ok = add("Real ATIS is recent", now - atis.Time <= MaxAge, Age(atis.Time, now));

        var wind = WeatherValues.FindWind(atis.Text);
        bool? windAgrees = null;
        if (wind != null && metarWind != null)
            windAgrees = Math.Abs(wind.Knots - metarWind.Knots) <= 7 &&
                !(wind is { Direction: { } a, Knots: >= 6 } && metarWind is { Direction: { } b, Knots: >= 6 } && RunwayPicker.Angle(a, b) > 40);
        ok &= add("Wind agrees with the METAR", windAgrees, $"{Show(wind)} / {Show(metarWind)}");

        double? p1 = WeatherValues.FindPressure(atis.Text), p2 = WeatherValues.FindPressure(metar.Text);
        ok &= add("Pressure agrees with the METAR", p1 == null || p2 == null ? null : Math.Abs(p1.Value - p2.Value) <= 2, $"{p1:F0} / {p2:F0} hPa");

        var mentioned = RunwayPicker.FindInText(atis.Text);
        var missing = mentioned.Where(m => !airport.Runways.Any(r => RunwayPicker.Matches(m, r.Name))).ToList();
        ok &= add("Runways exist", mentioned.Count == 0 || airport.Runways.Count == 0 ? null : missing.Count == 0, string.Join(", ", missing.Count > 0 ? missing : mentioned));

        if (atis.Kind != AtisKind.Departure)
        {
            // Seeing nobody proves nothing. Three aircraft elsewhere and none here does.
            int here = landings.Where(l => mentioned.Any(m => RunwayPicker.Matches(m, l.Key))).Sum(l => l.Value), elsewhere = landings.Values.Sum() - here;
            ok &= add("Aircraft land there", mentioned.Count == 0 || here == 0 && elsewhere < 3 ? null : here > 0, $"{here} there, {elsewhere} elsewhere");
        }
        return ok;
    }

    static string Age(DateTime time, DateTime now) => $"{(now - time).TotalMinutes:F0} min old";
    static string Show(Wind? w) => w == null ? "none" : $"{(w.Direction is { } d ? d.ToString("000") : "variable")} at {w.Knots:F0} kt";
}
