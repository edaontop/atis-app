using System.Text.RegularExpressions;

namespace AtisApp.Core.Sources;

/// <param name="Text">The report without the leading "METAR" and airport code.</param>
public record Metar(string Icao, DateTime Time, string Text, string Source);

public partial class MetarSource(WebSource web)
{
    static readonly TimeSpan Keep = TimeSpan.FromMinutes(5);

    public async Task<Metar?> GetAsync(string icao, CancellationToken cancel = default)
    {
        // The US weather service, then VATSIM. The newer report wins, and one failed source does not matter.
        var official = web.GetAsync($"https://aviationweather.gov/api/data/metar?ids={icao}", Keep, cancel);
        var backup = web.GetAsync($"https://metar.vatsim.net/{icao}", Keep, cancel);
        var found = new List<Metar>();
        HttpRequestException? failure = null;
        foreach (var (task, source) in new[] { (official, "aviationweather.gov"), (backup, "metar.vatsim.net") })
        {
            try { if (Parse(await task, icao, source, DateTime.UtcNow) is { } metar) found.Add(metar); }
            catch (HttpRequestException e) { failure = e; }
        }
        if (found.Count == 0 && failure != null) throw failure;
        return found.MaxBy(m => m.Time);   // the first one when both have the same time
    }

    public static Metar? Parse(string text, string icao, string source, DateTime now)
    {
        var m = Report().Match(text);
        if (!m.Success || m.Groups[1].Value != icao) return null;
        int day = int.Parse(m.Groups[2].Value);
        // The report has only the day of month, so look back to the last such day
        for (var date = now.Date.AddDays(1); date > now.Date.AddDays(-32); date = date.AddDays(-1))
            if (date.Day == day)
            {
                var time = date.AddHours(int.Parse(m.Groups[3].Value)).AddMinutes(int.Parse(m.Groups[4].Value));
                if (time <= now.AddMinutes(10)) return new Metar(icao, time, m.Groups[5].Value.Trim(), source);
            }
        return null;
    }

    [GeneratedRegex(@"^\s*(?:METAR |SPECI )?(?:COR )?([A-Z0-9]{4}) (\d{2})([01]\d|2[0-3])([0-5]\d)Z ([^\r\n]+)")]
    private static partial Regex Report();
}
