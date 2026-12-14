using System.Net;
using System.Net.Http;
using System.Text;
using Silencer.Services;
using Xunit;

namespace Silencer.Tests;

public sealed class UpdateCheckServiceTests
{
    private sealed class StubHttpHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            return Task.FromResult(response);
        }
    }

    [Theory]
    [InlineData("1.0.0", "v1.1.0", true)]
    [InlineData("1.0.0", "1.0.1", true)]
    [InlineData("1.0.0", "v2.0.0", true)]
    [InlineData("1.0.0", "v1.0.0", false)]
    [InlineData("1.2.0", "v1.1.9", false)]
    [InlineData("1.0.0", "invalid-tag", false)]
    public void IsNewerVersion_ComparesSemverTagsAccurately(string current, string latestTag, bool expected)
    {
        Assert.Equal(expected, UpdateCheckService.IsNewerVersion(current, latestTag));
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenNewerReleaseExists_ReturnsUpdateAvailableWithSafeUrl()
    {
        const string json = """
        {
          "tag_name": "v1.2.0",
          "html_url": "https://github.com/k25jura/silencer/releases/tag/v1.2.0"
        }
        """;
        using var client = new HttpClient(new StubHttpHandler(HttpStatusCode.OK, json));
        var checker = new UpdateCheckService("1.0.0", client);

        var result = await checker.CheckForUpdateAsync();

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("v1.2.0", result.LatestVersion);
        Assert.Equal("https://github.com/k25jura/silencer/releases/tag/v1.2.0", result.ReleaseUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenSameVersion_ReturnsUpToDate()
    {
        const string json = """
        {
          "tag_name": "v1.0.0",
          "html_url": "https://github.com/k25jura/silencer/releases/tag/v1.0.0"
        }
        """;
        using var client = new HttpClient(new StubHttpHandler(HttpStatusCode.OK, json));
        var checker = new UpdateCheckService("1.0.0", client);

        var result = await checker.CheckForUpdateAsync();

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenRepoPrivateOrNoRelease404_ReturnsErrorCleanlyWithoutThrowing()
    {
        using var client = new HttpClient(new StubHttpHandler(HttpStatusCode.NotFound, "{}"));
        var checker = new UpdateCheckService("1.0.0", client);

        var result = await checker.CheckForUpdateAsync();

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Equal(UpdateCheckService.ReleasesPageUrl, result.ReleaseUrl);
    }
}
