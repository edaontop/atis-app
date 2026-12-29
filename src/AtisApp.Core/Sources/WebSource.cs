using System.Net;

namespace AtisApp.Core.Sources;

/// <param name="Time">When it was downloaded, which can be a few minutes before it was used.</param>
public record SourceAnswer(string Url, DateTime Time, string Text);

/// <summary>Downloads text and remembers it for a while, so the free services are not asked too often.</summary>
public class WebSource
{
    readonly HttpClient http;
    readonly Dictionary<string, SourceAnswer> cache;
    readonly List<SourceAnswer> answers = [];

    public WebSource(HttpClient http) : this(http, []) { }
    WebSource(HttpClient http, Dictionary<string, SourceAnswer> cache) => (this.http, this.cache) = (http, cache);

    /// <summary>Shares the memory, but has its own list of <see cref="Answers"/>.</summary>
    public WebSource Track() => new(http, cache);

    /// <summary>Everything this object has returned.</summary>
    public IReadOnlyList<SourceAnswer> Answers { get { lock (cache) return answers.ToList(); } }

    public static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AtisApp/0.1 (+https://github.com/edaontop/atis-app)");
        return http;
    }

    /// <returns>The text, or an empty string when the service has nothing for this request.</returns>
    /// <exception cref="HttpRequestException">The service failed. Timeouts are reported the same way.</exception>
    public async Task<string> GetAsync(string url, TimeSpan keep, CancellationToken cancel = default)
    {
        lock (cache)
            if (cache.TryGetValue(url, out var hit) && DateTime.UtcNow - hit.Time < keep)
            {
                answers.Add(hit);
                return hit.Text;
            }
        string text;
        try
        {
            using var response = await http.GetAsync(url, cancel);
            if (response.StatusCode == HttpStatusCode.NotFound) text = "";
            else text = await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync(cancel);
        }
        catch (TaskCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new HttpRequestException("Timed out", e);
        }
        lock (cache) answers.Add(cache[url] = new SourceAnswer(url, DateTime.UtcNow, text));
        return text;
    }
}
