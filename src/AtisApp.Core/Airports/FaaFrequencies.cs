using System.Globalization;
using System.IO.Compression;

namespace AtisApp.Core.Airports;

/// <summary>Official US frequencies (public domain), published every 28 days.</summary>
static class FaaFrequencies
{
    static readonly DateTime KnownCycle = new(2026, 12, 24);

    public static async Task<byte[]> DownloadAsync(HttpClient http, DateTime now, CancellationToken cancel)
    {
        using var zip = new ZipArchive(new MemoryStream(await http.GetByteArrayAsync(Url(now), cancel)));
        var entry = zip.GetEntry("FRQ.csv") ?? throw new InvalidDataException("FRQ.csv is missing");
        using var data = new MemoryStream();
        using (var stream = entry.Open()) await stream.CopyToAsync(data, cancel);
        return data.ToArray();
    }

    public static string Url(DateTime now)
    {
        var cycle = KnownCycle.AddDays(Math.Floor((now - KnownCycle).TotalDays / 28) * 28);
        string date = cycle.ToString("dd_MMM_yyyy", CultureInfo.InvariantCulture);
        return $"https://nfdc.faa.gov/webContent/28DaySub/extra/{date}_FRQ_CSV.zip";
    }
}
