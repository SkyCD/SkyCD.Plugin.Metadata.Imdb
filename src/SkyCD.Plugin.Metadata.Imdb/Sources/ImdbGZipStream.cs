using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace SkyCD.Plugin.Metadata.Imdb.Sources;

/// <summary>Checks that a single-member IMDb gzip file produces the uncompressed size in its trailer.</summary>
internal sealed class ImdbGZipStream(FileStream file, uint expectedSize) : GZipStream(file, CompressionMode.Decompress)
{
    private uint bytesRead;

    internal static ImdbGZipStream Open(string path)
    {
        var file = File.OpenRead(path);
        try
        {
            // The gzip size field counts the uncompressed bytes modulo 2^32.
            Span<byte> size = stackalloc byte[4];
            file.Seek(-size.Length, SeekOrigin.End);
            file.ReadExactly(size);
            file.Position = 0;
            return new ImdbGZipStream(file, BinaryPrimitives.ReadUInt32LittleEndian(size));
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = base.Read(buffer, offset, count);
        bytesRead = unchecked(bytesRead + (uint)read);
        if (read == 0 && count != 0 && bytesRead != expectedSize)
            throw new InvalidDataException("IMDb gzip data ended before its declared uncompressed size.");

        return read;
    }
}
