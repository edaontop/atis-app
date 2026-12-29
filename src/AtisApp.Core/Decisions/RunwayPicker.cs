using System.Text.RegularExpressions;
using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

public enum RunwayBasis { None, Traffic, EarlierAtis, Wind }

public record RunwayChoice(IReadOnlyList<string> Runways, RunwayBasis Basis, string Reason)
{
    /// <summary>At least two aircraft were seen landing there. Anything else is an estimate.</summary>
    public bool Seen { get; init; }
}

public static partial class RunwayPicker
{
    const double CalmKnots = 3;

    public static RunwayChoice Pick(Airport airport, IReadOnlyDictionary<string, int> landings, Wind? wind, RealAtis? earlier = null)
    {
        int total = landings.Values.Sum();
        if (total >= 2)
        {
            // A single aircraft may be a sidestep or a bad position
            var used = landings.Where(l => l.Value >= 2).ToList();
            if (used.Count == 0) used = landings.ToList();
            var headings = used.Select(u => Heading(airport, u.Key)).ToList();
            if (used.All(u => u.Value >= 2) || headings.All(h => Angle(h, headings[0]) < 10))
            {
                var names = used.OrderByDescending(u => u.Value).Select(u => u.Key).ToList();
                return new(names, RunwayBasis.Traffic, $"{total} aircraft in 30 minutes") { Seen = true };
            }
        }
        if (total == 1)
        {
            string name = landings.Keys.First();
            if (wind?.Direction is not { } from || wind.Knots < CalmKnots || Angle(from, Heading(airport, name)) <= 90)
                return new([name], RunwayBasis.Traffic, "1 aircraft, and it agrees with the wind");
        }

        if (earlier != null)
        {
            var named = FindInText(earlier.Text)
                .SelectMany(n => airport.Runways.Where(r => Matches(n, r.Name)))
                .DistinctBy(r => r.Name).ToList();
            bool againstWind = wind is { Direction: { } w, Knots: > 5 } && named.Any(r => Angle(w, r.TrueHeading) > 90);
            if (named.Count > 0 && !againstWind)
                return new(named.Select(r => r.Name).ToList(), RunwayBasis.EarlierAtis, $"the real ATIS of {earlier.Time:HH:mm}Z");
        }

        if (wind?.Direction is not { } direction || wind.Knots < CalmKnots || airport.Runways.Count == 0)
            return new([], RunwayBasis.None, "no aircraft and no clear wind");

        // Airliners do not use the short runways
        double longest = airport.Runways.Max(r => r.LengthFeet);
        var candidates = airport.Runways.Where(r => r.LengthFeet >= longest * 0.7).ToList();
        // Next to ILS runways, one without it is often for departures only (18 in Frankfurt)
        var withIls = candidates.Where(r => r.HasIls && Angle(direction, r.TrueHeading) <= 90).ToList();
        var best = (withIls.Count > 0 ? withIls : candidates)
            .OrderBy(r => Math.Round(Angle(direction, r.TrueHeading) / 10)).ThenByDescending(r => r.LengthFeet).First();
        return new([best.Name], RunwayBasis.Wind, $"wind {direction:000} at {wind.Knots:F0} knots");
    }

    /// <summary>Runways named in ATIS text, except in the notices, which list closed ones too.</summary>
    public static IReadOnlyList<string> FindInText(string text)
    {
        text = Notices().Split(text)[0].Replace("(", " ").Replace(")", " ");
        text = SpelledRunway().Replace(text, m => m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value[0]);
        var result = new List<string>();
        foreach (Match list in RunwayList().Matches(text))
            foreach (Match m in RunwayName().Matches(list.Groups[1].Value))
                if (int.Parse(m.Groups[1].Value) is >= 1 and <= 36 && !result.Contains(m.Value)) result.Add(m.Value);
        return result;
    }

    /// <summary>"ILS", "RNP"... as named in ATIS text, or null.</summary>
    public static string? FindApproach(string text)
    {
        var m = ApproachType().Match(text);
        if (!m.Success) return null;
        return m.Groups[1].Value == "VIS" ? "VISUAL" : m.Groups[1].Value;
    }

    /// <summary>"4R" and "04R" are the same. A name without a letter, as in "runways 24 and 25", covers all its parallels.</summary>
    public static bool Matches(string mentioned, string runway)
    {
        string a = mentioned.TrimStart('0'), b = runway.TrimStart('0');
        return a == b || a == b.TrimEnd('L', 'R', 'C') || b == a.TrimEnd('L', 'R', 'C');
    }

    /// <summary>Difference of two directions, 0 to 180.</summary>
    public static double Angle(double a, double b) => Math.Abs((a - b + 540) % 360 - 180);

    static double Heading(Airport airport, string runway) => airport.Runways.First(r => r.Name == runway).TrueHeading;

    [GeneratedRegex(@"\bNOTAMS?\b|NOTICES? TO AIR")]
    private static partial Regex Notices();
    // "RUNWAY 3 4 LEFT", as Denver writes it
    [GeneratedRegex(@"\b(\d) ?(\d) (LEFT|RIGHT|CENTER)\b")]
    private static partial Regex SpelledRunway();
    // "RWY 13L", "RWYS 24 AND 25", "ILS 8L, 9R"
    [GeneratedRegex(@"\b(?:RWYS?|RYS?|RUNWAYS?|ILS|VA) ?(?:IN USE:? ?)?((?:\d{1,2}[LRC]?\b(?!\.\d)(?:\s*(?:,|/|AND|OR|&|)\s*(?=\d{1,2}[LRC]?\b))?)+)")]
    private static partial Regex RunwayList();
    [GeneratedRegex(@"\b(ILS|RNP|RNAV|GLS|LOC|VOR|NDB|VISUAL|VIS)\b[ A-Z/]{0,12}?\b(?:APCHS?|APPROACH(?:ES)?|APP)\b")]
    private static partial Regex ApproachType();
    [GeneratedRegex(@"(\d{1,2})[LRC]?")]
    private static partial Regex RunwayName();
}
