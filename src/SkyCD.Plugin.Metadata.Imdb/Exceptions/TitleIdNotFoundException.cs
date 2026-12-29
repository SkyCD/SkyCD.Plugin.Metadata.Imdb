namespace SkyCD.Plugin.Metadata.Imdb.Exceptions;

public sealed class TitleIdNotFoundException(string sourceUrl)
    : MetadataLookupException("The local IMDb dataset does not contain this title ID.", sourceUrl);
