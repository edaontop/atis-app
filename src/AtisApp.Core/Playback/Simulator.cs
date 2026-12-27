using AtisApp.Core.Airports;

namespace AtisApp.Core.Playback;

/// <param name="AltitudeFeet">Above sea level.</param>
/// <param name="Volume">Radio volume knob, 0 to 1. Zero also when the pilot does not listen to this radio.</param>
public record RadioState(double Mhz, double Lat, double Lon, double AltitudeFeet, double Volume);

/// <summary>A flight simulator, or something pretending to be one.</summary>
public interface ISimulator
{
    /// <returns>Null while not connected.</returns>
    RadioState? Read();
}

/// <summary>A pretend aircraft near an airport, for working without a flight simulator.</summary>
public class TestSimulator : ISimulator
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
