using AtisApp.Core.Airports;

namespace AtisApp.Core.Playback;

/// <param name="AltitudeFeet">Above sea level.</param>
/// <param name="Volume">Radio volume knob, 0 to 1. Zero also when the pilot does not listen to this radio.</param>
public record RadioState(double Mhz, double Lat, double Lon, double AltitudeFeet, double Volume)
{
    /// <summary>COM1 or COM2.</summary>
    public string Name { get; init; } = "";
    /// <summary>Code of the airport whose ATIS the simulator itself has on this frequency.</summary>
    public string? Station { get; init; }
}

/// <summary>A pretend aircraft near an airport, for working without a flight simulator.</summary>
public class TestSimulator
{
    public Airport? Airport { get; set; }
    public double Mhz { get; set; }
    /// <summary>Distance south of the airport.</summary>
    public double DistanceNm { get; set; }
    public double HeightFeet { get; set; }
    public double Volume { get; set; } = 1;

    public RadioState? Read() => Airport is not { } a ? null
        : new RadioState(Mhz, Math.Max(-90, a.Lat - DistanceNm / 60), a.Lon, a.ElevationFeet + HeightFeet, Volume);
}
