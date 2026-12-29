using System.Text.RegularExpressions;

namespace AtisApp.Core;

/// <summary>Turns abbreviated ATIS text into the words a controller would say.</summary>
public static class AtisSpeech
{
    static readonly string[] Digits = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "niner"];
    static readonly string[] Letters =
    [
        "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliett", "Kilo", "Lima", "Mike",
        "November", "Oscar", "Papa", "Quebec", "Romeo", "Sierra", "Tango", "Uniform", "Victor", "Whiskey", "X-ray", "Yankee", "Zulu"
    ];

    // "i l s" is read letter by letter
    static readonly Dictionary<string, string> Words = new()
    {
        ["ACFT"] = "aircraft", ["ACK"] = "acknowledge", ["AD"] = "aerodrome", ["ADVS"] = "advise",
        ["ADZ"] = "advise", ["AGL"] = "a g l", ["ALQDS"] = "all quadrants", ["ALT"] = "altitude",
        ["APCH"] = "approach", ["APCHS"] = "approaches", ["APP"] = "approach", ["APPR"] = "approach",
        ["ARPT"] = "airport", ["ARR"] = "arrival", ["ARRL"] = "arrival", ["ARVNG"] = "arriving", ["ATC"] = "a t c",
        ["ATIS"] = "information", ["ATTN"] = "attention", ["AVBL"] = "available", ["AVL"] = "available",
        ["AVLB"] = "available", ["BKN"] = "broken", ["BTN"] = "between", ["BTWN"] = "between",
        ["CB"] = "cumulonimbus", ["CD"] = "clearance delivery", ["CL"] = "centerline", ["CLD"] = "clouds",
        ["CLNC"] = "clearance", ["CLR"] = "clearance", ["CLSD"] = "closed", ["CNTRLN"] = "centerline",
        ["CNVGG"] = "converging", ["COND"] = "condition", ["CONS"] = "continuous", ["CRS"] = "course",
        ["CTC"] = "contact", ["CTL"] = "control", ["CTN"] = "caution", ["DEG"] = "degrees", ["DEL"] = "delivery",
        ["DEP"] = "departure", ["DEPART"] = "depart", ["DEPG"] = "departing", ["DEPS"] = "departures",
        ["DEPTG"] = "departing", ["DME"] = "d m e", ["DP"] = "departure procedure", ["DPNDNT"] = "dependent",
        ["DRCTN"] = "direction", ["DSNT"] = "distant", ["ELEV"] = "elevation", ["EQUIP"] = "equipment",
        ["EXP"] = "expect", ["EXPC"] = "expect", ["EXPECT"] = "expect", ["FEW"] = "few clouds", ["FLT"] = "flight",
        ["FM"] = "from", ["FNA"] = "final", ["FREQ"] = "frequency", ["FRQ"] = "frequent",
        ["FSS"] = "flight service", ["FST"] = "first", ["FT"] = "feet", ["GC"] = "ground control",
        ["GLS"] = "g l s", ["GND"] = "ground", ["GPS"] = "g p s", ["GS"] = "glide slope", ["HAZD"] = "hazardous",
        ["HAZUS"] = "hazardous", ["HDG"] = "heading", ["HDSRT"] = "hold short", ["HLDG"] = "holding",
        ["HLDSHRT"] = "hold short", ["IFR"] = "i f r", ["ILS"] = "i l s", ["IM"] = "inner marker",
        ["INFO"] = "information", ["INFORM"] = "inform", ["INST"] = "instrument", ["INSTR"] = "instrument",
        ["INSTRCNS"] = "instructions", ["INSTRNS"] = "instructions", ["INTCP"] = "intercept", ["KM"] = "kilometers",
        ["KT"] = "knots", ["LAHSO"] = "la so", ["LDG"] = "landing", ["LGT"] = "light", ["LGTS"] = "lights",
        ["LND"] = "landing", ["LNDG"] = "landing", ["LOC"] = "localizer", ["LTG"] = "lightning",
        ["MAINT"] = "maintenance", ["MAX"] = "maximum", ["MNM"] = "minimum", ["MSL"] = "m s l", ["NDB"] = "n d b",
        ["NE"] = "northeast", ["NM"] = "miles", ["NMRS"] = "numerous", ["NOSIG"] = "no significant change",
        ["NOTAM"] = "notice to airmen", ["NOTAMS"] = "notices to airmen", ["NUM"] = "numerous",
        ["NW"] = "northwest", ["OBST"] = "obstacle", ["OCNL"] = "occasional", ["OHD"] = "overhead",
        ["OTS"] = "out of service", ["OVC"] = "overcast", ["PAPI"] = "pappy", ["PAPIS"] = "pappies",
        ["PARL"] = "parallel", ["PCT"] = "percent", ["PRCT"] = "percent", ["PRESD"] = "pressurized",
        ["PRI"] = "primary", ["PROG"] = "progress", ["RBCK"] = "readback", ["RCC"] = "runway condition code",
        ["RCPT"] = "receipt", ["REP"] = "report", ["RGT"] = "right", ["RLS"] = "release", ["RNAV"] = "are nav",
        ["RNP"] = "r n p", ["RPRTD"] = "reported", ["RPTD"] = "reported", ["RQRD"] = "required",
        ["RUZYNE"] = "roozinyeh", ["RWSL"] = "runway status lights", ["RWY"] = "runway",
        ["RWYCC"] = "runway condition code", ["RWYS"] = "runways", ["RY"] = "runway", ["RYS"] = "runways",
        ["SCT"] = "scattered", ["SE"] = "southeast", ["SERV"] = "service", ["SFC"] = "surface",
        ["SFL"] = "sequenced flashing lights", ["SHRT"] = "short", ["SIGWX"] = "significant weather",
        ["SIMUL"] = "simultaneous", ["SIMULAPP"] = "simultaneous approaches", ["SPD"] = "speed", ["SQK"] = "squawk",
        ["SRY"] = "secondary", ["STD"] = "standard", ["SVC"] = "service", ["SW"] = "southwest",
        ["TCU"] = "towering cumulus", ["TFC"] = "traffic", ["THSD"] = "thousand", ["TL"] = "transition level",
        ["TPNDR"] = "transponder", ["TRL"] = "transition level", ["TRM"] = "terminal", ["TRSN"] = "transition",
        ["TURB"] = "turbulence", ["TWR"] = "tower", ["TWY"] = "taxiway", ["TWYS"] = "taxiways",
        ["UNAVBL"] = "unavailable", ["UTC"] = "u t c", ["VA"] = "visual approach", ["VC"] = "vicinity",
        ["VCTR"] = "vector", ["VCTRS"] = "vectors", ["VCY"] = "vicinity", ["VFR"] = "v f r", ["VIS"] = "visual",
        ["VISL"] = "visual", ["VOR"] = "v o r", ["VRB"] = "variable", ["WIP"] = "work in progress",
        ["WND"] = "wind", ["WS"] = "wind shear", ["WX"] = "weather", ["XPECT"] = "expect",
    };

    static readonly Dictionary<string, string> Compass = new()
    {
        ["E"] = "east", ["N"] = "north", ["NE"] = "northeast", ["NW"] = "northwest", ["S"] = "south",
        ["SE"] = "southeast", ["SW"] = "southwest", ["W"] = "west",
    };

    static readonly Dictionary<string, string> Phenomena = new()
    {
        ["BR"] = "mist", ["DS"] = "duststorm", ["DU"] = "dust", ["DZ"] = "drizzle", ["FC"] = "funnel cloud",
        ["FG"] = "fog", ["FU"] = "smoke", ["GR"] = "hail", ["GS"] = "small hail", ["HZ"] = "haze",
        ["IC"] = "ice crystals", ["PL"] = "ice pellets", ["PO"] = "dust whirls", ["RA"] = "rain", ["SA"] = "sand",
        ["SG"] = "snow grains", ["SN"] = "snow", ["SQ"] = "squalls", ["SS"] = "sandstorm",
        ["UP"] = "unknown precipitation", ["VA"] = "volcanic ash",
    };

    // Only codes that mean nothing else in free text, so no GS or VA
    static readonly Dictionary<string, string> Weather = new()
    {
        ["BCFG"] = "fog patches", ["BR"] = "mist", ["DZ"] = "drizzle", ["FG"] = "fog", ["FU"] = "smoke",
        ["FZFG"] = "freezing fog", ["FZRA"] = "freezing rain", ["GR"] = "hail", ["HZ"] = "haze",
        ["MIFG"] = "shallow fog", ["PL"] = "ice pellets", ["RA"] = "rain", ["RASN"] = "rain and snow",
        ["SHRA"] = "rain showers", ["SHSN"] = "snow showers", ["SN"] = "snow", ["TS"] = "thunderstorm",
        ["TSRA"] = "thunderstorm, rain", ["VCSH"] = "showers in the vicinity",
    };

    // The default of 15 is too few for the patterns below
    static AtisSpeech() => Regex.CacheSize = Math.Max(Regex.CacheSize, 200);

    /// <param name="airport">Spoken airport name, e.g. "Kennedy airport".</param>
    public static string ToSpeech(string atis, string airport)
    {
        string t = " " + Regex.Replace(atis.ToUpperInvariant(), @"\s+", " ").Trim() + " ";

        t = Regex.Replace(t, @"^ [A-Z0-9-]{3,7} (?=(ATIS|ARR|DEP)\b)", $" {airport.ToLowerInvariant()} ");
        t = t.Replace(" ATIS INFO ", " INFO ");
        t = Regex.Replace(t, @"(?<=\bA\d{4}) ?\([A-Z ]*\)", " ");       // A2992 (TWO NINER NINER TWO)
        t = Regex.Replace(t, @"\bRMK\b[^.]*\.?", ". ");
        t = Regex.Replace(t, @"[;,.\s]*,\s*,[,\s]*|\.{2,}", ". ");

        t = SayWeather(t);
        t = SayNumbers(t);
        t = SayRunways(t);
        t = SayRest(t);
        return Tidy(t);
    }

    /// <summary>Weather code in words, "-SHRASN" to "light rain and snow showers". Null when it is not one.</summary>
    public static string? WeatherWords(string code)
    {
        var m = Regex.Match(code, "^([-+]?)(VC)?(MI|BC|PR|DR|BL|SH|TS|FZ)?((?:[A-Z]{2}){0,3})$");
        string intensity = m.Groups[1].Value, kind = m.Groups[3].Value, codes = m.Groups[4].Value;
        if (!m.Success || kind.Length + codes.Length == 0) return null;

        var words = new List<string>();
        for (int i = 0; i < codes.Length; i += 2)
        {
            if (!Phenomena.TryGetValue(codes.Substring(i, 2), out string? word)) return null;
            words.Add(word);
        }
        string what = string.Join(" and ", words);
        string weather = kind switch
        {
            "SH" => what.Length > 0 ? what + " showers" : "showers",
            "TS" => what.Length > 0 ? "thunderstorm, " + what : "thunderstorm",
            "FZ" => "freezing " + what,
            "MI" => "shallow " + what,
            "PR" => "partial " + what,
            "BC" => what + " patches",
            "DR" => "low drifting " + what,
            "BL" => "blowing " + what,
            _ => what
        };
        string prefix = intensity switch { "-" => "light ", "+" => "heavy ", _ => "" };
        return prefix + weather + (m.Groups[2].Success ? " in the vicinity" : "");
    }

    static string SayWeather(string t)
    {
        t = Regex.Replace(t, @"\b(FEW|SCT|BKN|OVC) (\d{3,5})(?: ?(M|FT))?\b", SpacedCloud);
        t = Regex.Replace(t, @"\b(\d{4})Z", m => Say(m.Groups[1].Value) + " zulu. ");

        // Outside North America winds are read "two four zero degrees, one zero knots" and no ceiling is given
        bool icao = Regex.IsMatch(t, @"\bQ\d{4}\b|\bQNH\b|\bCAVOK\b|\bVIS \d+K?M\b|\d MPS\b|\dMPS\b");
        t = Regex.Replace(t, @"\b((?:(?:OCNL|FRQ|CONS) )?(?:LTG|CB|TCU)) (DSNT|OHD|VC)((?: AND| ALQDS|[ -](?:N|NE|E|SE|S|SW|W|NW)\b)*)", Storm);
        t = Regex.Replace(t, @"\b(\d{3}|VRB)(\d{2,3})(?:G(\d{2,3}))?(?:KT|(MPS))\b(?: (\d{3})V(\d{3})\b)?", m => Wind(m, icao));

        t = Regex.Replace(t, @"\bCAVOK\b", "cav okay, ");
        t = Regex.Replace(t, @"\bVIS 10KM\b", "visibility one zero kilometers or more, ");
        t = Regex.Replace(t, @"\bVIS (\d{1,2})KM\b", m => $"visibility {Say(m.Groups[1].Value)} kilometers, ");
        t = Regex.Replace(t, @"\bVIS (\d{1,4})M\b", m => $"visibility {Amount(m.Groups[1].Value)} meters, ");
        t = Regex.Replace(t, @"\bRVR RWY (\d{2})([LRC]?) (MORE THAN |LESS THAN )?(\d+)(M|FT)\b", RunwayVisualRange);
        t = Regex.Replace(t, @"(?<!\S)9999(?=[ .])(?! ?(?:FT|FEET))", "visibility one zero kilometers or more, ");
        t = Regex.Replace(t, @"(?<!\S)M?(?:(\d{1,2}) )?(\d{1,2})(?:/(\d{1,2}))?SM\b", Visibility);
        t = Clouds(t, icao);

        // Next to the visibility even IC or UP can only be weather. Each round reads one more code.
        for (string last = ""; last != t;)
        {
            last = t;
            t = Regex.Replace(t, @"(?<=(?:wind|visibility|visual range)[^.]*(?:, |[-+][A-Z]{2,8} )) *([A-Z]{2,9})(?![^\s.])",
                m => WeatherWords(m.Groups[1].Value) is { } words ? words + ", " : m.Value);
        }
        t = Regex.Replace(t, @"(?<!\S)([-+]?)([A-Z]{2,10})(?![^\s.])", m =>
        {
            bool certain = m.Groups[1].Length > 0 || m.Groups[2].Length >= 4;
            string? words = certain ? WeatherWords(m.Value) : Weather.GetValueOrDefault(m.Groups[2].Value);
            return words == null ? m.Value : words + ", ";
        });

        t = Regex.Replace(t, @"\bNSC\b", "no significant clouds, ");
        t = Regex.Replace(t, @"\bNCD\b", "no clouds detected, ");
        t = Regex.Replace(t, @"(?<=[,.] )\s*(?:(?:CLR|SKC)\b *)+", " sky clear, ");
        t = Regex.Replace(t, @"(?<!\S)(?<!\b(?:RWYS?|RYS?|RUNWAYS?) )(M?\d{2})/(M?\d{2})(?![\dLRC])",
            m => $"temperature {Temperature(m.Groups[1].Value)}, dew point {Temperature(m.Groups[2].Value)}, ");
        t = Regex.Replace(t, @"\bA(\d{4})\b", m => $"altimeter {Say(m.Groups[1].Value)}. ");
        return Regex.Replace(t, @"\bQ(\d{4})\b", m => $"q n h {Say(m.Groups[1].Value)}. ");
    }

    static string SayNumbers(string t)
    {
        t = Regex.Replace(t, @"\bBTN (\d{3}) AND (\d{3}) DEG\b", m => $"BTN {Say(m.Groups[1].Value)} AND {Say(m.Groups[2].Value)} DEG");
        t = Regex.Replace(t, @"\b(MAX|MNM) (\d{1,2})\b", SayLast);
        t = Regex.Replace(t, @"\b(\d{3}) DEG (\d{1,2}) KT\b", m => $"{Say(m.Groups[1].Value)} DEG {Say(m.Groups[2].Value)} KT");
        t = Regex.Replace(t, @"\b(TRL|TL|TRANSITION LEVEL|TIME|AT|FL) ?(?:FL)?(\d{2,4})\b", SayLast);
        return Regex.Replace(t, @"\b(\d)(?:[,/ ]+(\d)){2}\b", m => Say(Regex.Replace(m.Value, @"\D", "")));   // runway condition 5,5,5
    }

    static string SayRunways(string t)
    {
        t = Regex.Replace(t, @"\b(RWYS?|RYS?|RUNWAYS?) (\d{2})/(\d{2})(?=[LRC]?\b)", "$1 $2 AND RWY $3");
        t = Regex.Replace(t, @"(\d)%", "$1 percent");
        t = Regex.Replace(t, @"\b(RWYS?|RYS?|RUNWAYS?)(\d)", "$1 $2");
        t = Regex.Replace(t, @"\b(0?[1-9]|[12]\d|3[0-6])([LRCT])\b", m => Say(m.Groups[1].Value) + Side(m.Groups[2].Value));
        t = Regex.Replace(t, @"\b(RWYS?|RYS?|RUNWAYS?|IN USE|ILS|DEP|AND) (\d{1,2})\b(?! ?(?:FT|FEET|MILE|NM))", SayLast);
        t = Regex.Replace(t, @"(?<=(?:RWYS?|RUNWAYS?|IN USE) [a-z ]+) (\d{2})\b(?=[ .,])", m => " AND " + Say(m.Groups[1].Value));   // RWY 25L 18
        return Regex.Replace(t, @"\b(TWYS?|TAXIWAYS?) ([A-Z]{1,2})(\d{0,2})\b(?<! ON| OF| TO| IS| AT)", Taxiway);
    }

    static string SayRest(string t)
    {
        t = Regex.Replace(t, @"\b(1[1-3]\d)\.(\d{1,3})\b", m => $"{Say(m.Groups[1].Value)} point {Say(m.Groups[2].Value)}");
        t = Regex.Replace(t, @"\b(\d+)(FT|NM)\b", "$1 $2");
        t = Regex.Replace(t, @"\bR-?NAV(?:[ /]\(?GPS\)?)?(?=\W)", "RNAV").Replace("/", " ");
        t = Regex.Replace(t, @"(\d)'(?!\w)", "$1 feet");
        t = Regex.Replace(t, @"\b(\d{3,4})M\b", "$1 meters");
        t = Regex.Replace(t, @"(?<=[A-Z])(?=\d)|(?<=\d)(?=[A-Z])", " ");
        t = Regex.Replace(t, @"\b[A-Z]+\b", m => Word(m.Value));
        t = Regex.Replace(t, @"(?<=\d),(?=\d{3}\b)", "");
        t = Regex.Replace(t, @"(?<=\d)\.(?=\d)", " point ");
        return Regex.Replace(t, @"\d+", m => $" {Number(m.Value)} ");
    }

    static string Tidy(string t)
    {
        t = Regex.Replace(t, @"\s+([.,])", "$1");
        t = Regex.Replace(t, @"[.,\s]*\.[.,\s]*", ". ");
        t = Regex.Replace(t, @",[,\s]*", ", ");
        t = Regex.Replace(t, @"\s+", " ").Trim(' ', ',');
        return Regex.Replace(t, @"(^|\. )([a-z])", m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant());
    }

    static string Word(string word)
    {
        if (Words.TryGetValue(word, out string? spoken)) return spoken;
        if (word.Length == 1) return Phonetic(word);
        bool pronounceable = Regex.IsMatch(word, "[AEIOUY]");
        word = word.ToLowerInvariant();
        return pronounceable ? word : string.Join(' ', word.ToCharArray());
    }

    static string SayLast(Match m) => m.Groups[1].Value + " " + Say(m.Groups[2].Value);

    static string Say(string digits) => string.Join(' ', digits.Select(c => Digits[c - '0']));

    static string Phonetic(string letters) => string.Join(' ', letters.Select(c => Letters[c - 'A']));

    /// <summary>250 is "two five zero", 1500 is "one thousand five hundred".</summary>
    static string Amount(string number)
    {
        int n = int.Parse(number);
        if (n < 1000 || n % 100 != 0) return Say(n.ToString());
        return Say((n / 1000).ToString()) + " thousand" + (n % 1000 > 0 ? $" {Digits[n % 1000 / 100]} hundred" : "");
    }

    /// <summary>100 is "one hundred", 3500 "three thousand five hundred", anything else digit by digit.</summary>
    static string Number(string digits)
    {
        if (digits[0] == '0' || digits.Length is < 3 or > 5 || !digits.EndsWith("00")) return Say(digits);
        return digits.Length == 3 ? Say(digits[..1]) + " hundred" : Amount(digits);
    }

    static string Side(string side) => side switch { "L" => " left", "R" => " right", "T" => " true", _ => " center" };

    static string Temperature(string s)
    {
        string degrees = s.TrimStart('M').TrimStart('0');
        return (s[0] == 'M' ? "minus " : "") + Say(degrees.Length == 0 ? "0" : degrees);
    }

    static string Taxiway(Match m)
    {
        string name = $"{m.Groups[1].Value} {Phonetic(m.Groups[2].Value)}";
        return m.Groups[3].Length > 0 ? $"{name} {Say(m.Groups[3].Value)}" : name;
    }

    static string RunwayVisualRange(Match m)
    {
        string side = m.Groups[2].Length > 0 ? Side(m.Groups[2].Value) : "";
        string unit = m.Groups[5].Value == "M" ? "meters" : "feet";
        return $"runway visual range, runway {Say(m.Groups[1].Value)}{side}, " +
            $"{m.Groups[3].Value.ToLowerInvariant()}{Amount(m.Groups[4].Value)} {unit}, ";
    }

    static string Storm(Match m)
    {
        string where = m.Groups[3].Value.Replace("-", " through ");
        return $"{m.Groups[1].Value} {m.Groups[2].Value}" + Regex.Replace(where, @"\b[NESW]{1,2}\b", d => Compass[d.Value]);
    }

    static string Wind(Match m, bool icao)
    {
        string direction = m.Groups[1].Value;
        if (int.Parse(m.Groups[2].Value) == 0) return "wind calm, ";
        string speed = Say(m.Groups[2].Value.TrimStart('0'));
        string? gust = m.Groups[3].Success ? Say(m.Groups[3].Value.TrimStart('0')) : null;
        string metric = m.Groups[4].Success ? " meters per second" : "";
        string varying = m.Groups[5].Success ? $", variable between {Say(m.Groups[5].Value)} and {Say(m.Groups[6].Value)}" : "";
        if (!icao)
            return $"wind {(direction == "VRB" ? "variable" : Say(direction))} at {speed}{(gust == null ? "" : " gusts " + gust)}{metric}{varying}, ";

        string from = direction == "VRB" ? "variable" : Say(direction) + " degrees";
        string unit = metric.Length > 0 ? metric : " knots";
        if (varying.Length > 0) varying += " degrees";
        return $"wind {from}, {speed}{(gust == null ? "" : " gusting " + gust)}{unit}{varying}, ";
    }

    static string Visibility(Match m)
    {
        string miles = m.Groups[1].Value, number = m.Groups[2].Value, fraction = m.Groups[3].Value;
        string spoken = Say(number);
        if (fraction.Length > 0)
        {
            spoken += fraction switch
            {
                "2" => " half",
                "4" => number == "1" ? " quarter" : " quarters",
                "8" => " eighths",
                "16" => " sixteenths",
                _ => $" {Say(fraction)}ths"
            };
            if (miles.Length > 0) spoken = $"{Say(miles)} and {spoken}";
        }
        else if (miles.Length > 0) return m.Value;
        return (m.Value[0] == 'M' ? "visibility less than " : "visibility ") + spoken + ", ";
    }

    // "BKN 1200 FT", as some real ATIS write it
    static string SpacedCloud(Match m)
    {
        string unit = m.Groups[3].Value switch { "M" => " meters", "FT" => " feet", _ => "" };
        return $"{Words[m.Groups[1].Value]} {Amount(m.Groups[2].Value)}{unit}, ";
    }

    static string Clouds(string t, bool icao)
    {
        bool ceilingSaid = false;
        return Regex.Replace(t, @"\b(FEW|SCT|BKN|OVC|VV)(\d{3})(CB|TCU)?\b", m =>
        {
            string cover = m.Groups[1].Value, height = CloudHeight(int.Parse(m.Groups[2].Value));
            string type = m.Groups[3].Value switch { "CB" => " cumulonimbus", "TCU" => " towering cumulus", _ => "" };
            if (icao)
            {
                string start = cover switch { "VV" => "vertical visibility", "FEW" => "few at", _ => Words[cover] + " at" };
                return $"{start} {height} feet{type}, ";
            }
            if (cover == "FEW") return $"few clouds at {height}{type}, ";
            if (cover == "SCT") return $"{height} scattered{type}, ";

            string layer = cover switch
            {
                "VV" => $"indefinite, {height}",
                "BKN" => $"{height} broken",
                _ => $"{height} overcast"
            };
            string ceiling = ceilingSaid ? "" : "ceiling ";
            ceilingSaid = true;
            return $"{ceiling}{layer}{type}, ";
        });
    }

    static string CloudHeight(int hundredsOfFeet)
    {
        int thousands = hundredsOfFeet / 10, hundreds = hundredsOfFeet % 10;
        if (hundredsOfFeet == 0) return "zero";
        if (thousands == 0) return Digits[hundreds] + " hundred";
        return Say(thousands.ToString()) + " thousand" + (hundreds > 0 ? $" {Digits[hundreds]} hundred" : "");
    }
}
