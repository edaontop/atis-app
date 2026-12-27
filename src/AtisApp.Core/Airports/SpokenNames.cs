using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AtisApp.Core.Airports;

/// <summary>Airport names as heard on the radio, spelled so that an English voice says them right.</summary>
public static class SpokenNames
{
    static readonly Dictionary<string, string> Known = new()
    {
        ["LKPR"] = "Roozinyeh",       // Ruzyně
        ["LKTB"] = "Toorzhany",       // Tuřany
        ["KJFK"] = "Kennedy airport"
    };

    public static string For(Airport airport)
    {
        if (Known.TryGetValue(airport.Icao, out var name)) return name;
        string plain = Regex.Replace(airport.Name, @"\([^)]*\)|[/\\–-]", " ").Normalize(NormalizationForm.FormD);
        var s = new StringBuilder();
        foreach (char c in plain) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) s.Append(c);
        return Regex.Replace(s.ToString(), @"\s+", " ").Trim();
    }
}
