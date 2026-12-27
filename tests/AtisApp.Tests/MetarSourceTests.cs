using System.Net;
using AtisApp.Core.Sources;

namespace AtisApp.Tests;

public class MetarSourceTests
{
    class Web(int? officialAge, int? backupAge) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var age = request.RequestUri!.Host == "aviationweather.gov" ? officialAge : backupAge;
            return Task.FromResult(age is { } a
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"LKPR {DateTime.UtcNow.AddMinutes(-a):ddHHmm}Z 24011KT CAVOK 03/01 Q1017") }
                : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    [Theory]
    [InlineData(40, 10, "metar.vatsim.net")]
    [InlineData(10, 40, "aviationweather.gov")]
    [InlineData(10, 10, "aviationweather.gov")]
    [InlineData(null, 40, "metar.vatsim.net")]
    [InlineData(40, null, "aviationweather.gov")]
    public async Task Newer_report_wins(int? official, int? backup, string expected)
        => Assert.Equal(expected, (await new MetarSource(new WebSource(new HttpClient(new Web(official, backup)))).GetAsync("LKPR"))!.Source);

    [Fact]
    public async Task Both_failing_is_reported()
        => await Assert.ThrowsAsync<HttpRequestException>(() => new MetarSource(new WebSource(new HttpClient(new Web(null, null)))).GetAsync("LKPR"));
}
