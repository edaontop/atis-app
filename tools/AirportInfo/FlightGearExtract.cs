using System.IO.Compression;

/// <summary>Rebuilds the files in data/flightgear.</summary>
static class FlightGearExtract
{
    public static async Task WriteAsync(HttpClient http, string folder)
    {
        const string Base = "https://gitlab.com/flightgear/fgdata/-/raw/next/";
        async IAsyncEnumerable<string> Lines(string path)
        {
            using var reader = new StreamReader(new GZipStream(await http.GetStreamAsync(Base + path), CompressionMode.Decompress));
            while (await reader.ReadLineAsync() is { } line) yield return line.TrimEnd();
        }
        var atis = new SortedSet<string>(StringComparer.Ordinal);
        string icao = "";
        await foreach (string line in Lines("Airports/apt.dat.ws3.gz"))
        {
            // "1 1234 0 0 LKPR Prague" starts an airport, "1050 122160 ATIS" is a weather broadcast in kHz
            var w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length < 3) continue;
            if (w[0] is "1" or "16" or "17" && w.Length > 4) icao = w[4];
            else if (w[0] == "1302" && w[1] == "icao_code") icao = w[2];
            else if (w[0] == "1050" && icao.Length == 4 && line.Contains("ATIS", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(w[1], out int khz) || khz is < 118000 or >= 137000) continue;
                string description = string.Join(' ', w[2..]).Replace(',', ' ').Replace('"', ' ');
                atis.Add(FormattableString.Invariant($"{icao},{khz / 1000.0:F3},{description}"));
            }
        }
        var ils = new SortedSet<string>(StringComparer.Ordinal);
        await foreach (string line in Lines("Navaids/nav.dat.gz"))
        {
            if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not ["4", _, _, _, _, _, _, _, var airport, var runway, .. var type]) continue;
            if (string.Concat(type).StartsWith("ILS")) ils.Add($"{airport},{runway}");
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "atis.csv"), "icao,mhz,description\n" + string.Join('\n', atis) + "\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "ils.csv"), "icao,runway\n" + string.Join('\n', ils) + "\n");
        Console.WriteLine($"{atis.Count} ATIS frequencies, {ils.Count} ILS runways");
    }
}
