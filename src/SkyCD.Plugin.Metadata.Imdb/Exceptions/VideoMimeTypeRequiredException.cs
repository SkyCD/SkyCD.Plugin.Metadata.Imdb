namespace SkyCD.Plugin.Metadata.Imdb.Exceptions;

public sealed class VideoMimeTypeRequiredException()
    : MetadataLookupException("The source requires a video file with a resolved MIME type.", null);
