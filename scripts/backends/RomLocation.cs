using System.IO;
using System.Linq;

// Where a game's file sits on this machine. A local library game carries its own path. A RomM
// game downloads to RomsPath/<system slug>/<file name>, or, when it is a folder of its own (a PS3,
// PS4 or Wii U folder copy, an extracted disc, a Switch game with its update and add-on files, an
// Xbox 360 game with its title update), to RomsPath/<system slug>/<folder name> with its folders
// kept.
public static class RomLocation
{
    public static string For(ConfigManager configManager, Game game)
    {
        if (game == null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(game.LocalPath))
        {
            return game.LocalPath;
        }

        string systemSlug = game.System?.Slug ?? game.PlatformSlug;

        if (game.Files == null || game.Files.Count == 0 || string.IsNullOrEmpty(systemSlug))
        {
            return null;
        }

        if (IsFolderGame(game))
        {
            string folder = FolderFor(configManager, game);

            // RPCS3, shadPS4 and Cemu are handed the program inside a PS3, PS4 or Wii U folder
            // copy, as the local library does. Eden is handed the base game file of a Switch folder,
            // and Xenia the disc image or program of an Xbox 360 folder.
            return LocalLibraryScanner.FindDownloadedGameBootFile(systemSlug, folder)
                ?? (Directory.Exists(folder) ? null : FileFromBeforeTheFolder(configManager, game))
                ?? folder;
        }

        return Path.GetFullPath(Path.Combine(configManager.RomsPath, systemSlug, game.Files[0].FileName));
    }

    // True for a game whose files sit in folders below its own, which must keep that layout. A
    // game of several files side by side, such as a .cue and its .bin files, isn't one: those
    // stay in the system's folder as before. A Switch game of several files is one either way, so
    // its update and add-on files stay together in a folder Eden can be pointed at. An Xbox 360
    // game is one when its title update or add-on content sits in an update or dlc folder below
    // it. Its discs side by side stay in the system's folder.
    public static bool IsFolderGame(Game game)
    {
        if (game?.Files == null || game.Files.Count < 2 || string.IsNullOrEmpty(game.RomFullPath) || string.IsNullOrEmpty(game.LocalFilename))
        {
            return false;
        }

        if (LocalLibraryScanner.KeepsDownloadedGameFolder(game.System?.Slug ?? game.PlatformSlug))
        {
            return true;
        }

        string gameFolder = Normalized(game.RomFullPath);
        return game.Files.Any(file => !string.IsNullOrEmpty(file.FilePath) && Normalized(file.FilePath) != gameFolder);
    }

    // The game's file from a download made while the library kept the game as a single file, before
    // an update or add-on folder was put beside it. It sits among the system's other games.
    public static string FileFromBeforeTheFolder(ConfigManager configManager, Game game)
    {
        string gameFolder = Normalized(game.RomFullPath);

        return game.Files
            .Where(file => !string.IsNullOrEmpty(file.FileName) && !string.IsNullOrEmpty(file.FilePath) && Normalized(file.FilePath) == gameFolder)
            .Select(file => Path.GetFullPath(Path.Combine(configManager.RomsPath, game.System?.Slug ?? game.PlatformSlug, file.FileName)))
            .FirstOrDefault(File.Exists);
    }

    // The folder a folder game is unpacked into.
    public static string FolderFor(ConfigManager configManager, Game game)
    {
        string systemSlug = game.System?.Slug ?? game.PlatformSlug;
        return Path.GetFullPath(Path.Combine(configManager.RomsPath, systemSlug, game.LocalFilename));
    }

    // The folder that is the game's own, or null for a game that is one file among the system's
    // other games. For a local library's folder game it is the folder the game is named after,
    // found above the file that starts it.
    public static string GameFolder(ConfigManager configManager, Game game)
    {
        if (game == null)
        {
            return null;
        }

        if (string.IsNullOrEmpty(game.LocalPath))
        {
            return IsFolderGame(game) ? FolderFor(configManager, game) : null;
        }

        string folderGameExtension = LocalLibraryScanner.FolderGameExtensionFor(game.System?.Slug ?? game.PlatformSlug);

        if (string.IsNullOrEmpty(game.LocalFilename) || !game.LocalFilename.EndsWith(folderGameExtension, System.StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string folderName = game.LocalFilename.Substring(0, game.LocalFilename.Length - folderGameExtension.Length);
        DirectoryInfo folder = Directory.GetParent(game.LocalPath);

        while (folder != null
            && !string.Equals(folder.Name, folderName, System.StringComparison.OrdinalIgnoreCase)
            && !string.Equals(folder.Name, game.LocalFilename, System.StringComparison.OrdinalIgnoreCase))
        {
            folder = folder.Parent;
        }

        return folder?.FullName;
    }

    // True when the game's file, or its folder, is on this machine.
    public static bool IsPresent(ConfigManager configManager, Game game)
    {
        string path = For(configManager, game);
        return path != null && (File.Exists(path) || Directory.Exists(path));
    }

    public static string Normalized(string libraryPath)
    {
        return libraryPath.Replace('\\', '/').Trim('/');
    }
}
