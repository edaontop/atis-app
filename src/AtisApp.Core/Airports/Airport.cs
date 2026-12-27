namespace AtisApp.Core.Airports;

public record Airport(string Icao, string Name, double Lat, double Lon, double ElevationFeet,
    IReadOnlyList<AtisFrequency> AtisFrequencies, IReadOnlyList<RunwayEnd> Runways);

/// <param name="Description">Text from the source, for example "ATIS" or "D-ATIS DEP".</param>
public record AtisFrequency(double Mhz, string Description);

/// <summary>One landing direction of a runway.</summary>
/// <param name="TrueHeading">Degrees from true north, computed from the two thresholds.</param>
public record RunwayEnd(string Name, double Lat, double Lon, double TrueHeading);
