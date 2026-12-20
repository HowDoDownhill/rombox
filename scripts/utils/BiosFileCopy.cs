using System;
using System.IO;

// Decides whether a file from the system's BIOS folder is copied into the emulator's folder.
public static class BiosFileCopy
{
    // A file the emulator does not have yet is always copied. A file the emulator already has is
    // copied again only when the two files differ and either the recipe lists it in
    // emulator_bios_refresh or the player has pressed Update BIOS Files for the system.
    public static bool ShouldCopy(string sourceFilePath, string destinationFilePath, bool refreshWhenDifferent)
    {
        if (!File.Exists(destinationFilePath))
        {
            return true;
        }

        return refreshWhenDifferent && !HaveSameContent(sourceFilePath, destinationFilePath);
    }

    // Compares the lengths first, then the bytes in blocks, so a large file is never held in memory.
    public static bool HaveSameContent(string firstFilePath, string secondFilePath)
    {
        if (new FileInfo(firstFilePath).Length != new FileInfo(secondFilePath).Length)
        {
            return false;
        }

        using FileStream firstStream = new FileStream(firstFilePath, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
        using FileStream secondStream = new FileStream(secondFilePath, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);

        byte[] firstBlock = new byte[81920];
        byte[] secondBlock = new byte[81920];

        while (true)
        {
            int firstCount = firstStream.ReadAtLeast(firstBlock, firstBlock.Length, false);
            int secondCount = secondStream.ReadAtLeast(secondBlock, secondBlock.Length, false);

            if (firstCount != secondCount || !firstBlock.AsSpan(0, firstCount).SequenceEqual(secondBlock.AsSpan(0, secondCount)))
            {
                return false;
            }

            if (firstCount == 0)
            {
                return true;
            }
        }
    }
}
