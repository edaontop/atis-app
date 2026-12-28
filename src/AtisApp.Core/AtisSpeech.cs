using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace AtisApp.Core;

/// <summary>Turns abbreviated ATIS text into the words a controller would say.</summary>
public static class AtisSpeech
{
    // More patterns than .NET remembers by default, and preparing them again each time is slow
    static AtisSpeech() { Regex.CacheSize = Math.Max(Regex.CacheSize, 200); }

    static readonly string[] Digits = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "niner" };
    static readonly string[] Letters = ("Alpha Bravo Charlie Delta Echo Foxtrot Golf Hotel India Juliett Kilo Lima Mike " +
        "November Oscar Papa Quebec Romeo Sierra Tango Uniform Victor Whiskey X-ray Yankee Zulu").Split(' ');

    // Lower-case single letters are spoken as letters ("i l s"); upper-case ones become Alpha, Bravo...
    static readonly Dictionary<string, string> Words = new Dictionary<string, string>
    {
        {"INFO","information"},{"ATIS","information"},{"ARR","arrival"},{"DEP","departure"},{"DEPS","departures"},
        {"DEPG","departing"},{"DEPTG","departing"},{"DEPART","depart"},{"LND","landing"},{"LNDG","landing"},{"LDG","landing"},
        {"RY","runway"},{"RYS","runways"},{"RWY","runway"},{"RWYS","runways"},{"TWY","taxiway"},{"TWYS","taxiways"},
        {"APCH","approach"},{"APCHS","approaches"},{"APP","approach"},{"APPR","approach"},{"INST","instrument"},{"INSTR","instrument"},
        {"ILS","i l s"},{"RNAV","are nav"},{"RNP","r n p"},{"GPS","g p s"},{"VOR","v o r"},{"DME","d m e"},{"LOC","localizer"},
        {"GS","glide slope"},{"IM","inner marker"},{"PAPI","pappy"},{"PAPIS","pappies"},{"LAHSO","la so"},{"VA","visual approach"},
        {"VIS","visual"},{"SIMUL","simultaneous"},{"PARL","parallel"},{"PROG","progress"},{"EXP","expect"},{"EXPC","expect"},
        {"EXPECT","expect"},{"XPECT","expect"},{"VCTR","vector"},{"VCTRS","vectors"},{"INTCP","intercept"},{"FNA","final"},{"CRS","course"},
        {"OTS","out of service"},{"CLSD","closed"},{"UNAVBL","unavailable"},{"AVBL","available"},{"AVLB","available"},{"AVL","available"},
        {"NUM","numerous"},{"ARPT","airport"},{"AD","aerodrome"},{"VC","vicinity"},{"VCY","vicinity"},{"ADVS","advise"},{"ADZ","advise"},
        {"NOTAMS","notices to airmen"},{"NOTAM","notice to airmen"},{"HAZD","hazardous"},{"HAZUS","hazardous"},{"WX","weather"},
        {"FM","from"},{"FSS","flight service"},{"FLT","flight"},{"SVC","service"},{"SERV","service"},{"FREQ","frequency"},{"CTC","contact"},
        {"GC","ground control"},{"GND","ground"},{"TWR","tower"},{"CLNC","clearance"},{"DEL","delivery"},{"BTN","between"},{"BTWN","between"},
        {"HDG","heading"},{"DRCTN","direction"},{"CTN","caution"},{"EQUIP","equipment"},{"ACFT","aircraft"},{"ATTN","attention"},
        {"INSTRCNS","instructions"},{"INSTRNS","instructions"},{"ALT","altitude"},{"FT","feet"},{"MSL","m s l"},{"AGL","a g l"},
        {"NM","miles"},{"ATC","a t c"},{"TRL","transition level"},{"TL","transition level"},{"NOSIG","no significant change"},
        {"THSD","thousand"},{"LGT","light"},{"LGTS","lights"},{"CL","centerline"},{"CNTRLN","centerline"},{"RPRTD","reported"},{"RPTD","reported"},
        {"TPNDR","transponder"},{"SHRT","short"},{"HLDSHRT","hold short"},{"HDSRT","hold short"},{"RQRD","required"},{"RLS","release"},
        {"TRSN","transition"},{"TRM","terminal"},{"STD","standard"},{"SQK","squawk"},{"SPD","speed"},{"RGT","right"},{"RBCK","readback"},
        {"PCT","percent"},{"ACK","acknowledge"},{"RCPT","receipt"},{"COND","condition"},{"RWYCC","runway condition code"},{"WS","wind shear"},{"TURB","turbulence"},
        {"SIGWX","significant weather"},{"WND","wind"},{"MNM","minimum"},{"MAX","maximum"},{"CLD","clouds"},{"DEG","degrees"},{"KT","knots"},{"VRB","variable"},
        {"GLS","g l s"},{"NDB","n d b"},{"REP","report"},{"INFORM","inform"},{"RUZYNE","roozinyeh"},{"LTG","lightning"},{"KM","kilometers"},{"PRCT","percent"},{"TFC","traffic"},{"CD","clearance delivery"},{"DP","departure procedure"},{"SFL","sequenced flashing lights"},{"RCC","runway condition code"},{"RWSL","runway status lights"},{"NW","northwest"},{"NE","northeast"},{"SW","southwest"},{"SE","southeast"},{"ARVNG","arriving"},{"ELEV","elevation"},{"OBST","obstacle"},{"PRESD","pressurized"},{"WIP","work in progress"},{"MAINT","maintenance"},{"OCNL","occasional"},{"FRQ","frequent"},{"CONS","continuous"},{"DSNT","distant"},{"OHD","overhead"},{"ALQDS","all quadrants"},{"CB","cumulonimbus"},{"TCU","towering cumulus"},{"FEW","few clouds"},{"SCT","scattered"},{"BKN","broken"},{"OVC","overcast"},
        {"VISL","visual"},{"ARRL","arrival"},{"PRI","primary"},{"SRY","secondary"},{"HLDG","holding"},{"FST","first"},{"VFR","v f r"},{"IFR","i f r"},{"UTC","u t c"},{"CLR","clearance"},{"SFC","surface"},{"NMRS","numerous"},{"DPNDNT","dependent"},{"CNVGG","converging"},{"CTL","control"},{"SIMULAPP","simultaneous approaches"}
    };

    static readonly Dictionary<string, string> Compass = new Dictionary<string, string>
    {
        {"N","north"},{"NE","northeast"},{"E","east"},{"SE","southeast"},{"S","south"},{"SW","southwest"},{"W","west"},{"NW","northwest"}
    };

    static readonly Dictionary<string, string> Phenomena = new Dictionary<string, string>
    {
        {"DZ","drizzle"},{"RA","rain"},{"SN","snow"},{"SG","snow grains"},{"IC","ice crystals"},{"PL","ice pellets"},{"GR","hail"},{"GS","small hail"},
        {"UP","unknown precipitation"},{"BR","mist"},{"FG","fog"},{"FU","smoke"},{"VA","volcanic ash"},{"DU","dust"},{"SA","sand"},{"HZ","haze"},
        {"PO","dust whirls"},{"SQ","squalls"},{"FC","funnel cloud"},{"SS","sandstorm"},{"DS","duststorm"}
    };

    /// <summary>Weather code in words, "-SHRASN" to "light rain and snow showers". Null when it is not one.</summary>
    public static string? WeatherWords(string code)
    {
        var m = Regex.Match(code, "^([-+]?)(VC)?(MI|BC|PR|DR|BL|SH|TS|FZ)?((?:[A-Z]{2}){0,3})$");
        string kind = m.Groups[3].Value;
        if (!m.Success || kind.Length + m.Groups[4].Length == 0) return null;
        var words = new List<string>();
        for (int i = 0; i < m.Groups[4].Length; i += 2)
        {
            string? w;
            if (!Phenomena.TryGetValue(m.Groups[4].Value.Substring(i, 2), out w)) return null;
            words.Add(w);
        }
        string what = string.Join(" and ", words);
        string s = kind switch
        {
            "SH" => what.Length > 0 ? what + " showers" : "showers",
            "TS" => what.Length > 0 ? "thunderstorm, " + what : "thunderstorm",
            "FZ" => "freezing " + what, "MI" => "shallow " + what, "PR" => "partial " + what, "BC" => what + " patches",
            "DR" => "low drifting " + what, "BL" => "blowing " + what, _ => what
        };
        return (m.Groups[1].Value == "-" ? "light " : m.Groups[1].Value == "+" ? "heavy " : "") + s + (m.Groups[2].Success ? " in the vicinity" : "");
    }

    // Codes that are safe to expand inside free text, where "GS" or "VA" mean something else
    static readonly Dictionary<string, string> Weather = new Dictionary<string, string>
    {
        {"BR","mist"},{"FG","fog"},{"HZ","haze"},{"RA","rain"},{"SN","snow"},{"DZ","drizzle"},{"TS","thunderstorm"},{"TSRA","thunderstorm, rain"},
        {"SHRA","rain showers"},{"SHSN","snow showers"},{"FZRA","freezing rain"},{"FZFG","freezing fog"},{"FU","smoke"},{"PL","ice pellets"},
        {"GR","hail"},{"RASN","rain and snow"},{"VCSH","showers in the vicinity"},{"BCFG","fog patches"},{"MIFG","shallow fog"}
    };

    /// <param name="airport">Spoken airport name, e.g. "Kennedy airport".</param>
    public static string ToSpeech(string atis, string airport)
    {
        string t = " " + Regex.Replace(atis.ToUpperInvariant(), @"\s+", " ").Trim() + " ";

        t = Regex.Replace(t, @"^ [A-Z0-9-]{3,7} (?=(ATIS|ARR|DEP)\b)", " " + airport.ToLowerInvariant() + " ");
        t = t.Replace(" ATIS INFO ", " INFO ");
        t = Regex.Replace(t, @"(?<=\bA\d{4}) ?\([A-Z ]*\)", " ");       // the altimeter is repeated in brackets
        t = Regex.Replace(t, @"\bRMK\b[^.]*\.?", ". ");                // remarks are not read out
        t = Regex.Replace(t, @"[;,.\s]*,\s*,[,\s]*|\.{2,}", ". ");     // punctuation left over from the feed

        t = Regex.Replace(t, @"\b(FEW|SCT|BKN|OVC) (\d{3,5})(?: ?(M|FT))?\b", m => Words[m.Groups[1].Value] + " " + Amount(m.Groups[2].Value) + (m.Groups[3].Value == "M" ? " meters" : m.Groups[3].Success ? " feet" : "") + ", ");
        t = Regex.Replace(t, @"\b(\d{4})Z", m => Say(m.Groups[1].Value) + " zulu. ");
        // Outside North America: "two four zero degrees, one zero knots" and cloud heights without the word ceiling
        bool icao = Regex.IsMatch(t, @"\bQ\d{4}\b|\bQNH\b|\bCAVOK\b|\bVIS \d+K?M\b|\d MPS\b|\dMPS\b");
        t = Regex.Replace(t, @"\b((?:(?:OCNL|FRQ|CONS) )?(?:LTG|CB|TCU)) (DSNT|OHD|VC)((?: AND| ALQDS|[ -](?:N|NE|E|SE|S|SW|W|NW)\b)*)", m =>
            m.Groups[1].Value + " " + m.Groups[2].Value + Regex.Replace(m.Groups[3].Value.Replace("-", " through "), @"\b[NESW]{1,2}\b", d => Compass[d.Value]));
        t = Regex.Replace(t, @"\b(\d{3}|VRB)(\d{2,3})(?:G(\d{2,3}))?(?:KT|(MPS))\b(?: (\d{3})V(\d{3})\b)?", m => Wind(m, icao));
        t = Regex.Replace(t, @"\bCAVOK\b", "cav okay, ");
        t = Regex.Replace(t, @"\bVIS 10KM\b", "visibility one zero kilometers or more, ");
        t = Regex.Replace(t, @"\bVIS (\d{1,2})KM\b", m => "visibility " + Say(m.Groups[1].Value) + " kilometers, ");
        t = Regex.Replace(t, @"\bVIS (\d{1,4})M\b", m => "visibility " + Amount(m.Groups[1].Value) + " meters, ");
        t = Regex.Replace(t, @"\bRVR RWY (\d{2})([LRC]?) (MORE THAN |LESS THAN )?(\d+)(M|FT)\b", m => "runway visual range, runway " + Say(m.Groups[1].Value) +
            (m.Groups[2].Length > 0 ? Side(m.Groups[2].Value) : "") + ", " + m.Groups[3].Value.ToLowerInvariant() + Amount(m.Groups[4].Value) + (m.Groups[5].Value == "M" ? " meters, " : " feet, "));
        t = Regex.Replace(t, @"(?<!\S)9999(?=[ .])(?! ?(?:FT|FEET))", "visibility one zero kilometers or more, ");
        t = Regex.Replace(t, @"(?<!\S)M?(?:(\d{1,2}) )?(\d{1,2})(?:/(\d{1,2}))?SM\b", Visibility);
        t = Clouds(t, icao);
        // Right after the visibility even short codes like "IC" or "UP" are weather
        for (string last = ""; last != t;)
        {
            last = t;
            t = Regex.Replace(t, @"(?<=(?:wind|visibility|visual range)[^.]*(?:, |[-+][A-Z]{2,8} )) *([A-Z]{2,9})(?![^\s.])", m => WeatherWords(m.Groups[1].Value) is { } w ? w + ", " : m.Value);
        }
        t = Regex.Replace(t, @"(?<!\S)([-+]?)([A-Z]{2,10})(?![^\s.])", m =>
        {
            string? w;
            if (m.Groups[1].Length > 0 || m.Groups[2].Length >= 4) w = WeatherWords(m.Value);
            else Weather.TryGetValue(m.Groups[2].Value, out w);
            return w == null ? m.Value : w + ", ";
        });
        t = Regex.Replace(t, @"\bNSC\b", "no significant clouds, ");
        t = Regex.Replace(t, @"\bNCD\b", "no clouds detected, ");
        t = Regex.Replace(t, @"(?<=[,.] )\s*(?:(?:CLR|SKC)\b *)+", " sky clear, ");
        t = Regex.Replace(t, @"(?<!\S)(?<!\b(?:RWYS?|RYS?|RUNWAYS?) )(M?\d{2})/(M?\d{2})(?![\dLRC])", m =>
            "temperature " + Temperature(m.Groups[1].Value) + ", dew point " + Temperature(m.Groups[2].Value) + ", ");
        t = Regex.Replace(t, @"\bA(\d{4})\b", m => "altimeter " + Say(m.Groups[1].Value) + ". ");
        t = Regex.Replace(t, @"\bQ(\d{4})\b", m => "q n h " + Say(m.Groups[1].Value) + ". ");

        t = Regex.Replace(t, @"\bBTN (\d{3}) AND (\d{3}) DEG\b", m => "BTN " + Say(m.Groups[1].Value) + " AND " + Say(m.Groups[2].Value) + " DEG");
        t = Regex.Replace(t, @"\b(MAX|MNM) (\d{1,2})\b", m => m.Groups[1].Value + " " + Say(m.Groups[2].Value));
        t = Regex.Replace(t, @"\b(\d{3}) DEG (\d{1,2}) KT\b", m => Say(m.Groups[1].Value) + " DEG " + Say(m.Groups[2].Value) + " KT");
        t = Regex.Replace(t, @"\b(TRL|TL|TRANSITION LEVEL|TIME|AT|FL) ?(?:FL)?(\d{2,4})\b", m => m.Groups[1].Value + " " + Say(m.Groups[2].Value));
        t = Regex.Replace(t, @"\b(\d)(?:[,/ ]+(\d)){2}\b", m => Say(Regex.Replace(m.Value, @"\D", "")));   // runway condition 5,5,5

        t = Regex.Replace(t, @"\b(RWYS?|RYS?|RUNWAYS?) (\d{2})/(\d{2})(?=[LRC]?\b)", "$1 $2 AND RWY $3");
        t = Regex.Replace(t, @"(\d)%", "$1 percent");

        // Runways: 13L, 4R/22L, "34R, 35L"
        t = Regex.Replace(t, @"\b(RWYS?|RYS?|RUNWAYS?)(\d)", "$1 $2");
        t = Regex.Replace(t, @"\b(0?[1-9]|[12]\d|3[0-6])([LRCT])\b", m => Say(m.Groups[1].Value) + Side(m.Groups[2].Value));
        t = Regex.Replace(t, @"\b(RWYS?|RYS?|RUNWAYS?|IN USE|ILS|DEP|AND) (\d{1,2})\b(?! ?(?:FT|FEET|MILE|NM))", m => m.Groups[1].Value + " " + Say(m.Groups[2].Value));
        t = Regex.Replace(t, @"(?<=(?:RWYS?|RUNWAYS?|IN USE) [a-z ]+) (\d{2})\b(?=[ .,])", m => " AND " + Say(m.Groups[1].Value));   // "RWY 25L 18"
        // Taxiways: R10, SC
        t = Regex.Replace(t, @"\b(TWYS?|TAXIWAYS?) ([A-Z]{1,2})(\d{0,2})\b(?<! ON| OF| TO| IS| AT)", m =>
            m.Groups[1].Value + " " + Phonetic(m.Groups[2].Value) + (m.Groups[3].Length > 0 ? " " + Say(m.Groups[3].Value) : ""));
        t = Regex.Replace(t, @"\b(1[1-3]\d)\.(\d{1,3})\b", m => Say(m.Groups[1].Value) + " point " + Say(m.Groups[2].Value));
        t = Regex.Replace(t, @"\b(\d+)(FT|NM)\b", "$1 $2");

        t = Regex.Replace(t, @"\bR-?NAV(?:[ /]\(?GPS\)?)?(?=\W)", "RNAV").Replace("/", " ");   // charted as "RNAV (GPS)", spoken "R-nav"
        // Free text of real ATIS: "B11", "222'", "3000M"
        t = Regex.Replace(t, @"(\d)'(?!\w)", "$1 feet");
        t = Regex.Replace(t, @"\b(\d{3,4})M\b", "$1 meters");
        t = Regex.Replace(t, @"(?<=[A-Z])(?=\d)|(?<=\d)(?=[A-Z])", " ");
        t = Regex.Replace(t, @"\b[A-Z]+\b", m =>
        {
            string? w;
            if (Words.TryGetValue(m.Value, out w)) return w;
            if (m.Length == 1) return Phonetic(m.Value);
            // An unknown word without vowels cannot be pronounced, so spell it
            return Regex.IsMatch(m.Value, "[AEIOUY]") ? m.Value.ToLowerInvariant() : string.Join(" ", m.Value.ToLowerInvariant().ToCharArray());
        });
        t = Regex.Replace(t, @"(?<=\d),(?=\d{3}\b)", "");
        t = Regex.Replace(t, @"(?<=\d)\.(?=\d)", " point ");
        t = Regex.Replace(t, @"\d+", m => " " + Number(m.Value) + " ");

        t = Regex.Replace(t, @"\s+([.,])", "$1");
        t = Regex.Replace(t, @"[.,\s]*\.[.,\s]*", ". ");
        t = Regex.Replace(t, @",[,\s]*", ", ");
        t = Regex.Replace(t, @"\s+", " ").Trim(' ', ',');
        return Regex.Replace(t, @"(^|\. )([a-z])", m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant());
    }

    static string Say(string digits)
    {
        var s = new StringBuilder();
        foreach (char c in digits) s.Append(s.Length > 0 ? " " : "").Append(Digits[c - '0']);
        return s.ToString();
    }

    /// <summary>250 is "two five zero", 1500 is "one thousand five hundred".</summary>
    static string Amount(string number)
    {
        int n = int.Parse(number);
        if (n < 1000 || n % 100 != 0) return Say(n.ToString());
        return Say((n / 1000).ToString()) + " thousand" + (n % 1000 > 0 ? " " + Digits[n % 1000 / 100] + " hundred" : "");
    }

    /// <summary>100 is "one hundred", 3500 "three thousand five hundred", anything else digit by digit.</summary>
    static string Number(string digits) =>
        digits[0] == '0' || digits.Length is < 3 or > 5 || !digits.EndsWith("00") ? Say(digits) : digits.Length == 3 ? Say(digits.Substring(0, 1)) + " hundred" : Amount(digits);

    static string Phonetic(string letters)
    {
        var s = new StringBuilder();
        foreach (char c in letters) s.Append(s.Length > 0 ? " " : "").Append(Letters[c - 'A']);
        return s.ToString();
    }

    static string Side(string s) { return s == "L" ? " left" : s == "R" ? " right" : s == "T" ? " true" : " center"; }

    static string Temperature(string s)
    {
        bool minus = s[0] == 'M';
        string n = s.TrimStart('M').TrimStart('0');
        return (minus ? "minus " : "") + Say(n.Length == 0 ? "0" : n);
    }

    static string Wind(Match m, bool icao)
    {
        string dir = m.Groups[1].Value, speed = m.Groups[2].Value;
        if (int.Parse(speed) == 0) return "wind calm, ";
        string unit = m.Groups[4].Success ? " meters per second" : " knots";
        if (icao) return "wind " + (dir == "VRB" ? "variable, " : Say(dir) + " degrees, ") + Say(speed.TrimStart('0')) + (m.Groups[3].Success ? " gusting " + Say(m.Groups[3].Value.TrimStart('0')) : "") + unit +
            (m.Groups[5].Success ? ", variable between " + Say(m.Groups[5].Value) + " and " + Say(m.Groups[6].Value) + " degrees" : "") + ", ";
        string s = "wind " + (dir == "VRB" ? "variable" : Say(dir)) + " at " + Say(speed.TrimStart('0'));
        if (m.Groups[3].Success) s += " gusts " + Say(m.Groups[3].Value.TrimStart('0'));
        if (m.Groups[4].Success) s += " meters per second";
        if (m.Groups[5].Success) s += ", variable between " + Say(m.Groups[5].Value) + " and " + Say(m.Groups[6].Value);
        return s + ", ";
    }

    static string Visibility(Match m)
    {
        string n = Say(m.Groups[2].Value);
        if (m.Groups[3].Success)
        {
            string d = m.Groups[3].Value;
            n += d == "2" ? " half" : d == "8" ? " eighths" : d == "16" ? " sixteenths" : d == "4" ? (m.Groups[2].Value == "1" ? " quarter" : " quarters") : " " + Say(d) + "ths";
            if (m.Groups[1].Success) n = Say(m.Groups[1].Value) + " and " + n;
        }
        else if (m.Groups[1].Success) return m.Value;
        return (m.Value[0] == 'M' ? "visibility less than " : "visibility ") + n + ", ";
    }

    static string Clouds(string t, bool icao)
    {
        bool ceilingSaid = false;
        t = Regex.Replace(t, @"\b(FEW|SCT|BKN|OVC|VV)(\d{3})(CB|TCU)?\b", m =>
        {
            string k = m.Groups[1].Value;
            int feet = int.Parse(m.Groups[2].Value) * 100, thousands = feet / 1000, hundreds = feet % 1000 / 100;
            string h = (thousands > 0 ? Say(thousands.ToString()) + " thousand" : "") +
                       (hundreds > 0 ? (thousands > 0 ? " " : "") + Digits[hundreds] + " hundred" : "");
            if (h.Length == 0) h = "zero";
            string type = m.Groups[3].Value == "CB" ? " cumulonimbus" : m.Groups[3].Value == "TCU" ? " towering cumulus" : "";
            if (icao) return k switch { "FEW" => "few", "SCT" => "scattered", "BKN" => "broken", "OVC" => "overcast", _ => "vertical visibility" } + (k == "VV" ? " " : " at ") + h + " feet" + type + ", ";
            if (k == "FEW") return "few clouds at " + h + type + ", ";
            if (k == "SCT") return h + " scattered" + type + ", ";
            string prefix = ceilingSaid ? "" : "ceiling ";
            ceilingSaid = true;
            return prefix + (k == "VV" ? "indefinite, " + h : h + (k == "BKN" ? " broken" : " overcast")) + type + ", ";
        });
        return t;
    }
}
