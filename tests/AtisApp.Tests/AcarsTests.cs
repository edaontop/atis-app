using System.Net;
using AtisApp.Core.Acars;
using AtisApp.Core.Decisions;
using AtisApp.Core.Playback;
using AtisApp.Core.Sources;

namespace AtisApp.Tests;

public class AcarsTests
{
    /// <summary>Pretends to be the ACARS network and all the weather services.</summary>
    class FakeNetwork : HttpMessageHandler
    {
        public readonly Queue<string> Mail = [];
        public readonly List<(string To, string Text)> Sent = [];
        public readonly List<string> Addresses = [];
        public string Online = "", Error = "", Vatsim = """{"atis":[],"controllers":[]}""";
        public bool SendingFails;
        public int Polls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            string url = request.RequestUri!.ToString();
            Addresses.Add(url);
            string text = url.Contains("hoppie") ? await AcarsAsync(request) : url.Contains("vatsim-data") ? Vatsim
                : url.Contains("adsb") ? """{"ac":[]}""" : url.Contains("atis.info") ? ""
                : $"METAR LKPR {DateTime.UtcNow:ddHHmm}Z 24011KT 9999 FEW040 15/08 Q1018";
            return new(HttpStatusCode.OK) { Content = new StringContent(text) };
        }

        async Task<string> AcarsAsync(HttpRequestMessage request)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            var form = (await request.Content!.ReadAsStringAsync()).Split('&').Select(x => x.Split('='))
                .ToDictionary(x => x[0], x => WebUtility.UrlDecode(x[1]));
            if (Error.Length > 0) return $"error {{{Error}}}";
            switch (form["type"])
            {
                case "poll":
                    Polls++;
                    return "ok " + (Mail.TryDequeue(out var mail) ? mail : "");
                case "telex":
                    if (SendingFails) throw new HttpRequestException("no connection");
                    Sent.Add((form["to"], form["packet"]));
                    return "ok";
                default:
                    return $"ok {{{Online}}}";
            }
        }
    }

    readonly FakeNetwork network = new() { Online = "CSA123" };
    readonly AtisStation station;
    DateTime now = DateTime.UtcNow;

    public AcarsTests()
    {
        var http = new HttpClient(network);
        station = new(AirportDatabaseTests.Sample(), new AirportReporter(new WebSource(http)),
            new AtisDecider(new LandingHistory(), new AtisGenerator()), new Hoppie(http, "SecretCode", "ATISTST"), () => 0.5);
    }

    async Task Poll(string mail = "", SessionSettings? settings = null)
    {
        if (mail.Length > 0) network.Mail.Enqueue(mail);
        now = now.AddSeconds(61);
        station.Update(settings ?? new(), now);
        await station.Working;
    }

    [Fact]
    public void Reads_messages()
    {
        var messages = Hoppie.ReadMessages(" {CSA123 telex {LKPR}} {BAW1 telex {EGLL\nARR}} {EGLL cpdlc {/data2/1//Y/HELLO}}");
        Assert.Equal([new("CSA123", "telex", "LKPR"), new("BAW1", "telex", "EGLL\nARR"), new("EGLL", "cpdlc", "/data2/1//Y/HELLO")], messages);
        Assert.Empty(Hoppie.ReadMessages(""));
    }

    [Theory]
    [InlineData("LKPR")]
    [InlineData("lkpr arr")]
    [InlineData("REQUEST ATIS LKPR")]
    public async Task Answers_the_aircraft_that_asked(string request)
    {
        await Poll($"{{CSA123 telex {{{request}}}}}");
        var (to, text) = Assert.Single(network.Sent);
        Assert.Equal("CSA123", to);
        Assert.StartsWith("UNOFFICIAL ATIS MADE FROM METAR. RUNWAY ESTIMATED, ", text);
        Assert.Contains("LETTER MADE UP. LKPR ATIS INFO", text);
        Assert.Contains("Q1018", text);
        Assert.Matches("^[A-Z0-9 .,/()+:'-]+$", text);
        Assert.True(station.Connected);
        Assert.StartsWith("LKPR sent to CSA123", station.LastAnswer);
    }

    [Fact]
    public async Task Never_writes_first()
    {
        await Poll();
        await Poll();
        Assert.Equal(2, network.Polls);
        Assert.Empty(network.Sent);
    }

    [Fact]
    public async Task Stays_out_of_the_way_of_a_controller()
    {
        network.Vatsim = """{"atis":[{"callsign":"LKPR_ATIS","frequency":"122.160"}],"controllers":[]}""";
        await Poll("{CSA123 telex {LKPR}}");
        Assert.Equal("LKPR NO ATIS FROM THIS STATION. A CONTROLLER IS BROADCASTING THIS ATIS ON THE NETWORK.", network.Sent.Single().Text);
    }

    [Fact]
    public async Task Explains_how_to_ask()
    {
        await Poll("{CSA123 telex {HELLO}}");
        Assert.Contains("FOUR LETTER AIRPORT CODE", network.Sent.Single().Text);
    }

    [Fact]
    public async Task Two_stations_do_not_answer_each_other_forever()
    {
        await Poll("{CSA123 telex {LKPR}} {CSA123 telex {HELLO}}");
        Assert.Equal(2, network.Sent.Count);
        foreach (var (_, text) in network.Sent.ToList()) await Poll($"{{ATISXYZ telex {{{text}}}}}");
        Assert.Equal(2, network.Sent.Count);
    }

    [Fact]
    public async Task Ignores_requests_from_an_earlier_flight()
    {
        await Poll("{OLD1 telex {LKPR}} {CSA123 telex {LKPR}}");
        Assert.Equal("CSA123", network.Sent.Single().To);
    }

    [Fact]
    public async Task Does_not_poll_too_often()
    {
        await Poll();
        station.Update(new(), now.AddSeconds(44));
        await station.Working;
        Assert.Equal(1, network.Polls);
    }

    [Fact]
    public async Task Sends_again_after_a_lost_connection()
    {
        network.SendingFails = true;
        await Poll("{CSA123 telex {LKPR}}");
        Assert.Empty(network.Sent);
        network.SendingFails = false;
        await Poll();
        await Poll();
        Assert.Single(network.Sent);
    }

    [Fact]
    public async Task Spreads_many_requests_over_several_polls()
    {
        await Poll("{CSA123 telex {LKPR}} {CSA123 telex {EGLL}} {CSA123 telex {A}} {CSA123 telex {B}}");
        Assert.Equal(3, network.Sent.Count);
        await Poll();
        Assert.Equal(4, network.Sent.Count);
    }

    [Theory]
    [InlineData("invalid logon code", "not valid")]
    [InlineData("callsign already in use", "taken")]
    public async Task Says_what_is_wrong(string error, string expected)
    {
        network.Error = error;
        await Poll();
        Assert.False(station.Connected);
        Assert.Contains(expected, station.Problem);
        network.Error = "";
        await Poll();
        Assert.Equal("", station.Problem);
    }

    [Fact]
    public async Task Keeps_the_code_out_of_addresses()
    {
        await Poll("{CSA123 telex {LKPR}}");
        Assert.DoesNotContain(network.Addresses, a => a.Contains("SecretCode"));
    }

    [Fact]
    public async Task Stops_when_closed()
    {
        station.Dispose();
        await Poll();
        Assert.Equal(0, network.Polls);
    }
}
