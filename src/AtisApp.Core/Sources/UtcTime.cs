namespace AtisApp.Core.Sources;

static class UtcTime
{
    /// <summary>Turns "2051" into the most recent such moment. Allows a few minutes ahead, because clocks differ.</summary>
    public static DateTime? Latest(string hhmm, DateTime now)
    {
        if (hhmm.Length != 4 || !int.TryParse(hhmm[..2], out int h) || !int.TryParse(hhmm[2..], out int m) || h > 23 || m > 59) return null;
        var time = now.Date.AddHours(h).AddMinutes(m);
        return time > now.AddMinutes(10) ? time.AddDays(-1) : time;
    }
}
