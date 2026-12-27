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
    [InlineData("X. TWY SC 100FT", "taxiway Sierra Charlie 100 feet")]
    [InlineData("X. CTC GC ON 121.75", "contact ground control on one two one point seven five")]
    [InlineData("X. RY 28 RNAV/GPS APCH. SFL OTS", "are nav approach. S f l out of service")]
    [InlineData("X. RUNWAY IN USE 24.", "runway in use two four")]
    [InlineData("X INFO A 2230Z. RWY IN USE 24L AND 24R. ILS APCH. 24010KT", "Runway in use two four left and two four right. I l s approach. Wind")]
    [InlineData("X VRB01KT VIS 250M RVR RWY 27 650M FG", "visibility two five zero meters, runway visual range, runway two seven, six five zero meters, fog")]
    [InlineData("X 24005MPS 200V270 VIS 1500M +SHRASN", "at five meters per second, variable between two zero zero and two seven zero, visibility one thousand five hundred meters, heavy rain and snow showers")]
    [InlineData("X 24005KT VIS 10KM VCTS -DZ", "kilometers or more, thunderstorm in the vicinity, light drizzle")]
    public void Reads_like_a_controller(string atis, string expected)
    {
        Assert.Contains(expected, AtisSpeech.ToSpeech(atis, "Test airport"), StringComparison.OrdinalIgnoreCase);
    }
}
