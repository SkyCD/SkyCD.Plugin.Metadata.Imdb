using SkyCD.Plugin.Metadata.Imdb.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Dom;
using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.Scanning.Metadata.Suggestions;
using SkyCD.SDK.Networking;

namespace SkyCD.Plugin.Metadata.Imdb.Parsing;

/// <summary>Resolves exact title searches to a single provider detail page before parsing metadata.</summary>
internal static class TitleLookup
{
    public static Dictionary<string, string> ReadTextProperties(IDictionary<string, object> properties) =>
        properties.Where(pair => pair.Value is string)
            .ToDictionary(pair => pair.Key, pair => (string)pair.Value, StringComparer.OrdinalIgnoreCase);

    public static string? ReadTitle(IDictionary<string, string>? properties) =>
        properties?.TryGetValue("Title", out var title) == true ? title : null;

    public static string ReadSuggestionTitle(string fileName, IReadOnlyDictionary<string, string> properties) =>
        properties.TryGetValue("Title", out var title) && !string.IsNullOrWhiteSpace(title)
            ? title.Trim() : Path.GetFileNameWithoutExtension(fileName);

    public static bool IsDetailUrl(string? url, string[] hosts, Func<Uri, string?> detailUrl) =>
        MatchesHost(url, hosts) && detailUrl(new Uri(url!)) is not null;

    public static string? ReadNumericPathId(Uri uri, string prefix)
    {
        if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var id = uri.AbsolutePath[prefix.Length..].TrimEnd('/');
        return IsNumericId(id) ? id : null;
    }

    public static bool IsNumericId(string? id) => !string.IsNullOrEmpty(id) && id.All(char.IsAsciiDigit);

    public static async Task<IReadOnlyList<MetadataSuggestion>> SearchAsync(IHttpClientService http,
        Uri searchUrl, string query, string[] hosts, Func<Uri, string?> readId, CancellationToken cancellationToken)
    {
        var document = PageMeta.Parse(await FetchPageAsync(http, searchUrl, cancellationToken).ConfigureAwait(false));
        if (document is null) return [];

        var title = NormalizeTitle(query);
        var candidates = new Dictionary<string, MetadataSuggestion>(StringComparer.Ordinal);
        foreach (var link in document.QuerySelectorAll("a[href]"))
        {
            var label = NormalizeTitle(link.TextContent);
            if (label.Length == 0 || !Uri.TryCreate(searchUrl, link.GetAttribute("href"), out var uri) ||
                !MatchesHost(uri.AbsoluteUri, hosts))
                continue;

            var id = readId(uri);
            if (!IsNumericId(id) || id!.TrimStart('0').Length == 0) continue;

            // ANN includes the work type in the link. IMDb and AniDB can list additional
            // information in the result row beside the title link.
            var qualifier = link.QuerySelector("i");
            var details = NormalizeTitle(qualifier?.TextContent ?? string.Empty);
            if (details.Length > 0 && label.EndsWith(details, StringComparison.Ordinal))
                label = label[..^details.Length].TrimEnd();
            else if (link.Closest("li.ipc-metadata-list-summary-item, tr") is { } row)
            {
                details = NormalizeTitle(row.TextContent);
                if (details.StartsWith(label, StringComparison.Ordinal))
                    details = details[label.Length..].TrimStart();
            }
            var exact = string.Equals(label, title, StringComparison.OrdinalIgnoreCase);
            if (label.Length > 0 && (!candidates.TryGetValue(id, out var previous) ||
                (!previous.IsExactTitleMatch && exact)))
            {
                candidates[id] = new(id, label, details.Length == 0 || details == label ? null : details, exact);
            }
        }

        return candidates.Values.ToArray();
    }

    public static async Task<MetadataGatheringResult> GatherAsync(
        IHttpClientService http, string sourceId, string? url, string? query, string[] hosts, Func<Uri, string?> detailUrl,
        Action<string, Dictionary<string, string>> parse, IDictionary<string, object> properties,
        CancellationToken cancellationToken)
    {
        if (url is null)
            throw new UnsupportedLookupException();

        try
        {
            var requestUri = new Uri(url);
            var body = await FetchPageAsync(http, requestUri, cancellationToken).ConfigureAwait(false);
            var isSearch = detailUrl(requestUri) is null;
            if (isSearch)
            {
                var match = FindExactDetailUrl(body, requestUri, query, hosts, detailUrl);
                if (match is null)
                    throw new NoUniqueTitleMatchException(url);

                url = match;
                body = await FetchPageAsync(http, new Uri(url), cancellationToken).ConfigureAwait(false);
            }

            var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            parse(body, facts);
            if (isSearch && !facts.ContainsKey("Title"))
                throw new MissingDetailTitleException(url);

            if (facts.Count == 0)
                throw new MissingDetailFactsException(url);

            foreach (var (key, value) in facts)
                properties[key] = value;

            return MetadataGatheringResult.Success(sourceId, url);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not MetadataLookupException)
        {
            throw new LookupRequestFailedException(url, exception);
        }
    }

    private static async Task<string> FetchPageAsync(IHttpClientService http, Uri url,
        CancellationToken cancellationToken)
    {
        var body = await http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body))
            throw new EmptyProviderResponseException(url.OriginalString);

        return body;
    }

    private static string? FindExactDetailUrl(
        string html, Uri searchUrl, string? query, string[] hosts, Func<Uri, string?> detailUrl)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var document = PageMeta.Parse(html);
        if (document is null) return null;

        var title = NormalizeTitle(query);
        string? match = null;
        foreach (var link in document.QuerySelectorAll("a[href]"))
        {
            var href = link.GetAttribute("href");
            if (!string.Equals(title, NormalizeTitle(link.TextContent), StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(href) ||
                !Uri.TryCreate(searchUrl, href, out var uri) ||
                !MatchesHost(uri.AbsoluteUri, hosts) ||
                detailUrl(uri) is not { } candidate)
            {
                continue;
            }

            if (match is not null && match != candidate) return null;
            match = candidate;
        }

        return match;
    }

    private static string NormalizeTitle(string title) =>
        string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static bool MatchesHost(string? url, string[] hosts)
    {
        if (url is null || !Flurl.Url.IsValid(url)) return false;
        var parsed = new Uri(url);
        return (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps) &&
            hosts.Any(host => parsed.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ||
                parsed.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase));
    }
}
