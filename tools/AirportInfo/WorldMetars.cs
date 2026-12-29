using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

/// <summary>All current METARs in one download.</summary>
class WorldMetars(HttpClient http, AirportDatabase database)
{
    public async Task<Dictionary<string, Metar>> AllMetars()
    {
        string text = await DownloadAsync();
        var result = new Dictionary<string, Metar>();
        foreach (Match m in Regex.Matches(text, @"^""?((?:METAR |SPECI )?([A-Z0-9]{4}) \d{6}Z [^"",]*)", RegexOptions.Multiline))
        {
            if (MetarSource.Parse(m.Groups[1].Value, m.Groups[2].Value, "aviationweather.gov", DateTime.UtcNow) is not { } metar) continue;
            if (!result.TryGetValue(metar.Icao, out var old) || metar.Time > old.Time) result[metar.Icao] = metar;
        }
        foreach (var a in database.All.Where(a => a.WeatherStation != null && !result.ContainsKey(a.Icao)))
            if (result.TryGetValue(a.WeatherStation!, out var near))
                result[a.Icao] = near with { Icao = a.Icao, Source = $"{near.Source}, station {a.WeatherStation}" };
        return result;
    }

    // The weather service publishes its own reading of every report, made by other software
    public async Task<Dictionary<(string, DateTime), string[]>> DecodedByWeatherService()
    {
        var result = new Dictionary<(string, DateTime), string[]>();
        foreach (string line in (await DownloadAsync()).Split('\n'))
        {
            var m = Regex.Match(line, @"^(?:""[^""]*""|[^,]*),([A-Z0-9]{4}),([^,]+),(.*)$");
            if (!m.Success || !DateTime.TryParse(m.Groups[2].Value, null, DateTimeStyles.AdjustToUniversal, out var time)) continue;
            // lat, lon, temperature, dew point, wind direction, knots, gust, visibility, inches
            result[(m.Groups[1].Value, time.AddSeconds(-time.Second))] = m.Groups[3].Value.Split(',');
        }
        return result;
    }

    async Task<string> DownloadAsync()
    {
        const string Url = "https://aviationweather.gov/data/cache/metars.cache.csv.gz";
        using var gzip = new GZipStream(await http.GetStreamAsync(Url), CompressionMode.Decompress);
        return await new StreamReader(gzip).ReadToEndAsync();
    }
}
