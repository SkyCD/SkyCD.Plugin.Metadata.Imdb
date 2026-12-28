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
public sealed class ImdbRefreshTask : IBackgroundTask
{
    private readonly IHttpClientService http;
    private readonly INetworkAvailability network;
    private readonly IPluginDatabaseService storage;
    private readonly string directory;
    private readonly SemaphoreSlim operation = new(1);

    public ImdbRefreshTask(IHttpClientService http, INetworkAvailability network, IPluginDatabaseService storage)
        : this(http, network, storage, ImdbRefreshSettings.DefaultDirectory)
    {
    }

    internal ImdbRefreshTask(IHttpClientService http, INetworkAvailability network, IPluginDatabaseService storage,
        string directory)
    {
        this.http = http;
        this.network = network;
        this.storage = storage;
        this.directory = directory;
    }

    public int RescheduleInterval => 3600;

    public async Task RunAsync(CancellationToken cancellationToken) =>
        await RunRefreshAsync(forceDownload: false, cancellationToken).ConfigureAwait(false);

    internal Task<bool> DownloadNowAsync(CancellationToken cancellationToken, Action<double>? report = null) =>
        RunRefreshAsync(forceDownload: true, cancellationToken, report);

    private async Task<bool> RunRefreshAsync(bool forceDownload, CancellationToken cancellationToken,
        Action<double>? report = null)
    {
        if (!await operation.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return false;

        try
        {
            var settings = storage.GetSettingsCollection<ImdbRefreshSettings, string>();
            var interval = settings.Get().EffectiveSchedule switch
            {
                ImdbRefreshSchedule.Daily => TimeSpan.FromDays(1),
                ImdbRefreshSchedule.Weekly => TimeSpan.FromDays(7),
                ImdbRefreshSchedule.EveryThirtyDays => TimeSpan.FromDays(30),
                _ => (TimeSpan?)null
            };
            report?.Invoke(1);
            var imported = await RefreshAsync(directory, interval, cancellationToken, forceDownload: forceDownload,
                    report: report)
                .ConfigureAwait(false);
            if (imported is { } timestamp)
            {
                lock (ImdbRefreshSettings.WriteGate)
                {
                    var updated = settings.Get();
                    updated.LastSuccessfulImportUtc = timestamp.ToString("O", CultureInfo.InvariantCulture);
                    settings.Save(updated);
                }
            }

            report?.Invoke(100);
            return true;
        }
        finally
        {
            operation.Release();
        }
    }

    internal async Task<DateTimeOffset?> RefreshAsync(string directory, TimeSpan? interval,
        CancellationToken cancellationToken, TimeProvider? clock = null, bool forceDownload = false,
        Action<double>? report = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (forceDownload && !network.IsOnline)
            throw new HttpRequestException("IMDb downloads require an internet connection.");

        var local = new ImdbDataset(directory);
        var localVersion = local.LocalVersion();
        var canDownload = (forceDownload || interval.HasValue) && network.IsOnline;
        if (localVersion is null && !canDownload)
            return null;

        Directory.CreateDirectory(directory);
        using var importLock = new FileStream(Path.Combine(directory, ".imdb-import.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        var index = new ImdbIndex(directory);
        var previous = index.ReadSnapshot();
        clock ??= TimeProvider.System;
        var download = canDownload && (forceDownload || previous is not { Version: "remote" } remote ||
            clock.GetUtcNow() - remote.ImportedAt >= interval);
        var remoteSnapshot = previous is { Version: "remote" };
        if (!download && (localVersion is null || localVersion == previous?.Version || remoteSnapshot))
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
                report?.Invoke(70);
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
