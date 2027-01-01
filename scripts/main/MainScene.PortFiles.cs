using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Asks the player for a file of their own that a port needs. The folders are shown in GillCube's own
// list, so it works with a controller and in fullscreen.
public partial class MainScene
{
    // False when the player went back without choosing.
    private async Task<bool> ChoosePortFilesAsync(CatalogRecomp entry, Game game)
    {
        foreach (RecompFileInput input in RecompSetup.MissingFiles(appInstance.configManager, entry))
        {
            if (!await ChoosePortFileAsync(entry.Id, input, game))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<bool> ChoosePortFileAsync(string portId, RecompFileInput input, Game game)
    {
        string path = await PickFileAsync(input.Title, input.Text, input.Extensions, Path.GetFullPath(Path.Combine(appInstance.configManager.BiosPath, game?.System?.Slug ?? game?.PlatformSlug ?? "")));

        if (path == null)
        {
            return false;
        }

        appInstance.configManager.SaveChosenPortFile(portId, input.Id, path);
        return true;
    }

    private sealed record FolderEntry(string Path, string Label, bool IsFile);

    // Back goes up a folder, and out of the list from its first page. Null when the player left. The
    // list opens in the system's BIOS folder when a file there fits, so that one press chooses it.
    private async Task<string> PickFileAsync(string title, string text, List<string> extensions, string systemFolder)
    {
        string biosFolder = appInstance.configManager.BiosPath;
        var way = new List<string>();

        if (extensions.Count > 0 && await Task.Run(() => ReadFolder(systemFolder, extensions).Any(entry => entry.IsFile)))
        {
            way.Add(systemFolder);
        }

        bool isFirstPage = true;
        string cameFrom = null;
        string problem = null;

        while (true)
        {
            string folder = way.LastOrDefault();
            List<FolderEntry> entries = await Task.Run(() => folder == null ? StartingFolders(biosFolder) : ReadFolder(folder, extensions));
            string wanted = extensions.Count == 0 ? "" : $" ({string.Join(", ", extensions)})";
            string body = folder == null ? text : entries.Any(entry => entry.IsFile) ? folder : $"{folder}\nNo matching files here{wanted}";
            List<string> labels = entries.Select(entry => entry.Label).Append(folder == null ? "Cancel" : "Back").ToList();

            if (isFirstPage && folder != null)
            {
                body = $"{text}\n{body}".TrimStart();
            }

            isFirstPage = false;
            int answer = await overlays.ChooseAsync(title, labels, problem ?? body, selected: Math.Max(0, entries.FindIndex(entry => entry.Path == cameFrom)));
            problem = null;
            cameFrom = null;

            if (answer < 0 || answer == entries.Count)
            {
                if (folder == null)
                {
                    return null;
                }

                cameFrom = folder;
                way.RemoveAt(way.Count - 1);
            }

            else if (!entries[answer].IsFile)
            {
                way.Add(entries[answer].Path);
            }

            else if (CanRead(entries[answer].Path))
            {
                return entries[answer].Path;
            }

            else
            {
                problem = "GillCube can't open that file.";
            }
        }
    }

    private static List<FolderEntry> StartingFolders(string biosFolder)
    {
        string home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        var folders = new List<FolderEntry>
        {
            new FolderEntry(OS.GetSystemDir(OS.SystemDir.Downloads), "Downloads", false),
            new FolderEntry(OS.GetSystemDir(OS.SystemDir.Desktop), "Desktop", false),
            new FolderEntry(OS.GetSystemDir(OS.SystemDir.Documents), "Documents", false),
            new FolderEntry(home, "Home", false),
            new FolderEntry(Path.GetFullPath(biosFolder), "BIOS Folder", false)
        };

        try
        {
            // Linux also lists places that are no drives, such as /proc.
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                string root = drive.RootDirectory.FullName;

                if (OperatingSystem.IsWindows() ? drive.IsReady : new[] { "/run/media/", "/media/", "/mnt/" }.Any(place => root.StartsWith(place)))
                {
                    folders.Add(new FolderEntry(root, root, false));
                }
            }
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
        }

        if (!OperatingSystem.IsWindows())
        {
            folders.Add(new FolderEntry("/", "All Folders", false));
        }

        return folders.Where(folder => Directory.Exists(folder.Path)).GroupBy(folder => folder.Path).Select(same => same.First()).ToList();
    }

    // The files that fit, then the folders, hidden ones last.
    private static List<FolderEntry> ReadFolder(string folder, List<string> extensions)
    {
        try
        {
            var places = new DirectoryInfo(folder).GetFileSystemInfos();
            var files = places.OfType<FileInfo>()
                .Where(file => extensions.Count == 0 || extensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
                .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                .Select(file => new FolderEntry(file.FullName, file.Name, true));
            var folders = places.OfType<DirectoryInfo>()
                .Where(place => !place.Attributes.HasFlag(FileAttributes.System))
                .OrderBy(place => place.Attributes.HasFlag(FileAttributes.Hidden))
                .ThenBy(place => place.Name, StringComparer.OrdinalIgnoreCase)
                .Select(place => new FolderEntry(place.FullName, place.Name + "/", false));
            return files.Concat(folders).ToList();
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return new List<FolderEntry>();
        }
    }

    private static bool CanRead(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return true;
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return false;
        }
    }
}
