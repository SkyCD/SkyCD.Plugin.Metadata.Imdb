namespace SkyCD.Plugin.Metadata.Imdb.Exceptions;

public sealed class MissingDetailFactsException(string sourceUrl)
    : MetadataLookupException("The detail page did not provide metadata facts.", sourceUrl);
