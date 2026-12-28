using System;

namespace SkyCD.Plugin.Metadata.Imdb.Exceptions;

public sealed class DatasetUnavailableException(Exception innerException)
    : MetadataLookupException("The local IMDb dataset could not be opened or read. Check the dataset folder and download.", null, innerException);
