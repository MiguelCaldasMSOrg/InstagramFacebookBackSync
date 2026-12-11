using System.Globalization;
using System.Net;
using System.Text;

namespace InstagramFacebookBackSync.Cli.Tests;

[TestClass]
public sealed class DryRunTests
{
    [TestMethod]
    [DataRow("2024-02-29T00:00:00Z", false)]
    [DataRow("2024-02-29T00:00:00.0000001Z", true)]
    [DataRow("2024-03-01T23:59:59.9999999Z", true)]
    [DataRow("2024-03-02T00:00:00Z", false)]
    [DataRow("2024-03-02T01:00:00+02:00", true)]
    [DataRow("2024-02-29T01:00:00+02:00", false)]
    public void Range_UsesExclusiveStartAndFullUtcEndDay(string timestamp, bool expected)
    {
        var range = new SourceRange(new DateOnly(2024, 2, 29), new DateOnly(2024, 3, 1));
        Assert.AreEqual(expected, range.Contains(DateTimeOffset.Parse(timestamp)));
    }

    [TestMethod]
    public void Range_SameDayOpenEndAndMaximumDate_DoNotOverflow()
    {
        Assert.IsTrue(new SourceRange(new(2024, 1, 1), new(2024, 1, 1))
            .Contains(DateTimeOffset.Parse("2024-01-01T12:00:00Z")));
        var lastInstant = DateTimeOffset.MaxValue;
        Assert.IsTrue(new SourceRange(new(2024, 1, 1), null).Contains(lastInstant));
        Assert.IsTrue(new SourceRange(DateOnly.MaxValue, DateOnly.MaxValue).Contains(lastInstant));
    }

    [TestMethod]
    [DataRow(new[] { "dry-run", "--since", "2024-02-29", "--until", "2024-02-28" })]
    [DataRow(new[] { "check", "--since", "2024-02-29", "--until", "2023-02-29" })]
    [DataRow(new[] { "dry-run", "--since", "2024-01-01", "--until", "2024-1-2" })]
    [DataRow(new[] { "dry-run", "--since", "2024-01-01", "--since", "2024-01-02" })]
    [DataRow(new[] { "dry-run", "--since", "2024-01-01", "--token", "do-not-echo" })]
    public async Task InvalidRangesAndOptions_DoNotReadEnvironmentOrEchoArguments(string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var result = await CliApplication.RunAsync(args, output, error,
            _ => throw new AssertFailedException("Invalid arguments must not access runtime inputs."));
        Assert.AreEqual(2, result);
        Assert.AreEqual("", output.ToString());
        Assert.DoesNotContain("do-not-echo", error.ToString());
    }

    [TestMethod]
    public async Task Check_WithEndDate_RemainsOffline()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.AreEqual(0, await CliApplication.RunAsync(
            ["check", "--until", "2024-02-29", "--since", "2024-02-28"], output, error,
            _ => throw new AssertFailedException("check must remain offline.")));
        StringAssert.Contains(output.ToString(), "full UTC day 2024-02-29");
    }

    [TestMethod]
    [DataRow("BACKSYNC_INSTAGRAM_ACCOUNT_ID", "../wrong")]
    [DataRow("BACKSYNC_FACEBOOK_PAGE_ID", "")]
    [DataRow("BACKSYNC_INSTAGRAM_TOKEN", "")]
    [DataRow("BACKSYNC_FACEBOOK_PAGE_TOKEN", "secret\r\nbad-header")]
    public async Task DryRun_InvalidRuntimeInput_IsNotEchoed(string key, string value)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var handler = new QueueHandler();
        using var http = new HttpClient(handler);
        Assert.AreEqual(2, await CliApplication.RunAsync(
            ["dry-run", "--since", "2024-01-01"], output, error,
            name => name == key ? value : EnvironmentValue(name), http));
        Assert.IsEmpty(handler.Requests);
        Assert.DoesNotContain("secret", error.ToString());
        Assert.AreEqual("", output.ToString());
    }

    [TestMethod]
    public async Task DryRun_PaginatesInventoriesChildrenAndAttachments_WithoutFilteringFacebook()
    {
        using var handler = new QueueHandler(
            """{"data":[{"id":"11","timestamp":"2024-01-01T00:00:00+0000","media_type":"VIDEO"}],"paging":{"next":"https://graph.facebook.com/v27.0/1/media?after=two&access_token=untrusted"}}""",
            """{"data":[{"id":"12","timestamp":"2024-02-29T23:59:59+0000","media_type":"CAROUSEL_ALBUM","caption":"synthetic caption","permalink":"https://www.instagram.com/p/Synthetic_1/"},{"id":"13","timestamp":"2024-03-01T00:00:00Z","media_type":"IMAGE"}]}""",
            """{"data":[{"id":"121","media_type":"IMAGE","media_url":"https://example.invalid/a"}],"paging":{"next":"https://graph.facebook.com/v27.0/12/children?after=two"}}""",
            """{"data":[{"id":"122","media_type":"IMAGE","media_url":"https://example.invalid/b"}]}""",
            """{"data":[{"id":"2_21","created_time":"2020-01-01T00:00:00+0000","message":"synthetic caption"}],"paging":{"next":"https://graph.facebook.com/v27.0/2/posts?after=two"}}""",
            """{"data":[{"id":"2_22","created_time":"2026-01-01T02:03:04+0200","message":"synthetic caption"}]}""",
            """{"data":[{"type":"album","subattachments":{"data":[{"type":"photo","media":{"image":{"src":"https://example.invalid/a"}}}],"paging":{"next":"https://graph.facebook.com/v27.0/2_21/attachments?after=child"}}}],"paging":{"next":"https://graph.facebook.com/v27.0/2_21/attachments?after=two"}}""",
            """{"data":[{"type":"photo","media":{"image":{"src":"https://example.invalid/b"}}}]}""",
            """{"data":[]}""",
            """{"data":[]}""");
        using var http = new HttpClient(handler);
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.AreEqual(0, await CliApplication.RunAsync(
            ["dry-run", "--since", "2024-01-01", "--until", "2024-02-29"],
            output, error, EnvironmentValue, http));

        StringAssert.Contains(output.ToString(), "12\tambiguous");
        var firstLocalTime = DateTimeOffset.Parse("2020-01-01T00:00:00Z", CultureInfo.InvariantCulture).ToLocalTime();
        var secondLocalTime = DateTimeOffset.Parse("2026-01-01T00:03:04Z", CultureInfo.InvariantCulture).ToLocalTime();
        StringAssert.Contains(output.ToString(), $"Facebook post 2_21 (created_time local: {firstLocalTime.ToString("O", CultureInfo.InvariantCulture)})");
        StringAssert.Contains(output.ToString(), $"Facebook post 2_22 (created_time local: {secondLocalTime.ToString("O", CultureInfo.InvariantCulture)})");
        StringAssert.Contains(output.ToString(), "Summary: 1 selected");
        Assert.AreEqual("", error.ToString());
        Assert.HasCount(10, handler.Requests);
        Assert.IsTrue(handler.Requests.All(request => request.Method == "GET" && request.Host == "graph.facebook.com"));
        Assert.IsTrue(handler.Requests.Take(4).All(request => request.Token == "synthetic-instagram-token"));
        Assert.IsTrue(handler.Requests.Skip(4).All(request => request.Token == "synthetic-page-token"));
        Assert.IsTrue(handler.Requests.All(request => !request.Query.Contains("access_token") &&
            !request.Query.Contains("since") && !request.Query.Contains("until")));
    }

    [TestMethod]
    [DataRow("https://evil.invalid/steal")]
    [DataRow("http://graph.facebook.com/v27.0/1/media")]
    [DataRow("https://graph.facebook.com.evil.invalid/steal")]
    [DataRow("https://graph.facebook.com:444/steal")]
    [DataRow("https://user@graph.facebook.com/steal")]
    [DataRow("https://graph.facebook.com/steal#fragment")]
    public async Task Pagination_RejectsUntrustedNextLinkBeforeSendingToken(string next)
    {
        using var handler = new QueueHandler($$$"""{"data":[],"paging":{"next":"{{{next}}}"}}""");
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<GraphReadException>(() => new GraphInventoryClient(http)
            .ReadInstagramAsync("1", "synthetic", new(new(2024, 1, 1), null)));
        Assert.HasCount(1, handler.Requests);
    }

    [TestMethod]
    public async Task Pagination_RepeatedPage_FailsClosed()
    {
        const string page = """{"data":[],"paging":{"next":"https://graph.facebook.com/v27.0/1/media?after=same"}}""";
        using var handler = new QueueHandler(page, page);
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<GraphReadException>(() => new GraphInventoryClient(http)
            .ReadInstagramAsync("1", "synthetic", new(new(2024, 1, 1), null)));
        Assert.HasCount(2, handler.Requests);
    }

    [TestMethod]
    [DataRow("""{"error":{"message":"secret-account-data"}}""")]
    [DataRow("""{"paging":{}}""")]
    [DataRow("""{"data":{} }""")]
    [DataRow("""{"data":[null]}""")]
    [DataRow("""{"data":[],"paging":{"next":42}}""")]
    [DataRow("""{"data":[{"id":"1","timestamp":"not-a-date","media_type":"IMAGE"}]}""")]
    [DataRow("""{"data":[{"id":"1","timestamp":"2024-01-02T00:00:00Z"}]}""")]
    [DataRow("not-json-secret-account-data")]
    public async Task MalformedOrApiError_ProducesNoPartialReportOrSensitiveError(string body)
    {
        using var handler = new QueueHandler(body);
        using var http = new HttpClient(handler);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.AreEqual(3, await CliApplication.RunAsync(
            ["dry-run", "--since", "2024-01-01"], output, error, EnvironmentValue, http));
        Assert.AreEqual("", output.ToString());
        Assert.DoesNotContain("secret-account-data", error.ToString());
        Assert.IsFalse(string.IsNullOrWhiteSpace(error.ToString()));
    }

    [TestMethod]
    public async Task FailureAfterReadingInstagram_ProducesNoCandidates()
    {
        using var handler = new QueueHandler(
            """{"data":[{"id":"11","timestamp":"2024-01-02T00:00:00Z","media_type":"IMAGE"}]}""",
            """{"data":[],"paging":{"next":"https://graph.facebook.com/v27.0/2/posts?after=two"}}""");
        handler.Failure = () => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("secret-token-and-account-data")
        };
        using var http = new HttpClient(handler);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.AreEqual(3, await CliApplication.RunAsync(
            ["dry-run", "--since", "2024-01-01"], output, error, EnvironmentValue, http));
        Assert.AreEqual("", output.ToString());
        StringAssert.Contains(error.ToString(), "HTTP 403");
        Assert.DoesNotContain("secret", error.ToString());
    }

    [TestMethod]
    public async Task NetworkFailure_IsSanitized()
    {
        using var handler = new QueueHandler
        {
            Failure = () => throw new HttpRequestException("secret request URI")
        };
        using var http = new HttpClient(handler);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.AreEqual(3, await CliApplication.RunAsync(
            ["dry-run", "--since", "2024-01-01"], output, error, EnvironmentValue, http));
        Assert.AreEqual("", output.ToString());
        Assert.DoesNotContain("secret", error.ToString());
    }

    [TestMethod]
    [DataRow("""{"data":[{"type":"album","subattachments":{"data":[],"paging":{"next":"https://evil.invalid/steal"}}}]}""")]
    [DataRow("""{"data":[{"type":"photo","media":42}]}""")]
    [DataRow("""{"data":[{"type":"photo","media":{"image":42}}]}""")]
    public async Task AttachmentFailure_BlocksDecisions(string attachments)
    {
        using var handler = new QueueHandler(
            """{"data":[{"id":"2_21","created_time":"2024-01-02T00:00:00Z"}]}""", attachments);
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<GraphReadException>(() =>
            new GraphInventoryClient(http).ReadFacebookAsync("2", "synthetic"));
        Assert.HasCount(2, handler.Requests);
    }

    [TestMethod]
    public async Task DryRun_FirstRunWithoutPairs_ReportsCandidateAndUnsupported()
    {
        using var handler = FirstRunHandler();
        using var http = new HttpClient(handler);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.AreEqual(0, await CliApplication.RunAsync(
            ["dry-run", "--since", "2024-01-01"], output, error, EnvironmentValue, http));
        StringAssert.Contains(output.ToString(), "11\tcandidate");
        StringAssert.Contains(output.ToString(), "12\tunsupported");
        StringAssert.Contains(output.ToString(), "End date: open-ended");
        StringAssert.Contains(output.ToString(), "0 already present; 1 candidate; 0 ambiguous; 1 unsupported");
        Assert.DoesNotContain("created_time", output.ToString());
        Assert.AreEqual("", error.ToString());
    }

    [TestMethod]
    public async Task DryRun_OptionalPairsFile_IsReadAndAppliedWithoutModification()
    {
        const string pairs = """[{"instagramMediaId":"11","facebookPostId":"2_21"}]""";
        var path = Path.GetTempFileName();
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            await File.WriteAllTextAsync(path, pairs);
            using var handler = FirstRunHandler();
            using var http = new HttpClient(handler);
            using var output = new StringWriter();
            using var error = new StringWriter();
            Assert.AreEqual(0, await CliApplication.RunAsync(
                ["dry-run", "--since", "2024-01-01", "--confirmed-pairs", path],
                output, error, EnvironmentValue, http));
            StringAssert.Contains(output.ToString(), "11\talready present");
            var localTime = DateTimeOffset.Parse("2025-12-31T23:15:30Z", CultureInfo.InvariantCulture).ToLocalTime();
            StringAssert.Contains(output.ToString(), $"Facebook post 2_21 (created_time local: {localTime.ToString("O", CultureInfo.InvariantCulture)})");
            StringAssert.Contains(output.ToString(), "1 already present; 0 candidate; 0 ambiguous; 1 unsupported");
            Assert.AreEqual(pairs, await File.ReadAllTextAsync(path));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task DryRun_StalePair_DoesNotInventFacebookTimestamp()
    {
        const string pairs = """[{"instagramMediaId":"11","facebookPostId":"2_99"}]""";
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, pairs);
            using var handler = FirstRunHandler();
            using var http = new HttpClient(handler);
            using var output = new StringWriter();
            using var error = new StringWriter();
            Assert.AreEqual(0, await CliApplication.RunAsync(
                ["dry-run", "--since", "2024-01-01", "--confirmed-pairs", path],
                output, error, EnvironmentValue, http));
            StringAssert.Contains(output.ToString(), "11\tambiguous");
            StringAssert.Contains(output.ToString(), "Facebook post 2_99");
            StringAssert.Contains(output.ToString(), "stale, inaccessible, or wrong Page");
            Assert.DoesNotContain("created_time", output.ToString());
            Assert.AreEqual("", error.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task RedirectResponse_IsFailure_NotFollowed()
    {
        using var handler = new QueueHandler
        {
            Failure = () =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.Redirect);
                response.Headers.Location = new Uri("https://evil.invalid/");
                return response;
            }
        };
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<GraphReadException>(() => new GraphInventoryClient(http)
            .ReadInstagramAsync("1", "synthetic", new(new(2024, 1, 1), null)));
        Assert.HasCount(1, handler.Requests);
    }

    [TestMethod]
    public async Task Timeout_IsSanitizedAndProducesNoDecisions()
    {
        using var handler = new QueueHandler
        {
            Failure = () => throw new TaskCanceledException("secret request URI")
        };
        using var http = new HttpClient(handler);
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.AreEqual(3, await CliApplication.RunAsync(
            ["dry-run", "--since", "2024-01-01"], output, error, EnvironmentValue, http));
        Assert.AreEqual("", output.ToString());
        StringAssert.Contains(error.ToString(), "timed out");
        Assert.DoesNotContain("secret", error.ToString());
    }

    private static QueueHandler FirstRunHandler() => new(
        """{"data":[{"id":"11","timestamp":"2024-01-02T00:00:00Z","media_type":"IMAGE","permalink":"https://www.instagram.com/p/Synthetic_1/","media_url":"https://example.invalid/photo"},{"id":"12","timestamp":"2024-01-03T00:00:00Z","media_type":"VIDEO"}]}""",
        """{"data":[{"id":"2_21","created_time":"2026-01-01T01:15:30+0200"}]}""",
        """{"data":[]}""");

    private static string? EnvironmentValue(string name) => name switch
    {
        "BACKSYNC_INSTAGRAM_ACCOUNT_ID" => "1",
        "BACKSYNC_FACEBOOK_PAGE_ID" => "2",
        "BACKSYNC_INSTAGRAM_TOKEN" => "synthetic-instagram-token",
        "BACKSYNC_FACEBOOK_PAGE_TOKEN" => "synthetic-page-token",
        _ => null
    };

    private sealed class QueueHandler(params string[] bodies) : HttpMessageHandler
    {
        private readonly Queue<string> remaining = new(bodies);
        public List<(string Method, string Host, string Query, string? Token)> Requests { get; } = [];
        public Func<HttpResponseMessage>? Failure { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method.Method, request.RequestUri!.Host,
                request.RequestUri.Query, request.Headers.Authorization?.Parameter));
            if (remaining.Count == 0)
                return Task.FromResult(Failure?.Invoke() ?? throw new AssertFailedException("Unexpected HTTP request."));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(remaining.Dequeue(), Encoding.UTF8, "application/json")
            });
        }
    }
}
