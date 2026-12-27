using System.Text.Json;
using AtisApp.Core.Airports;

namespace AtisApp.Core.Sources;

/// <param name="AltitudeFeet">Above sea level.</param>
/// <param name="ClimbFeetPerMinute">Negative when descending.</param>
public record Aircraft(string Id, string Callsign, double Lat, double Lon, double AltitudeFeet, double Track, double ClimbFeetPerMinute);

public record Landing(Aircraft Aircraft, RunwayEnd Runway, double DistanceNm);

/// <summary>Live aircraft from adsb.lol (data under ODbL 1.0).</summary>
public class Traffic(WebSource web)
{
    const int RadiusNm = 15;

    public async Task<IReadOnlyList<Landing>> GetLandingsAsync(Airport airport, CancellationToken cancel = default)
    {
        string url = FormattableString.Invariant($"https://api.adsb.lol/v2/point/{airport.Lat:F4}/{airport.Lon:F4}/{RadiusNm}");
        return FindLandings(airport, Parse(await web.GetAsync(url, TimeSpan.FromMinutes(1), cancel)));
    }

    public static IReadOnlyList<Aircraft> Parse(string json)
    {
        if (json.Length == 0) return [];
        using var doc = JsonDocument.Parse(json);
        var result = new List<Aircraft>();
        foreach (var e in doc.RootElement.GetProperty("ac").EnumerateArray())
        {
            double? Number(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            string Text(string name) => e.TryGetProperty(name, out var v) ? v.GetString()?.Trim() ?? "" : "";
            // Aircraft on the ground send the word "ground" as altitude and are skipped here
            if (Text("category") == "A7" || Number("lat") is not { } lat || Number("lon") is not { } lon || Number("alt_baro") is not { } altitude ||
                Number("track") is not { } track || !(Number("gs") > 60)) continue;   // A7 = helicopter
            result.Add(new Aircraft(Text("hex"), Text("flight"), lat, lon, altitude, track, Number("baro_rate") ?? Number("geom_rate") ?? 0));
        }
        return result;
    }

    /// <summary>Aircraft descending along the extended centreline of a runway.</summary>
    public static IReadOnlyList<Landing> FindLandings(Airport airport, IEnumerable<Aircraft> aircraft)
    {
        var result = new List<Landing>();
        foreach (var a in aircraft)
        {
            if (a.ClimbFeetPerMinute > -200) continue;
            var best = airport.Runways
                .Select(r => (Runway: r, Position: Along(r, a)))
                .Where(x => x.Position.BeforeThreshold is > 0 and < 12
                    && x.Position.Sideways < 0.12 + x.Position.BeforeThreshold * 0.01
                    && Angle(a.Track, x.Runway.TrueHeading) < 10
                    && a.AltitudeFeet - airport.ElevationFeet < 1700 + x.Position.BeforeThreshold * 330)
                .OrderBy(x => x.Position.Sideways)
                .FirstOrDefault();
            if (best.Runway != null) result.Add(new Landing(a, best.Runway, best.Position.BeforeThreshold));
        }
        return result;
    }

    // Distances in NM relative to the threshold, on a flat map. Accurate enough this close.
    static (double BeforeThreshold, double Sideways) Along(RunwayEnd r, Aircraft a)
    {
        double rad = Math.PI / 180, north = (a.Lat - r.Lat) * 60, east = (a.Lon - r.Lon) * 60 * Math.Cos(r.Lat * rad);
        double sin = Math.Sin(r.TrueHeading * rad), cos = Math.Cos(r.TrueHeading * rad);
        return (-(east * sin + north * cos), Math.Abs(east * cos - north * sin));
    }

    static double Angle(double a, double b) => Math.Abs((a - b + 540) % 360 - 180);
}
