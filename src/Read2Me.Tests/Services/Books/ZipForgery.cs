using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace Read2Me.Tests.Services.Books;

/// <summary>Makes a ZIP's headers claim something its entries' data doesn't bear out.</summary>
internal static class ZipForgery
{
    private const uint LocalSignature = 0x04034b50;
    private const uint CentralSignature = 0x02014b50;
    private const uint EndOfCentralDirectorySignature = 0x06054b50;

    /// <summary>Flips the stored CRC32 of an entry, so its data no longer matches it.</summary>
    public static void CorruptCrc32(byte[] zip, string entryName)
    {
        var (local, central) = HeadersOf(zip, entryName);
        zip[local + 14] ^= 0xFF;
        zip[central + 16] ^= 0xFF;
    }

    public static void SetCrc32(byte[] zip, string entryName, uint crc32)
    {
        var (local, central) = HeadersOf(zip, entryName);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(local + 14), crc32);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(central + 16), crc32);
    }

    public static void SetUnzippedSize(byte[] zip, string entryName, uint size)
    {
        var (local, central) = HeadersOf(zip, entryName);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(local + 22), size);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(central + 24), size);
    }

    /// <summary>
    /// Declares a 64-bit unzipped size through a ZIP64 extra field in the central directory, which is
    /// where a reader takes the size from.
    /// </summary>
    public static byte[] WithZip64UnzippedSize(byte[] zip, string entryName, long size)
    {
        var central = HeadersOf(zip, entryName).Central;
        var extra = new byte[12];
        BinaryPrimitives.WriteUInt16LittleEndian(extra, 0x0001);
        BinaryPrimitives.WriteUInt16LittleEndian(extra.AsSpan(2), 8);
        BinaryPrimitives.WriteInt64LittleEndian(extra.AsSpan(4), size);

        var extraAt = central + 46 + BitConverter.ToUInt16(zip, central + 28);
        byte[] forged = [.. zip.AsSpan(0, extraAt), .. extra, .. zip.AsSpan(extraAt)];
        BinaryPrimitives.WriteUInt32LittleEndian(forged.AsSpan(central + 24), uint.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(
            forged.AsSpan(central + 30), (ushort)(BitConverter.ToUInt16(zip, central + 30) + extra.Length));

        var end = forged.Length - 22; // no archive comment
        Assert.Equal(EndOfCentralDirectorySignature, BitConverter.ToUInt32(forged, end));
        BinaryPrimitives.WriteUInt32LittleEndian(
            forged.AsSpan(end + 12), BitConverter.ToUInt32(forged, end + 12) + (uint)extra.Length);
        return forged;
    }

    private static (int Local, int Central) HeadersOf(byte[] zip, string entryName) =>
        (HeaderOf(zip, entryName, LocalSignature, nameLengthAt: 26, nameAt: 30),
            HeaderOf(zip, entryName, CentralSignature, nameLengthAt: 28, nameAt: 46));

    private static int HeaderOf(byte[] zip, string entryName, uint signature, int nameLengthAt, int nameAt)
    {
        var name = Encoding.UTF8.GetBytes(entryName);
        return Assert.Single(Enumerable.Range(0, zip.Length - nameAt - name.Length + 1), i =>
            BitConverter.ToUInt32(zip, i) == signature
            && BitConverter.ToUInt16(zip, i + nameLengthAt) == name.Length
            && zip.AsSpan(i + nameAt, name.Length).SequenceEqual(name));
    }
}
