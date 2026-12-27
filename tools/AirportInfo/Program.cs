using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using AtisApp.Core;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

// AirportInfo --coverage                how many airports in the world the app can serve right now
// AirportInfo --audit                   checks every live US ATIS and writes one for every airport in the world
// AirportInfo [--ivao] LKPR KJFK ...    prints what every source says about the airports
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var network = args.Contains("--ivao") ? Network.Ivao : Network.Vatsim;
args = args.Where(a => a != "--ivao").ToArray();
if (args.Length == 0) { Console.WriteLine("Usage: AirportInfo [--ivao] <ICAO> [ICAO...]"); return 1; }

using var http = WebSource.CreateClient();
string folder = Path.Combine(Path.GetTempPath(), "AtisApp", "airports");
var database = await AirportDatabase.LoadAsync(http, folder);
var decider = new AtisDecider(new LandingHistory(), new AtisGenerator());
if (args[0] == "--audit") { await Audit(); return 0; }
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
    var d = decider.Decide(r, AtisKind.Combined, new DecisionOptions(), DateTime.UtcNow);
    foreach (var c in d.Checks) Console.WriteLine($"    {c.Result switch { CheckResult.Passed => "ok  ", CheckResult.Failed => "FAIL", _ => "?   " }} {c.Name,-32} {c.Detail}");
    Console.WriteLine($"  => {d.Outcome.ToString().ToUpperInvariant()}: {d.Reason}");
    if (d.Text.Length > 0) Console.WriteLine($"     {d.Text}");
    foreach (string p in r.Problems) Console.WriteLine($"  PROBLEM         {p}");
    Console.WriteLine();
}
return 0;

async Task<Dictionary<string, Metar>> AllMetars()
{
    using var gzip = new GZipStream(await http.GetStreamAsync("https://aviationweather.gov/data/cache/metars.cache.csv.gz"), CompressionMode.Decompress);
    string text = await new StreamReader(gzip).ReadToEndAsync();
    var result = new Dictionary<string, Metar>();
    foreach (Match m in Regex.Matches(text, @"^""?((?:METAR |SPECI )?([A-Z0-9]{4}) \d{6}Z [^"",]*)", RegexOptions.Multiline))
        if (MetarSource.Parse(m.Groups[1].Value, m.Groups[2].Value, "aviationweather.gov", DateTime.UtcNow) is { } metar && (!result.TryGetValue(metar.Icao, out var old) || metar.Time > old.Time))
            result[metar.Icao] = metar;
    return result;
}

async Task Audit()
{
    var metars = await AllMetars();
    var nobody = new NetworkAirport([], []);
    var now = DateTime.UtcNow;
    var real = RealAtisSource.Parse(await http.GetStringAsync("https://atis.info/api/all"), now);
    int passed = 0;
    foreach (var a in real)
    {
        if (database.Find(a.Icao) is not { } airport) { Console.WriteLine($"{a.Icao}: unknown airport"); continue; }
        var d = decider.Decide(new AirportReport(airport, nobody, metars.GetValueOrDefault(a.Icao), [a], null, []), a.Kind, new DecisionOptions(), now);
        if (d.Outcome == Outcome.Real) passed++;
        else Console.WriteLine($"{a.Icao} {a.Kind}: {d.Reason} {string.Join("; ", d.Checks.Where(c => c.Result == CheckResult.Failed).Select(c => $"{c.Name} [{c.Detail}]"))}");
    }
    Console.WriteLine($"Real ATIS: {passed} of {real.Count} passed\n");

    var outcomes = new Dictionary<string, int>();
    var leftovers = new Dictionary<string, int>();
    foreach (var airport in database.All.Where(a => a.Frequencies.Any(f => f.Kind == BroadcastKind.Atis)))
    {
        var d = decider.Decide(new AirportReport(airport, nobody, metars.GetValueOrDefault(airport.Icao), [], null, []), AtisKind.Combined, new DecisionOptions(), now);
        string key = d.Outcome == Outcome.Silent ? d.Reason : d.Text.Contains("RWY") && d.Text.Contains("EXPECT") ? "Generated with runway" : "Generated without runway";
        outcomes[key] = outcomes.GetValueOrDefault(key) + 1;
        if (d.Outcome == Outcome.Silent) continue;
        // Left-over digits or a missing part mean the text would be read wrongly
        string speech = AtisSpeech.ToSpeech(d.Text, "airport");
        foreach (Match m in Regex.Matches(speech, @"\S*\d\S*")) leftovers["digits: " + m.Value] = leftovers.GetValueOrDefault("digits: " + m.Value) + 1;
        foreach (string part in new[] { "wind", "temperature", "visibility|cav okay", "altimeter|q n h" })
            if (!Regex.IsMatch(speech, part, RegexOptions.IgnoreCase)) leftovers["no " + part] = leftovers.GetValueOrDefault("no " + part) + 1;
    }
    foreach (var o in outcomes) Console.WriteLine($"{o.Value,6}  {o.Key}");
    foreach (var l in leftovers.OrderByDescending(l => l.Value).Take(15)) Console.WriteLine($"{l.Value,6}  {l.Key}");
}

async Task PrintCoverage()
{
    var stations = (await AllMetars()).Keys.ToHashSet();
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
