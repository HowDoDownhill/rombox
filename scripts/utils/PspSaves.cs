using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

// Reads the game's title from the PARAM.SFO file that every PSP save folder has.
public static class PspSaves
{
    public const string InfoFileName = "PARAM.SFO";
    private const string TitleKey = "TITLE";
    private const int HeaderLength = 20;
    private const int EntryLength = 16;
    private const int LongestInfoFile = 1024 * 1024;

    // Bracketed tags such as (USA) or [Undub].
    private static readonly Regex NameTag = new Regex(@"\([^)]*\)|\[[^\]]*\]");

    public static bool IsSameTitle(string title, string other)
    {
        string simplified = GameRequestsClient.SimplifyTitle(NameTag.Replace(title ?? "", ""));
        return simplified.Length > 0 && simplified == GameRequestsClient.SimplifyTitle(NameTag.Replace(other ?? "", ""));
    }

    // Null when the file is damaged or names no title.
    public static string ReadTitle(ZipArchiveEntry infoFile)
    {
        if (infoFile.Length > LongestInfoFile)
        {
            return null;
        }

        try
        {
            using Stream stream = infoFile.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return ReadTitle(copy.ToArray());
        }

        catch (Exception exception) when (exception is ArgumentOutOfRangeException or InvalidDataException or IOException)
        {
            return null;
        }
    }

    private static string ReadTitle(ReadOnlySpan<byte> info)
    {
        if (!info.StartsWith("\0PSF"u8))
        {
            return null;
        }

        int keys = BinaryPrimitives.ReadInt32LittleEndian(info[8..]);
        int values = BinaryPrimitives.ReadInt32LittleEndian(info[12..]);
        int count = BinaryPrimitives.ReadInt32LittleEndian(info[16..]);

        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> entry = info.Slice(HeaderLength + index * EntryLength, EntryLength);

            if (TextAt(info[(keys + BinaryPrimitives.ReadUInt16LittleEndian(entry))..]) == TitleKey)
            {
                int length = BinaryPrimitives.ReadInt32LittleEndian(entry[4..]);
                return TextAt(info.Slice(values + BinaryPrimitives.ReadInt32LittleEndian(entry[12..]), length));
            }
        }

        return null;
    }

    private static string TextAt(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
