using SkyCD.Plugin.Metadata.Imdb.Configuration;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.Networking;
using SkyCD.SDK.Plugins;
using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Metadata.Imdb.Sources;

/// <summary>Builds and refreshes the local IMDb search index through the host's background scheduler.</summary>
public sealed class ImdbRefreshTask(
    IHttpClientService http,
    INetworkAvailability network,
    IPluginDatabaseService storage) : IBackgroundTask
{
    internal const string DailyRefreshVariable = "SKYCD_IMDB_DAILY_REFRESH";

    public int RescheduleInterval => 3600;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var settings = storage.GetSettingsCollection<ImdbRefreshSettings, string>();
        var configured = Environment.GetEnvironmentVariable(DailyRefreshVariable);
        var hasOverride = bool.TryParse(configured, out var enabled);
        var refresh = hasOverride ? enabled : settings.Get().DailyRefreshEnabled;
        var imported = await RefreshAsync(ImdbMetadataPlugin.ReadDatasetDirectory(), refresh, cancellationToken)
            .ConfigureAwait(false);
        var updated = settings.Get();
        if (imported is null && (!hasOverride || updated.DailyRefreshEnabled == enabled))
            return;

        if (hasOverride)
            updated.DailyRefreshEnabled = enabled;
        if (imported is { } timestamp)
            updated.LastSuccessfulImportUtc = timestamp.ToString("O", CultureInfo.InvariantCulture);
        settings.Save(updated);
    }

    internal async Task<DateTimeOffset?> RefreshAsync(string directory, bool dailyRefresh,
        CancellationToken cancellationToken, TimeProvider? clock = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var local = new ImdbDataset(directory);
        var localVersion = local.LocalVersion();
        var canDownload = dailyRefresh && network.IsOnline;
        if (localVersion is null && !canDownload)
            return null;

        Directory.CreateDirectory(directory);
        using var importLock = new FileStream(Path.Combine(directory, ".imdb-import.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        var index = new ImdbIndex(directory);
        var previous = index.ReadSnapshot();
        clock ??= TimeProvider.System;
        var download = canDownload && (previous is not { Version: "remote" } remote ||
            clock.GetUtcNow() - remote.ImportedAt >= TimeSpan.FromDays(1));
        var remoteSnapshot = previous is { Version: "remote" };
        if (!download && (localVersion is null || localVersion == previous?.Version || (dailyRefresh && remoteSnapshot)))
            return null;

        var staging = Path.Combine(directory, ".imdb-staging");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);

        try
        {
            if (download)
            {
                await DownloadAsync(ImdbDataset.BasicsFile, staging, cancellationToken).ConfigureAwait(false);
                await DownloadAsync(ImdbDataset.RatingsFile, staging, cancellationToken).ConfigureAwait(false);
            }

            var source = download ? new ImdbDataset(staging) : local;
            var version = download ? "remote" : localVersion!;
            return await Task.Run(() => index.Replace(source, Path.Combine(staging, "index.sqlite"), version, clock,
                cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    private async Task DownloadAsync(string file, string staging, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"https://datasets.imdbws.com/{file}"));
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var target = File.Create(Path.Combine(staging, file));
        await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
    }
}
