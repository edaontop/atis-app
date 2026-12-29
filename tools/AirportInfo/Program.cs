using System.Globalization;
using AtisApp.Core;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Playback;
using AtisApp.Core.Sources;

// AirportInfo --coverage                how many airports in the world the app can serve right now
// AirportInfo --audit                   checks every live US ATIS and writes one for every airport in the world
// AirportInfo --history <hours> [seed]   writes an ATIS from every report of random hours since 2023 and checks it
// AirportInfo --soak <hours>            checks the live sources at random times
// AirportInfo --flightgear <folder>     rebuilds our extract of the FlightGear data
// AirportInfo --accuracy [minutes]      watches US traffic, writes our own ATIS and compares it with the real one
// AirportInfo --fake-msfs LKTB          pretends to be a flight simulator with an aircraft near the airport (or --fake-xplane)
// AirportInfo [--ivao] LKPR KJFK ...    prints what every source says about the airports
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var network = args.Contains("--ivao") ? Network.Ivao : Network.Vatsim;
args = args.Where(a => a != "--ivao").ToArray();
if (args.Length == 0)
{
    Console.WriteLine("Usage: AirportInfo [--ivao] <ICAO> [ICAO...]");
    return 1;
}

using var http = WebSource.CreateClient();
string folder = Path.Combine(Path.GetTempPath(), "AtisApp", "airports");
var database = await AirportDatabase.LoadAsync(http, folder);
var decider = new AtisDecider(new LandingHistory(), new AtisGenerator());
if (args[0] is "--fake-msfs" or "--fake-xplane")
{
    var a = database.Find(args[1])!;
    double mhz = a.Frequencies.First(f => f.Kind == BroadcastKind.Atis).Mhz;
    using IDisposable fake = args[0] == "--fake-msfs"
        ? new FakeMsfs(Msfs.PipeName, a.Lat - 0.2, a.Lon, 6000, mhz)
        : new FakeXPlane(49000, a.Lat - 0.2, a.Lon, 6000, mhz);
    Console.WriteLine($"{a.Name}, COM2 {mhz} MHz. Press Ctrl+C to stop.");
    await Task.Delay(Timeout.Infinite);
}

var audit = new TextAudit(http, database);
switch (args[0])
{
    case "--audit": await audit.Audit(); return 0;
    case "--history": await audit.TestHistory(int.Parse(args[1]), args.Length > 2 ? int.Parse(args[2]) : 1); return 0;
    case "--soak": await audit.Soak(double.Parse(args[1])); return 0;
    case "--accuracy": await new RunwayAccuracy(http, database).RunAsync(args.Length > 1 ? int.Parse(args[1]) : 12); return 0;
    case "--flightgear": await FlightGearExtract.WriteAsync(http, args[1]); return 0;
    case "--coverage": await PrintCoverage(); return 0;
}

var reporter = new AirportReporter(new WebSource(http));

foreach (string icao in args)
{
    if (database.Find(icao) is not { } airport) { Console.WriteLine($"{icao}: unknown airport\n"); continue; }
    var r = await reporter.GetAsync(airport, network);
    string Age(DateTime t) => $"{t:HH:mm}Z, {(DateTime.UtcNow - t).TotalMinutes:F0} min old";
    string List<T>(IEnumerable<T>? items, Func<T, string> text) =>
        items == null ? "source failed" : string.Join(", ", items.Select(text)) is { Length: > 0 } s ? s : "none";

    Console.WriteLine($"{airport.Icao}  {airport.Name}");
    Console.WriteLine($"  Frequencies     {List(airport.Frequencies, f => $"{f.Mhz:F3} {f.Kind} ({f.Description})")}");
    Console.WriteLine($"  Runways         {List(airport.Runways, e => e.Name)}");
    Console.WriteLine($"  {network,-6} ATIS     {List(r.Online?.Atis, s => $"{s.Callsign} {s.Mhz:F3}")}");
    Console.WriteLine($"  {network,-6} ATC      {List(r.Online?.Controllers, s => $"{s.Callsign} {s.Mhz:F3}")}");
    Console.WriteLine($"  METAR           {(r.Metar is { } m ? $"{m.Text}  [{Age(m.Time)}, {m.Source}]" : "none")}");
    Console.WriteLine($"  Real ATIS       {List(r.RealAtis, a => $"{a.Kind} {a.Letter} [{Age(a.Time)}, {a.Source}]")}");
    Console.WriteLine($"  Landing now     {List(r.Landings, l => $"{l.Runway.Name}: {l.Aircraft.Callsign} at {l.DistanceNm:F1} NM")}");
    var d = decider.Decide(r, AtisKind.Combined, new DecisionOptions(), DateTime.UtcNow);
    foreach (var c in d.Checks) Console.WriteLine($"    {c.Result,-8} {c.Name,-32} {c.Detail}");
    Console.WriteLine($"  => {d.Outcome.ToString().ToUpperInvariant()}: {d.Reason}");
    foreach (var p in d.Parts) Console.WriteLine($"     {p.Origin,-10} {p.Name}: {p.Detail}");
    if (d.Text.Length > 0) Console.WriteLine($"     {d.Text}\n     SPOKEN: {AtisSpeech.ToSpeech(d.Text, SpokenNames.For(airport))}");
    foreach (string p in r.Problems) Console.WriteLine($"  PROBLEM         {p}");
    Console.WriteLine();
}
return 0;

async Task PrintCoverage()
{
    var stations = (await new WorldMetars(http, database).AllMetars()).Keys.ToHashSet();
    var airports = database.All.ToList();
    void Row(string name, Func<Airport, bool> filter) =>
        Console.WriteLine($"{name,-34}{airports.Count(filter),7}{airports.Count(a => filter(a) && stations.Contains(a.Icao)),14}");
    Console.WriteLine($"{"",-34}{"airports",7}{"with METAR",14}");
    Row("All", _ => true);
    bool HasAtis(Airport a) => a.Frequencies.Any(f => f.Kind == BroadcastKind.Atis);
    Row("ATIS frequency", HasAtis);
    Row("AWOS/ASOS only", a => a.Frequencies.Count > 0 && a.Frequencies.All(f => f.Kind == BroadcastKind.AutomaticWeather));
    Row("No known frequency", a => a.Frequencies.Count == 0);
    foreach (string start in new[] { "LK", "E", "L", "K", "Y" })
        Row($"ATIS frequency, code {start}...", a => a.Icao.Length == 4 && a.Icao.StartsWith(start) && HasAtis(a));
}
