using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using SkyCD.Plugin.Metadata.Imdb.Exceptions;
using SkyCD.Plugin.Metadata.Imdb.Models;

namespace SkyCD.Plugin.Metadata.Imdb.Sources;

internal sealed class ImdbDataset(string directory)
{
    private const string BasicsHeader =
        "tconst\ttitleType\tprimaryTitle\toriginalTitle\tisAdult\tstartYear\tendYear\truntimeMinutes\tgenres";
    private const string RatingsHeader = "tconst\taverageRating\tnumVotes";

    internal List<ImdbTitle> FindTitles(string? id, string title, string? year, CancellationToken cancellationToken)
    {
        var identifier = id is null ? null : "tt" + id;
        var matches = new List<ImdbTitle>();
        try
        {
            using var reader = Open("title.basics.tsv.gz", BasicsHeader);
            Span<Range> fields = stackalloc Range[9];
            while (reader.ReadLine() is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = line.AsSpan();
                var firstTab = row.IndexOf('\t');
                if (firstTab < 0 || (identifier is not null && !row[..firstTab].SequenceEqual(identifier)))
                    continue;

                if (row.Split(fields, '\t') != fields.Length || firstTab <= 2 || !row.StartsWith("tt"))
                    continue;

                var primaryTitle = row[fields[2]];
                var originalTitle = row[fields[3]];
                var startYear = row[fields[5]];
                if (identifier is null && ((!primaryTitle.Equals(title, StringComparison.OrdinalIgnoreCase) &&
                    !originalTitle.Equals(title, StringComparison.OrdinalIgnoreCase)) ||
                    (year is not null && !startYear.SequenceEqual(year))))
                    continue;

                matches.Add(new ImdbTitle(row[2..firstTab].ToString(), primaryTitle.ToString(),
                    originalTitle.ToString(), row[fields[1]].ToString(), startYear.ToString(),
                    row[fields[7]].ToString(), row[fields[8]].ToString()));

                if (identifier is not null)
                    break;
            }

            return matches;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new DatasetUnavailableException(exception);
        }
    }

    internal string? FindRating(string id, CancellationToken cancellationToken)
    {
        var identifier = "tt" + id;
        try
        {
            using var reader = Open("title.ratings.tsv.gz", RatingsHeader);
            while (reader.ReadLine() is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = line.AsSpan();
                var firstTab = row.IndexOf('\t');
                if (firstTab < 0 || !row[..firstTab].SequenceEqual(identifier))
                    continue;

                var ratingAndVotes = row[(firstTab + 1)..];
                var nextTab = ratingAndVotes.IndexOf('\t');
                return nextTab > 0 ? ratingAndVotes[..nextTab].ToString() : null;
            }

            return null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new DatasetUnavailableException(exception);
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
