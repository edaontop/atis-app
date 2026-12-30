using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AtisApp;

/// <summary>What the pilot chose last time.</summary>
public record UserSettings
{
    public string Network { get; init; } = "VATSIM";
    public double Volume { get; init; } = 1;
    public bool PlayOverNetworkAtis { get; init; }
    public bool AcarsOn { get; init; }
    public string AcarsStation { get; init; } = NewStationName();
    /// <summary>The logon code, readable only by this Windows user.</summary>
    public string AcarsSecret { get; init; } = "";

    // Two pilots cannot use the same name, so everybody starts with a random one. Seven characters fit every cockpit.
    static string NewStationName() => "ATIS" + RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 3);

    public static string Protect(string code) => code.Length == 0 ? ""
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(code), null, DataProtectionScope.CurrentUser));

    public static string Unprotect(string secret)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is FormatException or CryptographicException) { return ""; }
    }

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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
