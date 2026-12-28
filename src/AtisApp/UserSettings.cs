using System.IO;
using System.Text.Json;

namespace AtisApp;

/// <summary>What the pilot chose last time.</summary>
public record UserSettings
{
    public string Network { get; init; } = "VATSIM";
    public double Volume { get; init; } = 0.8;
    public bool PlayOverNetworkAtis { get; init; }
    public bool IgnoreAircraftVolume { get; init; }

    public static UserSettings Load(string file)
    {
        try { return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the choices are then forgotten, nothing worse
    }
}
