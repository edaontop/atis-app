using System.Text.RegularExpressions;
using AtisApp.Core.Airports;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Decisions;

/// <summary>Reads the finished words back and compares them with the sources before anything is played.
/// Deliberately has its own parsing, so that a mistake in the generator or the speech does not repeat here.</summary>
public static partial class AtisGuard
{
    /// <summary>Finds numbers that no real weather has.</summary>
    /// <returns>What is wrong, or null.</returns>
    public static string? Implausible(string report)
    {
        if (WindGroup().Match(report) is { Success: true } w)
        {
            string direction = w.Groups[1].Value;
            int speed = int.Parse(w.Groups[2].Value);
            double knots = speed * (w.Groups[4].Value == "MPS" ? WeatherValues.KnotsPerMps : 1);
            if (direction != "VRB" && int.Parse(direction) > 360) return $"wind direction {direction}";
            if (knots > 120) return $"wind of {knots:F0} knots";
            if (w.Groups[3].Success && int.Parse(w.Groups[3].Value) < speed) return "gusts weaker than the wind";
        }
        if (TemperatureGroup().Match(report) is { Success: true } t)
        {
            int temperature = Signed(t.Groups[1].Value), dew = Signed(t.Groups[2].Value);
            if (temperature is < -80 or > 58) return $"temperature {temperature}";
            if (dew > temperature + 1) return $"dew point {dew} above temperature {temperature}";
        }
        return WeatherValues.FindPressure(report) is { } hPa and (< 870 or > 1085) ? $"pressure {hPa:F0} hPa" : null;
    }

    /// <summary>For an ATIS the app wrote: every word of weather and every runway must come from a source.</summary>
    /// <returns>What does not belong there, or null.</returns>
    public static string? CheckGenerated(string text, string speech, Metar metar, Airport airport, IReadOnlyList<string> runways)
    {
        var parts = AmericanLayout().Match(text) is { Success: true } american ? american : IcaoLayout().Match(text);
        if (!parts.Success) return "unexpected text";
        if (parts.Groups["time"].Value != metar.Time.ToString("HHmm")) return "another time than the METAR";
        string weather = WithMagneticWind(AtisGenerator.CurrentWeather(metar.Text), airport.Variation);
        return CheckRunways(parts, airport, runways)
            ?? CheckStorms(parts, metar)
            ?? CheckWeather(parts.Groups["weather"].Value, weather)
            ?? CheckSpeech(speech, parts.Groups["weather"].Value, weather);
    }

    static string? CheckRunways(Match parts, Airport airport, IReadOnlyList<string> chosen)
    {
        string named = parts.Groups["rwy"].Value;
        string[] names = named.Length > 0 ? named.Split(" AND ") : [];
        if (!names.SequenceEqual(chosen) || names.Any(n => airport.Runways.All(r => r.Name != n)))
            return "a runway that was not chosen or does not exist";
        return parts.Groups["approach"].Success && parts.Groups["approach"].Value != named ? "approach to another runway" : null;
    }

    static string? CheckStorms(Match parts, Metar metar)
    {
        string source = LightningType().Replace(metar.Text, "LTG");
        var unknown = parts.Groups["storm"].Captures.FirstOrDefault(storm => !source.Contains(storm.Value));
        return unknown == null ? null : $"\"{unknown.Value}\" is not in the METAR";
    }

    static string WithMagneticWind(string metar, double variation) => variation == 0 ? metar : TrueDirection().Replace(metar, m =>
    {
        double direction = Math.Round((double.Parse(m.Value) - variation) / 10, MidpointRounding.AwayFromZero) * 10;
        if (direction <= 0) direction += 360;
        else if (direction > 360) direction -= 360;
        return direction.ToString("000");
    });

    /// <summary>Every code of the text must be in the METAR, once and in the same order.</summary>
    static string? CheckWeather(string text, string metar)
    {
        var source = metar.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x.TrimEnd('/', '=', ':')).ToList();
        bool HasMeters(string meters) => source.Any(s => s.Replace("NDV", "") == meters);

        // Visibility is the only thing written differently than in the METAR. What agrees is taken out.
        text = RvrText().Replace(text, m =>
        {
            string runway = $"R{m.Groups[1].Value}/", meters = int.Parse(m.Groups[2].Value).ToString("0000");
            return source.Any(s => s.StartsWith(runway) && s.Contains(meters)) ? "" : "RVR";
        });
        text = KilometerText().Replace(text, m =>
            source.Contains(m.Groups[1].Value + "KM") || m.Groups[1].Value == "10" && HasMeters("9999") ? "" : "VIS");
        text = MeterText().Replace(text, m => HasMeters(int.Parse(m.Groups[1].Value).ToString("0000")) ? "" : "VIS");

        int next = 0;
        foreach (string code in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = source.IndexOf(code, next);
            if (at < 0) return $"\"{code}\" is not in the METAR";
            next = at + 1;
        }
        return null;
    }

    static string? CheckSpeech(string speech, string text, string metar)
    {
        if (speech.Any(char.IsDigit)) return "a number that is not in words";
        if (LostVariation().IsMatch(text)) return "a variable direction without a wind";
        string withoutLetter = InformationLetter().Replace(speech.ToLowerInvariant(), "");
        string? odd = withoutLetter.Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(w => !Vocabulary.Contains(w));
        if (odd != null) return $"the word \"{odd}\"";

        var heard = Spoken.Read(speech);
        var wind = WindGroup().Match(metar);
        if (wind.Success != (heard.Wind != null)) return "wind lost or added";
        if (wind.Success && heard.Wind != ExpectedWind(wind)) return $"wind read as {heard.Wind}";

        (int, int)? temperature = TemperatureGroup().Match(metar) is { Success: true } t
            ? (Signed(t.Groups[1].Value), Signed(t.Groups[2].Value))
            : null;
        if (heard.Temperature != temperature) return "temperature read wrongly";

        string? pressure = PressureGroup().Match(metar) is { Success: true } p ? p.Groups[1].Value : null;
        return heard.Pressure != pressure ? "pressure read wrongly" : null;
    }

    static string ExpectedWind(Match wind)
    {
        int speed = int.Parse(wind.Groups[2].Value), gust = wind.Groups[3].Success ? int.Parse(wind.Groups[3].Value) : 0;
        if (speed == 0) return "calm";
        string direction = wind.Groups[1].Value == "VRB" ? "variable" : wind.Groups[1].Value;
        return $"{direction} {speed} {gust} {wind.Groups[4].Value}";
    }

    /// <summary>For a real ATIS: the temperature that will be read must be possible and fit the METAR, when there is one.</summary>
    public static string? CheckReal(string speech, Metar? metar)
    {
        if (Spoken.Read(speech).Temperature is not { } heard) return null;
        if (heard.Dew > heard.Air + 1 || heard.Air is < -80 or > 58)
            return $"temperature {heard.Air} and dew point {heard.Dew} are impossible";
        if (metar == null || TemperatureGroup().Match(AtisGenerator.CurrentWeather(metar.Text)) is not { Success: true } m) return null;
        int expected = Signed(m.Groups[1].Value);
        return Math.Abs(heard.Air - expected) > 5 ? $"temperature {heard.Air}, the METAR has {expected}" : null;
    }

    [GeneratedRegex(@"(?<!KT |MPS )\b\d{3}V\d{3}\b")]
    private static partial Regex LostVariation();
    [GeneratedRegex(@"(?<=\binformation )(?:alpha|bravo|charlie|delta|echo|foxtrot|golf|hotel|india|juliett|kilo|lima|mike|november" +
        "|oscar|papa|quebec|romeo|sierra|tango|uniform|victor|whiskey|x-ray|yankee|zulu)\\b")]
    private static partial Regex InformationLetter();

    /// <summary>Everything a generated ATIS may say.</summary>
    static readonly HashSet<string> Vocabulary = [.. """
        zero one two three four five six seven eight niner thousand hundred minus half quarter quarters eighths sixteenths
        zulu information advise acknowledge on initial first contact you have
        runway in use landing and approach i l s are nav r n p g v o d b localizer visual left right center true
        wind calm variable at degrees knots gusts gusting between meters per second
        visibility kilometers or more less than range feet cav okay
        sky clear no significant clouds detected change few scattered broken overcast ceiling indefinite vertical
        cumulonimbus towering cumulus temperature dew point q h altimeter
        light heavy drizzle rain snow grains ice crystals pellets hail small unknown precipitation mist fog smoke
        volcanic ash dust sand haze whirls squalls funnel cloud sandstorm duststorm showers thunderstorm freezing
        shallow partial patches low drifting blowing the vicinity
        lightning occasional frequent continuous distant overhead all quadrants through
        north northeast east southeast south southwest west northwest
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    static int Signed(string s) => s[0] == 'M' ? -int.Parse(s[1..]) : int.Parse(s);

    /// <summary>The numbers as a pilot would write them down.</summary>
    partial record Spoken(string? Wind, (int Air, int Dew)? Temperature, string? Pressure)
    {
        static readonly string[] Names = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "niner"];

        public static Spoken Read(string speech)
        {
            speech = speech.ToLowerInvariant();
            (int, int)? temperature = TemperatureWords().Match(speech) is { Success: true } t
                ? (Number(t.Groups[1].Value), Number(t.Groups[2].Value))
                : null;
            string? pressure = PressureWords().Match(speech) is { Success: true } p ? Digits(p.Groups[1].Value) : null;
            return new(ReadWind(speech), temperature, pressure);
        }

        static string? ReadWind(string speech)
        {
            var m = WindWords().Match(speech);
            if (!m.Success) return null;
            if (m.Groups["calm"].Success) return "calm";
            string direction = m.Groups["dir"].Value == "variable" ? "variable" : Digits(m.Groups["dir"].Value);
            int gust = m.Groups["gust"].Success ? Number(m.Groups["gust"].Value) : 0;
            return $"{direction} {Number(m.Groups["speed"].Value)} {gust} {(m.Groups["mps"].Success ? "MPS" : "KT")}";
        }

        static string Digits(string words) =>
            string.Concat(words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Array.IndexOf(Names, w)));

        static int Number(string words) => words.StartsWith("minus ") ? -int.Parse(Digits(words[6..])) : int.Parse(Digits(words));

        const string Digit = "(?:zero|one|two|three|four|five|six|seven|eight|niner)", N = $"{Digit}(?: {Digit})*";
        [GeneratedRegex($@"\bwind (?:(?<calm>calm)|(?<dir>variable|{N})(?: at | degrees, |, )(?<speed>{N})" +
            $"(?: gust(?:s|ing) (?<gust>{N}))?(?<mps> meters per second)?)")]
        private static partial Regex WindWords();
        [GeneratedRegex($@"\btemperature ((?:minus )?{N}), dew point ((?:minus )?{N})")]
        private static partial Regex TemperatureWords();
        [GeneratedRegex($@"\b(?:q n h|altimeter) ({N})")]
        private static partial Regex PressureWords();
    }

    const string Start = @"^\S+ ATIS INFO (?<letter>[A-Z]) (?<time>\d{4})Z\. ";
    const string Runways = @"\d{1,2}[LRCT]?(?: AND \d{1,2}[LRCT]?)*";
    const string Storms = @"(?:(?<storm>(?:(?:OCNL|FRQ|CONS) )?(?:LTG|CB|TCU) [A-Z -]+)(?:\. |\.$))*";
    [GeneratedRegex(Start + @"(?<weather>[^.]*)(?:\. |\.$)" + Storms +
        "(?:(?:[A-Z]+ RWY (?<approach>" + Runways + @") APCH IN USE\. LDG RWY|RWY IN USE) (?<rwy>" + Runways + @")(?:\. |\.$))?" +
        @"(?:ADVS ON INITIAL CTC YOU HAVE INFO \k<letter>\.)?$")]
    private static partial Regex AmericanLayout();
    [GeneratedRegex(Start + @"(?:(?:[A-Z]+ APCH\. )?RWY IN USE (?<rwy>" + Runways + @")\. )?(?<weather>[^.]*)\." +
        @"(?: ACK INFO \k<letter> ON FIRST CTC\.)?$")]
    private static partial Regex IcaoLayout();
    [GeneratedRegex(@"LTG(?:IC|CC|CG|CA)+")]
    private static partial Regex LightningType();
    [GeneratedRegex(@"(?<!\S)\d{3}(?=(?!00+(?:KT|MPS))\d{2,3}(?:G\d{2,3})?(?:KT|MPS)(?!\S)|V\d{3}(?!\S))|(?<=(?<!\S)\d{3}V)\d{3}(?!\S)")]
    private static partial Regex TrueDirection();
    [GeneratedRegex(@"RVR RWY (\d\d[LRC]?) (?:MORE THAN |LESS THAN )?(\d+)(?:M|FT)")]
    private static partial Regex RvrText();
    [GeneratedRegex(@"VIS (\d+)M\b")]
    private static partial Regex MeterText();
    [GeneratedRegex(@"VIS (\d+)KM\b")]
    private static partial Regex KilometerText();
    [GeneratedRegex(@"(?<!\S)(\d{3}|VRB)(\d{2,3})(?:G(\d{2,3}))?(KT|MPS)(?![^\s.,])")]
    private static partial Regex WindGroup();
    [GeneratedRegex(@"(?<!\S)(?<!\b(?:RWYS?|RYS?|RUNWAYS?) )(M?\d{2})/(M?\d{2})(?![^\s.,])")]
    private static partial Regex TemperatureGroup();
    [GeneratedRegex(@"(?<!\S)[AQ](\d{4})(?![^\s=])")]
    private static partial Regex PressureGroup();
}
