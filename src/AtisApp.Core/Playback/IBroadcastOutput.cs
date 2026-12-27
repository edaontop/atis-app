namespace AtisApp.Core.Playback;

/// <summary>What the pilot hears. Separate from the session, so tests need no sound card.</summary>
public interface IBroadcastOutput
{
    double Signal { set; }
    double Volume { set; }
    /// <summary>Starts reading, or replaces the text from the next round.</summary>
    Task PlayAsync(string speech, string icao, CancellationToken cancel);
    void Stop();
}
