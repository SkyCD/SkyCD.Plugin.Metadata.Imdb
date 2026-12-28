using Microsoft.Data.Sqlite;
using SkyCD.Plugin.Metadata.Imdb.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace SkyCD.Plugin.Metadata.Imdb.Sources;

internal sealed class ImdbIndex(string directory)
{
    private static readonly object SnapshotGate = new();
    private string PathToIndex => Path.Combine(directory, "imdb-index-v1.sqlite");

    internal (string Version, DateTimeOffset ImportedAt)? ReadSnapshot()
    {
        lock (SnapshotGate)
        {
            if (!File.Exists(PathToIndex))
                return null;

            using var connection = Open(PathToIndex, SqliteOpenMode.ReadOnly);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT version, imported_at FROM snapshot";
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? (reader.GetString(0), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(1)))
                : null;
        }
    }

    internal List<ImdbTitle>? FindTitles(string? id, string title, string? year, CancellationToken cancellationToken)
    {
        lock (SnapshotGate)
        {
            if (!File.Exists(PathToIndex))
                return null;

            using var connection = Open(PathToIndex, SqliteOpenMode.ReadOnly);
            using var command = connection.CreateCommand();
            const string projection =
                "SELECT titles.id, title, original_title, kind, year, runtime, genres, rating FROM titles ";
            command.CommandText = projection + (id is not null
                ? "WHERE titles.id = $id"
                : """
                  JOIN title_names ON title_names.id = titles.id
                  WHERE title_names.name = $title AND ($year IS NULL OR year = $year)
                  ORDER BY title_names.id
                  """);
            if (id is not null)
                command.Parameters.AddWithValue("$id", id);
            else
            {
                command.Parameters.AddWithValue("$title", title.ToUpperInvariant());
                command.Parameters.AddWithValue("$year", (object?)year ?? DBNull.Value);
            }

            var matches = new List<ImdbTitle>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                matches.Add(new ImdbTitle(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                    reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7)));
            }

            return matches;
        }
    }

    internal DateTimeOffset Replace(ImdbDataset dataset, string stagingPath, string version, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        DateTimeOffset importedAt;
        using (var connection = Open(stagingPath, SqliteOpenMode.ReadWriteCreate))
        {
            using (var settings = connection.CreateCommand())
            {
                // An interrupted staged import is discarded. The active database is read-only.
                settings.CommandText = "PRAGMA journal_mode = OFF; PRAGMA cache_size = -65536;";
                settings.ExecuteNonQuery();
            }

            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                CREATE TABLE titles (
                    id TEXT PRIMARY KEY, title TEXT NOT NULL,
                    original_title TEXT NOT NULL, kind TEXT NOT NULL, year TEXT NOT NULL,
                    runtime TEXT NOT NULL, genres TEXT NOT NULL, rating TEXT
                ) WITHOUT ROWID;
                CREATE TABLE title_names (
                    name TEXT NOT NULL, id TEXT NOT NULL, PRIMARY KEY (name, id)
                ) WITHOUT ROWID;
                CREATE TABLE snapshot (version TEXT NOT NULL, imported_at INTEGER NOT NULL);
                """;
            command.ExecuteNonQuery();

            WriteTitles(connection, transaction, dataset, cancellationToken);
            WriteRatings(connection, transaction, dataset, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            importedAt = clock.GetUtcNow();
            command.CommandText = "INSERT INTO snapshot VALUES ($version, $importedAt)";
            command.Parameters.AddWithValue("$version", version);
            command.Parameters.AddWithValue("$importedAt", importedAt.ToUnixTimeSeconds());
            command.ExecuteNonQuery();
            transaction.Commit();
        }

        if (version.StartsWith("local:", StringComparison.Ordinal) && dataset.LocalVersion() != version)
            throw new InvalidDataException("IMDb dataset files changed during import.");

        lock (SnapshotGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(stagingPath, PathToIndex, overwrite: true);
        }

        return importedAt;
    }

    private static void WriteTitles(SqliteConnection connection, SqliteTransaction transaction,
        ImdbDataset dataset, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO titles VALUES ($id, $title, $original, $type, $year, $runtime, $genres, NULL);
            INSERT INTO title_names VALUES ($titleKey, $id);
            INSERT INTO title_names SELECT $originalKey, $id
                WHERE $originalKey <> $titleKey AND $originalKey <> '\N';
            """;
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var title = command.Parameters.Add("$title", SqliteType.Text);
        var original = command.Parameters.Add("$original", SqliteType.Text);
        var type = command.Parameters.Add("$type", SqliteType.Text);
        var year = command.Parameters.Add("$year", SqliteType.Text);
        var runtime = command.Parameters.Add("$runtime", SqliteType.Text);
        var genres = command.Parameters.Add("$genres", SqliteType.Text);
        var titleKey = command.Parameters.Add("$titleKey", SqliteType.Text);
        var originalKey = command.Parameters.Add("$originalKey", SqliteType.Text);
        command.Prepare();

        var count = 0;
        foreach (var row in dataset.ReadTitles(cancellationToken))
        {
            id.Value = row.Id;
            title.Value = row.Title;
            original.Value = row.OriginalTitle;
            type.Value = row.Type;
            year.Value = row.Year;
            runtime.Value = row.RuntimeMinutes;
            genres.Value = row.Genres;
            titleKey.Value = row.Title.ToUpperInvariant();
            originalKey.Value = row.OriginalTitle.ToUpperInvariant();
            command.ExecuteNonQuery();
            count++;
        }

        if (count == 0)
            throw new InvalidDataException("IMDb title dataset contains no valid titles.");
    }

    private static void WriteRatings(SqliteConnection connection, SqliteTransaction transaction,
        ImdbDataset dataset, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE titles SET rating = $rating WHERE id = $id";
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var rating = command.Parameters.Add("$rating", SqliteType.Text);
        command.Prepare();

        foreach (var row in dataset.ReadRatings(cancellationToken))
        {
            id.Value = row.Id;
            rating.Value = row.Rating;
            command.ExecuteNonQuery();
        }
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false
        }.ToString());

        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
