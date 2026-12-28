using System.Text.RegularExpressions;
using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

public enum Outcome { Silent, Real, Generated }
public enum CheckResult
{
    Passed, Failed, Unknown,
    /// <summary>Somebody is online on the network. Not an error, but it changes what the app does.</summary>
    Online
}

public enum Origin
{
    /// <summary>Taken from the real-world ATIS.</summary>
    Real,
    /// <summary>Written by the app from facts: an official report, or aircraft seen landing.</summary>
    Verified,
    /// <summary>The app's best guess.</summary>
    Estimated,
    /// <summary>Made up, because an ATIS needs it.</summary>
    Invented,
    /// <summary>Left out, nobody knows.</summary>
    Missing
}

/// <summary>Where one part of the ATIS comes from.</summary>
public record Part(string Name, Origin Origin, string Detail);

public record Check(string Name, CheckResult Result, string Detail);

/// <param name="Reason">One sentence for the pilot.</param>
/// <param name="Text">What to read, empty when silent.</param>
/// <param name="Time">When the ATIS or the METAR behind it was issued.</param>
public record AtisDecision(Outcome Outcome, string Reason, string Text, DateTime? Time, string Source, IReadOnlyList<Check> Checks)
{
    /// <summary>What is real, verified, estimated or made up. Empty when silent.</summary>
    public IReadOnlyList<Part> Parts { get; init; } = [];
}

public record DecisionOptions
{
    /// <summary>Play even when a controller broadcasts an ATIS on the network.</summary>
    public bool PlayOverNetworkAtis { get; init; }
}

/// <summary>Compares the sources and decides what the pilot hears. The rules are listed in PLAN.md.</summary>
public partial class AtisDecider(LandingHistory history, AtisGenerator generator)
{
    static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(90), MaxHintAge = TimeSpan.FromHours(6);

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
        if (report.Landings != null) history.Add(airport.Icao, report.Landings, now);
        var landings = history.Count(airport.Icao, now);

        // 1. The network comes first
        bool networkAtis = report.Online?.Atis.Count > 0;
        if (networkAtis) checks.Add(new Check("ATIS on the network", CheckResult.Online, string.Join(", ", report.Online!.Atis.Select(a => a.Callsign))));
        else Add("ATIS on the network", report.Online == null ? null : true, report.Online == null ? "could not ask" : "nobody");
        if (networkAtis && !options.PlayOverNetworkAtis) return Silent("A controller is broadcasting this ATIS on the network.");
        bool controllerDecides = !networkAtis && report.Online?.Controllers.Count > 0;

        // 2. Without a good METAR nothing is written. Only a real ATIS can still be played.
        var metar = report.Metar;
        string? noMetar = null;
        if (metar == null) { Add("METAR available", false, "none"); noMetar = "No METAR is available."; }
        else if (!Add("METAR is recent", now - metar.Time <= MaxAge, Age(metar.Time, now))) noMetar = "The METAR is too old.";
        else
        {
            // A broken report must not get on the air, however official it is
            string body = AtisGenerator.CurrentWeather(metar.Text);
            string? wrong = WeatherValues.FindWind(body) == null && WeatherValues.FindPressure(body) == null ? "it has no wind and no pressure" : AtisGuard.Implausible(body);
            if (!Add("METAR makes sense", wrong == null, wrong ?? "")) noMetar = $"The METAR cannot be trusted: {wrong}.";
            else if (!Add("Both METAR sources agree", metar.Second == null ? null : SameWeather(metar, metar.Second), metar.Second == null ? "only one has this report" : "")) noMetar = "The two weather sources contradict each other.";
        }
        if (noMetar != null) metar = null;
        var wind = metar == null ? null : WeatherValues.FindWind(AtisGenerator.CurrentWeather(metar.Text));

        // 3. The real ATIS, when it passes everything
        string network = networkAtis ? " On the network, the controller's ATIS applies." : "";
        var real = report.RealAtis?.FirstOrDefault(a => a.Kind == kind) ?? report.RealAtis?.FirstOrDefault(a => a.Kind == AtisKind.Combined)
            // The arrival one first, unless only the departure one is recent
            ?? (kind == AtisKind.Combined ? report.RealAtis?.OrderByDescending(a => now - a.Time <= MaxAge).ThenByDescending(a => a.Kind == AtisKind.Arrival).FirstOrDefault() : null);
        if (real != null && CheckReal(real, metar, wind, airport, landings, now, Add))
        {
            if (!controllerDecides)
                return new(Outcome.Real, (metar == null ? "Real-world ATIS. There is no METAR to compare it with." : checks.Any(c => c.Result == CheckResult.Unknown) ? "Real-world ATIS, nothing speaks against it." : "Real-world ATIS, all checks passed.") + network, real.Text, real.Time, real.Source, checks)
                {
                    Parts = [new("Whole text", Origin.Real, $"real-world ATIS of {real.Time:HH:mm}Z from {real.Source}")]
                };
        }

        if (controllerDecides) checks.Add(new Check("Controller without an ATIS", CheckResult.Online, string.Join(", ", report.Online!.Controllers.Select(c => c.Callsign))));

        // 4. Otherwise write one
        if (metar == null) return Silent(noMetar!);
        // Too old to play, but the runway and the approach have probably not changed since
        var earlier = real != null && real.Kind != AtisKind.Departure && now - real.Time is { } age && age > MaxAge && age <= MaxHintAge ? real : null;
        var runway = controllerDecides
            ? new RunwayChoice([], RunwayBasis.None, "a controller is online and will assign it")
            : RunwayPicker.Pick(airport, landings, wind, earlier);
        string runwayText = runway.Basis == RunwayBasis.None ? $"Runway left out: {runway.Reason}." : $"Runway {string.Join(", ", runway.Runways)} from {runway.Reason}.";
        bool ils = runway.Runways.Count > 0 && runway.Runways.All(name => airport.Runways.Any(r => r.Name == name && r.HasIls));
        bool sameRunway = earlier != null && runway.Runways.Count > 0 && RunwayPicker.FindInText(earlier.Text) is var old && runway.Runways.All(r => old.Any(o => RunwayPicker.Matches(o, r)));
        string? approach = sameRunway && RunwayPicker.FindApproach(earlier!.Text) is { } known ? known : ils ? "ILS" : null;
        string text = generator.Write(metar, runway, approach, airport.Variation, askToReport: !controllerDecides);
        if (AtisGuard.CheckGenerated(text, AtisSpeech.ToSpeech(text, ""), metar, airport, runway.Runways) is { } invented)
        {
            Add("Nothing is invented", false, invented);
            return Silent($"The safety check stopped it: {invented}.");
        }
        Add("Nothing is invented", true, "read back and compared with the METAR");
        var parts = new List<Part> { new("Weather", Origin.Verified, $"official METAR of {metar.Time:HH:mm}Z{(metar.Second != null ? ", the same in two sources" : "")}") };
        string weather = AtisGenerator.Weather(metar.Text, airport.Variation);
        if (wind?.Direction is { } trueWind && WeatherValues.FindWind(weather)?.Direction is { } magneticWind && trueWind != magneticWind)
            parts.Add(new("Wind direction", Origin.Verified, $"{trueWind:000} true in the METAR, {magneticWind:000} magnetic on the radio"));
        foreach (var (name, reported) in new[] { ("Wind", WeatherValues.FindWind(weather) != null), ("Visibility", HasVisibility().IsMatch(weather)), ("Temperature", HasTemperature().IsMatch(weather)), ("Pressure", WeatherValues.FindPressure(weather) != null) })
            if (!reported) parts.Add(new(name, Origin.Missing, "not in the METAR"));
        var notUnderstood = AtisGenerator.NotUnderstood(metar.Text).ToList();
        if (notUnderstood.Count > 0) parts.Add(new("Part of the METAR", Origin.Missing, "not read: " + string.Join(" ", notUnderstood)));
        parts.Add(runway.Basis == RunwayBasis.None ? new("Runway", Origin.Missing, runway.Reason)
            : new("Runway " + string.Join(", ", runway.Runways), runway.Seen ? Origin.Verified : Origin.Estimated, (runway.Seen ? "" : "from ") + runway.Reason));
        if (approach != null) parts.Add(new(approach + " approach", Origin.Estimated, sameRunway && RunwayPicker.FindApproach(earlier!.Text) != null ? $"from the real ATIS of {earlier.Time:HH:mm}Z" : "the runway has an ILS, but the approach in use is not known"));
        else if (runway.Basis != RunwayBasis.None) parts.Add(new("Approach type", Origin.Missing, "no ILS is known for this runway"));
        parts.Add(new("Letter " + AtisGenerator.LetterIn(text), Origin.Invented, "the real one is not known"));
        return new(Outcome.Generated, $"Made from the METAR. {runwayText}{network}", text, metar.Time, metar.Source, checks) { Parts = parts };
    }

    static bool SameWeather(Metar a, Metar b)
    {
        string x = AtisGenerator.CurrentWeather(a.Text), y = AtisGenerator.CurrentWeather(b.Text);
        return WindsAgree(WeatherValues.FindWind(x), WeatherValues.FindWind(y)) != false &&
            !(WeatherValues.FindPressure(x) is { } p && WeatherValues.FindPressure(y) is { } q && Math.Abs(p - q) > 2);
    }

    static bool? WindsAgree(Wind? x, Wind? y) => x == null || y == null ? null : Math.Abs(x.Knots - y.Knots) <= 7 &&
        !(x is { Direction: { } a, Knots: >= 6 } && y is { Direction: { } b, Knots: >= 6 } && RunwayPicker.Angle(a, b) > 40);

    [GeneratedRegex(@"\b(?:VIS|CAVOK)\b|\dSM\b")]
    private static partial Regex HasVisibility();
    [GeneratedRegex(@"(?<!\S)M?\d\d/M?\d\d(?!\S)")]
    private static partial Regex HasTemperature();
    [GeneratedRegex(@"\bINFO(?:RMATION)? ([A-Z])\b")]
    private static partial Regex LetterMention();

    static bool CheckReal(RealAtis atis, Metar? metar, Wind? metarWind, Airport airport, IReadOnlyDictionary<string, int> landings, DateTime now, Func<string, bool?, string, bool> add)
    {
        bool ok = add("Real ATIS is recent", now - atis.Time <= MaxAge, Age(atis.Time, now));

        var wind = WeatherValues.FindWind(atis.Text);
        if (metarWind?.Direction is { } trueWind) metarWind = metarWind with { Direction = ((int)Math.Round(trueWind - airport.Variation) + 360) % 360 };   // an ATIS has magnetic directions
        bool? windAgrees = WindsAgree(wind, metarWind);
        ok &= add("Wind agrees with the METAR", windAgrees, $"{Show(wind)} / {Show(metarWind)}");

        double? p1 = WeatherValues.FindPressure(atis.Text), p2 = metar == null ? null : WeatherValues.FindPressure(AtisGenerator.CurrentWeather(metar.Text));
        ok &= add("Pressure agrees with the METAR", p1 == null || p2 == null ? null : Math.Abs(p1.Value - p2.Value) <= 2, $"{p1:F0} / {p2:F0} hPa");

        // Text that cannot be compared with the weather at all is not trusted
        if (metar == null) ok &= add("Has wind and pressure", wind != null && p1 != null, "needed when there is no METAR");
        else if (windAgrees == null && (p1 == null || p2 == null)) ok &= add("Weather can be compared", false, "no wind or pressure found in the text");

        string? wrong = AtisGuard.Implausible(atis.Text) ?? AtisGuard.CheckReal(AtisSpeech.ToSpeech(atis.Text, ""), metar);
        ok &= add("Numbers make sense", wrong == null, wrong ?? "");

        var letters = LetterMention().Matches(atis.Text).Select(m => m.Groups[1].Value).Distinct().ToList();
        ok &= add("Letter is the same everywhere", letters.Count == 0 ? null : letters.All(l => l == atis.Letter), string.Join(", ", letters));

        var mentioned = RunwayPicker.FindInText(atis.Text);
        var missing = mentioned.Where(m => !airport.Runways.Any(r => RunwayPicker.Matches(m, r.Name))).ToList();
        ok &= add("Runways exist", mentioned.Count == 0 || airport.Runways.Count == 0 ? (metar == null ? false : null) : missing.Count == 0, string.Join(", ", missing.Count > 0 ? missing : mentioned));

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
