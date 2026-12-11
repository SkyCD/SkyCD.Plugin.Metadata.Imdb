namespace SkyCD.Plugin.Metadata.Imdb.Exceptions;

public sealed class MissingDetailTitleException(string sourceUrl)
    : MetadataLookupException("The detail page did not provide a title.", sourceUrl);
