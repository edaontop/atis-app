using AtisApp.Core;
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
    [Fact]
    public void Network_atis_can_be_played_over() =>
        Assert.Equal(Outcome.Real, Decide(real: Real(), atis: [Atis], controllers: [Tower], playOver: true).Outcome);
    [Fact] public void No_metar_means_silence() => Assert.Equal(Outcome.Silent, Decide(noMetar: true).Outcome);
    [Fact] public void Real_atis_can_be_played_without_a_metar() => Assert.Equal(Outcome.Real, Decide(real: Real(), noMetar: true).Outcome);
    [Theory]
    [InlineData("24010KT 10SM. ILS RWY 24R.")]          // no pressure
    [InlineData("24010KT A3000. ILS RWY 18.")]          // no such runway
    [InlineData("24010KT A3000. VISUAL APCHS.")]        // no runway
    [InlineData("24010KT 10/25 A3000. ILS RWY 24R.")]   // impossible dew point
    public void Without_a_metar_the_real_atis_must_be_complete(string text) =>
        Assert.Equal(Outcome.Silent, Decide(real: Real(text), noMetar: true).Outcome);

    [Theory]
    [InlineData("24010KT 10SM CLR 10/15 A3000")]
    [InlineData("24010KT 10SM CLR 80/05 A3000")]
    [InlineData("24010KT 10SM CLR 10/05 A4500")]
    [InlineData("99010KT 10SM CLR 10/05 A3000")]
    [InlineData("240199KT 10SM CLR 10/05 A3000")]
    [InlineData("AUTO RMK AO2 SLPNO")]
    public void Broken_metar_is_not_used(string metar) => Assert.Equal(Outcome.Silent, Decide(metar: Report(metar)).Outcome);

    [Theory]
    [InlineData("06010KT 10SM CLR 10/05 A3000", Outcome.Silent)]
    [InlineData("24010KT 10SM CLR 10/05 A2980", Outcome.Silent)]
    [InlineData("23012KT 10SM CLR 10/05 A3001", Outcome.Generated)]
    public void Contradicting_metars_are_not_used(string second, Outcome expected) =>
        Assert.Equal(expected, Decide(metar: Report() with { Second = Report(second) }).Outcome);

    [Fact]
    public void Forecast_wind_does_not_choose_the_runway()
    {
        var d = Decide(metar: Report("10SM CLR 10/05 A3000 TEMPO 06020KT"));
        Assert.DoesNotContain("RWY", d.Text);
        Assert.Contains(d.Parts, p => p is { Name: "Wind", Origin: Origin.Missing });
    }

    const string GoodText = "KTST ATIS INFO P 2050Z. RWY IN USE 24R. 24010G20KT VIS 9000M FEW040 M01/M05 Q1016. ACK INFO P ON FIRST CTC.";
    static string? Guard(string text, string? speech = null) => AtisGuard.CheckGenerated(text, speech ?? AtisSpeech.ToSpeech(text, ""), Report("24010G20KT 9000 FEW040 M01/M05 Q1016 TEMPO 30030KT 0500 FG"), Field, ["24R"]);

    [Fact]
    public void Variable_direction_is_read()
    {
        var d = Decide(metar: Report("28008KT 250V310 9999 NSC 20/10 Q1014"));
        Assert.Contains("250V310", d.Text);
        Assert.DoesNotContain(d.Parts, p => p.Name == "Part of the METAR");
    }

    [Fact]
    public void Variable_direction_without_a_wind_is_left_out() =>
        Assert.DoesNotContain("200V010", Decide(metar: Report("28004KYT 200V010 7000 NSC 34/10 Q1014")).Text);

    [Fact] public void Guard_lets_a_correct_text_through() => Assert.Null(Guard(GoodText));

    [Theory]
    [InlineData("24010G20KT", "24012G20KT")]
    [InlineData("24010G20KT", "30030KT")]        // only in the forecast
    [InlineData("VIS 9000M", "VIS 0500M")]
    [InlineData("FEW040", "FEW040 BKN010")]
    [InlineData("FEW040", "FEW040 FG")]
    [InlineData("FEW040", "FEW040 FEW040")]
    [InlineData("M01/M05", "01/M05")]
    [InlineData("Q1016", "Q1017")]
    [InlineData("RWY IN USE 24R", "RWY IN USE 24L")]
    [InlineData("RWY IN USE 24R", "RWY IN USE 18")]
    [InlineData("2050Z", "2150Z")]
    [InlineData("ACK", "BIRD ACTIVITY. ACK")]
    public void Guard_stops_anything_that_is_not_in_the_sources(string right, string wrong) =>
        Assert.NotNull(Guard(GoodText.Replace(right, wrong)));

    [Theory]
    [InlineData("two four zero degrees, one zero", "two four zero degrees, one one")]
    [InlineData("gusting two zero", "gusting two five")]
    [InlineData("temperature minus one", "temperature one")]
    [InlineData("one zero one six", "one zero one niner")]
    [InlineData("wind", "breeze")]
    public void Guard_stops_a_reading_mistake(string right, string wrong)
    {
        string speech = AtisSpeech.ToSpeech(GoodText, "");
        Assert.Contains(right, speech.ToLowerInvariant());
        Assert.NotNull(Guard(GoodText, speech.ToLowerInvariant().Replace(right, wrong)));
    }

    [Fact]
    public void Runway_pair_read_as_a_temperature_is_caught()   // a real mistake, Tokyo's "DEP RWY 05/34R"
        => Assert.NotNull(AtisGuard.CheckReal("Departure runway temperature five, dew point three four, Romeo", Report()));

    [Fact]
    public void Real_atis_with_two_letters_is_refused() =>
        Assert.Equal(Outcome.Generated, Decide(real: Real("24010KT 10/05 A3000. ILS RWY 24R. ADVS YOU HAVE INFO D.")).Outcome);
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
        Assert.Contains("ILS RWY 24R APCH IN USE. LDG RWY 24R. ADVS ON INITIAL CTC YOU HAVE INFO P.", Decide(airport: ils).Text);
        Assert.Contains("Z. ILS APCH. RWY IN USE 24R. 24010KT", Decide(airport: ils, metar: Report("24010KT 9999 10/05 Q1016")).Text);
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
    public void Our_letter_is_not_reported_to_a_controller()
    {
        Assert.EndsWith("A3000.", Decide(controllers: [Tower]).Text);
        Assert.EndsWith("Q1016.", Decide(controllers: [Tower], metar: Report("24010KT 9999 10/05 Q1016")).Text);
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

    [Theory]
    [InlineData(10, 10, "ARRIVAL")]
    [InlineData(200, 10, "DEPARTURE")]
    public void Recent_departure_atis_replaces_an_old_arrival_one(int arrivalAge, int departureAge, string expected)
    {
        var real = new[] { Real("24010KT A3000. ILS RWY 24R. DEPARTURE", departureAge, AtisKind.Departure), Real("24010KT A3000. ILS RWY 24R. ARRIVAL", arrivalAge, AtisKind.Arrival) };
        var d = new AtisDecider(new LandingHistory(), new AtisGenerator()).Decide(new AirportReport(Field, new NetworkAirport([], []), null, real, [], []), AtisKind.Combined, new DecisionOptions(), Now);
        Assert.EndsWith(expected, d.Text);
    }

    static readonly Airport Boston = Field with { Icao = "KBOS", Lat = 42.36, Lon = -71.01 }, Seattle = Field with { Icao = "KSEA", Lat = 47.45, Lon = -122.31 };

    [Fact]
    public void Wind_is_magnetic_like_in_a_real_atis()
    {
        // The real ATIS of 27 December 2026 differed from the METAR by +20 in Boston and by -20 in Seattle (-15 before rounding)
        Assert.Contains("25010KT 220V300", Decide(airport: Boston, metar: Report("24010KT 210V290 10SM 10/05 A3000")).Text);
        Assert.Contains("35010KT", Decide(airport: Seattle, metar: Report("36010KT 10SM 10/05 A3000")).Text);
        Assert.Contains("00000KT", Decide(airport: Boston, metar: Report("00000KT 10SM 10/05 A3000")).Text);
        var arctic = Boston with { Runways = [new("16T", 0, 0, 160, 5000), new("34T", 0, 0, 340, 5000)] };
        Assert.Contains("16010KT", Decide(airport: arctic, metar: Report("16010KT 10SM 10/05 A3000")).Text);
        Assert.Contains(Decide(airport: Seattle).Parts, p => p.Name == "Wind direction" && p.Detail.StartsWith("240 true"));
    }

    [Theory]   // compared with real ATIS of 28 and 29 December 2026
    [InlineData("LKPR", 50.10, 14.26, "23013KT", "23013KT")]
    [InlineData("EPWA", 52.17, 20.97, "26014KT", "26014KT")]
    [InlineData("SBGL", -22.81, -43.25, "16010KT", "16010KT")]
    [InlineData("RKSI", 37.46, 126.44, "05005KT", "06005KT")]
    [InlineData("YMML", -37.67, 144.84, "23015KT", "22015KT")]
    public void Wind_turns_only_where_the_real_atis_does(string icao, double lat, double lon, string metar, string atis) =>
        Assert.Contains(atis, Decide(airport: Field with { Icao = icao, Lat = lat, Lon = lon }, metar: Report(metar + " 9999 10/05 Q1013")).Text);

    [Fact]
    public void Storms_from_the_remarks_are_read_in_the_US()
    {
        string text = Decide(metar: Report("24010KT 10SM CLR 10/05 A3000 RMK AO2 FRQ LTGICCG DSNT W-N SLP123 CB DSNT NW MOV E T01000050")).Text;
        Assert.Contains("A3000. FRQ LTG DSNT W-N. CB DSNT NW. RWY IN USE", text);
    }

    [Theory]   // from the test values published with the model
    [InlineData(2025, 28, 89, -121, -99.77)]
    [InlineData(2025, 3, -50, -103, 27.96)]
    [InlineData(2025.5, 69, 38, -144, 12.93)]
    [InlineData(2025.5, 44, 33, -118, 11.1)]
    [InlineData(2026, 47, -72, -22, -6.32)]
    [InlineData(2026.5, 14, 0, 80, -3.1)]
    [InlineData(2026.5, 12, -79, 115, -137.58)]
    [InlineData(2027, 44, 22, 174, 6.46)]
    [InlineData(2027, 61, 59, -77, -16.48)]
    [InlineData(2027.5, 60, 27, 65, 1.85)]
    [InlineData(2028, 49, 20, 167, 5.1)]
    [InlineData(2028, 21, 6, -32, -14.34)]
    [InlineData(2028.5, 39, -65, -88, 29.45)]
    [InlineData(2028.5, 65, 48, 148, -9.55)]
    public void Magnetic_model_matches_its_published_values(double year, double km, double lat, double lon, double expected) =>
        Assert.Equal(expected, Magnetic.Declination(lat, lon, new DateTime(2025, 1, 1).AddDays((year - 2025) * 365.25), km), 0.011);

    static RunwayChoice Pick(string wind, params RunwayEnd[] landings)
        => RunwayPicker.Pick(Field, landings.GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.Count()), WeatherValues.FindWind(wind));

    [Fact] public void Traffic_beats_wind() => Assert.Equal(["06L"], Pick("24010KT", R06L, R06L).Runways);
    [Fact] public void Two_parallels_are_both_used() => Assert.Equal(["24L", "24R"], Pick("24010KT", R24L, R24R).Runways);
    [Fact]
    public void One_aircraft_against_the_wind_is_ignored() =>
        Assert.Equal((RunwayBasis.Wind, "24R"), (Pick("24010KT", R06L).Basis, Pick("24010KT", R06L).Runways[0]));
    [Fact] public void Wind_picks_the_longest_suitable_runway() => Assert.Equal(["24R"], Pick("26012KT").Runways);
    [Fact] public void Short_runway_is_not_picked() => Assert.NotEqual("33", Pick("33015KT").Runways[0]);
    [Theory] [InlineData("00000KT")] [InlineData("VRB04KT")] [InlineData("24002KT")]
    public void No_clear_wind_leaves_the_runway_out(string wind) => Assert.Empty(Pick(wind).Runways);

    [Theory]
    [InlineData("APPROACH IN USE RNAV GPS Z RY 13L, RNAV GPS X RY 22L. DEPG RY 13R. NOTAMS RY 4L CLSD", "13L 22L 13R")]
    [InlineData("SIMUL INSTR DEPARTURES IN PROG RWYS 24 AND 25. CTC GC ON 121.75", "24 25")]
    [InlineData("DEPG RWY25, RUNWAY 3 4 LEFT", "25 34L")]
    [InlineData("ILS 8L, ILS 9R, ILS 10. DEPG RWYS, 8R", "8L 9R 10")]
    public void Finds_runways_in_text(string text, string expected) =>
        Assert.Equal(expected, string.Join(" ", RunwayPicker.FindInText(text)));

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
