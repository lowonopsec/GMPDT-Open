// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Net;
using System.Text;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ProjectNoticeFeedTests
{
    private static readonly DateTimeOffset Today = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
    private static readonly Version Build = new(2, 1, 5);
    private const string Commit = "0123456789012345678901234567890123456789";

    private static byte[] Feed(string extra = "", string expiry = "2026-12-15T00:00:00Z") =>
        Encoding.UTF8.GetBytes("{\"schema\":1,\"notice\":{" +
            "\"id\":\"support-1\",\"title\":\"Update issue\",\"message\":\"Read this.\"," +
            "\"startsUtc\":\"2026-12-13T00:00:00Z\",\"expiresUtc\":\"" + expiry + "\"" + extra + "}}");

    [Fact]
    public void ReturnsTargetedNoticeAndOnlyFixedDownloadsAction()
    {
        var notice = Assert.IsType<ProjectNotice>(ProjectNoticeFeed.Parse(Feed(
            ",\"minVersion\":\"2.1.5\",\"beforeVersion\":\"2.2.0\",\"platform\":\"windows\",\"commit\":\"" +
            Commit + "\",\"showDownloads\":true,\"url\":\"https://example.com/\""), Build, Commit, "windows", Today));
        Assert.Equal("support-1", notice.Id);
        Assert.True(notice.ShowDownloads);
        Assert.Equal("Read this.", notice.Message);
    }

    [Theory]
    [InlineData(",\"minVersion\":\"2.1.6\"")]
    [InlineData(",\"beforeVersion\":\"2.1.5\"")]
    [InlineData(",\"platform\":\"linux\"")]
    [InlineData(",\"commit\":\"1111111111111111111111111111111111111111\"")]
    [InlineData(",\"minVersion\":\"bad\"")]
    [InlineData(",\"id\":\"duplicate\"")]
    public void OtherAudienceOrAmbiguousNoticeIsIgnored(string extra) =>
        Assert.Null(ProjectNoticeFeed.Parse(Feed(extra), Build, Commit, "windows", Today));

    [Fact]
    public void ExpiredFutureAndOverlongNoticesAreIgnored()
    {
        Assert.Null(ProjectNoticeFeed.Parse(Feed(expiry: "2026-12-14T00:00:00Z"), Build, Commit, "windows", Today));
        Assert.Null(ProjectNoticeFeed.Parse(Feed(expiry: "2027-12-15T00:00:00Z"), Build, Commit, "windows", Today));
        Assert.Null(ProjectNoticeFeed.Parse(Feed(), Build, Commit, "windows", Today.AddDays(-2)));
    }

    [Fact]
    public async Task FixedGetRequestDoesNotSendAudienceData()
    {
        using var handler = new Handler(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Feed())
            .Replace("2026-12-13T00:00:00Z", DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture))
            .Replace("2026-12-15T00:00:00Z", DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture))));
        using var client = new HttpClient(handler);
        Assert.NotNull(await new ProjectNoticeFeed(client).CheckAsync(Build, Commit, "windows", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RejectsOversizedFeed()
    {
        using var handler = new Handler(new byte[ProjectNoticeFeed.MaxBytes + 1]);
        using var client = new HttpClient(handler);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ProjectNoticeFeed(client).CheckAsync(Build, Commit, "windows", TestContext.Current.CancellationToken));
    }

    private sealed class Handler(byte[] response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(ProjectNoticeFeed.Endpoint, request.RequestUri);
            Assert.Empty(request.RequestUri!.Query);
            Assert.Null(request.Content);
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(response) });
        }
    }
}