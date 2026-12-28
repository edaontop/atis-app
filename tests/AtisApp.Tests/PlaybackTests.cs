using System.Net;
using AtisApp.Core;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Playback;
using AtisApp.Core.Sources;

namespace AtisApp.Tests;

public class PlaybackTests
{
    static float[] Tone(int samples) => Enumerable.Range(0, samples).Select(i => (float)Math.Sin(i * 0.285)).ToArray();
    static double Loudness(LoopingBroadcast b, int samples)
    {
        var x = new float[samples];
        b.Read(x);
        return Math.Sqrt(x.Average(v => v * v));
    }

    // The filters need a rate above 5800, so the sound tests use a real one
    static LoopingBroadcast Broadcast(double signal = 1) => new(22050, 0.025) { Signal = signal };

    [Fact] public void Nothing_to_play_is_silence() => Assert.Equal(0, Loudness(Broadcast(), 22050));

    [Fact]
    public void Speech_pauses_and_repeats()
    {
        var b = Broadcast();
        b.Play(Tone(22050 * 2));
        Loudness(b, 22050);                               // settle
        double speech = Loudness(b, 22050 / 2);
        Loudness(b, 22050);                               // into the pause
        double pause = Loudness(b, 22050);
        Loudness(b, 22050 * 2);                           // next round
        Assert.True(pause < speech / 4, $"{pause} {speech}");
        Assert.True(Loudness(b, 22050 / 2) > pause * 3);
    }

    [Fact]
    public void Out_of_range_is_silent()
    {
        var b = Broadcast(signal: 0);
        b.Play(Tone(22050 * 5));
        Loudness(b, 22050);
        Assert.True(Loudness(b, 22050) < 0.001);
    }

    [Fact]
    public void Stop_is_immediate()
    {
        var b = Broadcast();
        b.Play(Tone(22050));
        Loudness(b, 5000);
        b.Stop();
        Assert.False(b.IsPlaying);
        Assert.Equal(0, Loudness(b, 100));
    }

    class FakeOutput : IBroadcastOutput
    {
        public List<string> Played = [];
        public bool Playing;
        public double Signal { get; set; }
        public double Volume { get; set; }
        public Task PlayAsync(string speech, string icao, CancellationToken cancel) { Played.Add(speech); Playing = true; return Task.CompletedTask; }
        public void Stop() => Playing = false;
    }

    class FakeWeb : HttpMessageHandler
    {
        public string Vatsim = """{"atis":[],"controllers":[]}""";
        public TaskCompletionSource? Hold;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (Hold != null) await Hold.Task;
            string url = request.RequestUri!.ToString();
            string text = url.Contains("vatsim-data") ? Vatsim : url.Contains("adsb") ? """{"ac":[]}""" : url.Contains("atis.info") ? ""
                : $"METAR {(url.Contains("EGLL") ? "EGLL" : "LKPR")} {DateTime.UtcNow:ddHHmm}Z 24011KT 9999 Q1018";
            return new(HttpStatusCode.OK) { Content = new StringContent(text) };
        }
    }

    readonly FakeOutput output = new();
    readonly FakeWeb web = new();
    readonly AtisSession session;
    readonly DateTime now = DateTime.UtcNow;
    static readonly RadioState NearPrague = new(122.160, 50.3, 14.26, 9000, 0.7), NearLondon = new(122.160, 51.6, -0.46, 9000, 0.7);

    public PlaybackTests() => session = new(AirportDatabaseTests.Sample(), new AirportReporter(new WebSource(new HttpClient(web))),
        new AtisDecider(new LandingHistory(), new AtisGenerator()), output);

    async Task Update(RadioState? radio, DateTime time) { session.Update(radio, time); await session.Refreshing; }

    [Fact]
    public async Task Tuning_the_atis_plays_it()
    {
        await Update(NearPrague, now);
        Assert.Equal("LKPR", session.Status.Airport!.Icao);
        Assert.Contains("Runway in use two four", Assert.Single(output.Played));
        Assert.StartsWith("Roozinyeh", output.Played[0]);
        Assert.Equal((1, 0.7), (output.Signal, output.Volume));
        Assert.Contains(session.Status.Answers, a => a.Url == "https://aviationweather.gov/api/data/metar?ids=LKPR");
    }

    [Fact]
    public async Task Unchanged_atis_is_not_started_again()
    {
        await Update(NearPrague, now);
        await Update(NearPrague, now.AddMinutes(3));
        Assert.Single(output.Played);
    }

    [Fact]
    public async Task Tuning_away_or_flying_away_stops_it()
    {
        await Update(NearPrague, now);
        await Update(NearPrague with { Mhz = 121.5 }, now);
        Assert.False(output.Playing);
        await Update(NearPrague, now);
        Assert.True(output.Playing);
        await Update(NearPrague with { Lat = 45 }, now);
        Assert.False(output.Playing);
        Assert.Null(session.Status.Airport);
    }

    [Fact]
    public void Radio_with_an_atis_is_chosen()
    {
        var com1 = NearPrague with { Mhz = 121.5, Name = "COM1" };
        var com2 = NearPrague with { Name = "COM2" };
        Assert.Equal("COM2", session.Choose([com1, com2])!.Name);
        Assert.Equal("COM1", session.Choose([com1, com1 with { Name = "COM2" }])!.Name);
        Assert.Equal("COM2", session.Choose([com2 with { Volume = 0, Name = "COM1" }, com2])!.Name);   // turned down on COM1
        Assert.Null(session.Choose([]));
    }

    [Fact]
    public async Task Station_known_only_to_the_simulator_plays()
    {
        await Update(NearPrague with { Mhz = 133.333, Station = "LKPR" }, now);
        Assert.Equal("LKPR", session.Status.Airport!.Icao);
        await Update(NearPrague with { Mhz = 133.333, Station = "EGLL" }, now);   // out of range
        Assert.Null(session.Status.Airport);
    }

    [Fact]
    public async Task Same_frequency_at_another_airport_switches()
    {
        await Update(NearPrague, now);
        await Update(NearLondon, now);
        Assert.Equal("EGLL", session.Status.Airport!.Icao);
        Assert.Equal(2, output.Played.Count);
    }

    [Fact]
    public async Task Late_answer_after_tuning_away_is_ignored()
    {
        web.Hold = new();
        session.Update(NearPrague, now);
        var pending = session.Refreshing;
        session.Update(null, now);
        web.Hold.SetResult();
        await pending;
        Assert.Empty(output.Played);
    }

    [Fact]
    public async Task Settings_change_asks_again()
    {
        web.Vatsim = """{"atis":[{"callsign":"LKPR_ATIS","frequency":"122.160"}],"controllers":[]}""";
        await Update(NearPrague, now);
        Assert.Equal(Outcome.Silent, session.Status.Decision!.Outcome);
        session.Settings = session.Settings with { Decision = new DecisionOptions { PlayOverNetworkAtis = true } };
        await Update(NearPrague, now);
        Assert.True(output.Playing);
    }

    [Fact]
    public async Task Airport_without_atis_frequency_works_by_code()
    {
        var airport = new Airport("LKPR", "Prague", 50.1, 14.26, 1200, [], []);
        session.Update(NearPrague with { Mhz = 0 }, now, airport);
        await session.Refreshing;
        Assert.Single(output.Played);
        session.Update(NearPrague with { Mhz = 0, Lat = 40 }, now, airport);
        Assert.False(output.Playing);
    }

    [Theory]
    [InlineData("D-ATIS ARR", AtisKind.Arrival)]
    [InlineData("ATIS DEP", AtisKind.Departure)]
    [InlineData("D-ATIS ARR/DEP", AtisKind.Combined)]
    [InlineData("ATIS", AtisKind.Combined)]
    public void Frequency_says_which_atis_it_is(string description, AtisKind kind)
        => Assert.Equal(kind, AtisSession.Kind(new Airport("X", "", 0, 0, 0, [new(118, BroadcastKind.Atis, description)], []), 118));

    [Theory]
    [InlineData("Václav Havel Airport / Test (Old)", "Vaclav Havel Airport Test")]
    public void Names_are_plain_letters(string name, string expected)
        => Assert.Equal(expected, SpokenNames.For(new Airport("X", name, 0, 0, 0, [], [])));
}

public class ScenarioTests
{
    public static TheoryData<int, Network> All
    {
        get
        {
            var data = new TheoryData<int, Network>();
            for (int i = 0; i < TestScenario.All.Count; i++) { data.Add(i, Network.Vatsim); data.Add(i, Network.Ivao); }
            return data;
        }
    }

    static async Task<(AirportReport Report, AtisDecision Decision)> Decide(TestScenario s, Network network = Network.Vatsim, string icao = "KTST")
    {
        var airport = new Airport(icao, "Test field", 40, -80, 500, [new(118, BroadcastKind.Atis, "ATIS")],
            [new("09", 40, -80.02, 90, 10000), new("27", 40, -79.98, 270, 10000)]);
        var report = await new AirportReporter(new WebSource(s.CreateClient(airport))).GetAsync(airport, network);
        return (report, new AtisDecider(new LandingHistory(), new AtisGenerator()).Decide(report, AtisKind.Combined, new DecisionOptions(), DateTime.UtcNow));
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task Scenario_ends_as_described(int index, Network network)
    {
        var s = TestScenario.All[index];
        var (_, d) = await Decide(s, network);
        Assert.Equal(s.Outcome, d.Outcome);
        if (s.Outcome == Outcome.Generated) Assert.Equal(!s.Expected.StartsWith("Leave the runway out"), d.Text.Contains("RWY IN USE 09."));
    }

    [Fact]
    public async Task Europe_gets_qnh_and_America_gets_altimeter()
    {
        foreach (var s in TestScenario.All.Where(s => s.Outcome != Outcome.Silent))
        {
            string europe = AtisSpeech.ToSpeech((await Decide(s, icao: "LKPR")).Decision.Text, "test"), america = AtisSpeech.ToSpeech((await Decide(s)).Decision.Text, "test");
            Assert.Contains("q n h one zero one six", europe);
            Assert.DoesNotContain("altimeter", europe);
            Assert.Contains("altimeter three zero zero zero", america);
            Assert.DoesNotContain("q n h", america);
        }
    }

    [Fact]
    public async Task Log_has_everything_needed_to_check_the_decision()
    {
        string folder = Directory.CreateTempSubdirectory("atis-log").FullName;
        try
        {
            var s = TestScenario.All[4];
            var (report, decision) = await Decide(s);
            var log = new DecisionLog(folder);
            log.Add(report, decision, DateTime.UtcNow);
            log.Add(report, decision, DateTime.UtcNow);
            string text = File.ReadAllText(Assert.Single(Directory.GetFiles(folder)));
            foreach (string part in new[] { "GENERATED", "Failed   Aircraft land there", "TEST1", "https://atis.info/api/KTST", "https://api.adsb.lol/", "https://aviationweather.gov/", "LANDING RWY 27" })
                Assert.Contains(part, text);
        }
        finally { Directory.Delete(folder, true); }
    }
}
