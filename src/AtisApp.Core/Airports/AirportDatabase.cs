using System.Globalization;
using System.Text.RegularExpressions;

namespace AtisApp.Core.Airports;

/// <summary>Airports, runways and ATIS or AWOS frequencies from OurAirports, the FAA, FlightGear and our own corrections.</summary>
public partial class AirportDatabase
{
    const string BaseUrl = "https://davidmegginson.github.io/ourairports-data/";
    static readonly string[] Files = ["airports.csv", "airport-frequencies.csv", "runways.csv"];
    const string FaaFile = "faa-frequencies.csv";
    // GPL data, so it is downloaded and not built into the app
    const string FlightGearUrl = "https://raw.githubusercontent.com/edaontop/atis-app/main/data/flightgear/";
    const string FlightGearAtis = "atis.csv", FlightGearIls = "ils.csv";
    static readonly TimeSpan MaxFileAge = TimeSpan.FromDays(28);

    readonly Dictionary<string, Airport> airports, byStation;

    AirportDatabase(Dictionary<string, Airport> airports)
    {
        this.airports = airports;
        byStation = airports.Values.Where(a => a.WeatherStation != null).ToDictionary(a => a.WeatherStation!);
    }

    public IEnumerable<Airport> All => airports.Values;

    public Airport? Find(string icao)
    {
        icao = icao.ToUpperInvariant();
        return airports.GetValueOrDefault(icao) ?? byStation.GetValueOrDefault(icao);
    }

    /// <summary>The nearest airport whose ATIS is on this frequency and can be received at this position.</summary>
    /// <param name="altitudeFeet">Aircraft altitude above sea level.</param>
    public Airport? FindByFrequency(double mhz, double lat, double lon, double altitudeFeet) =>
        airports.Values
            .Where(a => a.Frequencies.Any(f => f.Kind == BroadcastKind.Atis && SameChannel(f.Mhz, mhz)))
            .Select(a => (Airport: a, Nm: RadioRange.DistanceNm(lat, lon, a.Lat, a.Lon)))
            .Where(x => RadioRange.Signal(x.Nm, altitudeFeet - x.Airport.ElevationFeet) > 0)
            .OrderBy(x => x.Nm)
            .Select(x => x.Airport)
            .FirstOrDefault();

    /// <summary>The same channel can be written as 128.075 (25 kHz) or 128.080 (8.33 kHz).</summary>
    public static bool SameChannel(double a, double b) => Math.Abs(a - b) < 0.0055;

    /// <summary>Downloads the files when they are missing or old. An old copy is better than none.</summary>
    public static async Task<AirportDatabase> LoadAsync(HttpClient http, string folder, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(folder);
        foreach (string file in Files)
            if (!await Refresh(file, () => http.GetByteArrayAsync(BaseUrl + file, cancel)))
                throw new HttpRequestException("Could not download " + file);
        await Refresh(FaaFile, () => FaaFrequencies.DownloadAsync(http, DateTime.UtcNow, cancel));
        foreach (string file in new[] { FlightGearAtis, FlightGearIls })
            await Refresh(file, () => http.GetByteArrayAsync(FlightGearUrl + file, cancel));

        using var airports = File.OpenText(Path.Combine(folder, Files[0]));
        using var frequencies = File.OpenText(Path.Combine(folder, Files[1]));
        using var runways = File.OpenText(Path.Combine(folder, Files[2]));
        using var corrections = OpenResource("atis-frequencies.csv");
        using var faa = OpenIfThere(FaaFile);
        using var moreAtis = OpenIfThere(FlightGearAtis);
        using var ils = OpenIfThere(FlightGearIls);
        return Parse(airports, frequencies, runways, corrections, faa, moreAtis, ils);

        // False only when there is no copy at all
        async Task<bool> Refresh(string file, Func<Task<byte[]>> download)
        {
            string path = Path.Combine(folder, file);
            if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < MaxFileAge) return true;
            try
            {
                byte[] data = await download();
                await File.WriteAllBytesAsync(path + ".tmp", data, cancel);
                File.Move(path + ".tmp", path, overwrite: true);
            }
            catch (Exception e) when (e is HttpRequestException or InvalidDataException) { }
            catch (TaskCanceledException) when (!cancel.IsCancellationRequested) { }
            return File.Exists(path);
        }

        TextReader OpenIfThere(string file)
        {
            string path = Path.Combine(folder, file);
            return File.Exists(path) ? File.OpenText(path) : TextReader.Null;
        }
    }

    static StreamReader OpenResource(string name) => new(typeof(AirportDatabase).Assembly.GetManifestResourceStream(name)!);

    public static AirportDatabase Parse(TextReader airports, TextReader frequencies, TextReader runways, TextReader corrections, TextReader faa,
        TextReader? flightGearAtis = null, TextReader? flightGearIls = null)
    {
        var world = new Dictionary<string, List<WeatherFrequency>>();
        foreach (var row in Csv.Read(frequencies))
            AddFrequency(world, row("airport_ident"), row("frequency_mhz"), $"{row("type")} {row("description")}", row("description"));

        var ours = new Dictionary<string, List<WeatherFrequency>>();
        foreach (var row in Csv.Read(corrections))
            AddFrequency(ours, row("icao"), row("mhz"), row("description"), row("description"));

        var us = new Dictionary<string, List<WeatherFrequency>>();
        foreach (var row in Csv.Read(faa))
        {
            string description = $"{row("FREQ_USE")} {row("SECTORIZATION")}".Trim();
            AddFrequency(us, row("SERVICED_FACILITY"), row("FREQ"), $"{row("FACILITY_TYPE")} {description}", description);
        }

        var community = new Dictionary<string, List<WeatherFrequency>>();
        foreach (var row in Csv.Read(flightGearAtis ?? TextReader.Null))
            AddFrequency(community, row("icao"), row("mhz"), "ATIS", row("description"));

        var ils = Csv.Read(flightGearIls ?? TextReader.Null).Select(row => (row("icao"), row("runway"))).ToHashSet();
        var ends = ReadRunways(runways);
        using var stationFile = OpenResource("metar-stations.csv");
        var stations = Csv.Read(stationFile).ToDictionary(row => row("airport"), row => row("station"));

        var result = new Dictionary<string, Airport>();
        foreach (var row in Csv.Read(airports))
        {
            if (!row("type").EndsWith("_airport")) continue;
            if (Number(row("latitude_deg")) is not { } lat || Number(row("longitude_deg")) is not { } lon) continue;
            string ident = row("ident"), gps = row("gps_code");
            string icao = row("icao_code").Length == 4 ? row("icao_code") : gps.Length == 4 ? gps : ident;

            // In order of trust. FAA codes are unique only within the US.
            var known = new List<WeatherFrequency>();
            if (row("iso_country") == "US") AddMissing(known, us.GetValueOrDefault(row("local_code")));
            AddMissing(known, ours.GetValueOrDefault(icao));
            AddMissing(known, world.GetValueOrDefault(ident));
            if (!known.Any(f => f.Kind == BroadcastKind.Atis)) known.AddRange(community.GetValueOrDefault(icao) ?? []);

            var all = ends.GetValueOrDefault(ident) ?? [];
            var withIls = all.Select(e => e with { HasIls = HasIls(ils, icao, e.Name, all) }).ToList();
            result[icao] = new Airport(icao, row("name"), lat, lon, Number(row("elevation_ft")) ?? 0, known, withIls)
            {
                WeatherStation = stations.GetValueOrDefault(icao)
            };
        }
        return new AirportDatabase(result);
    }

    static Dictionary<string, List<RunwayEnd>> ReadRunways(TextReader file)
    {
        var ends = new Dictionary<string, List<RunwayEnd>>();
        foreach (var row in Csv.Read(file))
        {
            string low = row("le_ident"), high = row("he_ident");
            // Skips water, grass and helicopter surfaces such as "N", "H1" or "ALL WAY"
            if (row("closed") == "1" || !RunwayName().IsMatch(low) || !RunwayName().IsMatch(high)) continue;
            if (Number(row("le_latitude_deg")) is not { } lat1 || Number(row("le_longitude_deg")) is not { } lon1) continue;
            if (Number(row("he_latitude_deg")) is not { } lat2 || Number(row("he_longitude_deg")) is not { } lon2) continue;
            double heading = Heading(lat1, lon1, lat2, lon2), length = Number(row("length_ft")) ?? 0;
            Add(ends, row("airport_ident"), new RunwayEnd(low, lat1, lon1, heading, length));
            Add(ends, row("airport_ident"), new RunwayEnd(high, lat2, lon2, (heading + 180) % 360, length));
        }
        return ends;
    }

    /// <summary>The ILS list is old and runways get renumbered as magnetic north moves: 28 in Brno is 27 today.</summary>
    static bool HasIls(HashSet<(string, string)> ils, string icao, string runway, List<RunwayEnd> all)
    {
        if (ils.Contains((icao, runway))) return true;
        if (runway.Length < 2 || !int.TryParse(runway[..2], out int number)) return false;
        bool WasNamed(int old)
        {
            string name = old.ToString("00") + runway[2..];
            return ils.Contains((icao, name)) && all.All(e => e.Name != name);
        }
        return WasNamed((number + 34) % 36 + 1) || WasNamed(number % 36 + 1);
    }

    static void AddMissing(List<WeatherFrequency> known, List<WeatherFrequency>? more)
    {
        foreach (var item in more ?? [])
            if (!known.Any(f => SameChannel(f.Mhz, item.Mhz))) known.Add(item);
    }

    /// <summary>Keeps only weather broadcasts that a COM radio can tune.</summary>
    static void AddFrequency(Dictionary<string, List<WeatherFrequency>> lists, string airport, string mhzText, string type, string description)
    {
        if (Number(mhzText) is not { } mhz || mhz is < 118 or >= 137) return;
        bool Has(string word) => type.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (Has("ATIS")) Add(lists, airport, new WeatherFrequency(mhz, BroadcastKind.Atis, description));
        else if (Has("AWOS") || Has("ASOS") || Has("AWIS") || Has("AWIB"))
            Add(lists, airport, new WeatherFrequency(mhz, BroadcastKind.AutomaticWeather, description));
    }

    [GeneratedRegex(@"^\d{1,2}[LRCT]?$")]
    private static partial Regex RunwayName();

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
