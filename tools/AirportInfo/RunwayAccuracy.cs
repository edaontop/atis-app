using System.Text.RegularExpressions;
using AtisApp.Core;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

/// <summary>Compares our choice of runway with the real US ATIS, which the choice does not see.</summary>
class RunwayAccuracy(HttpClient http, AirportDatabase database)
{
    const string AllRealAtis = "https://atis.info/api/all";

    public async Task RunAsync(int minutes)
    {
        // One wide request covers many airports and saves the daily limit
        const int EveryMinutes = 3, RadiusNm = 250, SecondsBetweenRequests = 8;
        var real = RealAtisSource.Parse(await http.GetStringAsync(AllRealAtis), DateTime.UtcNow)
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
                    string url = FormattableString.Invariant($"https://api.adsb.lol/v2/point/{c.Lat:F4}/{c.Lon:F4}/{RadiusNm}");
                    foreach (var a in Traffic.Parse(await http.GetStringAsync(url))) aircraft[a.Id] = a;
                }
                catch (HttpRequestException e) { Console.WriteLine($"  {c.Icao}: {e.Message}"); }
                await Task.Delay(TimeSpan.FromSeconds(SecondsBetweenRequests));   // the service refuses quick series
            }
            foreach (var a in airports) history.Add(a.Icao, Traffic.FindLandings(a, aircraft.Values), DateTime.UtcNow);
            Console.WriteLine($"  round {round + 1}: {aircraft.Count} aircraft");
            if (round + 1 < rounds) await roundEnd;
        }

        var metars = await new WorldMetars(http, database).AllMetars();
        real = RealAtisSource.Parse(await http.GetStringAsync(AllRealAtis), DateTime.UtcNow)
            .Where(a => a.Kind != AtisKind.Departure).ToList();
        var score = new SortedDictionary<string, (int Right, int SameWay, int All)>();
        foreach (var a in real)
        {
            if (database.Find(a.Icao) is not { } airport || !metars.TryGetValue(a.Icao, out var metar)) continue;
            var arrivals = a.Text.Split(". ").Where(s => !Regex.IsMatch(s, @"\bDEP|\bTKOF|TAKEOFF"));
            var truth = RunwayPicker.FindInText(string.Join(". ", arrivals));
            if (truth.Count == 0) continue;
            var wind = WeatherValues.FindWind(metar.Text);
            var ours = RunwayPicker.Pick(airport, history.Count(a.Icao, DateTime.UtcNow), wind);
            var windOnly = RunwayPicker.Pick(airport, new Dictionary<string, int>(), wind);
            foreach (var (name, choice) in new[] { ("our choice", ours), ("wind only", windOnly) })
            {
                bool right = choice.Runways.Count > 0 && choice.Runways.All(r => truth.Any(t => RunwayPicker.Matches(t, r)));
                double Heading(string r) => airport.Runways.FirstOrDefault(e => RunwayPicker.Matches(r, e.Name))?.TrueHeading ?? -999;
                bool sameWay = choice.Runways.Count > 0
                    && choice.Runways.All(r => truth.Any(t => Heading(t) >= 0 && RunwayPicker.Angle(Heading(t), Heading(r)) < 15));
                double Headwind(string r) => wind!.Knots * Math.Cos(RunwayPicker.Angle(wind.Direction!.Value, Heading(r)) * Math.PI / 180);
                string group = $"{name}: {choice.Basis}";
                if (choice.Basis == RunwayBasis.Wind)
                    group += Headwind(choice.Runways[0]) switch { < 3 => " headwind 0-2 kt", < 6 => " headwind 3-5 kt", _ => " headwind 6+ kt" };
                foreach (string key in new[] { name, group })
                {
                    var s = score.GetValueOrDefault(key);
                    score[key] = (s.Right + (right ? 1 : 0), s.SameWay + (sameWay ? 1 : 0), s.All + 1);
                }
                if (name == "our choice" && !right && choice.Basis != RunwayBasis.None)
                    Console.WriteLine($"  {a.Icao}: we say {string.Join(" ", choice.Runways)} ({choice.Reason}), " +
                        $"real says {string.Join(" ", truth)} at {a.Time:HHmm}Z");
            }
        }
        Console.WriteLine($"\n{"",-24}{"exact",8}{"direction",11}{"airports",10}");
        foreach (var (key, s) in score) Console.WriteLine($"{key,-24}{100.0 * s.Right / s.All,7:F0}%{100.0 * s.SameWay / s.All,10:F0}%{s.All,10}");
    }
}
