using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtisApp.Core.Sources;

public enum Network { Vatsim, Ivao, None }

public record Station(string Callsign, double Mhz);

/// <param name="Atis">ATIS stations online for the airport.</param>
/// <param name="Controllers">Delivery, ground, tower and approach online for the airport.</param>
public record NetworkAirport(IReadOnlyList<Station> Atis, IReadOnlyList<Station> Controllers);

/// <summary>Who is online for an airport on a flight simulation network.</summary>
public interface INetwork
{
    Task<NetworkAirport> GetAsync(string icao, CancellationToken cancel = default);
}

public class Vatsim(WebSource web) : INetwork
{
    public async Task<NetworkAirport> GetAsync(string icao, CancellationToken cancel = default) =>
        Parse(await web.GetAsync("https://data.vatsim.net/v3/vatsim-data.json", TimeSpan.FromSeconds(30), cancel), icao);

    public static NetworkAirport Parse(string json, string icao)
    {
        using var doc = JsonDocument.Parse(json);
        // US and Canadian controllers drop the first letter: JFK_TWR, but KJFK_ATIS
        string shortCode = icao[0] is 'K' or 'C' ? icao[1..] : icao;
        bool Ours(string callsign) => callsign.Split('_')[0] is var prefix && (prefix == icao || prefix == shortCode);

        Station[] Read(string list, Func<JsonElement, bool> filter) => doc.RootElement.GetProperty(list).EnumerateArray()
            .Where(e => Ours(e.GetProperty("callsign").GetString()!) && filter(e))
            .Select(e => new Station(e.GetProperty("callsign").GetString()!, Mhz(e)))
            .ToArray();

        return new NetworkAirport(
            Read("atis", _ => true),
            Read("controllers", e => e.GetProperty("facility").GetInt32() is >= 2 and <= 5));   // 2 = delivery ... 5 = approach
    }

    static double Mhz(JsonElement e) =>
        double.TryParse(e.GetProperty("frequency").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz) ? mhz : 0;
}

/// <summary>IVAO has no separate ATIS stations: the controller's own station carries the ATIS text.</summary>
public class Ivao(WebSource web) : INetwork
{
    // IVAO bans clients that refresh more often than every 15 seconds
    public async Task<NetworkAirport> GetAsync(string icao, CancellationToken cancel = default) =>
        Parse(await web.GetAsync("https://api.ivao.aero/v2/tracker/whazzup", TimeSpan.FromSeconds(30), cancel), icao);

    public static NetworkAirport Parse(string json, string icao)
    {
        using var doc = JsonDocument.Parse(json);
        var atis = new List<Station>();
        var controllers = new List<Station>();
        foreach (var e in doc.RootElement.GetProperty("clients").GetProperty("atcs").EnumerateArray())
        {
            string callsign = e.GetProperty("callsign").GetString()!;
            string text = e.TryGetProperty("atis", out var a) && a.ValueKind == JsonValueKind.Object && a.GetProperty("lines") is var lines && lines.GetArrayLength() > 1
                ? string.Join(" ", lines.EnumerateArray().Skip(1).Select(l => l.GetString())) : "";   // the first line is the voice server
            // An approach unit can speak for an airport with another code: SBWT_APP has the ATIS of SBCT
            bool reports = Regex.IsMatch(text, $@"\b{icao} \d{{6}}Z\b");
            if (callsign.Split('_')[0] != icao && !reports || !e.TryGetProperty("atcSession", out var session) || session.ValueKind != JsonValueKind.Object) continue;
            if (!reports && session.GetProperty("position").GetString() is not ("DEL" or "GND" or "TWR" or "APP" or "DEP")) continue;
            var station = new Station(callsign, session.GetProperty("frequency").GetDouble());
            controllers.Add(station);
            if (text.Length > 0) atis.Add(station);
        }
        return new NetworkAirport(atis, controllers);
    }
}
