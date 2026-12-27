using System.Text.Json;
using AtisApp.Core.Airports;

namespace AtisApp.Core.Sources;

/// <summary>Everything the sources say about one airport. Null means the source failed, see <see cref="Problems"/>.</summary>
public record AirportReport(Airport Airport, NetworkAirport? Online, Metar? Metar, IReadOnlyList<RealAtis>? RealAtis,
    IReadOnlyList<Landing>? Landings, IReadOnlyList<string> Problems);

public class AirportReporter(WebSource web, Network network = Network.Vatsim)
{
    public async Task<AirportReport> GetAsync(Airport airport, CancellationToken cancel = default)
    {
        var problems = new List<string>();
        // One broken source must not stop the others
        async Task<T?> Try<T>(string name, Task<T> task) where T : class?
        {
            try { return await task; }
            catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                lock (problems) problems.Add($"{name}: {e.Message}");
                return null;
            }
        }
        var online = Try(network.ToString(), (network == Network.Ivao ? new Ivao(web) : (INetwork)new Vatsim(web)).GetAsync(airport.Icao, cancel));
        var metar = Try("METAR", new MetarSource(web).GetAsync(airport.Icao, cancel));
        var atis = Try("Real ATIS", new RealAtisSource(web).GetAsync(airport.Icao, cancel));
        var landings = Try("Traffic", new Traffic(web).GetLandingsAsync(airport, cancel));
        return new AirportReport(airport, await online, await metar, await atis, await landings, problems);
    }
}
