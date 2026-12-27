using System.Text.RegularExpressions;
using AtisApp.Core.Airports;

namespace AtisApp.Core.Decisions;

public enum RunwayBasis { None, Traffic, Wind }

public record RunwayChoice(IReadOnlyList<string> Runways, RunwayBasis Basis, string Reason);

public static partial class RunwayPicker
{
    const double CalmKnots = 3;

    public static RunwayChoice Pick(Airport airport, IReadOnlyDictionary<string, int> landings, Wind? wind)
    {
        int total = landings.Values.Sum();
        if (total >= 2)
        {
            // One aircraft can be a mistake, so prefer runways with at least two
            var used = landings.Where(l => l.Value >= 2).ToList();
            if (used.Count == 0) used = landings.ToList();
            var headings = used.Select(u => Heading(airport, u.Key)).ToList();
            if (used.All(u => u.Value >= 2) || headings.All(h => Angle(h, headings[0]) < 10))
                return new(used.OrderByDescending(u => u.Value).Select(u => u.Key).ToList(), RunwayBasis.Traffic, $"{total} aircraft in 30 minutes");
        }
        if (total == 1 && (wind?.Direction is not { } d || wind.Knots < CalmKnots || Angle(d, Heading(airport, landings.Keys.First())) <= 90))
            return new([landings.Keys.First()], RunwayBasis.Traffic, "1 aircraft, and it agrees with the wind");

        if (wind?.Direction is not { } direction || wind.Knots < CalmKnots || airport.Runways.Count == 0)
            return new([], RunwayBasis.None, "no aircraft and no clear wind");
        // Airliners do not use the short runways, however good the wind
        double longest = airport.Runways.Max(r => r.LengthFeet);
        var best = airport.Runways.Where(r => r.LengthFeet >= longest * 0.7)
            .OrderBy(r => Math.Round(Angle(direction, r.TrueHeading) / 10)).ThenByDescending(r => r.LengthFeet).First();
        return new([best.Name], RunwayBasis.Wind, $"wind {direction:000} at {wind.Knots:F0} knots");
    }

    /// <summary>Runways named in ATIS text. Notices are skipped, because they talk about closed runways too.</summary>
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

    /// <summary>"4R" and "04R" are the same. A name without a letter, as in "runways 24 and 25", covers all its parallels.</summary>
    public static bool Matches(string mentioned, string runway)
    {
        string a = mentioned.TrimStart('0'), b = runway.TrimStart('0');
        return a == b || char.IsDigit(a[^1]) && a == b.TrimEnd('L', 'R', 'C') || char.IsDigit(b[^1]) && b == a.TrimEnd('L', 'R', 'C');
    }

    public static double Angle(double a, double b) => Math.Abs((a - b + 540) % 360 - 180);

    static double Heading(Airport airport, string runway) => airport.Runways.First(r => r.Name == runway).TrueHeading;

    [GeneratedRegex(@"\bNOTAMS?\b|NOTICES? TO AIR")]
    private static partial Regex Notices();
    // "RUNWAY 3 4 LEFT", as Denver writes it
    [GeneratedRegex(@"\b(\d) ?(\d) (LEFT|RIGHT|CENTER)\b")]
    private static partial Regex SpelledRunway();
    // "RWY 13L", "RWYS 24 AND 25", "ILS 8L, 9R"
    [GeneratedRegex(@"\b(?:RWYS?|RYS?|RUNWAYS?|ILS|VA) ?((?:\d{1,2}[LRC]?\b(?!\.\d)(?:\s*(?:,|/|AND|OR|&)\s*(?=\d{1,2}[LRC]?\b))?)+)")]
    private static partial Regex RunwayList();
    [GeneratedRegex(@"(\d{1,2})[LRC]?")]
    private static partial Regex RunwayName();
}
