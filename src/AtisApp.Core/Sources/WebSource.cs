using System.Net;

namespace AtisApp.Core.Sources;

/// <summary>Downloads text and remembers it for a while, so the free services are not asked too often.</summary>
public class WebSource(HttpClient http)
{
    readonly Dictionary<string, (DateTime Time, string Text)> cache = [];

    public static HttpClient CreateClient()
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AtisApp/0.1");
        return http;
    }

    /// <returns>The text, or an empty string when the service has nothing for this request.</returns>
    /// <exception cref="HttpRequestException">The service failed. Timeouts are reported the same way.</exception>
    public async Task<string> GetAsync(string url, TimeSpan keep, CancellationToken cancel = default)
    {
        lock (cache)
            if (cache.TryGetValue(url, out var hit) && DateTime.UtcNow - hit.Time < keep) return hit.Text;
        string text;
        try
        {
            using var response = await http.GetAsync(url, cancel);
            if (response.StatusCode == HttpStatusCode.NotFound) text = "";
            else text = await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync(cancel);
        }
        catch (TaskCanceledException e) when (!cancel.IsCancellationRequested) { throw new HttpRequestException("Timed out", e); }
        lock (cache) cache[url] = (DateTime.UtcNow, text);
        return text;
    }
}
