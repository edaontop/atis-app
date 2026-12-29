using System.Text.RegularExpressions;
using AtisApp.Core;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

/// <summary>Checks the texts for all airports, now, in the archive or over many hours.</summary>
class TextAudit(HttpClient http, AirportDatabase database)
{
    const string AllRealAtis = "https://atis.info/api/all";

    readonly AtisDecider decider = new(new LandingHistory(), new AtisGenerator());
    readonly WorldMetars world = new(http, database);

    public async Task Audit()
    {
        var metars = await world.AllMetars();
        var now = DateTime.UtcNow;
        var real = RealAtisSource.Parse(await http.GetStringAsync(AllRealAtis), now);
        int passed = 0;
        foreach (var a in real)
        {
            if (database.Find(a.Icao) is not { } airport) { Console.WriteLine($"{a.Icao}: unknown airport"); continue; }
            var d = Decide(airport, metars.GetValueOrDefault(a.Icao), a, now);
            if (d.Outcome == Outcome.Real)
            {
                passed++;
                continue;
            }
            var failed = d.Checks.Where(c => c.Result == CheckResult.Failed).Select(c => $"{c.Name} [{c.Detail}]");
            Console.WriteLine($"{a.Icao} {a.Kind}: {d.Reason} {string.Join("; ", failed)}");
        }
        Console.WriteLine($"Real ATIS: {passed} of {real.Count} passed\n");

        var decoded = await world.DecodedByWeatherService();
        var test = new TextTest(decider);
        int compared = 0;
        var differences = new List<string>();
        foreach (var airport in database.All.Where(a => metars.ContainsKey(a.Icao)))
        {
            var metar = metars[airport.Icao];
            if (test.Run(airport, metar, now) is not { } speech) continue;
            string station = airport.WeatherStation != null && metar.Source.Contains("station") ? airport.WeatherStation : airport.Icao;
            if (!decoded.TryGetValue((station, metar.Time), out var truth)) continue;
            compared++;
            if (Difference(speech, truth, metar.Text, airport.Variation) is { } wrong) differences.Add($"{airport.Icao}: {wrong}  {metar.Text}");
        }
        test.Print();
        Console.WriteLine($"Compared with the numbers of the weather service: {compared} airports, {differences.Count} differ");
        foreach (string x in differences.Take(15)) Console.WriteLine("  " + x);

        CheckMagneticModel(database.All.Where(a => metars.ContainsKey(a.Icao)));
    }

    // Every report of random hours from the archive of Iowa State University
    public async Task TestHistory(int hours, int seed)
    {
        var random = new Random(seed);
        var test = new TextTest(decider);
        var served = new HashSet<string>();
        var byStation = database.All.Where(a => a.WeatherStation != null).ToLookup(a => a.WeatherStation!);
        var first = new DateTime(2023, 1, 1);
        for (int i = 0; i < hours; i++)
        {
            var hour = first.AddHours(random.Next((int)(DateTime.UtcNow.AddDays(-2) - first).TotalHours));
            string text;
            try { text = await http.GetStringAsync($"https://mesonet.agron.iastate.edu/cgi-bin/request/metars.py?valid={hour:yyyyMMddHH}"); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                Console.WriteLine($"  {hour:yyyy-MM-dd HH}Z: {e.Message}");
                await Task.Delay(30000);
                continue;
            }
            int before = test.Written, silent = test.Silent;
            foreach (string line in text.Split('\n').Distinct())
            {
                if (line.Length < 12 || MetarSource.Parse(line, line[..4], "archive", hour.AddHours(1)) is not { } metar) continue;
                var airport = database.Find(metar.Icao) ?? byStation[metar.Icao].FirstOrDefault();
                if (airport == null) continue;
                if (test.Run(airport, metar with { Icao = airport.Icao }, metar.Time.AddMinutes(5)) != null) served.Add(airport.Icao);
            }
            Console.WriteLine($"  {hour:yyyy-MM-dd HH}Z: {test.Written - before} written, {test.Silent - silent} refused, " +
                $"{served.Count} different airports so far");
            await Task.Delay(4000);   // a free university service
        }
        test.Print();
    }

    // Live sources at random times. Prints only what is new.
    public async Task Soak(double hours)
    {
        var random = new Random();
        var end = DateTime.UtcNow.AddHours(hours);
        var known = new HashSet<string>();
        void Report(string kind, string text)
        {
            if (known.Add(kind + text)) Console.WriteLine($"  {DateTime.UtcNow:HH:mm}Z {kind}: {text}");
        }
        int real = 0, played = 0, generated = 0, refused = 0;
        while (true)
        {
            try
            {
                var metars = await world.AllMetars();
                var now = DateTime.UtcNow;
                var test = new TextTest(decider);
                foreach (var airport in database.All.Where(a => metars.ContainsKey(a.Icao))) test.Run(airport, metars[airport.Icao], now);
                generated += test.Written;
                refused += test.Silent;
                foreach (string p in test.Problems) Report("generated", p);

                var texts = RealAtisSource.Parse(await http.GetStringAsync(AllRealAtis), now).ToList();
                // atis.guru is a small site, so only three airports each time
                var busy = metars.Keys.Where(k => k[0] is not ('K' or 'C' or 'P') && database.Find(k) is { Frequencies.Count: > 0 } a
                    && a.Runways.Any(r => r.LengthFeet > 8000)).ToList();
                for (int i = 0; i < 3; i++)
                {
                    texts.AddRange(await new AtisGuru(new WebSource(http)).GetAsync(busy[random.Next(busy.Count)]));
                    await Task.Delay(5000);
                }
                foreach (var a in texts)
                {
                    if (database.Find(a.Icao) is not { } airport) continue;
                    real++;
                    var d = Decide(airport, metars.GetValueOrDefault(a.Icao), a, now);
                    if (d.Outcome == Outcome.Real)
                    {
                        played++;
                        foreach (string odd in TextTest.Odd(AtisSpeech.ToSpeech(a.Text, ""))) Report("odd word", $"{odd}  ({a.Icao})");
                    }
                    else foreach (var c in d.Checks.Where(c => c.Result == CheckResult.Failed && !c.Name.Contains("recent")))
                        Report("real refused", $"{a.Icao} {c.Name} [{c.Detail}] {a.Text[..Math.Min(140, a.Text.Length)]}");
                }
                Console.WriteLine($"{DateTime.UtcNow:MM-dd HH:mm}Z totals: {generated} written, {refused} refused, " +
                    $"{real} real ATIS, {played} good enough to play");
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
            {
                Console.WriteLine($"{DateTime.UtcNow:HH:mm}Z {e.Message}");
            }
            var pause = TimeSpan.FromMinutes(10 + random.Next(30));
            if (DateTime.UtcNow + pause > end) return;
            await Task.Delay(pause);
        }
    }

    AtisDecision Decide(Airport airport, Metar? metar, RealAtis real, DateTime now) =>
        decider.Decide(new AirportReport(airport, new NetworkAirport([], []), metar, [real], null, []), real.Kind, new DecisionOptions(), now);

    // Runway names are painted by the magnetic direction
    static void CheckMagneticModel(IEnumerable<Airport> airports)
    {
        var off = new List<(string Icao, double Degrees)>();
        foreach (var a in airports.Where(a => a.Variation != 0))
        {
            var differences = a.Runways.Where(r => int.TryParse(r.Name.TrimEnd('L', 'R', 'C'), out _))
                .Select(r => RunwayPicker.Angle(r.TrueHeading - a.Variation, int.Parse(r.Name.TrimEnd('L', 'R', 'C')) * 10)).ToList();
            if (differences.Count > 0) off.Add((a.Icao, differences.Min()));
        }
        var far = off.Where(o => o.Degrees > 10).ToList();
        Console.WriteLine($"Runway names agree with the magnetic model within 10 degrees: {off.Count - far.Count} of {off.Count}. " +
            $"Others: {string.Join(", ", far.Take(25).Select(o => $"{o.Icao} {o.Degrees:F0}"))}");
    }

    // Compares what is said with those numbers
    static string? Difference(string speech, string[] truth, string metar, double variation)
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
        if (Said("wind #(?:at|degrees,) #") is { } direction && True(4) is { } trueDirection
            && RunwayPicker.Angle(direction, trueDirection - variation) > 5.01) return $"wind direction {direction} / {truth[4]} - {variation:F1}";
        double? speed = Said("wind (?:variable|#),? ?(?:at|degrees,)? ?#", 2);
        if (Far(speed * knots, True(5), 1)) return $"wind speed {speed} / {truth[5]}";
        if (Far(Said("gust(?:s|ing) #") * knots, True(6), 1)) return $"gusts {Said("gust(?:s|ing) #")} / {truth[6]}";
        if (Far(Said("altimeter #") / 100, True(8), 0.02)) return $"altimeter {Said("altimeter #")} / {truth[8]}";
        if (Far(Said("q n h #"), True(8) * 33.8639, 1)) return $"pressure {Said("q n h #")} / {truth[8]}";
        return null;
    }
}
