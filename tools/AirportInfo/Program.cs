using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

// AirportInfo --coverage                how many airports in the world the app can serve right now
// AirportInfo [--ivao] LKPR KJFK ...    prints what every source says about the airports
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var network = args.Contains("--ivao") ? Network.Ivao : Network.Vatsim;
args = args.Where(a => a != "--ivao").ToArray();
if (args.Length == 0) { Console.WriteLine("Usage: AirportInfo [--ivao] <ICAO> [ICAO...]"); return 1; }

using var http = WebSource.CreateClient();
string folder = Path.Combine(Path.GetTempPath(), "AtisApp", "airports");
var database = await AirportDatabase.LoadAsync(http, folder);
if (args[0] == "--coverage") { await PrintCoverage(); return 0; }
var reporter = new AirportReporter(new WebSource(http), network);

foreach (string icao in args)
{
    if (database.Find(icao) is not { } airport) { Console.WriteLine($"{icao}: unknown airport\n"); continue; }
    var r = await reporter.GetAsync(airport);
    string Age(DateTime t) => $"{t:HH:mm}Z, {(DateTime.UtcNow - t).TotalMinutes:F0} min old";
    string List<T>(IEnumerable<T>? items, Func<T, string> text) =>
        items == null ? "source failed" : string.Join(", ", items.Select(text)) is { Length: > 0 } s ? s : "none";

    Console.WriteLine($"{airport.Icao}  {airport.Name}");
    Console.WriteLine($"  Frequencies     {List(airport.Frequencies, f => $"{f.Mhz:F3} {(f.Kind == BroadcastKind.Atis ? "ATIS" : "AWOS")} ({f.Description})")}");
    Console.WriteLine($"  Runways         {List(airport.Runways, e => e.Name)}");
    Console.WriteLine($"  {network,-6} ATIS     {List(r.Online?.Atis, s => $"{s.Callsign} {s.Mhz:F3}")}");
    Console.WriteLine($"  {network,-6} ATC      {List(r.Online?.Controllers, s => $"{s.Callsign} {s.Mhz:F3}")}");
    Console.WriteLine($"  METAR           {(r.Metar is { } m ? $"{m.Text}  [{Age(m.Time)}, {m.Source}]" : "none")}");
    Console.WriteLine($"  Real ATIS       {List(r.RealAtis, a => $"{a.Kind} {a.Letter} [{Age(a.Time)}, {a.Source}]")}");
    Console.WriteLine($"  Landing now     {List(r.Landings, l => $"{l.Runway.Name}: {l.Aircraft.Callsign} at {l.DistanceNm:F1} NM")}");
    foreach (string p in r.Problems) Console.WriteLine($"  PROBLEM         {p}");
    Console.WriteLine();
}
return 0;

async Task PrintCoverage()
{
    using var gzip = new GZipStream(await http.GetStreamAsync("https://aviationweather.gov/data/cache/metars.cache.csv.gz"), CompressionMode.Decompress);
    string text = await new StreamReader(gzip).ReadToEndAsync();
    var stations = Regex.Matches(text, @"^""?(?:METAR |SPECI )?([A-Z0-9]{4}) \d{6}Z", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToHashSet();
    var airports = database.All.ToList();
    void Row(string name, Func<Airport, bool> filter) =>
        Console.WriteLine($"{name,-34}{airports.Count(filter),7}{airports.Count(a => filter(a) && stations.Contains(a.Icao)),14}");
    Console.WriteLine($"{"",-34}{"airports",7}{"with METAR",14}");
    Row("All", _ => true);
    Row("ATIS frequency", a => a.Frequencies.Any(f => f.Kind == BroadcastKind.Atis));
    Row("AWOS/ASOS only", a => a.Frequencies.Count > 0 && a.Frequencies.All(f => f.Kind == BroadcastKind.AutomaticWeather));
    Row("No known frequency", a => a.Frequencies.Count == 0);
    foreach (string start in new[] { "LK", "E", "L", "K", "Y" }) Row($"ATIS frequency, code {start}...", a => a.Icao.Length == 4 && a.Icao.StartsWith(start) && a.Frequencies.Any(f => f.Kind == BroadcastKind.Atis));
}
