using AtisApp.Core.Airports;
using AtisApp.Core.Decisions;
using AtisApp.Core.Sources;

namespace AtisApp.Core.Playback;

public record SessionSettings
{
    public Network Network { get; init; } = Network.Vatsim;
    public DecisionOptions Decision { get; init; } = new();
    /// <summary>Join the broadcast in the middle, as in reality, instead of from the beginning.</summary>
    public bool JoinMidway { get; init; } = true;
}

/// <param name="Decision">Null while the sources are being read.</param>
public record SessionStatus(Airport? Airport, double Signal, AtisDecision? Decision, IReadOnlyList<string> Problems)
{
    /// <summary>What the sources answered, with links.</summary>
    public IReadOnlyList<SourceAnswer> Answers { get; init; } = [];

    public static readonly SessionStatus Nothing = new(null, 0, null, []);
}

/// <summary>Follows one radio: finds the station, asks the sources, and keeps the broadcast up to date.
/// Call <see cref="Update"/> about once a second, always from the same thread.</summary>
public class AtisSession(AirportDatabase database, AirportReporter reporter, AtisDecider decider, IBroadcastOutput output)
{
    static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(2);

    Airport? airport;
    double tunedMhz;
    DateTime refreshed;
    Task refresh = Task.CompletedTask;
    CancellationTokenSource? cancel;
    string playing = "";
    SessionSettings settings = new();

    public SessionStatus Status { get; private set; } = SessionStatus.Nothing;

    public SessionSettings Settings
    {
        get => settings;
        set { if (value != settings) { settings = value; Reset(); } }
    }

    /// <summary>Called after every decision, for the log.</summary>
    public Action<AirportReport, AtisDecision>? Decided { get; set; }

    /// <summary>The work started by the last update, for tests.</summary>
    public Task Refreshing => refresh;

    /// <param name="chosen">Airport picked by its code, for airports without a known ATIS frequency. Used when no frequency is tuned (0).</param>
    public void Update(RadioState? radio, DateTime now, Airport? chosen = null)
    {
        var found = radio == null ? null : radio.Mhz == 0 ? InRange(chosen, radio) : Find(radio);
        if (found != airport || found != null && !AirportDatabase.SameChannel(radio!.Mhz, tunedMhz))
        {
            Reset();
            airport = found;
            tunedMhz = radio?.Mhz ?? 0;
        }
        if (airport == null || radio == null) return;

        double signal = RadioRange.Signal(RadioRange.DistanceNm(radio.Lat, radio.Lon, airport.Lat, airport.Lon), radio.AltitudeFeet - airport.ElevationFeet);
        output.Signal = signal;
        output.Volume = radio.Volume;
        Status = Status with { Airport = airport, Signal = signal };
        if (refresh.IsCompleted && now - refreshed >= RefreshEvery)
        {
            refreshed = now;
            cancel ??= new CancellationTokenSource();
            refresh = RefreshAsync(airport, Kind(airport, tunedMhz), now, cancel.Token);
        }
    }

    /// <summary>The radio to listen to: one tuned to an ATIS, preferably with its volume up.</summary>
    public RadioState? Choose(IReadOnlyList<RadioState> radios)
    {
        var tuned = radios.Where(r => Find(r) != null).ToList();
        return tuned.FirstOrDefault(r => r.Volume > 0) ?? tuned.FirstOrDefault() ?? radios.FirstOrDefault();
    }

    // The simulator knows some frequencies that our lists do not
    Airport? Find(RadioState r) =>
        database.FindByFrequency(r.Mhz, r.Lat, r.Lon, r.AltitudeFeet) ?? (r.Station == null ? null : InRange(database.Find(r.Station), r));

    static Airport? InRange(Airport? a, RadioState radio) =>
        a != null && RadioRange.Signal(RadioRange.DistanceNm(radio.Lat, radio.Lon, a.Lat, a.Lon), radio.AltitudeFeet - a.ElevationFeet) > 0 ? a : null;

    async Task RefreshAsync(Airport a, AtisKind kind, DateTime now, CancellationToken token)
    {
        try
        {
            var report = await reporter.GetAsync(a, settings.Network, token);
            token.ThrowIfCancellationRequested();   // the pilot tuned away meanwhile
            var decision = decider.Decide(report, kind, settings.Decision, now);
            Status = Status with { Decision = decision, Problems = report.Problems, Answers = report.Answers };
            Decided?.Invoke(report, decision);
            if (decision.Text == playing) return;
            playing = decision.Text;
            if (decision.Outcome == Outcome.Silent) output.Stop();
            else await output.PlayAsync(AtisSpeech.ToSpeech(decision.Text, SpokenNames.For(a)), a.Icao, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            // No voice or no sound device. Show it and try again at the next refresh.
            if (token.IsCancellationRequested) return;
            playing = "";
            Status = Status with { Problems = [.. Status.Problems, e.Message] };
        }
    }

    void Reset()
    {
        cancel?.Cancel();
        cancel = null;
        refresh = Task.CompletedTask;
        refreshed = default;
        airport = null;
        playing = "";
        Status = SessionStatus.Nothing;
        output.Stop();
    }

    /// <summary>Large airports broadcast arrivals and departures on different frequencies.</summary>
    public static AtisKind Kind(Airport airport, double mhz)
    {
        string d = (airport.Frequencies.FirstOrDefault(f => f.Kind == BroadcastKind.Atis && AirportDatabase.SameChannel(f.Mhz, mhz))?.Description ?? "").ToUpperInvariant();
        bool arrival = d.Contains("ARR"), departure = d.Contains("DEP");
        return arrival == departure ? AtisKind.Combined : arrival ? AtisKind.Arrival : AtisKind.Departure;
    }
}
