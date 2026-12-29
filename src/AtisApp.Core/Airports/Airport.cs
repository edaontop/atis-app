namespace AtisApp.Core.Airports;

/// <param name="Icao">ICAO code, or the local code of a small airport that has none.</param>
public record Airport(string Icao, string Name, double Lat, double Lon, double ElevationFeet,
    IReadOnlyList<WeatherFrequency> Frequencies, IReadOnlyList<RunwayEnd> Runways)
{
    /// <summary>Code of the weather station at the airport, when it reports under another code. Checked by position and name.</summary>
    public string? WeatherStation { get; init; }

    /// <summary>Degrees to subtract from the METAR wind direction to get the one in the ATIS.
    /// Zero where the real ATIS repeats the METAR: in the Arctic (runways like "16T"), in Brazil and where the variation is small.</summary>
    public double Variation
    {
        get
        {
            if (Icao.StartsWith("SB") || Runways.Any(r => r.Name.EndsWith('T'))) return 0;
            double declination = Magnetic.Declination(Lat, Lon, DateTime.UtcNow);
            return Math.Abs(declination) < 7.5 ? 0 : declination;
        }
    }
}

public enum BroadcastKind
{
    /// <summary>Recorded for an airport with a tower: weather, runways and notices.</summary>
    Atis,
    /// <summary>AWOS or ASOS, an automatic station at a small airport: weather only.</summary>
    AutomaticWeather
}

/// <param name="Description">Text from the source, for example "ATIS" or "ATIS DEP".</param>
public record WeatherFrequency(double Mhz, BroadcastKind Kind, string Description);

/// <summary>One landing direction of a runway.</summary>
/// <param name="TrueHeading">Degrees from true north, computed from the two thresholds.</param>
public record RunwayEnd(string Name, double Lat, double Lon, double TrueHeading, double LengthFeet = 0)
{
    /// <summary>An instrument landing system is known here. False also when we do not know.</summary>
    public bool HasIls { get; init; }
}
