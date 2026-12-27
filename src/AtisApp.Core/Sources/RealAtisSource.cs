using System.Text.Json;

namespace AtisApp.Core.Sources;

public enum AtisKind { Combined, Arrival, Departure }

public record RealAtis(string Icao, AtisKind Kind, string Letter, DateTime Time, string Text, string Source);

/// <summary>Real-world digital ATIS from atis.info, an unofficial copy of FAA data. Covers large US airports.</summary>
public class RealAtisSource(WebSource web)
{
    public async Task<IReadOnlyList<RealAtis>> GetAsync(string icao, CancellationToken cancel = default) =>
        Parse(await web.GetAsync($"https://atis.info/api/{icao}", TimeSpan.FromMinutes(5), cancel), DateTime.UtcNow);

    public static IReadOnlyList<RealAtis> Parse(string json, DateTime now)
    {
        if (json.Length == 0) return [];
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];   // an error message, not a list
        var result = new List<RealAtis>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            string Get(string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
            if (UtcTime.Latest(Get("time"), now) is not { } time) continue;
            var kind = Get("type") switch { "arr" => AtisKind.Arrival, "dep" => AtisKind.Departure, _ => AtisKind.Combined };
            result.Add(new RealAtis(Get("airport"), kind, Get("code"), time, Get("datis"), "atis.info"));
        }
        return result;
    }
}
