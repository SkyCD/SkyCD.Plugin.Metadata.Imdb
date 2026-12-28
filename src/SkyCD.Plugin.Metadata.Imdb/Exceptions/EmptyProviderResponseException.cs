namespace SkyCD.Plugin.Metadata.Imdb.Exceptions;

public sealed class EmptyProviderResponseException(string sourceUrl)
    : MetadataLookupException("IMDb returned no usable response.", sourceUrl);
