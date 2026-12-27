using System.Text.RegularExpressions;

namespace AtisApp.Core.Decisions;

/// <param name="Direction">Null when variable.</param>
public record Wind(int? Direction, double Knots);

/// <summary>Reads the numbers the checks need. Works for both METAR and ATIS text.</summary>
public static partial class WeatherValues
{
    public static Wind? FindWind(string text)
    {
        var m = WindPattern().Match(text);
        if (!m.Success) return null;
        double speed = int.Parse(m.Groups[2].Value) * (m.Groups[3].Value == "MPS" ? 1.94384 : 1);
        return new Wind(m.Groups[1].Value == "VRB" ? null : int.Parse(m.Groups[1].Value), speed);
    }

    /// <returns>Pressure in hPa.</returns>
    public static double? FindPressure(string text)
    {
        var m = PressurePattern().Match(text);
        if (!m.Success) return null;
        int value = int.Parse(m.Groups[2].Value);
        return m.Groups[1].Value == "Q" ? value : value * 0.338639;
    }

    [GeneratedRegex(@"\b(\d{3}|VRB)(\d{2,3})(?:G\d{2,3})?(KT|MPS)\b")]
    private static partial Regex WindPattern();
    [GeneratedRegex(@"\b([AQ])(\d{4})\b")]
    private static partial Regex PressurePattern();
}
