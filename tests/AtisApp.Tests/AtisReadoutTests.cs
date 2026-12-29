using AtisApp.Core.Decisions;

namespace AtisApp.Tests;

public class AtisReadoutTests
{
    [Fact]
    public void Reads_the_values_of_a_european_text() =>
        Assert.Equal(new AtisReadout("Y", "27", "190° 7 kt", "1010", false, "6 / -4 °C", "10 km"),
            AtisReadout.From("LKTB ATIS INFO Y 1200Z. ILS APCH. RWY IN USE 27. 19007KT VIS 10KM SCT019 OVC022 06/M04 Q1010 NOSIG. ACK INFO Y ON FIRST CTC."));

    [Fact]
    public void Reads_the_values_of_an_american_text() =>
        Assert.Equal(new AtisReadout("T", "24", "190° 3 gusts 15 kt", "29.92", true, "16 / 11 °C", "1 1/2 SM"),
            AtisReadout.From("KFUL ATIS INFO T 2253Z. 19003G15KT 1 1/2SM SCT030 OVC041 16/11 A2992. RWY IN USE 24. ADVS ON INITIAL CTC YOU HAVE INFO T."));

    [Fact]
    public void Two_runways_in_use_are_both_shown() => Assert.Equal("24L, 24R", AtisReadout.From("RWY IN USE 24L AND 24R. 00000KT").Runway);

    [Theory]   // the pilot must read the text himself
    [InlineData("RWY IN USE 24. RWY 12 CLSD.")]
    [InlineData("ARR RWY 15. DEP RWY 22R.")]
    [InlineData("ILS RWY 27, DEP 33L. READBACK")]
    [InlineData("ILS APCH.")]
    public void An_unclear_runway_is_not_shown(string text) => Assert.Null(AtisReadout.From(text).Runway);

    [Fact]
    public void Two_different_winds_are_not_shown() => Assert.Null(AtisReadout.From("RWY 35R 27005KT RWY 35L 26006KT").Wind);
}
