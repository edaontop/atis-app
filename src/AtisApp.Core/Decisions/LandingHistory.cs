using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

/// <summary>Remembers which runway each aircraft landed on during the last 30 minutes.</summary>
public class LandingHistory
{
    static readonly TimeSpan Keep = TimeSpan.FromMinutes(30);
    readonly Dictionary<(string Icao, string Aircraft), (string Runway, DateTime Time)> seen = [];

    public void Add(string icao, IEnumerable<Landing> landings, DateTime now)
    {
        // An aircraft seen again replaces its older entry, so it always counts once
        foreach (var l in landings) seen[(icao, l.Aircraft.Id)] = (l.Runway.Name, now);
        foreach (var old in seen.Where(s => now - s.Value.Time > Keep).Select(s => s.Key).ToList()) seen.Remove(old);
    }

    /// <summary>Number of aircraft per runway.</summary>
    public IReadOnlyDictionary<string, int> Count(string icao, DateTime now) => seen
        .Where(s => s.Key.Icao == icao && now - s.Value.Time <= Keep)
        .GroupBy(s => s.Value.Runway).ToDictionary(g => g.Key, g => g.Count());
}
