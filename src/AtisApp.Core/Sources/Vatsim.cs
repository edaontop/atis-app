using System.Globalization;
using System.Text.Json;

namespace AtisApp.Core.Sources;

public record VatsimStation(string Callsign, double Mhz);

/// <param name="Atis">ATIS stations online for the airport.</param>
/// <param name="Controllers">Delivery, ground, tower and approach online for the airport.</param>
public record VatsimAirport(IReadOnlyList<VatsimStation> Atis, IReadOnlyList<VatsimStation> Controllers);

public class Vatsim(WebSource web)
{
    public async Task<VatsimAirport> GetAsync(string icao, CancellationToken cancel = default) =>
        Parse(await web.GetAsync("https://data.vatsim.net/v3/vatsim-data.json", TimeSpan.FromSeconds(30), cancel), icao);

    public static VatsimAirport Parse(string json, string icao)
    {
        using var doc = JsonDocument.Parse(json);
        // US and Canadian controllers drop the first letter: JFK_TWR, but KJFK_ATIS
        string shortCode = icao[0] is 'K' or 'C' ? icao[1..] : icao;
        bool Ours(string callsign) => callsign.Split('_')[0] is var prefix && (prefix == icao || prefix == shortCode);

        VatsimStation[] Read(string list, Func<JsonElement, bool> filter) => doc.RootElement.GetProperty(list).EnumerateArray()
            .Where(e => Ours(e.GetProperty("callsign").GetString()!) && filter(e))
            .Select(e => new VatsimStation(e.GetProperty("callsign").GetString()!, Mhz(e)))
            .ToArray();

        return new VatsimAirport(
            Read("atis", _ => true),
            Read("controllers", e => e.GetProperty("facility").GetInt32() is >= 2 and <= 5));   // 2 = delivery ... 5 = approach
    }

    static double Mhz(JsonElement e) =>
        double.TryParse(e.GetProperty("frequency").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz) ? mhz : 0;
}
