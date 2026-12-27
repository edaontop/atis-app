using System.Text.RegularExpressions;

namespace AtisApp.Core.Sources;

/// <param name="Icao">The airport the report is used for.</param>
/// <param name="Text">The report without the leading "METAR" and airport code.</param>
public record Metar(string Icao, DateTime Time, string Text, string Source)
{
    /// <summary>The same report from the second source, for comparison. Null when it has none of this time.</summary>
    public Metar? Second { get; init; }
}

public partial class MetarSource(WebSource web)
{
    static readonly TimeSpan Keep = TimeSpan.FromMinutes(5);

    /// <param name="station">Code of the weather station at the airport, when it differs from the airport's own.</param>
    public async Task<Metar?> GetAsync(string icao, string? station = null, CancellationToken cancel = default)
    {
        // The US weather service, then VATSIM. The newer report wins, and one failed source does not matter.
        string ids = station == null ? icao : $"{icao},{station}";
        var official = web.GetAsync($"https://aviationweather.gov/api/data/metar?ids={ids}", Keep, cancel);
        var backup = web.GetAsync($"https://metar.vatsim.net/{ids}", Keep, cancel);
        var found = new List<Metar>();
        HttpRequestException? failure = null;
        foreach (var (task, source) in new[] { (official, "aviationweather.gov"), (backup, "metar.vatsim.net") })
        {
            try { if (Find(await task, source) is { } metar) found.Add(metar); }
            catch (HttpRequestException e) { failure = e; }
        }
        if (found.Count == 0)
        {
            // The plain files of the US weather service have a few more stations and work when its main service is down
            try { if (Find(await web.GetAsync($"https://tgftp.nws.noaa.gov/data/observations/metar/stations/{station ?? icao}.TXT", Keep, cancel), "tgftp.nws.noaa.gov") is { } metar) return metar; }
            catch (HttpRequestException e) { failure ??= e; }
            return failure == null ? null : throw failure;
        }
        var best = found.MaxBy(m => m.Time)!;   // the first one when both have the same time
        return best with { Second = found.FirstOrDefault(m => m != best && m.Time == best.Time) };

        Metar? Find(string text, string source) => text.Split('\n')
            .Select(line => Parse(line, icao, source, DateTime.UtcNow) ?? (station == null ? null : Parse(line, station, source, DateTime.UtcNow) is { } m ? m with { Icao = icao, Source = $"{source}, station {station}" } : null))
            .OfType<Metar>().MaxBy(m => m.Time);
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
