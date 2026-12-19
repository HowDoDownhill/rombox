using System.IO;
using System.Linq;

// Where a game's file sits on this machine. A local library game carries its own path. A RomM
// game downloads to RomsPath/<system slug>/<file name>, or, when it is a folder of its own (a PS3,
// PS4 or Wii U folder copy, an extracted disc), to RomsPath/<system slug>/<folder name> with its
// folders kept.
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
            // copy, as the local library does.
            return LocalLibraryScanner.FindFolderGameBootFile(systemSlug, folder) ?? folder;
        }

        return Path.GetFullPath(Path.Combine(configManager.RomsPath, systemSlug, game.Files[0].FileName));
    }

    // True for a game whose files sit in folders below its own, which must keep that layout. A
    // game of several files side by side, such as a .cue and its .bin files, isn't one: those
    // stay in the system's folder as before.
    public static bool IsFolderGame(Game game)
    {
        if (game?.Files == null || game.Files.Count < 2 || string.IsNullOrEmpty(game.RomFullPath) || string.IsNullOrEmpty(game.LocalFilename))
        {
            return false;
        }

        string gameFolder = Normalized(game.RomFullPath);
        return game.Files.Any(file => !string.IsNullOrEmpty(file.FilePath) && Normalized(file.FilePath) != gameFolder);
    }

    // The folder a folder game is unpacked into.
    public static string FolderFor(ConfigManager configManager, Game game)
    {
        string systemSlug = game.System?.Slug ?? game.PlatformSlug;
        return Path.GetFullPath(Path.Combine(configManager.RomsPath, systemSlug, game.LocalFilename));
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
