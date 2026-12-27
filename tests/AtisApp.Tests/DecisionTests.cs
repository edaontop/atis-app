using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

namespace AtisApp.Tests;

public class DecisionTests
{
    static readonly DateTime Now = new(2026, 12, 27, 21, 0, 0);
    static readonly RunwayEnd R24L = new("24L", 0, 0, 240, 9000), R24R = new("24R", 0, 0, 240, 10000), R06L = new("06L", 0, 0, 60, 10000),
        R06R = new("06R", 0, 0, 60, 9000), R33 = new("33", 0, 0, 330, 3000), R15 = new("15", 0, 0, 150, 3000);
    static readonly Airport Field = new("KTST", "Test", 0, 0, 0, [new(118.5, BroadcastKind.Atis, "ATIS")], [R24L, R24R, R06L, R06R, R33, R15]);
    static readonly Station Tower = new("TST_TWR", 118.1), Atis = new("KTST_ATIS", 118.5);

    static Metar Report(string text = "24010KT 10SM CLR 10/05 A3000", int age = 10) => new("KTST", Now.AddMinutes(-age), text, "metar");
    static RealAtis Real(string text = "TST ATIS INFO B 2050Z. 24010KT 10SM CLR 10/05 A3000. ILS RWY 24R. DEPG RWY 24L. NOTAMS. RWY 99 CLSD.", int age = 10, AtisKind kind = AtisKind.Combined)
        => new("KTST", kind, "B", Now.AddMinutes(-age), text, "real");
    static Landing[] Landings(params RunwayEnd[] runways) => runways.Select((r, i) => new Landing(new Aircraft($"{r.Name}{i}", "", 0, 0, 0, 0, 0), r, 3)).ToArray();

    static AtisDecision Decide(Metar? metar = null, bool noMetar = false, RealAtis? real = null, Station[]? atis = null, Station[]? controllers = null,
        Landing[]? landings = null, bool playOver = false, Airport? airport = null, AtisKind kind = AtisKind.Combined)
        => new AtisDecider(new LandingHistory(), new AtisGenerator()).Decide(
            new AirportReport(airport ?? Field, new NetworkAirport(atis ?? [], controllers ?? []), noMetar ? null : metar ?? Report(), real == null ? [] : [real], landings ?? [], []),
            kind, new DecisionOptions { PlayOverNetworkAtis = playOver }, Now);

    [Fact]
    public void Good_real_atis_is_played()
    {
        var d = Decide(real: Real());
        Assert.Equal(Outcome.Real, d.Outcome);
        Assert.StartsWith("TST ATIS INFO B", d.Text);
        Assert.DoesNotContain(d.Checks, c => c.Result == CheckResult.Failed);
    }

    [Fact] public void Network_atis_means_silence() => Assert.Equal(Outcome.Silent, Decide(real: Real(), atis: [Atis]).Outcome);
    [Fact] public void Network_atis_can_be_played_over() => Assert.Equal(Outcome.Real, Decide(real: Real(), atis: [Atis], controllers: [Tower], playOver: true).Outcome);
    [Fact] public void No_metar_means_silence() => Assert.Equal(Outcome.Silent, Decide(real: Real(), noMetar: true).Outcome);
    [Fact] public void Old_metar_means_silence() => Assert.Equal(Outcome.Silent, Decide(metar: Report(age: 91)).Outcome);
    [Fact]
    public void Every_part_says_where_it_comes_from()
    {
        static string Origins(AtisDecision d) => string.Join(", ", d.Parts.Select(p => $"{p.Name}={p.Origin}"));
        var ils = Field with { Runways = Field.Runways.Select(r => r with { HasIls = r.Name == "24R" }).ToList() };
        Assert.Equal("Whole text=Real", Origins(Decide(real: Real())));
        Assert.Equal("Weather=Verified, Runway 24R=Verified, ILS approach=Estimated, Letter P=Invented", Origins(Decide(airport: ils, landings: Landings(R24R, R24R))));
        Assert.Equal("Weather=Verified, Runway 24L=Estimated, Approach type=Missing, Letter P=Invented", Origins(Decide(airport: ils, landings: Landings(R24L))));
        Assert.Equal("Weather=Verified, Runway=Missing, Letter P=Invented", Origins(Decide(metar: Report("00000KT CAVOK 10/05 Q1016"))));
        Assert.Contains("RWY IN USE 24R. ILS APCH.", Decide(airport: ils).Text);
    }

    [Fact]
    public void Network_atis_is_named_and_is_not_a_failure()
    {
        var check = Decide(atis: [Atis]).Checks[0];
        Assert.Equal(("ATIS on the network", CheckResult.Online, "KTST_ATIS"), (check.Name, check.Result, check.Detail));
    }

    [Fact]
    public void Departure_only_runway_is_not_guessed()
    {
        // Frankfurt: 18 has no ILS, 25C has one. Wind 200 favours 18.
        RunwayEnd r18 = new("18", 0, 0, 180, 13000), r25 = new("25C", 0, 0, 250, 13000) { HasIls = true }, r07 = new("07C", 0, 0, 70, 13000) { HasIls = true };
        Assert.Equal(["25C"], RunwayPicker.Pick(Field with { Runways = [r18, r25, r07] }, new Dictionary<string, int>(), WeatherValues.FindWind("20010KT")).Runways);
    }

    public static TheoryData<string, int, string> BadRealAtis => new()
    {
        { "24010KT A3000. ILS RWY 24R.", 91, "Real ATIS is recent" },
        { "24020KT A3000. ILS RWY 24R.", 10, "Wind agrees with the METAR" },
        { "06010KT A3000. ILS RWY 24R.", 10, "Wind agrees with the METAR" },
        { "24010KT A2990. ILS RWY 24R.", 10, "Pressure agrees with the METAR" },
        { "24010KT A3000. ILS RWY 18.", 10, "Runways exist" },
        { "24010KT A3000. ILS RWY 6L.", 10, "Aircraft land there" },
    };

    [Theory]
    [MemberData(nameof(BadRealAtis))]
    public void Bad_real_atis_is_replaced(string text, int age, string failed)
    {
        var d = Decide(real: Real(text, age), landings: Landings(R24R, R24R, R24R));
        Assert.Equal(Outcome.Generated, d.Outcome);
        Assert.Contains(d.Checks, c => c.Name == failed && c.Result == CheckResult.Failed);
        Assert.Contains("RWY IN USE 24R.", d.Text);
    }

    [Fact]
    public void Controller_without_atis_assigns_the_runway()
    {
        var d = Decide(real: Real(), controllers: [Tower]);
        Assert.Equal(Outcome.Generated, d.Outcome);
        Assert.DoesNotContain("RWY", d.Text);
    }

    [Fact]
    public void Departure_frequency_does_not_get_the_arrival_atis()
        => Assert.Equal(Outcome.Generated, Decide(real: Real(kind: AtisKind.Arrival), kind: AtisKind.Departure).Outcome);

    static RunwayChoice Pick(string wind, params RunwayEnd[] landings)
        => RunwayPicker.Pick(Field, landings.GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.Count()), WeatherValues.FindWind(wind));

    [Fact] public void Traffic_beats_wind() => Assert.Equal(["06L"], Pick("24010KT", R06L, R06L).Runways);
    [Fact] public void Two_parallels_are_both_used() => Assert.Equal(["24L", "24R"], Pick("24010KT", R24L, R24R).Runways);
    [Fact] public void One_aircraft_against_the_wind_is_ignored() => Assert.Equal((RunwayBasis.Wind, "24R"), (Pick("24010KT", R06L).Basis, Pick("24010KT", R06L).Runways[0]));
    [Fact] public void Wind_picks_the_longest_suitable_runway() => Assert.Equal(["24R"], Pick("26012KT").Runways);
    [Fact] public void Short_runway_is_not_picked() => Assert.NotEqual("33", Pick("33015KT").Runways[0]);
    [Theory] [InlineData("00000KT")] [InlineData("VRB04KT")] [InlineData("24002KT")]
    public void No_clear_wind_leaves_the_runway_out(string wind) => Assert.Empty(Pick(wind).Runways);

    [Theory]
    [InlineData("APPROACH IN USE RNAV GPS Z RY 13L, RNAV GPS X RY 22L. DEPG RY 13R. NOTAMS RY 4L CLSD", "13L 22L 13R")]
    [InlineData("SIMUL INSTR DEPARTURES IN PROG RWYS 24 AND 25. CTC GC ON 121.75", "24 25")]
    [InlineData("DEPG RWY25, RUNWAY 3 4 LEFT", "25 34L")]
    [InlineData("ILS 8L, ILS 9R, ILS 10. DEPG RWYS, 8R", "8L 9R 10")]
    public void Finds_runways_in_text(string text, string expected) => Assert.Equal(expected, string.Join(" ", RunwayPicker.FindInText(text)));

    [Fact]
    public void Landings_expire_and_count_once()
    {
        var h = new LandingHistory();
        h.Add("KTST", Landings(R24L), Now);
        h.Add("KTST", Landings(R24L), Now.AddMinutes(1));
        Assert.Equal(1, h.Count("KTST", Now.AddMinutes(1))["24L"]);
        Assert.Empty(h.Count("KTST", Now.AddMinutes(40)));
    }

    [Theory]
    [InlineData("VRB01KT 0250 R27/0650N FG SCT001 00/M00 Q1019 NOSIG", "VRB01KT VIS 250M RVR RWY 27 650M FG SCT001 00/M00 Q1019 NOSIG")]
    [InlineData("AUTO 22020KT 9999 // OVC028/// 04/01 Q0997 TEMPO 23020G30KT BKN012", "22020KT VIS 10KM OVC028 04/01 Q0997")]
    [InlineData("05004KT 1 1/2SM -RASN BR R04R/2800V3500FT/U OVC005 08/02 A3028 RMK AO2 SLP253 $", "05004KT 1 1/2SM -RASN BR RVR RWY 04R 2800FT OVC005 08/02 A3028")]
    [InlineData("24005MPS 200V270 3000 1200SW +SHSN 01/M01 Q1002", "24005MPS 200V270 VIS 3000M +SHSN 01/M01 Q1002")]
    public void Weather_is_copied_from_the_metar(string metar, string expected) => Assert.Equal(expected, AtisGenerator.Weather(metar));

    [Fact]
    public void Letter_moves_with_each_new_metar()
    {
        var g = new AtisGenerator();
        var none = new RunwayChoice([], RunwayBasis.None, "");
        string first = g.Write(Report(age: 60), none), same = g.Write(Report(age: 60), none), next = g.Write(Report(age: 0), none);
        Assert.Equal(first, same);
        Assert.NotEqual(first.Split(' ')[3], next.Split(' ')[3]);
    }
}
