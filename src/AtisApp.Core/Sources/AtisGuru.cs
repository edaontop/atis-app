using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace AtisApp.Core.Sources;

/// <summary>Real-world digital ATIS from atis.guru, used with their permission: one airport on request, at most once in ten minutes.</summary>
public partial class AtisGuru(WebSource web)
{
    public async Task<IReadOnlyList<RealAtis>> GetAsync(string icao, CancellationToken cancel = default) =>
        Parse(await web.GetAsync("https://atis.guru/atis/" + icao, TimeSpan.FromMinutes(10), cancel), icao);

    public static IReadOnlyList<RealAtis> Parse(string html, string icao)
    {
        var result = new List<RealAtis>();
        foreach (Match m in Card().Matches(html))
        {
            string text = WebUtility.HtmlDecode(m.Groups[3].Value);
            if (Header().Match(text) is not { Success: true } header || header.Groups[1].Value != icao) continue;
            string letter = header.Groups[2].Value, issued = header.Groups[3].Value;
            var received = DateTime.ParseExact(m.Groups[2].Value, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            if (UtcTime.Latest(issued, received) is not { } time) continue;

            string body = text[header.Length..];
            var (kind, name) = m.Groups[1].Value switch
            {
                "Arrival " => (AtisKind.Arrival, "ARR ATIS"),
                "Departure " => (AtisKind.Departure, "DEP ATIS"),
                _ => (AtisKind.Combined, "ATIS")
            };
            // Datalink always asks for one of the two, even where the airport has a single ATIS for both
            if (OneForBoth().IsMatch(body)) (kind, name) = (AtisKind.Combined, "ATIS");
            if (kind == AtisKind.Combined && result.Any(a => a.Kind == kind && a.Time > time)) continue;

            // Of two versions of the same card, the last one is complete
            result.RemoveAll(a => a.Kind == kind);
            result.Add(new RealAtis(icao, kind, letter, time, $"{icao} {name} INFO {letter} {issued}Z. {Clean(body)}", "atis.guru"));
        }
        return result;
    }

    /// <summary>Brings the layouts of different countries to the codes used in METARs.</summary>
    public static string Clean(string text)
    {
        string t = NewItem().Replace(text.ToUpperInvariant(), ". ");
        t = Regex.Replace(t, @"[\s=()\[\]]+", " ");
        t = Regex.Replace(t, @"\b(RWYS?|RUNWAYS?) ?(\d{2}) ([LRC])\b", "$1 $2$3");   // "RWY 18 R" in Amsterdam
        t = Regex.Replace(t, @"\b(APCH|APP)(RWY)", "$1 $2");
        t = Regex.Replace(t, @"\b((?:FEW|SCT|BKN|OVC)\d{3})(?:CU|SC|ST|AC|CI)\b", "$1");   // "FEW030CU" in Tokyo
        t = Regex.Replace(t, @"\b(?:CIG (?=(?:BKN|OVC)\d)|VIS (?=CAVOK\b)|SLASH\b)", " ");
        t = RepeatedHeader().Replace(t, ". ");
        t = Regex.Replace(t, @"\bT ?(M|MS|-)?(\d{1,2})[,. /]*DP ?(M|MS|-)?(\d{1,2})\b",
            m => Temperature(m.Groups[1], m.Groups[2]) + "/" + Temperature(m.Groups[3], m.Groups[4]));
        t = Regex.Replace(t, @"\bQNH[: ]*(\d{4})(?: ?HPA)?\b", "Q$1");
        t = WindWithExtremes().Replace(t, m =>
        {
            string gust = m.Groups[3].Success ? "G" + m.Groups[3].Value : "";
            string varying = m.Groups[4].Success ? $" {m.Groups[4].Value}V{m.Groups[5].Value}" : "";
            return $"{m.Groups[1].Value}{m.Groups[2].Value.PadLeft(2, '0')}{gust}KT{varying}";
        });
        t = PlainWind().Replace(t, m =>
            m.Groups[1].Value.PadLeft(3, '0') + m.Groups[2].Value.PadLeft(2, '0') + (m.Groups[3].Value == "MPS" ? "MPS" : "KT"));
        t = Regex.Replace(t, @"\b(?:WIND|WND) CALM\b", "00000KT");
        t = Regex.Replace(t, @"\bVIS 9999\b", "9999");
        t = Regex.Replace(t, @"\bVIS(?:IBILITY)?[: ]+(\d{1,2}) ?KM\b", "VIS $1KM");
        t = Regex.Replace(t, @"\bVIS(?:IBILITY)?[: ]+(\d{3,4}) ?M\b", m => $"VIS {int.Parse(m.Groups[1].Value)}M");
        t = Regex.Replace(t, @"(?:\bCLD )?\b(FEW|SCT|BKN|OVC) (\d{3,5}) ?FT\b",
            m => m.Groups[1].Value + (int.Parse(m.Groups[2].Value) / 100).ToString("000"));
        t = Regex.Replace(t, @"[\s.,-]*\.[\s.,-]*(?!\d)", ". ");
        return Regex.Replace(t, @"\s+", " ").Trim(' ', '.', '-') + ".";

        static string Temperature(Group minus, Group degrees) => (minus.Success ? "M" : "") + degrees.Value.PadLeft(2, '0');
    }

    [GeneratedRegex(@"<h5 class=""card-title""[^>]*>\s*(Arrival |Departure |)ATIS\s*</h5>\s*" +
        @"<h6[^>]*>(\d{4}-\d\d-\d\d \d\d:\d\d) UTC</h6>\s*<div class=""atis""[^>]*>([^<]*)</div>")]
    private static partial Regex Card();
    [GeneratedRegex(@"^\s*([A-Z]{4}) (?:ARR |DEP )?ATIS ([A-Z])\s+(\d{4})Z")]
    private static partial Regex Header();
    [GeneratedRegex(@"^\s*[A-Z]{4} ATIS [A-Z] AT \d{4}\b")]
    private static partial Regex OneForBoth();
    // "WND 240 DEG 12 KT MAX 25 MNM 8 KT VRB BTN 200 AND 280 DEG"
    [GeneratedRegex(@"(?<!\bRS )\bWND (?:TDZ |MID |RWY ?\d\d[LRC]? )?(\d{3}|VRB)(?: DEG |/)(\d{1,2}) ?KT" +
        @"(?: MAX (\d{1,2})(?: MNM \d{1,2})? KT)?(?: VRB BTN (\d{3}) AND (\d{3}) DEG)?")]
    private static partial Regex WindWithExtremes();
    [GeneratedRegex(@"(?<!\bRS )\b(?:SFC )?(?:WIND|WND)[: ]+(\d{1,3}|VRB)(?: ?DEG,? ?|/| )(\d{1,2})(?: ?(KTS?|MPS))?(?=[ .,])")]
    private static partial Regex PlainWind();
    [GeneratedRegex(@"-(?:ARR|DEP)-ATIS [A-Z]{4} [A-Z]\b|\b[A-Z]{4} (?:ARR |DEP )?ATIS [A-Z] AT \d{4}\b|\b(?:METAR )?[A-Z]{4} \d{6}Z?\b" +
        @"|\bMETAR \d{6}Z?\b|\bMET ?REPORT(?: \d{4}Z)?")]
    private static partial Regex RepeatedHeader();
    // A dash at the start of a line, or a line that starts a new subject. Other line ends only wrap the text.
    [GeneratedRegex(@"[\r\n]\s*-|(?:[\r\n]+\s*| {2,})(?=(?:ILS|RNP|RNAV|VOR|GLS|EXP|EXPECT|RUNWAY|RWY|TRL|TL|WND|VIS|CLD" +
        @"|FOR|ON|ACK|RS|END|METAR|INFORM|CONTACT|CAUTION|[A-Z]{4} ATIS)\b)")]
    private static partial Regex NewItem();
}
