using AtisApp.Core;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;
using Xunit.Abstractions;

namespace AtisApp.Tests;

public class AtisGuruTests(ITestOutputHelper output)
{
    // Real pages from 27 December 2026, without the flight that asked for the ATIS
    static readonly string Html = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "atis-guru.html"));

    [Theory]
    [InlineData("LKPR", AtisKind.Combined, "R", "2026-12-27 20:30", "24", "ILS", 210, 11, 1018)]
    [InlineData("LPMA", AtisKind.Arrival, "L", "2026-12-27 16:03", "05", "RNP", 30, 13, 1030)]
    [InlineData("LPMA", AtisKind.Departure, "Z", "2026-11-09 16:30", "23", null, 260, 11, 1012)]
    [InlineData("EDDF", AtisKind.Departure, "L", "2026-12-27 22:20", "25L 18", null, 200, 10, 1019)]
    public void Reads_real_pages(string icao, AtisKind kind, string letter, string time, string runways, string? approach, int direction, int knots, int hPa)
    {
        var a = AtisGuru.Parse(Html, icao).Single(x => x.Kind == kind);
        output.WriteLine(a.Text);
        output.WriteLine(AtisSpeech.ToSpeech(a.Text, "test"));
        Assert.Equal((letter, DateTime.Parse(time)), (a.Letter, a.Time));
        Assert.Equal(runways, string.Join(" ", RunwayPicker.FindInText(a.Text)));
        Assert.Equal(approach, RunwayPicker.FindApproach(a.Text));
        var wind = WeatherValues.FindWind(a.Text)!;
        Assert.Equal((direction, knots, hPa), ((int)wind.Direction!, (int)wind.Knots, (int)WeatherValues.FindPressure(a.Text)!));
        Assert.DoesNotMatch(@"\d", AtisSpeech.ToSpeech(a.Text, "test"));
    }

    [Fact]
    public void Prague_has_one_atis_for_arrivals_and_departures()
    {
        var a = Assert.Single(AtisGuru.Parse(Html, "LKPR"));   // the newer of the two cards
        Assert.StartsWith("LKPR ATIS INFO R 2030Z.", a.Text);
        Assert.StartsWith("Roozinyeh information Romeo", AtisSpeech.ToSpeech(a.Text, "Roozinyeh"));
    }

    [Theory]
    [InlineData("LDG RWY 34L DEP RWY 05/34R DEP FREQ 126.0", "departure runway zero five and runway three four right departure frequency")]
    [InlineData("MAIN LANDING RWY 18 R. T 09 DP 08", "runway one eight right. Temperature niner, dew point eight")]
    [InlineData("SFC WIND 080 DEG, 6 KT. VIS CAVOK. T 18. DP 7. QNH 1021", "wind zero eight zero degrees, six knots. Cav okay. Temperature one eight, dew point seven. Q n h one zero two one")]
    [InlineData("WIND 310/09KT VISIBILITY 0800M", "wind three one zero degrees, niner knots, visibility eight zero zero meters")]
    [InlineData("WIND 010 DEG 4 MPS VIS 9999 CLD SCT 1500M T 11 /DP M03 QNH 1024 HPA", "wind zero one zero degrees, four meters per second, visibility one zero kilometers or more, clouds scattered one thousand five hundred meters, temperature one one, dew point minus three, q n h one zero two four")]
    [InlineData("WIND 0 DEG 0 MPS T M2 /DP M5", "wind calm, temperature minus two, dew point minus five")]
    [InlineData("WIND CALM. CLD FEW 2000 SCT 9000", "wind calm. Clouds few clouds two thousand, scattered niner thousand")]
    public void Other_layouts_are_read_correctly(string text, string expected)
        => Assert.Contains(expected, AtisSpeech.ToSpeech(AtisGuru.Clean(text), "test"), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Page_without_atis_is_empty() =>
        Assert.Empty(AtisGuru.Parse("<h1>D-ATIS for LKTB</h1><p><em>No ATIS available...</em></p>", "LKTB"));
}
