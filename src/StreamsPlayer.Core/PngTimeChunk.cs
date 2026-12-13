using System.Buffers.Binary;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0342 / <c>CAPTURE-OUTPUT</c> rule 16: a PNG capture carries its time in the <c>tIME</c> chunk, after
/// <c>IHDR</c>, holding the same local wall-clock second its name was formed from.
/// </summary>
public static class PngTimeChunk
{
    /// <summary>The signature (8 bytes) and the whole <c>IHDR</c> chunk (25 bytes).</summary>
    private const int AfterHeader = 33;

    private const int DataLength = 7;

    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary><paramref name="png"/> with the chunk of <paramref name="localTime"/> added.</summary>
    public static byte[] Insert(ReadOnlySpan<byte> png, DateTime localTime)
    {
        if (png.Length < AfterHeader || !png[..8].SequenceEqual(Signature) || !png.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            throw new InvalidDataException("The image is not a PNG that starts with its header chunk.");
        }

        // Length, type, data, checksum of type and data.
        var chunk = new byte[4 + 4 + DataLength + 4];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, DataLength);
        "tIME"u8.CopyTo(chunk.AsSpan(4));
        BinaryPrimitives.WriteUInt16BigEndian(chunk.AsSpan(8), (ushort)localTime.Year);
        chunk[10] = (byte)localTime.Month;
        chunk[11] = (byte)localTime.Day;
        chunk[12] = (byte)localTime.Hour;
        chunk[13] = (byte)localTime.Minute;
        chunk[14] = (byte)localTime.Second;
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(15), Checksum(chunk.AsSpan(4, 4 + DataLength)));

        var result = new byte[png.Length + chunk.Length];
        png[..AfterHeader].CopyTo(result);
        chunk.CopyTo(result.AsSpan(AfterHeader));
        png[AfterHeader..].CopyTo(result.AsSpan(AfterHeader + chunk.Length));
        return result;
    }

    /// <summary>The CRC-32 of the PNG format (polynomial <c>0xEDB88320</c>, reflected).</summary>
    private static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
