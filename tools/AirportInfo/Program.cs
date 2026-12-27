using System.Globalization;
using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

// AirportInfo LKPR KJFK ...    prints what every source says about the airports
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 0) { Console.WriteLine("Usage: AirportInfo <ICAO> [ICAO...]"); return 1; }

using var http = WebSource.CreateClient();
string folder = Path.Combine(Path.GetTempPath(), "AtisApp", "airports");
var database = await AirportDatabase.LoadAsync(http, folder);
var reporter = new AirportReporter(new WebSource(http));

foreach (string icao in args)
{
    if (database.Find(icao) is not { } airport) { Console.WriteLine($"{icao}: unknown airport\n"); continue; }
    var r = await reporter.GetAsync(airport);
    string Age(DateTime t) => $"{t:HH:mm}Z, {(DateTime.UtcNow - t).TotalMinutes:F0} min old";
    string List<T>(IEnumerable<T>? items, Func<T, string> text) =>
        items == null ? "source failed" : string.Join(", ", items.Select(text)) is { Length: > 0 } s ? s : "none";

    Console.WriteLine($"{airport.Icao}  {airport.Name}");
    Console.WriteLine($"  ATIS frequency  {List(airport.AtisFrequencies, f => $"{f.Mhz:F3} ({f.Description})")}");
    Console.WriteLine($"  Runways         {List(airport.Runways, e => e.Name)}");
    Console.WriteLine($"  VATSIM ATIS     {List(r.Vatsim?.Atis, s => $"{s.Callsign} {s.Mhz:F3}")}");
    Console.WriteLine($"  VATSIM ATC      {List(r.Vatsim?.Controllers, s => $"{s.Callsign} {s.Mhz:F3}")}");
    Console.WriteLine($"  METAR           {(r.Metar is { } m ? $"{m.Text}  [{Age(m.Time)}, {m.Source}]" : "none")}");
    Console.WriteLine($"  Real ATIS       {List(r.RealAtis, a => $"{a.Kind} {a.Letter} [{Age(a.Time)}, {a.Source}]")}");
    Console.WriteLine($"  Landing now     {List(r.Landings, l => $"{l.Runway.Name}: {l.Aircraft.Callsign} at {l.DistanceNm:F1} NM")}");
    foreach (string p in r.Problems) Console.WriteLine($"  PROBLEM         {p}");
    Console.WriteLine();
}
return 0;
