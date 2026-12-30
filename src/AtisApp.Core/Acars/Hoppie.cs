using System.Text.RegularExpressions;

namespace AtisApp.Core.Acars;

public record AcarsMessage(string From, string Type, string Text);

/// <summary>The network answered, but refused the request.</summary>
public class AcarsException(string message) : Exception(message);

/// <summary>Talks to Hoppie's ACARS, https://www.hoppie.nl/acars/system/tech.html</summary>
public partial class Hoppie(HttpClient http, string logonCode, string callsign)
{
    const string Url = "https://www.hoppie.nl/acars/system/connect.html";
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public string Callsign => callsign;

    /// <summary>Messages waiting for this station. The network hands out each one only once.</summary>
    public async Task<IReadOnlyList<AcarsMessage>> PollAsync(CancellationToken cancel = default) =>
        ReadMessages(await SendAsync("SERVER", "poll", "", cancel));

    public Task SendTelexAsync(string to, string text, CancellationToken cancel = default) => SendAsync(to, "telex", text, cancel);

    /// <summary>Checks the logon code without appearing online.</summary>
    public Task PingAsync(CancellationToken cancel = default) => SendAsync("SERVER", "ping", "", cancel);

    /// <summary>Checks which of the stations are online now.</summary>
    public async Task<IReadOnlyList<string>> OnlineAsync(IEnumerable<string> stations, CancellationToken cancel = default)
    {
        string answer = await SendAsync("SERVER", "ping", string.Join(' ', stations), cancel);
        return answer.Split([' ', '{', '}', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    }

    async Task<string> SendAsync(string to, string type, string packet, CancellationToken cancel)
    {
        // In the body and not in the address, so the logon code does not end up in any log
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["logon"] = logonCode, ["from"] = callsign, ["to"] = to, ["type"] = type, ["packet"] = packet
        });
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Timeout);
        try
        {
            using var response = await http.PostAsync(Url, form, limit.Token);
            string answer = (await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync(limit.Token)).Trim();
            if (answer.StartsWith("ok", StringComparison.OrdinalIgnoreCase)) return answer[2..];
            var error = ErrorAnswer().Match(answer);
            throw new AcarsException(error.Success ? error.Groups[1].Value : "unexpected answer");
        }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new HttpRequestException("Timed out", e);
        }
    }

    /// <summary>Reads "{KLM123 telex {LKPR}} {BAW1 telex {EGLL ARR}}".</summary>
    public static IReadOnlyList<AcarsMessage> ReadMessages(string answer) =>
        Message().Matches(answer).Select(m => new AcarsMessage(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value.Trim())).ToList();

    [GeneratedRegex(@"\{(\S+) (\S+) \{([^{}]*)\}\s*\}")]
    private static partial Regex Message();

    [GeneratedRegex(@"^error\s*\{([^}]*)\}", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorAnswer();
}
