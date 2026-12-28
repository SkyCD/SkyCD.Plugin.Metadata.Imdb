using System;

namespace SkyCD.Plugin.Metadata.Imdb.Exceptions;

public sealed class DatasetUnavailableException(Exception innerException)
    : MetadataLookupException("The local IMDb dataset could not be opened or read. Use Download now in IMDb Options.", null, innerException);
