using AtisApp.Core.Airports;

namespace AtisApp.Tests;

public class AirportDatabaseTests
{
    // Two airports share 122.160 on purpose
    public static AirportDatabase Sample() => AirportDatabase.Parse(
        new StringReader(""""
            "ident","type","name","latitude_deg","longitude_deg","elevation_ft","icao_code","gps_code","local_code","iso_country"
            "LKPR","large_airport","Prague, ""Ruzyne""",50.1008,14.26,1247,"LKPR","LKPR","","CZ"
            "EGLL","large_airport","Heathrow",51.4706,-0.4619,83,"EGLL","EGLL","","GB"
            "LGSM","medium_airport","Samos",37.69,26.9117,19,"LGSM","LGSM","","GR"
            "XXXX","heliport","Not an airport",50,14,0,"","","",""
            "01M","small_airport","Tishomingo County",34.49,-88.20,578,"","01M","01M","US"
            "XX01","small_airport","Same local code abroad",10,10,0,"","","01M","XX"
            """"),
        new StringReader("""
            "airport_ident","type","description","frequency_mhz"
            "LKPR","ATIS","ATIS",122.16
            "LKPR","TWR","TWR",134.56
            "EGLL","ATIS","ATIS",122.16
            "LGSM","TWR","TWR",122.1
            """),
        new StringReader("""
            "airport_ident","length_ft","closed","le_ident","le_latitude_deg","le_longitude_deg","he_ident","he_latitude_deg","he_longitude_deg"
            "LKPR",12188,"0","06",50.0913,14.2270,"24",50.1092,14.2739
            "LKPR",6890,"1","04",50.09,14.22,"22",50.11,14.25
            """),
        new StringReader("icao,mhz,description,source\nLKPR,122.160,ATIS,duplicate\nEGLL,128.080,ATIS,test\n"),
        new StringReader("SERVICED_FACILITY,FACILITY_TYPE,FREQ,FREQ_USE,SECTORIZATION\n01M,ASOS_AWOS,119.3,01M AWOS-3PT,\n01M,ATCT,112.5,ATIS,\n"));

    [Fact]
    public void Reads_airport_with_quotes_and_commas()
        => Assert.Equal("Prague, \"Ruzyne\"", Sample().Find("lkpr")!.Name);

    [Fact]
    public void Ignores_heliports_and_closed_runways()
    {
        Assert.Null(Sample().Find("XXXX"));
        Assert.Equal(["06", "24"], Sample().Find("LKPR")!.Runways.Select(r => r.Name));
    }

    [Fact]
    public void Runway_headings_point_the_right_way()
    {
        var runways = Sample().Find("LKPR")!.Runways;
        Assert.InRange(runways[0].TrueHeading, 55, 64);
        Assert.InRange(runways[1].TrueHeading, 235, 244);
    }

    [Fact]
    public void Corrections_add_frequencies_without_duplicates()
    {
        Assert.Single(Sample().Find("LKPR")!.Frequencies);
        Assert.Equal(2, Sample().Find("EGLL")!.Frequencies.Count);
    }

    [Fact]
    public void Small_US_airport_gets_its_AWOS_from_the_FAA()
    {
        var f = Assert.Single(Sample().Find("01M")!.Frequencies);   // 112.5 is a VOR, not a COM frequency
        Assert.Equal((119.3, BroadcastKind.AutomaticWeather), (f.Mhz, f.Kind));
        Assert.Empty(Sample().Find("XX01")!.Frequencies);
    }

    [Theory]
    [InlineData("2026-12-27", "24_Dec_2026")]
    [InlineData("2027-01-20", "24_Dec_2026")]
    [InlineData("2027-01-21", "21_Jan_2027")]
    public void Finds_the_current_FAA_cycle(string date, string expected) =>
        Assert.Contains(expected, FaaFrequencies.Url(DateTime.Parse(date)));

    [Theory]
    [InlineData(122.16, 122.160, true)]
    [InlineData(128.075, 128.080, true)]
    [InlineData(121.730, 121.755, false)]
    public void Compares_channels(double a, double b, bool same) => Assert.Equal(same, AirportDatabase.SameChannel(a, b));

    [Theory]
    [InlineData(122.160, 50.5, 14.0, 10000, "LKPR")]   // near Prague
    [InlineData(122.160, 51.6, -0.3, 10000, "EGLL")]   // same frequency near London
    [InlineData(122.160, 50.0, 7.5, 35000, null)]      // between them, out of range of both
    [InlineData(122.100, 37.7, 26.9, 3000, null)]      // Samos has no ATIS
    [InlineData(134.560, 50.1, 14.3, 3000, null)]      // tower is not ATIS
    public void Finds_the_airport_by_frequency_and_position(double mhz, double lat, double lon, double altitude, string? expected)
        => Assert.Equal(expected, Sample().FindByFrequency(mhz, lat, lon, altitude)?.Icao);
}
