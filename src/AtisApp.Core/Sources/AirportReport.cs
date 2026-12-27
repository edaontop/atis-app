using System.Text.Json;
using AtisApp.Core.Airports;

namespace AtisApp.Core.Sources;

/// <summary>Everything the sources say about one airport. Null means the source failed, see <see cref="Problems"/>.</summary>
public record AirportReport(Airport Airport, NetworkAirport? Online, Metar? Metar, IReadOnlyList<RealAtis>? RealAtis,
    IReadOnlyList<Landing>? Landings, IReadOnlyList<string> Problems)
{
    /// <summary>The original answers, for checking the decision by hand.</summary>
    public IReadOnlyList<SourceAnswer> Answers { get; init; } = [];
}

public class AirportReporter(WebSource source)
{
    public async Task<AirportReport> GetAsync(Airport airport, Network network, CancellationToken cancel = default)
    {
        var problems = new List<string>();
        var web = source.Track();
        // One broken source must not stop the others
        async Task<T?> Try<T>(string name, Task<T> task) where T : class?
        {
            try { return await task; }
            catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                string text = e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } ? "busy, will try again later" : e.Message;
                lock (problems) problems.Add($"{name}: {text}");
                return null;
            }
        }
        var online = Try(network.ToString(), network switch
        {
            Network.Vatsim => new Vatsim(web).GetAsync(airport.Icao, cancel),
            Network.Ivao => new Ivao(web).GetAsync(airport.Icao, cancel),
            _ => Task.FromResult(new NetworkAirport([], []))
        });
        var metar = Try("METAR", new MetarSource(web).GetAsync(airport.Icao, airport.WeatherStation, cancel));
        var atis = Try("Real ATIS", RealAtisAsync());
        var landings = Try("Traffic", new Traffic(web).GetLandingsAsync(airport, cancel));

        // atis.guru is a small site, so it is asked only when the first source has nothing
        async Task<IReadOnlyList<RealAtis>> RealAtisAsync()
        {
            IReadOnlyList<RealAtis> us = [];
            try { us = await new RealAtisSource(web).GetAsync(airport.Icao, cancel); }
            catch (HttpRequestException) { }
            return us.Count > 0 ? us : await new AtisGuru(web).GetAsync(airport.Icao, cancel);
        }
        return new AirportReport(airport, await online, await metar, await atis, await landings, problems) { Answers = web.Answers };
    }
}
