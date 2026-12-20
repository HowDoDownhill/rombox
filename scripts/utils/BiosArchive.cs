using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

// Firmware that is a folder of files, such as the Xbox dashboard or the Switch system files. A
// library server's firmware area holds single files, so the folder arrives as a zip.
public static class BiosArchive
{
    // Unpacks the first zip in biosDirectory that holds markerFileName, which is a file name or a
    // pattern such as *.nca. The marker's own folder inside the zip becomes the top of
    // destinationDirectory. Files already there are kept, or replaced when replaceExisting is set.
    // Returns the zip's path, or null when no zip holds the marker.
    public static string Unpack(string biosDirectory, string destinationDirectory, string markerFileName, bool replaceExisting = false)
    {
        if (!Directory.Exists(biosDirectory))
        {
            return null;
        }

        foreach (string zipPath in Directory.GetFiles(biosDirectory, "*.zip").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            if (UnpackFrom(zipPath, destinationDirectory, markerFileName, replaceExisting))
            {
                return zipPath;
            }
        }

        return null;
    }

    private static bool UnpackFrom(string zipPath, string destinationDirectory, string markerFileName, bool replaceExisting)
    {
        using ZipArchive archive = ZipFile.OpenRead(zipPath);

        string markerEntryName = archive.Entries
            .Select(entry => EntryName(entry))
            .Where(name => !name.EndsWith('/') && EmulatorMeta.MatchesFilePattern(name.Split('/')[^1], markerFileName))
            .OrderBy(name => name.Count(character => character == '/'))
            .FirstOrDefault();

        if (markerEntryName == null)
        {
            return false;
        }

        string topFolder = markerEntryName.Substring(0, markerEntryName.LastIndexOf('/') + 1);
        string destinationRoot = Path.GetFullPath(destinationDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string entryName = EntryName(entry);

            if (entryName.EndsWith('/') || !entryName.StartsWith(topFolder, StringComparison.Ordinal))
            {
                continue;
            }

            string destinationPath = Path.GetFullPath(Path.Combine(destinationRoot, entryName.Substring(topFolder.Length)));

            if (!destinationPath.StartsWith(destinationRoot, StringComparison.Ordinal) || (File.Exists(destinationPath) && !replaceExisting))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath));

            // A file gets its real name once it is whole, so an interrupted unpack finishes next time.
            string partialPath = destinationPath + ".partial";
            entry.ExtractToFile(partialPath, true);
            File.Move(partialPath, destinationPath, replaceExisting);
        }

        return true;
    }

    // Some Windows tools write backslashes into a zip's names.
    private static string EntryName(ZipArchiveEntry entry)
    {
        return entry.FullName.Replace('\\', '/');
    }
}
