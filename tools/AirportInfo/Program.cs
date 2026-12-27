using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using AtisApp.Core;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

// AirportInfo --coverage                how many airports in the world the app can serve right now
// AirportInfo --audit                   checks every live US ATIS and writes one for every airport in the world
// AirportInfo --flightgear <folder>     rebuilds our extract of the FlightGear data
// AirportInfo --accuracy [minutes]      watches US traffic, writes our own ATIS and compares it with the real one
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
if (args[0] == "--accuracy") { await Accuracy(args.Length > 1 ? int.Parse(args[1]) : 12); return 0; }
if (args[0] == "--flightgear") { await ExtractFlightGear(args[1]); return 0; }
if (args[0] == "--coverage") { await PrintCoverage(); return 0; }
var reporter = new AirportReporter(new WebSource(http));

foreach (string icao in args)
{
    if (database.Find(icao) is not { } airport) { Console.WriteLine($"{icao}: unknown airport\n"); continue; }
    var r = await reporter.GetAsync(airport, network);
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
    foreach (var c in d.Checks) Console.WriteLine($"    {c.Result switch { CheckResult.Passed => "ok  ", CheckResult.Failed => "FAIL", CheckResult.Online => "ONLN", _ => "?   " }} {c.Name,-32} {c.Detail}");
    Console.WriteLine($"  => {d.Outcome.ToString().ToUpperInvariant()}: {d.Reason}");
    foreach (var p in d.Parts) Console.WriteLine($"     {p.Origin,-10} {p.Name}: {p.Detail}");
    if (d.Text.Length > 0) Console.WriteLine($"     {d.Text}\n     SPOKEN: {AtisSpeech.ToSpeech(d.Text, SpokenNames.For(airport))}");
    foreach (string p in r.Problems) Console.WriteLine($"  PROBLEM         {p}");
    Console.WriteLine();
}
return 0;

async Task ExtractFlightGear(string folder)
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
        else if (w[0] == "1050" && icao.Length == 4 && line.Contains("ATIS", StringComparison.OrdinalIgnoreCase) && int.TryParse(w[1], out int khz) && khz is >= 118000 and < 137000)
            atis.Add(FormattableString.Invariant($"{icao},{khz / 1000.0:F3},{string.Join(' ', w[2..]).Replace(',', ' ').Replace('"', ' ')}"));
    }
    var ils = new SortedSet<string>(StringComparer.Ordinal);
    await foreach (string line in Lines("Navaids/nav.dat.gz"))
        if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is ["4", _, _, _, _, _, _, _, var airport, var runway, .. var type] && string.Concat(type).StartsWith("ILS")) ils.Add($"{airport},{runway}");
    await File.WriteAllTextAsync(Path.Combine(folder, "atis.csv"), "icao,mhz,description\n" + string.Join('\n', atis) + "\n");
    await File.WriteAllTextAsync(Path.Combine(folder, "ils.csv"), "icao,runway\n" + string.Join('\n', ils) + "\n");
    Console.WriteLine($"{atis.Count} ATIS frequencies, {ils.Count} ILS runways");
}

async Task<Dictionary<string, Metar>> AllMetars()
{
    using var gzip = new GZipStream(await http.GetStreamAsync("https://aviationweather.gov/data/cache/metars.cache.csv.gz"), CompressionMode.Decompress);
    string text = await new StreamReader(gzip).ReadToEndAsync();
    var result = new Dictionary<string, Metar>();
    foreach (Match m in Regex.Matches(text, @"^""?((?:METAR |SPECI )?([A-Z0-9]{4}) \d{6}Z [^"",]*)", RegexOptions.Multiline))
        if (MetarSource.Parse(m.Groups[1].Value, m.Groups[2].Value, "aviationweather.gov", DateTime.UtcNow) is { } metar && (!result.TryGetValue(metar.Icao, out var old) || metar.Time > old.Time))
            result[metar.Icao] = metar;
    foreach (var a in database.All.Where(a => a.WeatherStation != null && !result.ContainsKey(a.Icao)))
        if (result.TryGetValue(a.WeatherStation!, out var other)) result[a.Icao] = other with { Icao = a.Icao, Source = $"{other.Source}, station {a.WeatherStation}" };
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

    var decoded = await DecodedByWeatherService();
    int compared = 0, broken = 0, caught = 0;
    var differences = new List<string>();
    var random = new Random(1);
    var outcomes = new Dictionary<string, int>();
    var leftovers = new Dictionary<string, int>();
    foreach (var airport in database.All.Where(a => metars.ContainsKey(a.Icao)))
    {
        var d = decider.Decide(new AirportReport(airport, nobody, metars.GetValueOrDefault(airport.Icao), [], null, []), AtisKind.Combined, new DecisionOptions(), now);
        string key = d.Outcome == Outcome.Silent ? d.Reason : d.Text.Contains("RWY") && true ? "Generated with runway" : "Generated without runway";
        outcomes[key] = outcomes.GetValueOrDefault(key) + 1;
        if (d.Outcome == Outcome.Silent) { if (!d.Reason.Contains("too old")) Console.WriteLine($"  {airport.Icao}: {d.Reason}  {metars[airport.Icao].Text}"); continue; }
        // Left-over digits or a missing part mean the text would be read wrongly
        string speech = AtisSpeech.ToSpeech(d.Text, "airport");
        var metar = metars[airport.Icao];
        if (decoded.TryGetValue((airport.WeatherStation != null && metar.Source.Contains("station") ? airport.WeatherStation : airport.Icao, metar.Time), out var truth))
        {
            compared++;
            if (Difference(speech, truth, metar.Text) is { } wrong) differences.Add($"{airport.Icao}: {wrong}  {metar.Text}");
        }
        // Change one digit of the finished text. The guard must notice every time.
        var digits = Enumerable.Range(0, d.Text.IndexOf(" ADVS ")).Where(i => char.IsDigit(d.Text[i]) && i > d.Text.IndexOf(" INFO ")).ToList();
        int at = digits[random.Next(digits.Count)];
        string bad = d.Text[..at] + (char)('0' + (d.Text[at] - '0' + random.Next(1, 10)) % 10) + d.Text[(at + 1)..];
        var runways = Regex.Match(d.Text, @"RWY IN USE ([^.]+)\.") is { Success: true } used ? used.Groups[1].Value.Split(" AND ") : [];
        broken++;
        if (AtisGuard.CheckGenerated(bad, AtisSpeech.ToSpeech(bad, ""), metar, airport, runways) != null) caught++;
        else Console.WriteLine($"  NOT CAUGHT {d.Text}\n          -> {bad}\n             {metar.Text}");
        foreach (Match m in Regex.Matches(speech, @"\S*\d\S*")) leftovers["digits: " + m.Value] = leftovers.GetValueOrDefault("digits: " + m.Value) + 1;
        foreach (string part in new[] { "wind", "temperature", "visibility|cav okay", "altimeter|q n h" })
            if (!Regex.IsMatch(speech, part, RegexOptions.IgnoreCase)) leftovers["no " + part] = leftovers.GetValueOrDefault("no " + part) + 1;
    }
    Console.WriteLine($"Compared with the numbers of the weather service: {compared} airports, {differences.Count} differ");
    foreach (string x in differences.Take(15)) Console.WriteLine("  " + x);
    Console.WriteLine($"Broken on purpose: {broken}, stopped by the guard: {caught}\n");
    foreach (var o in outcomes) Console.WriteLine($"{o.Value,6}  {o.Key}");
    foreach (var l in leftovers.OrderByDescending(l => l.Value).Take(15)) Console.WriteLine($"{l.Value,6}  {l.Key}");
}

// The weather service publishes its own reading of every report, made by other software
async Task<Dictionary<(string, DateTime), string[]>> DecodedByWeatherService()
{
    using var gzip = new GZipStream(await http.GetStreamAsync("https://aviationweather.gov/data/cache/metars.cache.csv.gz"), CompressionMode.Decompress);
    var result = new Dictionary<(string, DateTime), string[]>();
    foreach (string line in (await new StreamReader(gzip).ReadToEndAsync()).Split('\n'))
        if (Regex.Match(line, @"^(?:""[^""]*""|[^,]*),([A-Z0-9]{4}),([^,]+),(.*)$") is { Success: true } m && DateTime.TryParse(m.Groups[2].Value, null, DateTimeStyles.AdjustToUniversal, out var time))
            result[(m.Groups[1].Value, time.AddSeconds(-time.Second))] = m.Groups[3].Value.Split(',');   // lat, lon, temperature, dew point, wind direction, knots, gust, visibility, inches
    return result;
}

// Compares what is said with those numbers
static string? Difference(string speech, string[] truth, string metar)
{
    string[] names = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "niner"];
    string N = $"((?:minus )?(?:(?:{string.Join('|', names)}) ?)+)";
    double? Said(string pattern, int group = 1)
    {
        var m = Regex.Match(speech.ToLowerInvariant(), pattern.Replace("#", N));
        if (!m.Success) return null;
        string words = m.Groups[group].Value.Trim();
        double value = double.Parse(string.Concat(words.Replace("minus ", "").Split(' ').Select(w => Array.IndexOf(names, w))));
        return words.StartsWith("minus") ? -value : value;
    }
    double? True(int i) => double.TryParse(truth[i], out double v) ? v : null;
    bool Far(double? a, double? b, double limit) => a != null && b != null && Math.Abs(a.Value - b.Value) > limit;
    double knots = metar.Contains("MPS") ? 1.94384 : 1;
    if (Far(Said("temperature #"), True(2), 1)) return $"temperature {Said("temperature #")} / {truth[2]}";
    if (Far(Said("dew point #"), True(3), 1)) return $"dew point {Said("dew point #")} / {truth[3]}";
    if (Far(Said("wind # ?at #"), True(4), 5)) return $"wind direction {Said("wind # ?at #")} / {truth[4]}";
    if (Far(Said("wind (?:variable|#) ?at #", 2) * knots, True(5), 1)) return $"wind speed {Said("wind (?:variable|#) ?at #", 2)} / {truth[5]}";
    if (Far(Said("gusts #") * knots, True(6), 1)) return $"gusts {Said("gusts #")} / {truth[6]}";
    if (Far(Said("altimeter #") / 100, True(8), 0.02)) return $"altimeter {Said("altimeter #")} / {truth[8]}";
    if (Far(Said("q n h #"), True(8) * 33.8639, 1)) return $"pressure {Said("q n h #")} / {truth[8]}";
    return null;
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

// The real ATIS is hidden from the runway choice and used only as the correct answer
async Task Accuracy(int minutes)
{
    const int EveryMinutes = 3, RadiusNm = 250, SecondsBetweenRequests = 8;   // one wide request covers many airports and saves the daily limit
    var real = RealAtisSource.Parse(await http.GetStringAsync("https://atis.info/api/all"), DateTime.UtcNow)
        .Where(a => a.Kind != AtisKind.Departure && database.Find(a.Icao) != null).ToList();
    var airports = real.Select(a => database.Find(a.Icao)!).ToList();
    var centres = new List<Airport>();
    var left = new HashSet<Airport>(airports);
    bool Covers(Airport centre, Airport a) => RadioRange.DistanceNm(centre.Lat, centre.Lon, a.Lat, a.Lon) < RadiusNm - 15;
    while (left.Count > 0)
    {
        var best = airports.MaxBy(c => left.Count(a => Covers(c, a)))!;
        centres.Add(best);
        left.RemoveWhere(a => Covers(best, a));
    }
    int rounds = minutes / EveryMinutes + 1;
    Console.WriteLine($"{airports.Count} airports, {rounds} rounds of {centres.Count} traffic requests");

    var history = new LandingHistory();
    for (int round = 0; round < rounds; round++)
    {
        var roundEnd = Task.Delay(TimeSpan.FromMinutes(EveryMinutes));
        var aircraft = new Dictionary<string, Aircraft>();
        foreach (var c in centres)
        {
            try
            {
                string json = await http.GetStringAsync(FormattableString.Invariant($"https://api.adsb.lol/v2/point/{c.Lat:F4}/{c.Lon:F4}/{RadiusNm}"));
                foreach (var a in Traffic.Parse(json)) aircraft[a.Id] = a;
            }
            catch (HttpRequestException e) { Console.WriteLine($"  {c.Icao}: {e.Message}"); }
            await Task.Delay(TimeSpan.FromSeconds(SecondsBetweenRequests));   // the service refuses quick series
        }
        foreach (var a in airports) history.Add(a.Icao, Traffic.FindLandings(a, aircraft.Values), DateTime.UtcNow);
        Console.WriteLine($"  round {round + 1}: {aircraft.Count} aircraft");
        if (round + 1 < rounds) await roundEnd;
    }

    var metars = await AllMetars();
    real = RealAtisSource.Parse(await http.GetStringAsync("https://atis.info/api/all"), DateTime.UtcNow).Where(a => a.Kind != AtisKind.Departure).ToList();
    var score = new SortedDictionary<string, (int Right, int SameWay, int All)>();
    foreach (var a in real)
    {
        if (database.Find(a.Icao) is not { } airport || !metars.TryGetValue(a.Icao, out var metar)) continue;
        var truth = RunwayPicker.FindInText(string.Join(". ", a.Text.Split(". ").Where(s => !Regex.IsMatch(s, @"\bDEP|\bTKOF|TAKEOFF"))));
        if (truth.Count == 0) continue;
        var wind = WeatherValues.FindWind(metar.Text);
        foreach (var (name, choice) in new[] { ("our choice", RunwayPicker.Pick(airport, history.Count(a.Icao, DateTime.UtcNow), wind)), ("wind only", RunwayPicker.Pick(airport, new Dictionary<string, int>(), wind)) })
        {
            bool right = choice.Runways.Count > 0 && choice.Runways.All(r => truth.Any(t => RunwayPicker.Matches(t, r)));
            double Heading(string r) => airport.Runways.FirstOrDefault(e => RunwayPicker.Matches(r, e.Name))?.TrueHeading ?? -999;
            bool sameWay = choice.Runways.Count > 0 && choice.Runways.All(r => truth.Any(t => Heading(t) >= 0 && RunwayPicker.Angle(Heading(t), Heading(r)) < 15));
            double Headwind(string r) => wind!.Knots * Math.Cos(RunwayPicker.Angle(wind.Direction!.Value, Heading(r)) * Math.PI / 180);
            foreach (string key in new[] { name, $"{name}: {choice.Basis}" + (choice.Basis == RunwayBasis.Wind ? Headwind(choice.Runways[0]) switch { < 3 => " headwind 0-2 kt", < 6 => " headwind 3-5 kt", _ => " headwind 6+ kt" } : "") })
            {
                var s = score.GetValueOrDefault(key);
                score[key] = (s.Right + (right ? 1 : 0), s.SameWay + (sameWay ? 1 : 0), s.All + 1);
            }
            if (name == "our choice" && !right && choice.Basis != RunwayBasis.None)
                Console.WriteLine($"  {a.Icao}: we say {string.Join(" ", choice.Runways)} ({choice.Reason}), real says {string.Join(" ", truth)} at {a.Time:HHmm}Z");
        }
    }
    Console.WriteLine($"\n{"",-24}{"exact",8}{"direction",11}{"airports",10}");
    foreach (var (key, s) in score) Console.WriteLine($"{key,-24}{100.0 * s.Right / s.All,7:F0}%{100.0 * s.SameWay / s.All,10:F0}%{s.All,10}");
}
