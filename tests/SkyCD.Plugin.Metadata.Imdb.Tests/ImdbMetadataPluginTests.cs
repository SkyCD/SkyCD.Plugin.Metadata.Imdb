using SkyCD.Plugin.Metadata.Imdb.Exceptions;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private ImdbMetadataPlugin Plugin() => new(new RecordingTranslationService(), directory);

    private static Dictionary<string, object> VideoProperties() => new() { ["ContentType"] = "video/mp4" };

    private void WriteDataset(string name, string body)
    {
        using var file = File.Create(Path.Combine(directory, name));
        using var writer = new StreamWriter(new GZipStream(file, CompressionMode.Compress));
        writer.Write(body);
    }
}
