namespace AtisApp.Core;

/// <summary>How well an aircraft receives a ground VHF transmitter. VHF travels in a straight line, so height matters most.</summary>
public static class RadioRange
{
    const double AntennaFeet = 50;
    /// <summary>An estimate, ATIS transmitters are not very powerful.</summary>
    public const double MaxNm = 150;

    /// <param name="heightFeet">Aircraft height above the airport, not above sea level.</param>
    public static double LimitNm(double heightFeet) =>
        Math.Min(MaxNm, 1.23 * (Math.Sqrt(Math.Max(0, heightFeet)) + Math.Sqrt(AntennaFeet)));

    /// <summary>1 = clear, falls to 0 over the last tenth of the range, 0 = nothing heard.</summary>
    public static double Signal(double distanceNm, double heightFeet) =>
        Math.Clamp((1 - distanceNm / LimitNm(heightFeet)) / 0.1, 0, 1);

    public static double DistanceNm(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180, a = Math.Sin((lat2 - lat1) * r / 2), b = Math.Sin((lon2 - lon1) * r / 2);
        return 2 * 3440.065 * Math.Asin(Math.Sqrt(a * a + Math.Cos(lat1 * r) * Math.Cos(lat2 * r) * b * b));
    }
}
