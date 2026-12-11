namespace SkyCD.Plugin.Metadata.Imdb.Exceptions;

public sealed class UnsupportedLookupException()
    : MetadataLookupException("The source cannot serve this request.", null);
