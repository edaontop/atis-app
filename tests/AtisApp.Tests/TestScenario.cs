using System.Net;
using System.Text.Json;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;

namespace AtisApp.Tests;

/// <summary>Made-up answers of all sources for one airport, with the decision that is correct for them.</summary>
/// <param name="Expected">What the app should do.</param>
public record TestScenario(string Name, Outcome Outcome, string Expected)
{
    int AtisAge { get; init; } = 10;
    int AtisWindShift { get; init; }
    double AtisPressure { get; init; } = 30.00;
    bool AtisOtherWay { get; init; }
    bool HasAtis { get; init; } = true;
    bool HasMetar { get; init; } = true;
    bool Offline { get; init; }
    bool Fog { get; init; }
    bool Broken { get; init; }
    bool OtherMetar { get; init; }
    int Aircraft { get; init; } = 3;
    string[] Atis { get; init; } = [];
    string[] Controllers { get; init; } = [];

    public static readonly IReadOnlyList<TestScenario> All =
    [
        new("Everything agrees", Outcome.Real, "Play the real ATIS."),
        new("Real ATIS is 3 hours old", Outcome.Generated, "Refuse the old ATIS and make one from the METAR.") { AtisAge = 180 },
        new("Real ATIS has another wind", Outcome.Generated, "Refuse the ATIS, its wind is 90 degrees off.") { AtisWindShift = 90 },
        new("Real ATIS has another pressure", Outcome.Generated, "Refuse the ATIS, its pressure is 10 hPa (0.30 inHg) off.") { AtisPressure = 29.70 },
        new("Aircraft land the other way", Outcome.Generated, "Refuse the ATIS and use the runway where 3 aircraft land.") { AtisOtherWay = true },
        new("No real ATIS, 3 aircraft landing", Outcome.Generated, "Take the runway from the aircraft.") { HasAtis = false },
        new("No real ATIS, no aircraft", Outcome.Generated, "Take the runway from the wind.") { HasAtis = false, Aircraft = 0 },
        new("Fog and no wind", Outcome.Generated, "Leave the runway out, nothing tells which one is used.") { HasAtis = false, Aircraft = 0, Fog = true },
        new("Controller broadcasts an ATIS", Outcome.Silent, "Stay silent.") { Atis = ["ATIS"], Controllers = ["TWR"] },
        new("Controller without an ATIS", Outcome.Generated, "Leave the runway out, the controller assigns it.") { Controllers = ["TWR"] },
        new("No METAR", Outcome.Silent, "Stay silent, the weather is never invented.") { HasMetar = false, HasAtis = false },
        new("No METAR, but a recent real ATIS", Outcome.Real, "Play the real ATIS, nothing in it is made by the app.") { HasMetar = false },
        new("Broken METAR", Outcome.Silent, "Stay silent, a dew point above the temperature is impossible.") { HasAtis = false, Broken = true },
        new("The two METAR sources contradict each other", Outcome.Silent, "Stay silent, nobody knows which one is right.") { HasAtis = false, OtherMetar = true },
        new("Internet is down", Outcome.Silent, "Stay silent and show which sources failed.") { Offline = true },
    ];

    /// <summary>An HTTP client that answers like the real services, without using the internet.</summary>
    public HttpClient CreateClient(Airport airport) => new(new Answers(this, airport));

    public override string ToString() => Name;

    class Answers(TestScenario s, Airport airport) : HttpMessageHandler
    {
        // The wind blows straight along the longest runway
        readonly RunwayEnd? runway = airport.Runways.MaxBy(r => r.LengthFeet);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (s.Offline) throw new HttpRequestException("No internet connection (test)");
            string host = request.RequestUri!.Host;
            string text = host switch
            {
                "data.vatsim.net" => Vatsim(),
                "api.ivao.aero" => Ivao(),
                "atis.info" => RealAtis(),
                "api.adsb.lol" => Traffic(),
                _ => s.HasMetar ? $"METAR {airport.Icao} {DateTime.UtcNow.AddMinutes(-10):ddHHmm}Z {(s.OtherMetar && host == "metar.vatsim.net" ? Conditions(180, 30, "9999") : s.Broken ? Weather().Replace("15/08", "15/28") : Weather())}" : ""
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }

        // Feet, miles and inches in North America; meters and hectopascals (QNH) elsewhere
        bool American => airport.Icao[0] is 'K' or 'C' or 'P' or 'T';
        string Pressure(double inches) => American ? $"A{inches * 100:0000}" : $"Q{inches * 33.8639:0000}";
        string Conditions(int shift, double inches, string visibility) => $"{Wind(shift):000}12KT {(American ? "10SM" : visibility)} FEW040 15/08 {Pressure(inches)}";

        int Wind(int shift = 0) => ((int)Math.Round((runway?.TrueHeading ?? 270) / 10) * 10 + shift + 350) % 360 + 10;

        string Weather() => s.Fog ? $"00000KT {(American ? "1/8SM" : "0200")} FG VV001 00/00 {Pressure(30)}" : Conditions(0, 30, "9999");

        string RealAtis()
        {
            if (!s.HasAtis || runway == null) return "";
            var used = s.AtisOtherWay ? airport.Runways.MaxBy(r => RunwayPicker.Angle(r.TrueHeading, runway.TrueHeading))! : runway;
            string time = DateTime.UtcNow.AddMinutes(-s.AtisAge).ToString("HHmm");
            string text = $"{airport.Icao} ATIS INFO T {time}Z. {Conditions(s.AtisWindShift, s.AtisPressure, "VIS 10KM")}. LANDING RWY {used.Name}. NOTAMS. THIS IS A TEST. ADVS YOU HAVE INFO T.";
            return JsonSerializer.Serialize(new[] { new { airport = airport.Icao, type = "combined", code = "T", time, datis = text } });
        }

        string Traffic() => JsonSerializer.Serialize(new
        {
            ac = Enumerable.Range(0, runway == null ? 0 : s.Aircraft).Select(i =>
            {
                double nm = 3 + i * 3, rad = runway!.TrueHeading * Math.PI / 180;
                return new
                {
                    hex = $"test{i}", flight = $"TEST{i + 1}", category = "A3", gs = 140, track = runway.TrueHeading, baro_rate = -700,
                    alt_baro = airport.ElevationFeet + nm * 320,
                    lat = runway.Lat - Math.Cos(rad) * nm / 60,
                    lon = runway.Lon - Math.Sin(rad) * nm / 60 / Math.Cos(runway.Lat * Math.PI / 180)
                };
            })
        });

        string Vatsim() => JsonSerializer.Serialize(new
        {
            atis = s.Atis.Select(x => new { callsign = $"{airport.Icao}_{x}", frequency = "118.000" }),
            controllers = s.Controllers.Select(x => new { callsign = $"{airport.Icao}_{x}", frequency = "118.100", facility = 4 })
        });

        // On IVAO the ATIS belongs to the controller's own station
        string Ivao() => JsonSerializer.Serialize(new
        {
            clients = new
            {
                atcs = s.Controllers.Select(x => new
                {
                    callsign = $"{airport.Icao}_{x}",
                    atcSession = new { position = x, frequency = 118.1 },
                    atis = new { lines = s.Atis.Length > 0 ? new[] { "TEST", "TEST ATIS" } : [] }
                })
            }
        });
    }
}
