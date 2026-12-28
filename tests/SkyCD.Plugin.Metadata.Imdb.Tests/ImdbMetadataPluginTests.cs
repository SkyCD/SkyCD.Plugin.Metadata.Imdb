using SkyCD.Plugin.Metadata.Imdb.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.Plugin.Runtime.Factories;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Metadata.Imdb.Tests;

public class ImdbMetadataPluginTests
{
    private static ImdbMetadataPlugin Plugin(string body = "") => new(new StubMetadataHttpClient(body), new RecordingTranslationService());

    [Theory]
    [InlineData("ImdbId", "123")]
    [InlineData("ScannedImdbId", "123")]
    public async Task CatalogLookupFetchesStoredRecordDirectly(string key, string id)
    {
        var http = new StubMetadataHttpClient("""<html><head><meta property="og:title" content="Example"></head></html>""");

        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["FileName"] = "Example.mkv";
        properties[key] = id;

        properties.Remove("ContentType");
        using var input = new MetadataGatheringInput { MimeType = "video/mp4" };
        var result = await new ImdbMetadataPlugin(http, new RecordingTranslationService())
            .GatherAsync(input, properties, CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Equal("https://www.imdb.com/title/tt0000123/", Assert.Single(http.Requested));
    }

    [Fact]
    public async Task SuggestUsesScannedIdentityWithoutSearchingByTitle()
    {
        var http = new StubMetadataHttpClient("");
        var plugin = new ImdbMetadataPlugin(http, new RecordingTranslationService());
        var result = Assert.Single(await plugin.SuggestAsync("unidentified.mkv",
            new Dictionary<string, string> { ["ScannedImdbId"] = "tt0084787" }, CancellationToken.None));

        Assert.Equal("0084787", result.ProviderId);
        Assert.False(result.IsExactTitleMatch);
        Assert.Empty(http.Requested);
    }

    [Fact]
    public async Task SearchKeepsSameTitleRecordsSeparate()
    {
        var http = new StubMetadataHttpClient("""
            <li class="ipc-metadata-list-summary-item"><a href="/title/tt0084787/">The Thing</a> 1982</li>
            <li class="ipc-metadata-list-summary-item"><a href="/title/tt0905372/">The Thing</a> 2011</li>
            """);
        var plugin = new ImdbMetadataPlugin(http, new RecordingTranslationService());

        var results = await plugin.SuggestAsync("The Thing.mkv",
            new Dictionary<string, string> { ["Year"] = "1982", ["Type"] = "Movie" }, CancellationToken.None);

        Assert.Equal(["0084787", "0905372"], results.Select(candidate => candidate.ProviderId));
        Assert.All(results, candidate => Assert.True(candidate.IsExactTitleMatch));
        Assert.Contains("1982", results[0].Details);
        Assert.Contains("2011", results[1].Details);
        Assert.Single(http.Requested);
    }

    [Fact]
    public async Task CatalogLookupSkipsTitleSearchWithoutConfirmedId()
    {
        var http = new StubMetadataHttpClient("");
        var target = new MetadataGatheringInput();
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["FileName"] = "Example.mkv";

        var result = await Assert.ThrowsAsync<UnsupportedLookupException>(() =>
            new ImdbMetadataPlugin(http, new RecordingTranslationService()).GatherAsync(target, properties, CancellationToken.None));
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData("application/pdf", true)]
    [InlineData("audio/mpeg", false)]
    [InlineData("video/*", false)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public async Task GatherSkipsIneligibleFilesBeforeMakingRequests(string? contentType, bool direct)
    {
        var http = new StubMetadataHttpClient("");
        var target = direct ? new MetadataGatheringInput { Path = "https://www.imdb.com/title/tt0133093/" } : new MetadataGatheringInput();
        var properties = new Dictionary<string, object>();
        if (contentType is not null) properties["ContentType"] = contentType;

        var result = await Assert.ThrowsAsync<VideoMimeTypeRequiredException>(() =>
            new ImdbMetadataPlugin(http, new RecordingTranslationService()).GatherAsync(target, properties, CancellationToken.None));
        Assert.Null(result.SourceUrl);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public void ReadsJsonLdFacts()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title.html"), facts);

        Assert.Equal("The Matrix", facts["Title"]);
        Assert.Equal("Action|Sci-Fi", facts["Genre"]);
        Assert.Equal("1999", facts["Year"]);
        Assert.Equal("2 h 11 min", facts["Runtime"]);
        Assert.Equal("Lana Wachowski|Lilly Wachowski", facts["Director"]);
        Assert.Contains("Keanu Reeves", facts["Cast"]);
        Assert.Equal("8.7/10", facts["Rating"]);
        Assert.Equal("Matrix", facts["OriginalTitle"]);
    }

    [Fact]
    public void MovieFactsTakePrecedenceOverEarlierWebPageFacts()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title-mixed-graph.html"), facts);

        Assert.Equal("Film Title", facts["Title"]);
        Assert.Equal("Film plot", facts["Plot"]);
        Assert.Equal("2024", facts["Year"]);
        Assert.Equal("Drama", facts["Genre"]);
    }

    [Fact]
    public void ParseNeverOverwritesAnExistingFact()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = "Existing"
        };

        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title.html"), facts);

        Assert.Equal("Existing", facts["Title"]);
    }

    [Fact]
    public void GarbageBodyProducesNoFacts()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Plugin().Parse("<<<not html>>>", facts);

        Assert.Empty(facts.Keys);
    }

    [Theory]
    [InlineData("https://imdb.com/title/tt0133093/")]
    [InlineData("https://WWW.IMDB.COM/title/tt0133093/")]
    public void UsesAnExplicitTitleUrl(string url)
    {
        Assert.Equal(url, Plugin().ResolveUrl(new MetadataGatheringInput { Path = url }));
    }

    [Theory]
    [InlineData("tt0133093")]
    [InlineData("0133093")]
    [InlineData("133093")]
    public async Task StoredIdWithTitleFetchesOnlyTheExactDetailPage(string id)
    {
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var request = new MetadataGatheringInput();
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["ImdbId"] = id;
        properties["Title"] = "The Matrix";

        var result = await new ImdbMetadataPlugin(http, new RecordingTranslationService()).GatherAsync(request, properties, CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Equal(detailUrl, Assert.Single(http.Requested));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("tt")]
    [InlineData("tt0000000")]
    [InlineData("tt0133093/other")]
    public void AbsentOrMalformedStoredIdFallsBackToTheSearchPage(string? id)
    {
        var request = new MetadataGatheringInput();
        var properties = new Dictionary<string, string> { ["Title"] = "The Matrix" };
        if (id is not null) properties["ImdbId"] = id;

        Assert.Equal("https://www.imdb.com/find/?q=The%20Matrix&s=tt", Plugin().ResolveUrl(request, properties));
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Example")]
    [InlineData("https://fakeimdb.com/title/tt0133093/")]
    [InlineData("https://imdb.com.example.org/title/tt0133093/")]
    [InlineData("ftp://www.imdb.com/title/tt0133093/")]
    public void UnsupportedUrlWithoutAQueryResolvesNothing(string url)
    {
        Assert.Null(Plugin().ResolveUrl(new MetadataGatheringInput { Path = url }));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var plugin = new ImdbMetadataPlugin(http, new RecordingTranslationService());
        var request = new MetadataGatheringInput { Path = "https://www.imdb.com/title/tt0133093/" };

        var properties = OnlineMetadataTestRequest.VideoProperties();
        var result = await plugin.GatherAsync(request, properties, CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Equal("imdb", result.SourceId);
        Assert.Equal(request.Path, result.SourceUrl);
        Assert.Equal(request.Path, http.Requested.Single());
        Assert.Equal("The Matrix", Assert.IsType<string>(properties["Title"]));
    }

    [Fact]
    public async Task FetchFailsWhenTheDetailPageProvidesNoFacts()
    {
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var plugin = Plugin("<html><body></body></html>");

        var result = await Assert.ThrowsAsync<MissingDetailFactsException>(() =>
            plugin.GatherAsync(new MetadataGatheringInput { Path = detailUrl },
            OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None));
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Contains("did not provide metadata facts", result.Message);
    }

    [Fact]
    public async Task TitleSearch_FetchesTheUniqueDetailPage()
    {
        const string searchUrl = "https://www.imdb.com/find/?q=The%20Matrix&s=tt";
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var http = new StubMetadataHttpClient(url => url switch
        {
            searchUrl => OnlineMetadataFixtures.Read("imdb-search.html"),
            detailUrl => OnlineMetadataFixtures.Read("imdb-title.html"),
            _ => null
        });
        IMetadataGathererCapability plugin = new ImdbMetadataPlugin(http, new RecordingTranslationService());

        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["Title"] = "The Matrix";
        var result = await plugin.GatherAsync(new MetadataGatheringInput(),
            properties, CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Equal("The Matrix", Assert.IsType<string>(properties["Title"]));
        Assert.Equal([searchUrl, detailUrl], http.Requested);
    }

    [Theory]
    [InlineData("The Matrix", true)]
    [InlineData("Unmatched Title", false)]
    public async Task TitleSearch_FailsWithoutAUniqueExactMatch(string query, bool ambiguous)
    {
        var body = OnlineMetadataFixtures.Read("imdb-search.html");
        if (ambiguous)
        {
            body = body.Replace("</body>", """
                <a href="/title/tt9999999/">The Matrix</a>
                </body>
                """);
        }
        var http = new StubMetadataHttpClient(body);
        var plugin = new ImdbMetadataPlugin(http, new RecordingTranslationService());

        var result = await Assert.ThrowsAsync<NoUniqueTitleMatchException>(() =>
            plugin.GatherAsync(new MetadataGatheringInput(), VideoPropertiesWithTitle(query), CancellationToken.None));
        Assert.Single(http.Requested);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task GatherReportsAnEmptyAcceptedResponse(bool useStoredId, bool emptyDetailAfterSearch)
    {
        const string searchUrl = "https://www.imdb.com/find/?q=The%20Matrix&s=tt";
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var http = new StubMetadataHttpClient(
            url => emptyDetailAfterSearch && url == searchUrl
                ? OnlineMetadataFixtures.Read("imdb-search.html")
                : "",
            HttpStatusCode.Accepted);
        var plugin = new ImdbMetadataPlugin(http, new RecordingTranslationService());
        var properties = VideoPropertiesWithTitle("The Matrix");
        if (useStoredId)
            properties["ImdbId"] = "tt0133093";
        var originalProperties = properties.ToArray();

        var failure = await Assert.ThrowsAsync<EmptyProviderResponseException>(() =>
            plugin.GatherAsync(new MetadataGatheringInput(), properties, CancellationToken.None));

        var failedUrl = useStoredId || emptyDetailAfterSearch ? detailUrl : searchUrl;
        Assert.Equal(failedUrl, failure.SourceUrl);
        Assert.Equal(emptyDetailAfterSearch ? [searchUrl, detailUrl] : [failedUrl], http.Requested);
        Assert.Equal(originalProperties, properties.ToArray());
    }

    [Fact]
    public async Task SuggestionsReportAnEmptyAcceptedResponse()
    {
        const string searchUrl = "https://www.imdb.com/find/?q=The%20Matrix&s=tt";
        var http = new StubMetadataHttpClient(_ => "", HttpStatusCode.Accepted);
        var plugin = new ImdbMetadataPlugin(http, new RecordingTranslationService());

        var failure = await Assert.ThrowsAsync<EmptyProviderResponseException>(() =>
            plugin.SuggestAsync("The Matrix.mkv", new Dictionary<string, string>(), CancellationToken.None));

        Assert.Equal(searchUrl, failure.SourceUrl);
        Assert.Equal(searchUrl, Assert.Single(http.Requested));
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await Assert.ThrowsAsync<LookupRequestFailedException>(() =>
            new ImdbMetadataPlugin(new StubMetadataHttpClient(_ => null!), new RecordingTranslationService())
                .GatherAsync(new MetadataGatheringInput(), VideoPropertiesWithTitle("The Matrix"), CancellationToken.None));
        Assert.Contains("HttpRequestException", result.Message);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var plugin = OnlineMetadataDiscovery.Discover<ImdbMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = new MetadataGatheringInput { Path = "https://www.imdb.com/title/tt0133093/" };

        var properties = OnlineMetadataTestRequest.VideoProperties();
        var result = await plugin.GatherAsync(request, properties, cancellation.Token);

        Assert.False(result.Skipped);
        Assert.Equal("The Matrix", Assert.IsType<string>(properties["Title"]));
        var sent = Assert.Single(http.Requests);
        Assert.Equal("https://www.imdb.com/title/tt0133093/", sent.Uri?.AbsoluteUri);
        Assert.Equal(System.Net.Http.HttpMethod.Get, sent.Method);
        Assert.Equal(TimeSpan.Zero, sent.Interval);
        Assert.Equal(cancellation.Token, sent.Token);
    }

    [Fact]
    public void AssemblyIsDiscoveredAsAnOnlineMetadataSource()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(ImdbMetadataPlugin).Assembly);

        Assert.Equal("skycd.metadata-imdb", plugin.Id);
        var capability = Assert.IsType<ImdbMetadataPlugin>(
            Assert.Single(plugin.Capabilities.OfType<IMetadataGathererCapability>()));
        Assert.Equal("imdb", capability.SourceId);
        Assert.Contains("imdb.com", capability.KnownHosts);
    }

    private static Dictionary<string, object> VideoPropertiesWithTitle(string title)
    {
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["Title"] = title;
        return properties;
    }
}
