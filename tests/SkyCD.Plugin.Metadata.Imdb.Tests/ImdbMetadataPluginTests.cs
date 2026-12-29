using SkyCD.Plugin.Metadata.Imdb.Exceptions;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.Plugin.Metadata.Imdb.Sources;
using SkyCD.SDK.Networking;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SkyCD.Plugin.Metadata.Imdb.Tests;

public sealed class ImdbMetadataPluginTests : IDisposable
{
    private const string MatrixUrl = "https://www.imdb.com/title/tt0133093/";
    private readonly string directory = Path.Combine(AppContext.BaseDirectory, $"imdb-{Guid.NewGuid():N}");

    public ImdbMetadataPluginTests()
    {
        Directory.CreateDirectory(directory);
        WriteDataset("title.basics.tsv.gz",
            "tconst\ttitleType\tprimaryTitle\toriginalTitle\tisAdult\tstartYear\tendYear\truntimeMinutes\tgenres\n" +
            "tt0133093\tmovie\tThe Matrix\tThe Matrix\t0\t1999\t\\N\t136\tAction,Sci-Fi\n" +
            "tt0084787\tmovie\tThe Thing\tThe Thing\t0\t1982\t\\N\t109\tHorror\n" +
            "tt0905372\tmovie\tThe Thing\tThe Thing\t0\t2011\t\\N\t103\tHorror\n" +
            "tt0000123\tshort\tExample\tOriginal Example\t0\t\\N\t\\N\t\\N\t\\N\n");
        WriteDataset("title.ratings.tsv.gz", "tconst\taverageRating\tnumVotes\ntt0133093\t8.7\t1234\n");
    }

    [Fact]
    public async Task FilenameTitleAndYearFindTheSameRecordAsAStoredId()
    {
        var plugin = Plugin();
        var candidates = await plugin.SuggestAsync("The Matrix (1999).mkv",
            new Dictionary<string, string>(), CancellationToken.None);
        var candidate = Assert.Single(candidates);
        Assert.Equal("0133093", candidate.ProviderId);
        Assert.True(candidate.IsExactTitleMatch);
        Assert.Contains("1999", candidate.Details);

        using var input = new MetadataGatheringInput { MimeType = "video/mp4" };
        var properties = new Dictionary<string, object> { ["ImdbId"] = candidate.ProviderId, ["FileName"] = "file.mkv" };
        var result = await plugin.GatherAsync(input, properties, CancellationToken.None);

        Assert.False(result.Skipped);
        Assert.Equal("imdb", result.SourceId);
        Assert.Equal(MatrixUrl, result.SourceUrl);
        Assert.Equal("The Matrix", properties["Title"]);
        Assert.Equal("1999", properties["Year"]);
        Assert.Equal("2 h 16 min", properties["Runtime"]);
        Assert.Equal("Action|Sci-Fi", properties["Genre"]);
        Assert.Equal("8.7/10", properties["Rating"]);
    }

    [Theory]
    [InlineData("ImdbId", "123")]
    [InlineData("ScannedImdbId", "tt0000123")]
    [InlineData("SeriesImdbId", "0000123")]
    public async Task ExistingIdsStillResolve(string key, string id)
    {
        using var input = new MetadataGatheringInput();
        var properties = VideoProperties();
        properties["FileName"] = "unidentified.mkv";
        properties[key] = id;

        var result = await Plugin().GatherAsync(input, properties, CancellationToken.None);

        Assert.Equal("https://www.imdb.com/title/tt0000123/", result.SourceUrl);
        Assert.Equal("Example", properties["Title"]);
        Assert.Equal("Original Example", properties["OriginalTitle"]);
        Assert.False(properties.ContainsKey("Year"));
        Assert.False(properties.ContainsKey("Runtime"));
        Assert.False(properties.ContainsKey("Genre"));
        Assert.False(properties.ContainsKey("Rating"));
    }

    [Theory]
    [InlineData("https://www.imdb.com/title/tt0133093/?ref_=test")]
    [InlineData("https://imdb.com/title/tt0133093/")]
    public async Task DirectUrlsResolveWithoutTheOptionalRatingsFile(string url)
    {
        File.Delete(Path.Combine(directory, "title.ratings.tsv.gz"));
        using var input = new MetadataGatheringInput { Path = url };
        var properties = VideoProperties();
        var result = await Plugin().GatherAsync(input, properties, CancellationToken.None);

        Assert.Equal(MatrixUrl, result.SourceUrl);
        Assert.Equal("The Matrix", properties["Title"]);
        Assert.False(properties.ContainsKey("Rating"));
    }

    [Fact]
    public async Task SameTitleSuggestionsStaySeparateAndYearCanDisambiguate()
    {
        var plugin = Plugin();
        var properties = new Dictionary<string, string>();
        var candidates = await plugin.SuggestAsync("The Thing.mkv", properties, CancellationToken.None);
        Assert.Equal(["0084787", "0905372"], candidates.Select(candidate => candidate.ProviderId));

        using var input = new MetadataGatheringInput();
        var facts = VideoProperties();
        facts["Title"] = "The Thing (1982)";
        var result = await plugin.GatherAsync(input, facts, CancellationToken.None);
        Assert.Equal("https://www.imdb.com/title/tt0084787/", result.SourceUrl);
    }

    [Theory]
    [InlineData("The Thing")]
    [InlineData("Nonexistent title")]
    public async Task GatherRejectsAmbiguousAndUnmatchedTitles(string title)
    {
        using var input = new MetadataGatheringInput();
        var properties = VideoProperties();
        properties["Title"] = title;
        await Assert.ThrowsAsync<NoUniqueTitleMatchException>(() =>
            Plugin().GatherAsync(input, properties, CancellationToken.None));
        Assert.Equal(title, properties["Title"]);
    }

    [Fact]
    public async Task MissingIdDoesNotFallBackToAnUnrelatedTitleMatch()
    {
        using var input = new MetadataGatheringInput();
        var properties = VideoProperties();
        properties["Title"] = "The Matrix";
        properties["ImdbId"] = "999999999";
        await Assert.ThrowsAsync<TitleIdNotFoundException>(() =>
            Plugin().GatherAsync(input, properties, CancellationToken.None));
        Assert.False(properties.ContainsKey("Year"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrInvalidDatasetIsReportedSeparatelyFromNoMatch(bool invalidHeader)
    {
        if (invalidHeader)
            WriteDataset("title.basics.tsv.gz", "Unexpected header");
        else
            File.Delete(Path.Combine(directory, "title.basics.tsv.gz"));

        var plugin = Plugin();
        using var input = new MetadataGatheringInput { Path = MatrixUrl };
        var properties = VideoProperties();
        await Assert.ThrowsAsync<DatasetUnavailableException>(() =>
            plugin.GatherAsync(input, properties, CancellationToken.None));
        await Assert.ThrowsAsync<DatasetUnavailableException>(() =>
            plugin.SuggestAsync("The Matrix.mkv", new Dictionary<string, string>(), CancellationToken.None));
        Assert.Single(properties);
    }

    [Theory]
    [InlineData("ftp://www.imdb.com/title/tt0133093/")]
    [InlineData("https://imdb.com.invalid/title/tt0133093/")]
    [InlineData("https://www.imdb.com/title/tt0133093/reviews")]
    public async Task RejectsUnsupportedDetailUrls(string url)
    {
        using var input = new MetadataGatheringInput { Path = url };
        await Assert.ThrowsAsync<UnsupportedLookupException>(() =>
            Plugin().GatherAsync(input, VideoProperties(), CancellationToken.None));
    }

    [Fact]
    public async Task CatalogGatherRequiresAConfirmedId()
    {
        using var input = new MetadataGatheringInput();
        var properties = VideoProperties();
        properties["FileName"] = "The Matrix.mkv";
        properties["Title"] = "The Matrix";
        await Assert.ThrowsAsync<UnsupportedLookupException>(() =>
            Plugin().GatherAsync(input, properties, CancellationToken.None));
    }

    [Theory]
    [InlineData("audio/mpeg")]
    [InlineData("video/*")]
    [InlineData(null)]
    public async Task GatherRequiresAVideoMimeType(string? mimeType)
    {
        using var input = new MetadataGatheringInput { Path = MatrixUrl, MimeType = mimeType };
        await Assert.ThrowsAsync<VideoMimeTypeRequiredException>(() =>
            Plugin().GatherAsync(input, new Dictionary<string, object>(), CancellationToken.None));
    }

    [Fact]
    public async Task CancellationPreservesCatalogProperties()
    {
        using var input = new MetadataGatheringInput { Path = MatrixUrl };
        var properties = VideoProperties();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Plugin().GatherAsync(input, properties, new CancellationToken(canceled: true)));
        Assert.Single(properties);
    }

    [Fact]
    public async Task LocalImportIsReusableAfterTheDownloadsAreRemoved()
    {
        var http = new DatasetHttpClient(_ => throw new InvalidOperationException("Unexpected network request"));
        var database = new ImdbSettingsDatabase();
        var plugin = new ImdbMetadataPlugin(new RecordingTranslationService(), database, directory);
        var refresh = new ImdbRefreshTask(http, new OnlineNetwork(), database, directory);
        await refresh.RunAsync(CancellationToken.None);
        Assert.NotNull(database.Settings.Get().LastSuccessfulImportUtc);
        Assert.Null(await refresh.RefreshAsync(directory, null, CancellationToken.None));
        File.Delete(Path.Combine(directory, ImdbDataset.BasicsFile));
        File.Delete(Path.Combine(directory, ImdbDataset.RatingsFile));

        var candidates = await plugin.SuggestAsync("the matrix (1999).mkv",
            new Dictionary<string, string>(), CancellationToken.None);
        Assert.Equal("0133093", Assert.Single(candidates).ProviderId);
        Assert.Equal("0000123", Assert.Single(await plugin.SuggestAsync("Original Example.mkv",
            new Dictionary<string, string>(), CancellationToken.None)).ProviderId);

        using var input = new MetadataGatheringInput { Path = MatrixUrl };
        var facts = VideoProperties();
        await plugin.GatherAsync(input, facts, CancellationToken.None);
        Assert.Equal("8.7/10", facts["Rating"]);
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(30)]
    public async Task AFailedDownloadKeepsThePreviousSnapshotAndRefreshHonorsTheInterval(int days)
    {
        var interval = TimeSpan.FromDays(days);
        var http = new DatasetHttpClient(url => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(File.OpenRead(Path.Combine(directory, Path.GetFileName(url.AbsolutePath))))
        });
        var database = new ImdbSettingsDatabase();
        var refresh = new ImdbRefreshTask(http, new OnlineNetwork(), database);
        await refresh.RefreshAsync(directory, null, CancellationToken.None);
        http.ReturnUnavailable = true;

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            refresh.RefreshAsync(directory, interval, CancellationToken.None));

        var plugin = Plugin(database);
        var candidates = await plugin.SuggestAsync("The Matrix.mkv",
            new Dictionary<string, string>(), CancellationToken.None);
        Assert.Equal("0133093", Assert.Single(candidates).ProviderId);
        Assert.False(Directory.Exists(Path.Combine(directory, ".imdb-staging")));

        http.ReturnUnavailable = false;
        http.Requests.Clear();
        var clock = new RefreshClock();
        Assert.NotNull(await refresh.RefreshAsync(directory, interval, CancellationToken.None, clock));
        clock.UtcNow = clock.UtcNow.Add(interval).AddMinutes(-1);
        Assert.Null(await refresh.RefreshAsync(directory, interval, CancellationToken.None, clock));
        string[] datasetUrls =
        [
            "https://datasets.imdbws.com/title.basics.tsv.gz",
            "https://datasets.imdbws.com/title.ratings.tsv.gz"
        ];
        Assert.Equal(datasetUrls, http.Requests.Select(url => url.AbsoluteUri));

        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        WriteDataset(ImdbDataset.RatingsFile, "tconst\taverageRating\tnumVotes\ntt0133093\t8.6\t1235\n");
        Assert.NotNull(await refresh.RefreshAsync(directory, interval, CancellationToken.None, clock));
        Assert.Equal(datasetUrls.Concat(datasetUrls), http.Requests.Select(url => url.AbsoluteUri));

        using var input = new MetadataGatheringInput { Path = MatrixUrl };
        var facts = VideoProperties();
        await plugin.GatherAsync(input, facts, CancellationToken.None);
        Assert.Equal("8.6/10", facts["Rating"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnInvalidReplacementLeavesTheActiveSnapshotAvailable(bool truncateDownload)
    {
        var http = new DatasetHttpClient(_ => throw new InvalidOperationException("Unexpected network request"));
        var database = new ImdbSettingsDatabase();
        var refresh = new ImdbRefreshTask(http, new OnlineNetwork(), database);
        await refresh.RefreshAsync(directory, null, CancellationToken.None);
        if (truncateDownload)
        {
            using var compressed = File.OpenWrite(Path.Combine(directory, ImdbDataset.BasicsFile));
            compressed.SetLength(compressed.Length - 8);
        }
        else
            WriteDataset(ImdbDataset.BasicsFile, "Invalid header");

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            refresh.RefreshAsync(directory, null, CancellationToken.None));

        using var input = new MetadataGatheringInput { Path = MatrixUrl };
        var facts = VideoProperties();
        await Plugin(database).GatherAsync(input, facts, CancellationToken.None);
        Assert.Equal("The Matrix", facts["Title"]);
        Assert.Equal("8.7/10", facts["Rating"]);
    }

    private sealed class RefreshClock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    internal sealed class OnlineNetwork : INetworkAvailability
    {
        public bool IsOnline => true;
        public event EventHandler? ChangedState
        {
            add { }
            remove { }
        }
    }

    internal sealed class DatasetHttpClient(Func<Uri, HttpResponseMessage> respond) : IHttpClientService
    {
        public List<Uri> Requests { get; } = [];
        public bool ReturnUnavailable { get; set; }
        public bool WaitForCancellation { get; set; }
        public Task? BeforeResponse { get; set; }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
            TimeSpan minimumRequestInterval = default)
        {
            var url = request.RequestUri!;
            Requests.Add(url);
            if (WaitForCancellation)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            if (BeforeResponse is { } beforeResponse)
                await beforeResponse.WaitAsync(cancellationToken);

            return ReturnUnavailable ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : respond(url);
        }
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private ImdbMetadataPlugin Plugin(ImdbSettingsDatabase? database = null) =>
        new(new RecordingTranslationService(), database ?? new ImdbSettingsDatabase(), directory);

    private static Dictionary<string, object> VideoProperties() => new() { ["ContentType"] = "video/mp4" };

    private void WriteDataset(string name, string body)
    {
        using var file = File.Create(Path.Combine(directory, name));
        using var writer = new StreamWriter(new GZipStream(file, CompressionMode.Compress));
        writer.Write(body);
    }
}
