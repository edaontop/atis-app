using System.Globalization;

namespace AtisApp.Core.Airports;

/// <summary>Airports, ATIS frequencies and runways from OurAirports, with our own corrections on top.</summary>
public class AirportDatabase
{
    const string BaseUrl = "https://davidmegginson.github.io/ourairports-data/";
    static readonly string[] Files = ["airports.csv", "airport-frequencies.csv", "runways.csv"];
    static readonly TimeSpan MaxFileAge = TimeSpan.FromDays(30);

    readonly Dictionary<string, Airport> airports;

    AirportDatabase(Dictionary<string, Airport> airports) => this.airports = airports;

    public int Count => airports.Count;

    public Airport? Find(string icao) => airports.GetValueOrDefault(icao.ToUpperInvariant());

    /// <summary>The nearest airport whose ATIS is on this frequency and can be received at this position.</summary>
    /// <param name="altitudeFeet">Aircraft altitude above sea level.</param>
    public Airport? FindByFrequency(double mhz, double lat, double lon, double altitudeFeet) =>
        airports.Values
            .Where(a => a.AtisFrequencies.Any(f => SameChannel(f.Mhz, mhz)))
            .Select(a => (Airport: a, Nm: RadioRange.DistanceNm(lat, lon, a.Lat, a.Lon)))
            .Where(x => RadioRange.Signal(x.Nm, altitudeFeet - x.Airport.ElevationFeet) > 0)
            .OrderBy(x => x.Nm)
            .Select(x => x.Airport)
            .FirstOrDefault();

    /// <summary>Sources write the same channel differently, for example 128.075 (25 kHz name) and 128.080 (8.33 kHz name).</summary>
    public static bool SameChannel(double a, double b) => Math.Abs(a - b) < 0.0055;

    /// <summary>Downloads the files when they are missing or old. An old copy is better than none.</summary>
    public static async Task<AirportDatabase> LoadAsync(HttpClient http, string folder, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(folder);
        foreach (string file in Files)
        {
            string path = Path.Combine(folder, file);
            if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < MaxFileAge) continue;
            try
            {
                byte[] data = await http.GetByteArrayAsync(BaseUrl + file, cancel);
                await File.WriteAllBytesAsync(path + ".tmp", data, cancel);
                File.Move(path + ".tmp", path, overwrite: true);
            }
            catch (Exception e) when (File.Exists(path) && e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested) { }
        }
        using var a = File.OpenText(Path.Combine(folder, Files[0]));
        using var f = File.OpenText(Path.Combine(folder, Files[1]));
        using var r = File.OpenText(Path.Combine(folder, Files[2]));
        using var corrections = new StreamReader(typeof(AirportDatabase).Assembly.GetManifestResourceStream("atis-frequencies.csv")!);
        return Parse(a, f, r, corrections);
    }

    public static AirportDatabase Parse(TextReader airports, TextReader frequencies, TextReader runways, TextReader corrections)
    {
        var atis = new Dictionary<string, List<AtisFrequency>>();
        foreach (var row in Csv.Read(frequencies))
            if ((row("type") + row("description")).Contains("ATIS", StringComparison.OrdinalIgnoreCase) && Number(row("frequency_mhz")) is { } mhz)
                Add(atis, row("airport_ident"), new AtisFrequency(mhz, row("description")));
        foreach (var row in Csv.Read(corrections))
            if (Number(row("mhz")) is { } mhz && !(atis.TryGetValue(row("icao"), out var known) && known.Any(k => SameChannel(k.Mhz, mhz))))
                Add(atis, row("icao"), new AtisFrequency(mhz, row("description")));

        var ends = new Dictionary<string, List<RunwayEnd>>();
        foreach (var row in Csv.Read(runways))
        {
            if (row("closed") == "1" || Number(row("le_latitude_deg")) is not { } lat1 || Number(row("le_longitude_deg")) is not { } lon1 ||
                Number(row("he_latitude_deg")) is not { } lat2 || Number(row("he_longitude_deg")) is not { } lon2) continue;
            double heading = Heading(lat1, lon1, lat2, lon2);
            Add(ends, row("airport_ident"), new RunwayEnd(row("le_ident"), lat1, lon1, heading));
            Add(ends, row("airport_ident"), new RunwayEnd(row("he_ident"), lat2, lon2, (heading + 180) % 360));
        }

        var result = new Dictionary<string, Airport>();
        foreach (var row in Csv.Read(airports))
        {
            if (!row("type").EndsWith("_airport") || Number(row("latitude_deg")) is not { } lat || Number(row("longitude_deg")) is not { } lon) continue;
            string ident = row("ident"), icao = row("icao_code").Length == 4 ? row("icao_code") : ident;
            if (icao.Length != 4) continue;
            result[icao] = new Airport(icao, row("name"), lat, lon, Number(row("elevation_ft")) ?? 0,
                atis.GetValueOrDefault(ident) ?? atis.GetValueOrDefault(icao) ?? [], ends.GetValueOrDefault(ident) ?? []);
        }
        return new AirportDatabase(result);
    }

    static double Heading(double lat1, double lon1, double lat2, double lon2)
    {
        double east = (lon2 - lon1) * Math.Cos(lat1 * Math.PI / 180);
        return (Math.Atan2(east, lat2 - lat1) * 180 / Math.PI + 360) % 360;
    }

    static double? Number(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;

    static void Add<T>(Dictionary<string, List<T>> lists, string key, T item)
    {
        if (!lists.TryGetValue(key, out var list)) lists[key] = list = [];
        list.Add(item);
    }
}
