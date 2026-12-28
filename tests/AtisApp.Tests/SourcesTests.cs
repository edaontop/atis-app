using System.Net;
using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

namespace AtisApp.Tests;

public class SourcesTests
{
    static readonly DateTime Now = new(2026, 12, 27, 21, 40, 0, DateTimeKind.Utc);

    const string VatsimJson = """
        {"atis":[{"callsign":"KDEN_A_ATIS","frequency":"125.600"},{"callsign":"EDDF_D_ATIS","frequency":"118.730"}],
         "controllers":[{"callsign":"DEN_TWR","frequency":"133.300","facility":4},{"callsign":"DEN_CTR","frequency":"125.900","facility":6},
                        {"callsign":"DEN_OBS","frequency":"199.998","facility":0},{"callsign":"EDDF_TWR","frequency":"119.900","facility":4}]}
        """;

    [Fact]
    public void Vatsim_finds_atis_and_airport_controllers_only()
    {
        var v = Vatsim.Parse(VatsimJson, "KDEN");
        Assert.Equal(new Station("KDEN_A_ATIS", 125.6), Assert.Single(v.Atis));
        Assert.Equal("DEN_TWR", Assert.Single(v.Controllers).Callsign);
    }

    [Fact]
    public void Vatsim_without_stations_is_empty() => Assert.Empty(Vatsim.Parse(VatsimJson, "LKPR").Controllers);

    [Fact]
    public void Ivao_approach_can_have_the_atis_of_another_airport()
    {
        const string Json = """
            {"clients":{"atcs":[{"callsign":"SBWT_APP","atcSession":{"frequency":119.95,"position":"APP"},"atis":{"lines":["voice","Information ALPHA SBCT 281100Z 13005KT RMK SBBI RNP Z 36"]}}]}}
            """;
        Assert.Equal("SBWT_APP", Assert.Single(Ivao.Parse(Json, "SBCT").Atis).Callsign);
        Assert.Empty(Ivao.Parse(Json, "SBBI").Atis);
    }

    [Fact]
    public void Ivao_atis_belongs_to_the_controller()
    {
        var v = Ivao.Parse("""
            {"clients":{"atcs":[
              {"callsign":"EGPH_TWR","atcSession":{"frequency":118.705,"position":"TWR"},"atis":{"lines":["voice","INFORMATION KILO"]}},
              {"callsign":"EGPH_GND","atcSession":{"frequency":121.755,"position":"GND"},"atis":null},
              {"callsign":"EGPX_CTR","atcSession":{"frequency":135.53,"position":"CTR"}}]}}
            """, "EGPH");
        Assert.Equal("EGPH_TWR", Assert.Single(v.Atis).Callsign);
        Assert.Equal(2, v.Controllers.Count);
    }

    [Theory]
    [InlineData("METAR LKPR 272130Z 23011KT 9999 Q1018 NOSIG\n", "2026-12-27T21:30")]
    [InlineData("LKPR 272130Z 23011KT 9999 Q1018 NOSIG", "2026-12-27T21:30")]
    [InlineData("SPECI LKPR 302350Z 23011KT 9999 Q1018 NOSIG", "2026-11-30T23:50")]   // last month
    public void Metar_is_read(string text, string time)
    {
        var m = MetarSource.Parse(text, "LKPR", "test", Now)!;
        Assert.Equal(DateTime.Parse(time), m.Time);
        Assert.StartsWith("23011KT", m.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("METAR EGLL 272130Z 23011KT")]
    [InlineData("<html>error</html>")]
    public void Metar_that_is_not_ours_is_rejected(string text) => Assert.Null(MetarSource.Parse(text, "LKPR", "test", Now));

    [Fact]
    public void Real_atis_is_read()
    {
        var list = RealAtisSource.Parse("""[{"airport":"KDEN","type":"arr","code":"U","datis":"DEN ARR INFO U","time":"2053"},{"airport":"KDEN","type":"dep","code":"H","datis":"x","time":"2355"}]""", Now);
        Assert.Equal(AtisKind.Arrival, list[0].Kind);
        Assert.Equal(new DateTime(2026, 12, 27, 20, 53, 0), list[0].Time);
        Assert.Equal(new DateTime(2026, 12, 26, 23, 55, 0), list[1].Time);   // yesterday, not in the future
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{"error":"No results found"}""")]
    public void Real_atis_missing_is_empty(string json) => Assert.Empty(RealAtisSource.Parse(json, Now));

    static Aircraft Plane(double lat, double lon, double altitude = 3000, double track = 239, double climb = -700) => new("id", "CSA1", lat, lon, altitude, track, climb);
    static readonly Airport Prague = AirportDatabaseTests.Sample().Find("LKPR")!;
    static string[] LandingOn(Aircraft a) => Traffic.FindLandings(Prague, [a]).Select(l => l.Runway.Name).ToArray();

    [Fact] public void Aircraft_on_the_centreline_is_landing() => Assert.Equal(["24"], LandingOn(Plane(50.1526, 14.3876)));
    [Fact] public void Climbing_aircraft_is_not_landing() => Assert.Empty(LandingOn(Plane(50.1526, 14.3876, climb: 1500)));
    [Fact] public void Aircraft_beside_the_centreline_is_not_landing() => Assert.Empty(LandingOn(Plane(50.18, 14.3876)));
    [Fact] public void Aircraft_flying_across_is_not_landing() => Assert.Empty(LandingOn(Plane(50.1526, 14.3876, track: 180)));
    [Fact] public void High_aircraft_is_not_landing() => Assert.Empty(LandingOn(Plane(50.1526, 14.3876, altitude: 12000)));

    [Fact]
    public void Traffic_skips_helicopters_and_aircraft_on_the_ground()
    {
        var list = Traffic.Parse("""
            {"ac":[{"hex":"1","flight":"CSA1  ","lat":50.1,"lon":14.3,"alt_baro":3000,"track":240,"gs":140,"baro_rate":-700,"category":"A3"},
                   {"hex":"2","lat":50.1,"lon":14.3,"alt_baro":"ground","track":240,"gs":15},
                   {"hex":"3","lat":50.1,"lon":14.3,"alt_baro":900,"track":240,"gs":90,"category":"A7"}]}
            """);
        Assert.Equal("CSA1", Assert.Single(list).Callsign);
    }

    class Fake(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(answer(request.RequestUri!.ToString()));
        }
    }

    static HttpResponseMessage Ok(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };

    [Fact]
    public async Task Same_address_is_downloaded_once()
    {
        var fake = new Fake(_ => Ok("x"));
        var web = new WebSource(new HttpClient(fake));
        await web.GetAsync("http://test/", TimeSpan.FromMinutes(5));
        await web.GetAsync("http://test/", TimeSpan.FromMinutes(5));
        Assert.Equal(1, fake.Calls);
    }

    [Fact]
    public async Task One_broken_source_does_not_stop_the_others()
    {
        string metar = $"METAR LKPR {DateTime.UtcNow:ddHHmm}Z 23011KT 9999 Q1018";
        var fake = new Fake(url => url.Contains("metar.vatsim") ? Ok(metar) : url.Contains("vatsim-data") ? Ok("not json") : new(HttpStatusCode.InternalServerError));
        var report = await new AirportReporter(new WebSource(new HttpClient(fake))).GetAsync(Prague, Network.Vatsim);
        Assert.Equal("metar.vatsim.net", report.Metar!.Source);   // the backup was used
        Assert.Null(report.Online);
        Assert.Null(report.RealAtis);
        Assert.Null(report.Landings);
        Assert.Equal(3, report.Problems.Count);
    }
}
