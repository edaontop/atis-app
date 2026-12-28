using AtisApp.Core;

namespace AtisApp.Tests;

public class AtisSpeechTests
{
    [Theory]
    [InlineData("JFK ATIS INFO B 2051Z.", "Test airport information Bravo two zero five one zulu.")]
    [InlineData("ATL ARR INFO D 1952Z.", "Test airport arrival information Delta one niner five two zulu.")]
    [InlineData("X 00000KT 10SM", "wind calm, visibility one zero")]
    [InlineData("X 30023G30KT 10SM", "wind three zero zero at two three gusts three zero, visibility one zero")]
    [InlineData("X VRB03KT 9999 FEW018", "wind variable at three, visibility one zero kilometers or more, few clouds at one thousand eight hundred")]
    [InlineData("X 23010KT 190V260 9999", "variable between one niner zero and two six zero, visibility one zero kilometers")]
    [InlineData("X 35003KT 1 1/2SM BR OVC005", "visibility one and one half, mist, ceiling five hundred overcast")]
    [InlineData("X 35003KT 3/4SM -RA", "visibility three quarters, light rain")]
    [InlineData("X 10SM BKN150 OVC250", "ceiling one five thousand broken, two five thousand overcast")]
    [InlineData("X 27003KT 10SM CLR 22/04", "sky clear, temperature two two, dew point four")]
    [InlineData("X 09/M02 A3028 (THREE ZERO TWO EIGHT) RMK AO2 SLP254. ILS", "temperature niner, dew point minus two, altimeter three zero two eight. I l s")]
    [InlineData("X 00/M00 Q1018 NOSIG", "temperature zero, dew point minus zero, q n h one zero one eight. No significant change")]
    [InlineData("X. RNAV GPS Z RY 13L, RNAV GPS X RY 22L.", "are nav Zulu runway one three left, are nav X-ray runway two two left")]
    [InlineData("X. DEPG RWY8, RWY25", "departing runway eight, runway two five")]
    [InlineData("X. ILS 8L, ILS 10.", "i l s eight left, i l s one zero")]
    [InlineData("X. TWY R10 CLSD.", "taxiway Romeo one zero closed")]
    [InlineData("X. TWY SC 100FT", "taxiway Sierra Charlie one hundred feet")]
    [InlineData("X. CTC GC ON 121.75", "contact ground control on one two one point seven five")]
    [InlineData("X. RY 28 RNAV/GPS APCH. SFL OTS", "are nav approach. Sequenced flashing lights out of service")]
    [InlineData("X. RUNWAY IN USE 24.", "runway in use two four")]
    [InlineData("X INFO A 2230Z. RWY IN USE 24L AND 24R. ILS APCH. 24010KT", "Runway in use two four left and two four right. I l s approach. Wind")]
    [InlineData("X VRB01KT VIS 250M RVR RWY 27 650M FG", "visibility two five zero meters, runway visual range, runway two seven, six five zero meters, fog")]
    [InlineData("X 24005MPS 200V270 VIS 1500M +SHRASN", "wind two four zero degrees, five meters per second, variable between two zero zero and two seven zero degrees, visibility one thousand five hundred meters, heavy rain and snow showers")]
    [InlineData("X 24005KT VIS 10KM VCTS -DZ", "kilometers or more, thunderstorm in the vicinity, light drizzle")]
    [InlineData("X 21011G22KT CAVOK 03/02 Q1018", "wind two one zero degrees, one one gusting two two knots, cav okay, temperature three, dew point two, q n h one zero one eight")]
    [InlineData("X VRB03KT VIS 10KM FEW018 BKN032CB Q1018", "wind variable, three knots, visibility one zero kilometers or more, few at one thousand eight hundred feet, broken at three thousand two hundred feet cumulonimbus")]
    [InlineData("X 24010KT VIS 10KM NSC 03/02 Q1018", "more, no significant clouds, temperature")]
    [InlineData("X 24010KT VIS 10KM NCD 03/02 Q1018", "more, no clouds detected, temperature")]
    [InlineData("X 24010KT 10SM CLR 10/05 A3000. FRQ LTG DSNT W-N AND SE. TCU OHD.", "altimeter three zero zero zero. Frequent lightning distant west through north and southeast. Towering cumulus overhead")]
    [InlineData("X A3000. ILS RWY 27 APCH IN USE. LDG RWY 27. ADVS ON INITIAL CTC YOU HAVE INFO B.", "I l s runway two seven approach in use. Landing runway two seven. Advise on initial contact you have information Bravo")]
    [InlineData("X 24010KT 10SM BR. RWY IN USE 24.", "visibility one zero, mist. Runway in use two four")]
    [InlineData("X 24010KT 3SM IC BR CLR M20/M22 A3000", "visibility three, ice crystals, mist, sky clear, temperature minus two zero")]
    [InlineData("X 24010KT VIS 3000M UP DU 03/01 Q1010", "meters, unknown precipitation, dust, temperature three")]
    [InlineData("X 00000KT 10SM CLR CLR A3037", "visibility one zero, sky clear, altimeter")]
    [InlineData("X. CRANE 222' TWY B11 CLSD. BRAKING 80 PCT. CLIMB 3,500 FT", "crane two two two feet taxiway Bravo one one closed. Braking eight zero percent. Climb three thousand five hundred feet")]
    [InlineData("X 00000KT UP OVC025 A2956", "wind calm, unknown precipitation, ceiling")]
    [InlineData("X 17026G50KT 2SM +TSRA SQ FEW020 A2968", "heavy thunderstorm, rain, squalls, few")]
    public void Reads_like_a_controller(string atis, string expected)
    {
        Assert.Contains(expected, AtisSpeech.ToSpeech(atis, "Test airport"), StringComparison.OrdinalIgnoreCase);
    }
}
