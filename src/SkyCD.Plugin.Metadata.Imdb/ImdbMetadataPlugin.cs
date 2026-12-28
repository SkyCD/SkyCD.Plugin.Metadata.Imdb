using SkyCD.SDK.Localization;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Configuration;
using SkyCD.Plugin.Metadata.Imdb.Configuration;
using SkyCD.Plugin.Metadata.Imdb.Exceptions;
using SkyCD.Plugin.Metadata.Imdb.Sources;
using SkyCD.SDK.Database.Catalog.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.Scanning.Metadata.Suggestions;

namespace SkyCD.Plugin.Metadata.Imdb;

/// <summary>Looks up film and series entries in the user's local IMDb datasets.</summary>
public sealed class ImdbMetadataPlugin : IMetadataSuggestionsCapability, IPluginConfigurationCapability
{
    /// <summary>Stable source id shared with saved GenDesc settings and template variables.</summary>
    public const string SourceIdValue = "imdb";

    private static readonly string[] Hosts = ["imdb.com"];
    private static readonly Regex TitleWithYear = new(@"^(?<title>.+?)\s+\((?<year>[0-9]{4})\)$");

    private readonly string datasetDirectory;

    public ImdbMetadataPlugin(ITranslationService registry, IPluginDatabaseService storage,
        IUserInterfaceService? userInterface = null, ImdbRefreshTask? refresh = null)
        : this(registry, storage, ImdbRefreshSettings.DefaultDirectory, userInterface, refresh)
    {
    }

    internal ImdbMetadataPlugin(ITranslationService registry, IPluginDatabaseService storage,
        string datasetDirectory, IUserInterfaceService? userInterface = null, ImdbRefreshTask? refresh = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        this.datasetDirectory = datasetDirectory;
        var settings = storage.GetSettingsCollection<ImdbRefreshSettings, string>();
        registry.RegisterCatalog(new EmbeddedTranslationCatalog(typeof(ImdbMetadataPlugin).Assembly,
            "SkyCD.Plugin.Metadata.Imdb.Translations."));
        ConfigurationPages = new Dictionary<string, IPluginConfigurationPage>
        {
            [ImdbOptionsPage.PageId] = new ImdbOptionsPage(settings, registry, userInterface, refresh)
        };
    }

    public IReadOnlyDictionary<string, IPluginConfigurationPage> ConfigurationPages { get; }

    public string SourceId => SourceIdValue;

    public string DisplayName => "IMDb";

    public IReadOnlyList<string> KnownHosts => Hosts;

    public string ProviderIdProperty => "ImdbId";

    public Task<IReadOnlyList<MetadataSuggestion>> SuggestAsync(string fileName,
        IReadOnlyDictionary<string, string> properties, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<MetadataSuggestion>>(() =>
        {
            var title = properties.GetValueOrDefault("Title");
            if (string.IsNullOrWhiteSpace(title))
                title = Path.GetFileNameWithoutExtension(fileName);

            var id = ReadStoredId(properties.GetValueOrDefault("ScannedImdbId"));
            if (id is null && string.IsNullOrWhiteSpace(title))
                return [];

            var query = ParseTitle(title);
            var index = new ImdbIndex(datasetDirectory);
            var dataset = new ImdbDataset(datasetDirectory);
            var matches = index.FindTitles(id, query.Title, query.Year, cancellationToken)
                ?? dataset.FindTitles(id, query.Title, query.Year, cancellationToken);
            return matches
                .Select(match => new MetadataSuggestion(match.Id, match.Title,
                    match.Year == @"\N" ? match.Type : $"{match.Year} · {match.Type}", id is null))
                .ToArray();
        }, cancellationToken);

    public Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Task.Run(() => Gather(input, properties, cancellationToken), cancellationToken);
    }

    private MetadataGatheringResult Gather(MetadataGatheringInput input, IDictionary<string, object> properties,
        CancellationToken cancellationToken)
    {
        var mimeType = input.MimeType ?? ReadProperty(properties, KnownPropertyKeys.MimeType)
                                      ?? ReadProperty(properties, "ContentType");
        if (!MediaTypeHeaderValue.TryParse(mimeType, out var contentType) ||
            contentType.MediaType is not { } mediaType ||
            !mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
            mediaType.AsSpan("video/".Length).Contains('*'))
        {
            throw new VideoMimeTypeRequiredException();
        }

        var id = ReadDetailId(input.Path) ?? ReadStoredId(ReadProperty(properties, "ImdbId"))
            ?? ReadStoredId(ReadProperty(properties, "ScannedImdbId"))
            ?? ReadStoredId(ReadProperty(properties, "SeriesImdbId"));
        var query = ParseTitle(ReadProperty(properties, "Title"));
        if (id is null && (string.IsNullOrEmpty(query.Title) ||
            properties.Keys.Contains("FileName", StringComparer.OrdinalIgnoreCase)))
        {
            throw new UnsupportedLookupException();
        }

        var index = new ImdbIndex(datasetDirectory);
        var dataset = new ImdbDataset(datasetDirectory);
        var indexedMatches = index.FindTitles(id, query.Title, query.Year, cancellationToken);
        var matches = indexedMatches ?? dataset.FindTitles(id, query.Title, query.Year, cancellationToken);
        if (id is not null && matches.Count == 0)
            throw new TitleIdNotFoundException($"https://www.imdb.com/title/tt{id}/");
        if (matches.Count != 1)
            throw new NoUniqueTitleMatchException($"https://www.imdb.com/find/?q={Uri.EscapeDataString(query.Title)}&s=tt");

        var match = matches[0];
        var rating = indexedMatches is null ? dataset.FindRating(match.Id, cancellationToken) : match.Rating;
        var facts = match.ReadFacts(rating);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var (key, value) in facts)
            properties[key] = value;

        return MetadataGatheringResult.Success(SourceId, match.Url);
    }

    private static string? ReadProperty(IDictionary<string, object> properties, string key)
    {
        if (properties.TryGetValue(key, out var value))
            return value as string;
        return properties.FirstOrDefault(pair => pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value as string;
    }

    private static (string Title, string? Year) ParseTitle(string? title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        var match = TitleWithYear.Match(trimmed);
        return match.Success ? (match.Groups["title"].Value, match.Groups["year"].Value) : (trimmed, null);
    }

    private static string? ReadDetailId(string? path)
    {
        const string prefix = "/title/tt";
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            (!uri.Host.Equals("imdb.com", StringComparison.OrdinalIgnoreCase) &&
             !uri.Host.EndsWith(".imdb.com", StringComparison.OrdinalIgnoreCase)) ||
            !uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return NormalizeId(uri.AbsolutePath[prefix.Length..].TrimEnd('/'));
    }

    private static string? ReadStoredId(string? value)
    {
        var id = value?.Trim();
        if (id?.StartsWith("tt", StringComparison.OrdinalIgnoreCase) == true)
            id = id[2..];
        return NormalizeId(id);
    }

    private static string? NormalizeId(string? id) =>
        !string.IsNullOrEmpty(id) && id.All(char.IsAsciiDigit) && id.TrimStart('0').Length > 0
            ? id.PadLeft(7, '0') : null;
}
