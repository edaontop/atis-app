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
    [InlineData("LKPR", AtisKind.Arrival, "R", "2026-12-27 20:30", "24", "ILS", 210, 11, 1018)]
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

    [Fact] public void Page_without_atis_is_empty() => Assert.Empty(AtisGuru.Parse("<h1>D-ATIS for LKTB</h1><p><em>No ATIS available...</em></p>", "LKTB"));
}
