using System.Text.RegularExpressions;
using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Playback;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Acars;

/// <summary>A ground station that answers telexes such as "LKPR" or "EGLL ARR" with the ATIS.
/// It never writes to an aircraft that did not ask. Call <see cref="Update"/> regularly, always from the same thread.</summary>
public partial class AtisStation(AirportDatabase database, AirportReporter reporter, AtisDecider decider, Hoppie network, Func<double> random)
    : IDisposable
{
    // Automatic answers are always longer, so two stations cannot keep answering each other
    const int LongestRequest = 45;
    const int AnswersPerPoll = 3, MostWaiting = 10;
    const string Help = "REQUEST NOT UNDERSTOOD. SEND A FOUR LETTER AIRPORT CODE, FOR EXAMPLE LKPR OR EGLL ARR";

    DateTime nextPoll;
    bool firstPoll = true;
    readonly Queue<AcarsMessage> waiting = [];
    readonly CancellationTokenSource stop = new();

    public string Callsign => network.Callsign;
    public bool Connected { get; private set; }
    /// <summary>Why the network cannot be used, or empty.</summary>
    public string Problem { get; private set; } = "";
    /// <summary>The last answer sent, for the window.</summary>
    public string LastAnswer { get; private set; } = "";

    /// <summary>The work started by the last update, for tests.</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    public void Update(SessionSettings settings, DateTime now)
    {
        if (stop.IsCancellationRequested || !Working.IsCompleted || now < nextPoll) return;
        // The network asks for one poll every 45 to 75 seconds, at random
        nextPoll = now.AddSeconds(45 + 30 * random());
        Working = PollAsync(settings, now, stop.Token);
    }

    async Task PollAsync(SessionSettings settings, DateTime now, CancellationToken cancel)
    {
        try
        {
            var messages = (await network.PollAsync(cancel)).Where(m => m.Type == "telex" && m.Text.Length <= LongestRequest).ToList();
            if (firstPoll) messages = await SkipOldAsync(messages, cancel);
            firstPoll = false;
            Connected = true;
            Problem = "";
            foreach (var message in messages.Where(m => !waiting.Contains(m)).Distinct().Take(MostWaiting - waiting.Count))
                waiting.Enqueue(message);
            for (int i = 0; i < AnswersPerPoll && waiting.TryPeek(out var request); i++)
            {
                try { await AnswerAsync(request, settings, now, cancel); }
                catch (HttpRequestException) { break; }   // stays in the queue for the next poll
                catch (AcarsException e) { Problem = Explain(e); }
                waiting.Dequeue();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is AcarsException or HttpRequestException)
        {
            Connected = false;
            Problem = Explain(e);
        }
    }

    // The network keeps messages for a day, so the first ones can be from yesterday's flight
    async Task<List<AcarsMessage>> SkipOldAsync(List<AcarsMessage> messages, CancellationToken cancel)
    {
        if (messages.Count == 0) return messages;
        var online = await network.OnlineAsync(messages.Select(m => m.From).Distinct(), cancel);
        return messages.Where(m => online.Contains(m.From, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    async Task AnswerAsync(AcarsMessage request, SessionSettings settings, DateTime now, CancellationToken cancel)
    {
        var (airport, kind) = ReadRequest(request.Text);
        string answer = Help;
        if (airport != null)
        {
            var report = await reporter.GetAsync(airport, settings.Network, cancel);
            answer = Write(airport, decider.Decide(report, kind, settings.Decision, now));
        }
        await network.SendTelexAsync(request.From, answer, cancel);
        LastAnswer = $"{airport?.Icao ?? "Help"} sent to {request.From} at {now:HH:mm}Z";
    }

    (Airport? Airport, AtisKind Kind) ReadRequest(string text)
    {
        var words = Word().Matches(text.ToUpperInvariant()).Select(m => m.Value).ToList();
        var airport = words.Where(w => w.Length == 4 && w != "ATIS").Select(database.Find).FirstOrDefault(a => a != null);
        var kind = words.Any(w => w.StartsWith("ARR")) ? AtisKind.Arrival
            : words.Any(w => w.StartsWith("DEP")) ? AtisKind.Departure : AtisKind.Combined;
        return (airport, kind);
    }

    /// <summary>Says first what the text is, so nobody takes it for the ATIS of a controller.</summary>
    public static string Write(Airport airport, AtisDecision decision)
    {
        string text = decision.Outcome switch
        {
            Outcome.Real => "REAL WORLD ATIS, NOT FROM A CONTROLLER ON THE NETWORK. " + decision.Text,
            Outcome.Generated => $"UNOFFICIAL ATIS MADE FROM METAR. {MadeUp(decision)}{decision.Text}",
            _ => $"{airport.Icao} NO ATIS FROM THIS STATION. {decision.Reason}"
        };
        return Spaces().Replace(NotAllowed().Replace(text.ToUpperInvariant(), " "), " ").Trim();
    }

    static string MadeUp(AtisDecision decision)
    {
        var estimated = decision.Parts.Where(p => p.Origin == Origin.Estimated).Select(p => p.Name).ToList();
        string runway = estimated.Any(n => n.StartsWith("Runway")) ? "RUNWAY ESTIMATED, " : "";
        string approach = estimated.Any(n => n.EndsWith("approach")) ? "APPROACH ESTIMATED, " : "";
        return $"{runway}{approach}LETTER MADE UP. ";
    }

    public static string Explain(Exception e) => e.Message switch
    {
        "invalid logon code" or "illegal logon code" => "The logon code is not valid.",
        "callsign already in use" => "This station name is taken. Wait two minutes or choose another one.",
        _ => e is AcarsException ? $"ACARS refused the request: {e.Message}." : "No answer from the ACARS network, will try again."
    };

    public void Dispose()
    {
        stop.Cancel();
        GC.SuppressFinalize(this);
    }

    [GeneratedRegex("[A-Z0-9]+")]
    private static partial Regex Word();

    // Braces separate messages on the network, and cockpit screens know few other signs
    [GeneratedRegex(@"[^A-Z0-9 .,/()+:'-]")]
    private static partial Regex NotAllowed();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
