using System.Text.RegularExpressions;
using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

/// <summary>The last check before anything is played. It reads the finished words back and compares them with the sources.
/// It shares no code with the parts that wrote them, so a mistake there is caught here.</summary>
public static partial class AtisGuard
{
    /// <summary>Numbers that no real weather has mean a broken report. Returns what is wrong, or null.</summary>
    public static string? Implausible(string report)
    {
        if (WindGroup().Match(report) is { Success: true } w)
        {
            double knots = int.Parse(w.Groups[2].Value) * (w.Groups[4].Value == "MPS" ? 1.94384 : 1);
            if (w.Groups[1].Value != "VRB" && int.Parse(w.Groups[1].Value) > 360) return $"wind direction {w.Groups[1].Value}";
            if (knots > 120) return $"wind of {knots:F0} knots";
            if (w.Groups[3].Success && int.Parse(w.Groups[3].Value) < int.Parse(w.Groups[2].Value)) return "gusts weaker than the wind";
        }
        if (TemperatureGroup().Match(report) is { Success: true } t)
        {
            int temperature = Signed(t.Groups[1].Value), dew = Signed(t.Groups[2].Value);
            if (temperature is < -80 or > 58) return $"temperature {temperature}";
            if (dew > temperature + 1) return $"dew point {dew} above temperature {temperature}";
        }
        if (WeatherValues.FindPressure(report) is { } hPa && hPa is < 870 or > 1085) return $"pressure {WeatherValues.FindPressure(report):F0} hPa";
        return null;
    }

    /// <summary>For an ATIS the app wrote: every word of weather and every runway must come from a source.</summary>
    /// <returns>What does not belong there, or null.</returns>
    public static string? CheckGenerated(string text, string speech, Metar metar, Airport airport, IReadOnlyList<string> runways)
    {
        var m = Layout().Match(text);
        if (!m.Success) return "unexpected text";
        if (m.Groups["time"].Value != metar.Time.ToString("HHmm")) return "another time than the METAR";
        var named = m.Groups["rwy"].Success ? m.Groups["rwy"].Value.Split(" AND ") : [];
        if (!named.SequenceEqual(runways) || named.Any(n => airport.Runways.All(r => r.Name != n))) return "a runway that was not chosen or does not exist";

        // The forecast and the remarks must not get in
        string body = AtisGenerator.CurrentWeather(metar.Text);
        var source = body.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x.TrimEnd('/', '=')).ToList();
        string weather = RvrText().Replace(m.Groups["weather"].Value, x => source.Any(s => s.StartsWith($"R{x.Groups[1].Value}/") && s.Contains(int.Parse(x.Groups[2].Value).ToString("0000"))) ? "" : "RVR");
        weather = VisibilityText().Replace(weather, x => source.Any(s => s.Replace("NDV", "") == (x.Value == "VIS 10KM" ? "9999" : int.Parse(x.Groups[1].Value).ToString("0000"))) ? "" : "VIS");
        int next = 0;   // each word once and in the same order
        foreach (string word in weather.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = source.IndexOf(word, next);
            if (at < 0) return $"\"{word}\" is not in the METAR";
            next = at + 1;
        }

        // What the pilot will hear
        if (speech.Any(char.IsDigit)) return "a number that is not in words";
        var heard = Spoken.Read(speech);
        var wind = WindGroup().Match(body);
        if (wind.Success != (heard.Wind != null)) return "wind lost or added";
        if (wind.Success)
        {
            string direction = wind.Groups[1].Value, knots = wind.Groups[2].Value;
            bool calm = int.Parse(knots) == 0;
            string expected = calm ? "calm" : $"{(direction == "VRB" ? "variable" : direction)} {int.Parse(knots)} {(wind.Groups[3].Success ? int.Parse(wind.Groups[3].Value) : 0)} {wind.Groups[4].Value}";
            if (heard.Wind != expected) return $"wind read as {heard.Wind}";
        }
        var temperature = TemperatureGroup().Match(body);
        if ((temperature.Success ? (Signed(temperature.Groups[1].Value), Signed(temperature.Groups[2].Value)) : ((int, int)?)null) != heard.Temperature) return "temperature read wrongly";
        var pressure = PressureGroup().Match(body);
        if ((pressure.Success ? pressure.Groups[1].Value : null) != heard.Pressure) return "pressure read wrongly";
        return null;
    }

    /// <summary>For a real ATIS: the way it will be read must still fit the weather. Without a METAR only impossible numbers are found.</summary>
    public static string? CheckReal(string speech, Metar? metar)
    {
        var heard = Spoken.Read(speech);
        if (heard.Temperature is not { } t) return null;
        if (t.Dew > t.Air + 1 || t.Air is < -80 or > 58) return $"temperature {t.Air} and dew point {t.Dew} are impossible";
        if (metar != null && TemperatureGroup().Match(AtisGenerator.CurrentWeather(metar.Text)) is { Success: true } m && Math.Abs(t.Air - Signed(m.Groups[1].Value)) > 5)
            return $"temperature {t.Air}, the METAR has {Signed(m.Groups[1].Value)}";
        return null;
    }

    static int Signed(string s) => s[0] == 'M' ? -int.Parse(s[1..]) : int.Parse(s);

    /// <summary>Numbers understood from the spoken words, the way a pilot would write them down.</summary>
    partial record Spoken(string? Wind, (int Air, int Dew)? Temperature, string? Pressure)
    {
        public static Spoken Read(string speech)
        {
            speech = speech.ToLowerInvariant();
            string? wind = null;
            if (WindWords().Match(speech) is { Success: true } w)
                wind = w.Groups["calm"].Success ? "calm" : $"{(w.Groups["dir"].Value == "variable" ? "variable" : Digits(w.Groups["dir"].Value))} {int.Parse(Digits(w.Groups["speed"].Value))} " +
                    $"{(w.Groups["gust"].Success ? int.Parse(Digits(w.Groups["gust"].Value)) : 0)} {(w.Groups["mps"].Success ? "MPS" : "KT")}";
            (int, int)? temperature = TemperatureWords().Match(speech) is { Success: true } t ? (Number(t.Groups[1].Value), Number(t.Groups[2].Value)) : null;
            string? pressure = PressureWords().Match(speech) is { Success: true } p ? Digits(p.Groups[1].Value) : null;
            return new(wind, temperature, pressure);
        }

        static readonly string[] Names = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "niner"];
        static string Digits(string words) => string.Concat(words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Array.IndexOf(Names, w)));
        static int Number(string words) => words.StartsWith("minus ") ? -int.Parse(Digits(words[6..])) : int.Parse(Digits(words));

        const string N = "(?:zero|one|two|three|four|five|six|seven|eight|niner)(?: (?:zero|one|two|three|four|five|six|seven|eight|niner))*";
        [GeneratedRegex($@"\bwind (?:(?<calm>calm)|(?<dir>variable|{N}) at (?<speed>{N})(?: gusts (?<gust>{N}))?(?<mps> meters per second)?)")]
        private static partial Regex WindWords();
        [GeneratedRegex($@"\btemperature ((?:minus )?{N}), dew point ((?:minus )?{N})")]
        private static partial Regex TemperatureWords();
        [GeneratedRegex($@"\b(?:q n h|altimeter) ({N})")]
        private static partial Regex PressureWords();
    }

    [GeneratedRegex(@"^\S+ ATIS INFO (?<letter>[A-Z]) (?<time>\d{4})Z\. (?:RWY IN USE (?<rwy>\d{1,2}[LRCT]?(?: AND \d{1,2}[LRCT]?)*)\. (?:[A-Z]+ APCH\. )?)?(?<weather>.*)\. ADVS YOU HAVE INFO \k<letter>\.$")]
    private static partial Regex Layout();
    [GeneratedRegex(@"RVR RWY (\d\d[LRC]?) (?:MORE THAN |LESS THAN )?(\d+)(?:M|FT)")]
    private static partial Regex RvrText();
    [GeneratedRegex(@"VIS (?:10KM|(\d+)M)\b")]
    private static partial Regex VisibilityText();
    [GeneratedRegex(@"(?<!\S)(\d{3}|VRB)(\d{2,3})(?:G(\d{2,3}))?(KT|MPS)(?![^\s.,])")]
    private static partial Regex WindGroup();
    [GeneratedRegex(@"(?<!\S)(?<!\b(?:RWYS?|RYS?|RUNWAYS?) )(M?\d{2})/(M?\d{2})(?![^\s.,])")]
    private static partial Regex TemperatureGroup();
    [GeneratedRegex(@"(?<!\S)[AQ](\d{4})(?![^\s=])")]
    private static partial Regex PressureGroup();
}
