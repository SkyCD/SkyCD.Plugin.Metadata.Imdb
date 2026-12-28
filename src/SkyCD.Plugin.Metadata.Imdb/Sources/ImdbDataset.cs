using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using SkyCD.Plugin.Metadata.Imdb.Exceptions;
using SkyCD.Plugin.Metadata.Imdb.Models;

namespace SkyCD.Plugin.Metadata.Imdb.Sources;

internal sealed class ImdbDataset(string directory)
{
    internal const string BasicsFile = "title.basics.tsv.gz";
    internal const string RatingsFile = "title.ratings.tsv.gz";

    private const string BasicsHeader =
        "tconst\ttitleType\tprimaryTitle\toriginalTitle\tisAdult\tstartYear\tendYear\truntimeMinutes\tgenres";
    private const string RatingsHeader = "tconst\taverageRating\tnumVotes";

    internal List<ImdbTitle> FindTitles(string? id, string title, string? year, CancellationToken cancellationToken)
    {
        try
        {
            var matches = ReadTitles(cancellationToken, id, title, year);
            return (id is null ? matches : matches.Take(1)).ToList();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new DatasetUnavailableException(exception);
        }
    }

    internal string? FindRating(string id, CancellationToken cancellationToken)
    {
        try
        {
            return ReadRatings(cancellationToken, id).FirstOrDefault().Rating;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new DatasetUnavailableException(exception);
        }
    }

    internal IEnumerable<ImdbTitle> ReadTitles(CancellationToken cancellationToken, string? id = null,
        string? title = null, string? year = null)
    {
        var identifier = id is null ? null : "tt" + id;
        using var reader = Open(BasicsFile, BasicsHeader);
        while (reader.ReadLine() is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ParseTitle(line, identifier, title, year) is { } match)
                yield return match;
        }
    }

    internal IEnumerable<(string Id, string? Rating)> ReadRatings(CancellationToken cancellationToken, string? id = null)
    {
        var identifier = id is null ? null : "tt" + id;
        using var reader = OpenOptionalRatings();
        if (reader is null)
            yield break;

        while (reader.ReadLine() is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var firstTab = line.IndexOf('\t');
            if (firstTab <= 2 || !line.StartsWith("tt", StringComparison.Ordinal) ||
                (identifier is not null && !line.AsSpan(0, firstTab).SequenceEqual(identifier)))
                continue;

            var secondTab = line.IndexOf('\t', firstTab + 1);
            if (secondTab > firstTab + 1)
                yield return (line[2..firstTab], line[(firstTab + 1)..secondTab]);
        }
    }

    internal string? LocalVersion()
    {
        var basics = new FileInfo(Path.Combine(directory, BasicsFile));
        var ratings = new FileInfo(Path.Combine(directory, RatingsFile));
        return basics.Exists ? $"local:{Stamp(basics)}:{Stamp(ratings)}" : null;

        static string Stamp(FileInfo file) => file.Exists ? $"{file.Length}-{file.LastWriteTimeUtc.Ticks}" : "";
    }

    private static ImdbTitle? ParseTitle(ReadOnlySpan<char> row, string? identifier, string? title, string? year)
    {
        var firstTab = row.IndexOf('\t');
        if (firstTab <= 2 || !row.StartsWith("tt") ||
            (identifier is not null && !row[..firstTab].SequenceEqual(identifier)))
            return null;

        Span<Range> fields = stackalloc Range[9];
        if (row.Split(fields, '\t') != fields.Length)
            return null;

        var primaryTitle = row[fields[2]];
        var originalTitle = row[fields[3]];
        var startYear = row[fields[5]];
        if (identifier is null && title is not null &&
            ((!primaryTitle.Equals(title, StringComparison.OrdinalIgnoreCase) &&
              !originalTitle.Equals(title, StringComparison.OrdinalIgnoreCase)) ||
             (year is not null && !startYear.SequenceEqual(year))))
            return null;

        return new ImdbTitle(row[2..firstTab].ToString(), primaryTitle.ToString(), originalTitle.ToString(),
            row[fields[1]].ToString(), startYear.ToString(), row[fields[7]].ToString(), row[fields[8]].ToString());
    }

    private StreamReader? OpenOptionalRatings()
    {
        try
        {
            return Open(RatingsFile, RatingsHeader);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private StreamReader Open(string fileName, string expectedHeader)
    {
        var file = File.OpenRead(Path.Combine(directory, fileName));
        var reader = new StreamReader(new GZipStream(file, CompressionMode.Decompress));
        try
        {
            if (reader.ReadLine() != expectedHeader)
                throw new InvalidDataException($"Unexpected header in {fileName}.");

            return reader;
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }
}
