using SkyCD.Plugin.Metadata.Imdb.Models;
using SkyCD.SDK.Database.Collections;
using SkyCD.SDK.Database.PluginData;
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Metadata.Imdb.Sources;

internal sealed class ImdbIndex(IPluginDatabaseService storage)
{
    private const int BatchSize = 1000;
    private const int ShardCount = 16;
    private const string ActiveId = "active";
    private static readonly object SnapshotGate = new();
    private IPluginCollection<ImdbSnapshot, string> Snapshots => storage.GetCollection<ImdbSnapshot, string>("imdb_snapshot");

    internal ImdbSnapshot? ReadSnapshot() => Snapshots.FindById(ActiveId);

    internal List<ImdbTitle>? FindTitles(string? id, string title, string? year, CancellationToken cancellationToken)
    {
        lock (SnapshotGate)
        {
            if (ReadSnapshot() is not { } snapshot)
                return null;

            var titles = Titles(snapshot.Slot);
            if (id is not null)
                return titles.FindById(id) is { } exact ? [exact] : [];

            var names = Names(snapshot.Slot);
            var key = TitleKey(title);
            var ids = new List<string>();
            for (var shard = 0; shard < ShardCount; shard++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (names.FindById($"{key}-{shard}") is { } bucket)
                    ids.AddRange(bucket.TitleIds);
            }

            var matches = new List<ImdbTitle>();
            foreach (var matchId in ids.Order(StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (titles.FindById(matchId) is { } match && (year is null || match.Year == year))
                    matches.Add(match);
            }

            return matches;
        }
    }

    internal async Task<DateTimeOffset> ReplaceAsync(ImdbDataset dataset, string version, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        // The refresh file lock serializes writers. Readers finish using the previous slot before it can be reused.
        var slot = ReadSnapshot()?.Slot == "a" ? "b" : "a";
        var titles = Titles(slot);
        var names = Names(slot);
        await EmptyAsync(titles, cancellationToken).ConfigureAwait(false);
        await EmptyAsync(names, cancellationToken).ConfigureAwait(false);

        var imported = false;
        foreach (var rows in dataset.ReadTitles(cancellationToken).Chunk(BatchSize))
        {
            await WriteBatchAsync(titles, () =>
            {
                var buckets = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (var row in rows)
                {
                    titles.Add(row);
                    var primary = TitleKey(row.Title);
                    AddName(primary, row.Id);
                    var original = TitleKey(row.OriginalTitle);
                    if (row.OriginalTitle != @"\N" && original != primary)
                        AddName(original, row.Id);
                }

                foreach (var (key, ids) in buckets)
                {
                    var existing = names.FindById(key);
                    names[key] = new ImdbNameBucket(key,
                        existing is null ? ids.ToArray() : [.. existing.TitleIds, .. ids]);
                }

                void AddName(string key, string id)
                {
                    var shard = int.Parse(id.AsSpan(Math.Max(0, id.Length - 4)),
                        CultureInfo.InvariantCulture) % ShardCount;
                    var bucket = $"{key}-{shard}";
                    if (!buckets.TryGetValue(bucket, out var ids))
                        buckets[bucket] = ids = [];
                    ids.Add(id);
                }
            }, cancellationToken).ConfigureAwait(false);
            imported = true;
        }

        if (!imported)
            throw new InvalidDataException("IMDb title dataset contains no valid titles.");

        foreach (var rows in dataset.ReadRatings(cancellationToken).Chunk(BatchSize))
        {
            await WriteBatchAsync(titles, () =>
            {
                foreach (var (id, rating) in rows)
                {
                    if (titles.FindById(id) is { } title)
                        titles[id] = title with { Rating = rating };
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        if (version.StartsWith("local:", StringComparison.Ordinal) && dataset.LocalVersion() != version)
            throw new InvalidDataException("IMDb dataset files changed during import.");

        lock (SnapshotGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var importedAt = clock.GetUtcNow();
            Snapshots[ActiveId] = new ImdbSnapshot(ActiveId, slot, version, importedAt);
            return importedAt;
        }
    }

    private IPluginCollection<ImdbTitle, string> Titles(string slot) =>
        storage.GetCollection<ImdbTitle, string>($"imdb_titles_{slot}");

    private IPluginCollection<ImdbNameBucket, string> Names(string slot) =>
        storage.GetCollection<ImdbNameBucket, string>($"imdb_names_{slot}");

    private static string TitleKey(string title) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(title.ToUpperInvariant())));

    private static Task WriteBatchAsync<T>(IPluginCollection<T, string> table, Action write, CancellationToken token)
        where T : class, IModel<string> =>
        table.InTransactionAsync(cancellationToken =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            write();
            return Task.FromResult(true);
        }, cancellationToken: token);

    private static async Task EmptyAsync<T>(IPluginCollection<T, string> table, CancellationToken token)
        where T : class, IModel<string>
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var batch = table.Take(BatchSize).ToList();
            if (batch.Count == 0)
                return;

            await WriteBatchAsync(table, () =>
            {
                foreach (var row in batch)
                    table.Remove(row);
            }, token).ConfigureAwait(false);
        }
    }
}
