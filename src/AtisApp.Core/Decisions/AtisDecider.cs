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

/// <summary>Compares the sources and decides what the pilot hears.</summary>
public partial class AtisDecider(LandingHistory history, AtisGenerator generator)
{
    static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(90), MaxHintAge = TimeSpan.FromHours(6);

    /// <param name="kind">Which ATIS the tuned frequency carries.</param>
    public AtisDecision Decide(AirportReport report, AtisKind kind, DecisionOptions options, DateTime now)
    {
        var checks = new CheckList();
        AtisDecision Silent(string reason) => new(Outcome.Silent, reason, "", null, "", checks.Items);

        var airport = report.Airport;
        if (report.Landings != null) history.Add(airport.Icao, report.Landings, now);
        var landings = history.Count(airport.Icao, now);

        bool networkAtis = report.Online?.Atis.Count > 0;
        if (networkAtis) checks.AddOnline("ATIS on the network", report.Online!.Atis);
        else checks.Add("ATIS on the network", report.Online == null ? null : true, report.Online == null ? "could not ask" : "nobody");
        if (networkAtis && !options.PlayOverNetworkAtis) return Silent("A controller is broadcasting this ATIS on the network.");
        bool controllerDecides = !networkAtis && report.Online?.Controllers.Count > 0;
        string network = networkAtis ? " On the network, the controller's ATIS applies." : "";

        string? noMetar = MetarProblem(report.Metar, now, checks);
        var metar = noMetar == null ? report.Metar : null;
        var wind = metar == null ? null : WeatherValues.FindWind(AtisGenerator.CurrentWeather(metar.Text));

        var real = ChooseReal(report.RealAtis ?? [], kind, now);
        if (real != null && CheckReal(real, metar, wind, airport, landings, now, checks) && !controllerDecides)
        {
            string reason = metar == null ? "Real-world ATIS. There is no METAR to compare it with."
                : checks.Items.Any(c => c.Result == CheckResult.Unknown) ? "Real-world ATIS, nothing speaks against it."
                : "Real-world ATIS, all checks passed.";
            return new(Outcome.Real, reason + network, real.Text, real.Time, real.Source, checks.Items)
            {
                Parts = [new("Whole text", Origin.Real, $"real-world ATIS of {real.Time:HH:mm}Z from {real.Source}")]
            };
        }

        if (controllerDecides) checks.AddOnline("Controller without an ATIS", report.Online!.Controllers);
        if (metar == null) return Silent(noMetar!);

        // An ATIS too old to play still tells the runway, which rarely changes within a few hours
        var earlier = real != null && real.Kind != AtisKind.Departure && now - real.Time > MaxAge && now - real.Time <= MaxHintAge ? real : null;
        var runway = controllerDecides
            ? new RunwayChoice([], RunwayBasis.None, "a controller is online and will assign it")
            : RunwayPicker.Pick(airport, landings, wind, earlier);
        var approach = ChooseApproach(airport, runway, earlier);

        string text = generator.Write(metar, runway, approach?.Name, airport.Variation, askToReport: !controllerDecides);
        string? invented = AtisGuard.CheckGenerated(text, AtisSpeech.ToSpeech(text, ""), metar, airport, runway.Runways);
        checks.Add("Nothing is invented", invented == null, invented ?? "read back and compared with the METAR");
        if (invented != null) return Silent($"The safety check stopped it: {invented}.");

        string runwayText = runway.Basis == RunwayBasis.None
            ? $"Runway left out: {runway.Reason}."
            : $"Runway {string.Join(", ", runway.Runways)} from {runway.Reason}.";
        return new(Outcome.Generated, $"Made from the METAR. {runwayText}{network}", text, metar.Time, metar.Source, checks.Items)
        {
            Parts = [.. WeatherParts(metar, airport), .. RunwayParts(runway, approach),
                new("Letter " + AtisGenerator.LetterIn(text), Origin.Invented, "the real one is not known")]
        };
    }

    /// <returns>Why the METAR cannot be used, or null.</returns>
    static string? MetarProblem(Metar? metar, DateTime now, CheckList checks)
    {
        if (metar == null)
        {
            checks.Add("METAR available", false, "none");
            return "No METAR is available.";
        }
        if (!checks.Add("METAR is recent", now - metar.Time <= MaxAge, Age(metar.Time, now))) return "The METAR is too old.";

        string body = AtisGenerator.CurrentWeather(metar.Text);
        string? wrong = WeatherValues.FindWind(body) == null && WeatherValues.FindPressure(body) == null
            ? "it has no wind and no pressure"
            : AtisGuard.Implausible(body);
        if (!checks.Add("METAR makes sense", wrong == null, wrong ?? "")) return $"The METAR cannot be trusted: {wrong}.";

        bool? agree = metar.Second == null ? null : SameWeather(metar, metar.Second);
        return checks.Add("Both METAR sources agree", agree, metar.Second == null ? "only one has this report" : "")
            ? null
            : "The two weather sources contradict each other.";
    }

    static RealAtis? ChooseReal(IReadOnlyList<RealAtis> all, AtisKind kind, DateTime now)
    {
        var exact = all.FirstOrDefault(a => a.Kind == kind) ?? all.FirstOrDefault(a => a.Kind == AtisKind.Combined);
        if (exact != null || kind != AtisKind.Combined) return exact;
        return all.OrderByDescending(a => now - a.Time <= MaxAge).ThenByDescending(a => a.Kind == AtisKind.Arrival).FirstOrDefault();
    }

    static (string Name, string Source)? ChooseApproach(Airport airport, RunwayChoice runway, RealAtis? earlier)
    {
        if (runway.Runways.Count == 0) return null;
        if (earlier != null && RunwayPicker.FindApproach(earlier.Text) is { } known)
        {
            var before = RunwayPicker.FindInText(earlier.Text);
            if (runway.Runways.All(r => before.Any(b => RunwayPicker.Matches(b, r)))) return (known, $"from the real ATIS of {earlier.Time:HH:mm}Z");
        }
        bool ils = runway.Runways.All(name => airport.Runways.Any(r => r.Name == name && r.HasIls));
        return ils ? ("ILS", "the runway has an ILS, but the approach in use is not known") : null;
    }

    static IEnumerable<Part> WeatherParts(Metar metar, Airport airport)
    {
        yield return new("Weather", Origin.Verified, $"official METAR of {metar.Time:HH:mm}Z{(metar.Second != null ? ", the same in two sources" : "")}");

        string weather = AtisGenerator.Weather(metar.Text, airport.Variation);
        var wind = WeatherValues.FindWind(weather);
        int? inMetar = WeatherValues.FindWind(AtisGenerator.CurrentWeather(metar.Text))?.Direction;
        if (inMetar != null && wind?.Direction is { } spoken && inMetar != spoken)
            yield return new("Wind direction", Origin.Verified, $"{inMetar:000} true in the METAR, {spoken:000} magnetic on the radio");

        if (wind == null) yield return NotReported("Wind");
        if (!HasVisibility().IsMatch(weather)) yield return NotReported("Visibility");
        if (!HasTemperature().IsMatch(weather)) yield return NotReported("Temperature");
        if (WeatherValues.FindPressure(weather) == null) yield return NotReported("Pressure");

        string notUnderstood = string.Join(" ", AtisGenerator.NotUnderstood(metar.Text));
        if (notUnderstood.Length > 0) yield return new("Part of the METAR", Origin.Missing, "not read: " + notUnderstood);

        static Part NotReported(string name) => new(name, Origin.Missing, "not in the METAR");
    }

    static IEnumerable<Part> RunwayParts(RunwayChoice runway, (string Name, string Source)? approach)
    {
        if (runway.Basis == RunwayBasis.None)
        {
            yield return new("Runway", Origin.Missing, runway.Reason);
            yield break;
        }
        string name = "Runway " + string.Join(", ", runway.Runways);
        yield return runway.Seen
            ? new(name, Origin.Verified, runway.Reason)
            : new(name, Origin.Estimated, "from " + runway.Reason);
        yield return approach is { } a
            ? new(a.Name + " approach", Origin.Estimated, a.Source)
            : new("Approach type", Origin.Missing, "no ILS is known for this runway");
    }

    static bool SameWeather(Metar a, Metar b)
    {
        string x = AtisGenerator.CurrentWeather(a.Text), y = AtisGenerator.CurrentWeather(b.Text);
        return WindsAgree(WeatherValues.FindWind(x), WeatherValues.FindWind(y)) != false
            && PressuresAgree(WeatherValues.FindPressure(x), WeatherValues.FindPressure(y)) != false;
    }

    static bool? WindsAgree(Wind? x, Wind? y)
    {
        if (x == null || y == null) return null;
        if (Math.Abs(x.Knots - y.Knots) > 7) return false;
        // The direction of a light wind means little
        bool comparable = x.Knots >= 6 && y.Knots >= 6;
        return !(comparable && x.Direction is { } a && y.Direction is { } b && RunwayPicker.Angle(a, b) > 40);
    }

    static bool? PressuresAgree(double? x, double? y) => x == null || y == null ? null : Math.Abs(x.Value - y.Value) <= 2;

    static bool CheckReal(RealAtis atis, Metar? metar, Wind? metarWind, Airport airport,
        IReadOnlyDictionary<string, int> landings, DateTime now, CheckList checks)
    {
        bool ok = checks.Add("Real ATIS is recent", now - atis.Time <= MaxAge, Age(atis.Time, now));

        var wind = WeatherValues.FindWind(atis.Text);
        if (metarWind?.Direction is { } trueWind)
            metarWind = metarWind with { Direction = ((int)Math.Round(trueWind - airport.Variation) + 360) % 360 };
        bool? windAgrees = WindsAgree(wind, metarWind);
        ok &= checks.Add("Wind agrees with the METAR", windAgrees, $"{Show(wind)} / {Show(metarWind)}");

        double? pressure = WeatherValues.FindPressure(atis.Text);
        double? metarPressure = metar == null ? null : WeatherValues.FindPressure(AtisGenerator.CurrentWeather(metar.Text));
        bool? pressureAgrees = PressuresAgree(pressure, metarPressure);
        ok &= checks.Add("Pressure agrees with the METAR", pressureAgrees, $"{pressure:F0} / {metarPressure:F0} hPa");

        if (metar == null) ok &= checks.Add("Has wind and pressure", wind != null && pressure != null, "needed when there is no METAR");
        else if (windAgrees == null && pressureAgrees == null)
            ok &= checks.Add("Weather can be compared", false, "no wind or pressure found in the text");

        string? wrong = AtisGuard.Implausible(atis.Text) ?? AtisGuard.CheckReal(AtisSpeech.ToSpeech(atis.Text, ""), metar);
        ok &= checks.Add("Numbers make sense", wrong == null, wrong ?? "");

        var letters = LetterMention().Matches(atis.Text).Select(m => m.Groups[1].Value).Distinct().ToList();
        ok &= checks.Add("Letter is the same everywhere", letters.Count == 0 ? null : letters.All(l => l == atis.Letter), string.Join(", ", letters));

        var mentioned = RunwayPicker.FindInText(atis.Text);
        var missing = mentioned.Where(m => !airport.Runways.Any(r => RunwayPicker.Matches(m, r.Name))).ToList();
        bool? exist = mentioned.Count > 0 && airport.Runways.Count > 0 ? missing.Count == 0 : metar == null ? false : null;
        ok &= checks.Add("Runways exist", exist, string.Join(", ", missing.Count > 0 ? missing : mentioned));

        if (atis.Kind != AtisKind.Departure)
        {
            int here = landings.Where(l => mentioned.Any(m => RunwayPicker.Matches(m, l.Key))).Sum(l => l.Value);
            int elsewhere = landings.Values.Sum() - here;
            bool? used = mentioned.Count == 0 || here == 0 && elsewhere < 3 ? null : here > 0;
            ok &= checks.Add("Aircraft land there", used, $"{here} there, {elsewhere} elsewhere");
        }
        return ok;
    }

    static string Age(DateTime time, DateTime now) => $"{(now - time).TotalMinutes:F0} min old";
    static string Show(Wind? w) => w == null ? "none" : $"{(w.Direction is { } d ? d.ToString("000") : "variable")} at {w.Knots:F0} kt";

    [GeneratedRegex(@"\b(?:VIS|CAVOK)\b|\dSM\b")]
    private static partial Regex HasVisibility();
    [GeneratedRegex(@"(?<!\S)M?\d\d/M?\d\d(?!\S)")]
    private static partial Regex HasTemperature();
    [GeneratedRegex(@"\bINFO(?:RMATION)? ([A-Z])\b")]
    private static partial Regex LetterMention();

    class CheckList
    {
        public List<Check> Items { get; } = [];

        /// <param name="ok">Null when it could not be checked, which does not stop anything.</param>
        public bool Add(string name, bool? ok, string detail)
        {
            var result = ok switch { true => CheckResult.Passed, false => CheckResult.Failed, null => CheckResult.Unknown };
            Items.Add(new Check(name, result, detail));
            return ok != false;
        }

        public void AddOnline(string name, IReadOnlyList<Station> stations) =>
            Items.Add(new Check(name, CheckResult.Online, string.Join(", ", stations.Select(s => s.Callsign))));
    }
}
