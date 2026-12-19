using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// Games already on disk: a root folder with one subfolder per system, as ES-DE, EmuDeck and
// RetroArch lay them out. The folder is scanned at every start, so nothing is cached.
public sealed class LocalFolderBackend : ILibraryBackend
{
    private LocalLibraryScan scan;

    public string SourceId => LibrarySources.Local;

    public string DisplayName => LibrarySources.DisplayName(LibrarySources.Local);

    public LibraryFeatures Features => LibraryFeatures.None;

    private string rootPath;
    private string biosPath;

    public Task<(bool isSuccess, string errorMessage)> ConnectAsync(ConfigManager configManager)
    {
        rootPath = configManager.LocalLibraryPath;
        biosPath = configManager.BiosPath;
        scan = null;

        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return Task.FromResult((false, "Choose the folder that holds your games."));
        }

        if (!Directory.Exists(rootPath))
        {
            return Task.FromResult((false, $"The folder {rootPath} wasn't found. If it's on a network share, check that the share is mounted."));
        }

        return Task.FromResult((true, (string)null));
    }

    public async Task<List<GameSystem>> GetSystemsAsync()
    {
        scan ??= await Task.Run(() => LocalLibraryScanner.Scan(rootPath));
        return scan.Systems;
    }

    public async Task<List<Game>> GetGamesAsync(GameSystem system, Action<int> reportCount = null)
    {
        scan ??= await Task.Run(() => LocalLibraryScanner.Scan(rootPath));
        List<Game> games = scan.Games.TryGetValue(system.Id, out var found) ? found : new List<Game>();

        foreach (Game game in games)
        {
            game.System = system;
        }

        reportCount?.Invoke(games.Count);
        return games;
    }

    public Task<List<Collection>> GetCollectionsAsync()
    {
        return Task.FromResult(new List<Collection>());
    }

    // Every file already in a system's BIOS folder counts as that system's firmware.
    public Task<List<Firmware>> GetFirmwareAsync()
    {
        var firmware = new List<Firmware>();

        if (scan == null || string.IsNullOrEmpty(biosPath))
        {
            return Task.FromResult(firmware);
        }

        foreach (GameSystem system in scan.Systems)
        {
            string systemBiosPath = Path.Combine(biosPath, system.Slug);

            if (!Directory.Exists(systemBiosPath))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(systemBiosPath))
            {
                string fileName = Path.GetFileName(file);

                if (fileName.EndsWith(".config.json", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                firmware.Add(new Firmware
                {
                    Id = LocalLibraryScanner.StableId("bios:" + system.Slug + "/" + fileName),
                    PlatformId = system.Id,
                    FileName = fileName,
                    FileNameNoExt = Path.GetFileNameWithoutExtension(fileName),
                    FileExtension = Path.GetExtension(fileName).TrimStart('.'),
                    FullPath = file,
                    FileSizeBytes = new FileInfo(file).Length
                });
            }
        }

        return Task.FromResult(firmware);
    }
}

public sealed class LocalLibraryScan
{
    public List<GameSystem> Systems { get; } = new List<GameSystem>();

    public Dictionary<int, List<Game>> Games { get; } = new Dictionary<int, List<Game>>();

    // Subfolders whose names match no known system.
    public List<string> UnrecognisedFolders { get; } = new List<string>();

    public int GameCount => Games.Values.Sum(list => list.Count);
}

public static class LocalLibraryScanner
{
    private const int MaximumFolderDepth = 3;

    // Folder names from ES-DE, EmuDeck and RetroArch, mapped to the slugs RomM and the emulator map use.
    private static readonly (string Slug, string Name, string[] Folders)[] KnownSystems =
    {
        ("nes", "Nintendo Entertainment System", new[] { "nes", "famicom", "fc" }),
        ("snes", "Super Nintendo Entertainment System", new[] { "snes", "sfc", "snesna", "superfamicom" }),
        ("n64", "Nintendo 64", new[] { "n64" }),
        ("gb", "Game Boy", new[] { "gb", "gameboy" }),
        ("gbc", "Game Boy Color", new[] { "gbc", "gameboycolor" }),
        ("gba", "Game Boy Advance", new[] { "gba", "gameboyadvance" }),
        ("nds", "Nintendo DS", new[] { "nds", "ds" }),
        ("nintendo-dsi", "Nintendo DSi", new[] { "dsi", "nintendo-dsi" }),
        ("new-nintendo-3ds", "Nintendo 3DS", new[] { "3ds", "n3ds", "new-nintendo-3ds" }),
        ("ngc", "Nintendo GameCube", new[] { "gc", "gamecube", "ngc" }),
        ("wii", "Wii", new[] { "wii" }),
        ("wiiu", "Wii U", new[] { "wiiu" }),
        ("switch", "Nintendo Switch", new[] { "switch", "nswitch", "ns" }),
        ("virtual-boy", "Virtual Boy", new[] { "virtualboy", "vb", "virtual-boy" }),
        ("psx", "PlayStation", new[] { "psx", "ps1", "playstation" }),
        ("ps2", "PlayStation 2", new[] { "ps2", "playstation2" }),
        ("ps3", "PlayStation 3", new[] { "ps3", "playstation3" }),
        ("ps4", "PlayStation 4", new[] { "ps4", "playstation4" }),
        ("psp", "PlayStation Portable", new[] { "psp" }),
        ("xbox", "Xbox", new[] { "xbox" }),
        ("xbox360", "Xbox 360", new[] { "xbox360", "x360" }),
        ("win", "PC (Windows)", new[] { "windows", "pc", "win" }),
        ("genesis", "Sega Mega Drive/Genesis", new[] { "genesis", "megadrive", "md" }),
        ("sms", "Sega Master System", new[] { "mastersystem", "sms" }),
        ("game-gear", "Sega Game Gear", new[] { "gamegear", "gg", "game-gear" }),
        ("segacd", "Sega CD", new[] { "segacd", "megacd" }),
        ("sega32", "Sega 32X", new[] { "sega32x", "32x", "sega32" }),
        ("saturn", "Sega Saturn", new[] { "saturn" }),
        ("dc", "Dreamcast", new[] { "dreamcast", "dc" }),
        ("sg-1000", "SG-1000", new[] { "sg-1000", "sg1000" }),
        ("pce", "TurboGrafx-16/PC Engine", new[] { "pcengine", "tg16", "turbografx16", "pce" }),
        ("pcfx", "PC-FX", new[] { "pcfx", "pc-fx" }),
        ("arcade", "Arcade", new[] { "arcade", "mame", "fbneo", "fba" }),
        ("neogeomvs", "Neo Geo", new[] { "neogeo", "neogeomvs" }),
        ("neo-geo-pocket", "Neo Geo Pocket", new[] { "ngp", "neo-geo-pocket" }),
        ("neo-geo-pocket-color", "Neo Geo Pocket Color", new[] { "ngpc", "neo-geo-pocket-color" }),
        ("atari2600", "Atari 2600", new[] { "atari2600" }),
        ("atari5200", "Atari 5200", new[] { "atari5200" }),
        ("atari7800", "Atari 7800", new[] { "atari7800" }),
        ("lynx", "Atari Lynx", new[] { "atarilynx", "lynx" }),
        ("jaguar", "Atari Jaguar", new[] { "atarijaguar", "jaguar" }),
        ("wonderswan", "WonderSwan", new[] { "wonderswan", "ws" }),
        ("wonderswan-color", "WonderSwan Color", new[] { "wonderswancolor", "wsc", "wonderswan-color" }),
        ("3do", "3DO", new[] { "3do" }),
        ("colecovision", "ColecoVision", new[] { "colecovision", "coleco" }),
        ("intellivision", "Intellivision", new[] { "intellivision" }),
        ("msx", "MSX", new[] { "msx", "msx1" }),
        ("msx2", "MSX2", new[] { "msx2" }),
        ("c64", "Commodore 64", new[] { "c64" }),
        ("amiga", "Amiga", new[] { "amiga" }),
        ("vectrex", "Vectrex", new[] { "vectrex" }),
        ("fds", "Famicom Disk System", new[] { "fds", "famicomdisk" }),
        ("turbografx-cd", "TurboGrafx-CD/PC Engine CD", new[] { "pcenginecd", "tg-cd", "tgcd", "turbografx-cd" }),
        ("supergrafx", "PC Engine SuperGrafx", new[] { "supergrafx", "sgx" }),
        ("neo-geo-cd", "Neo Geo CD", new[] { "neogeocd", "neo-geo-cd" }),
        ("philips-cd-i", "Philips CD-i", new[] { "cdimono1", "cdi", "philips-cd-i" }),
        ("amiga-cd32", "Amiga CD32", new[] { "amigacd32", "cd32", "amiga-cd32" }),
        ("odyssey-2", "Odyssey 2/Videopac G7000", new[] { "odyssey2", "videopac", "odyssey-2" }),
        ("videopac-g7400", "Videopac+ G7400", new[] { "videopacplus", "videopac-g7400" }),
        ("dos", "MS-DOS", new[] { "dos", "msdos" }),
        ("atari-st", "Atari ST", new[] { "atarist", "atari-st" }),
        ("atari8bit", "Atari 8-bit", new[] { "atari800", "atarixe", "atari8bit" }),
        ("zxs", "ZX Spectrum", new[] { "zxspectrum", "zxs", "spectrum" }),
        ("zx81", "ZX81", new[] { "zx81" }),
        ("acpc", "Amstrad CPC", new[] { "amstradcpc", "cpc", "acpc" }),
        ("c128", "Commodore 128", new[] { "c128" }),
        ("vic-20", "Commodore VIC-20", new[] { "vic20", "c20", "vic-20" }),
        ("cpet", "Commodore PET", new[] { "pet", "cpet" }),
        ("sharp-x68000", "Sharp X68000", new[] { "x68000", "sharp-x68000" }),
        ("pc-8800-series", "NEC PC-8801", new[] { "pc88", "pc-8800-series" }),
        ("pc-9800-series", "NEC PC-9801", new[] { "pc98", "pc-9800-series" }),
        ("psp-minis", "PlayStation Minis", new[] { "pspminis", "psp-minis" }),
        ("naomi2", "Sega NAOMI 2", new[] { "naomi2" }),
        ("naomigd", "Sega NAOMI GD-ROM", new[] { "naomigd" }),
        ("stv", "Sega Titan Video", new[] { "stv" }),
        ("swancrystal", "SwanCrystal", new[] { "swancrystal" }),
        ("pocket-challenge-v2", "Pocket Challenge V2", new[] { "pcv2", "pocket-challenge-v2" }),
        ("atari-xegs", "Atari XEGS", new[] { "xegs", "atarixegs", "atari-xegs" }),
        ("amstrad-gx4000", "Amstrad GX4000", new[] { "gx4000", "amstrad-gx4000" }),
        ("c16", "Commodore 16", new[] { "c16" }),
        ("c-plus-4", "Commodore Plus/4", new[] { "plus4", "c-plus-4" }),
        ("commodore-cdtv", "Commodore CDTV", new[] { "cdtv", "amigacdtv", "commodore-cdtv" }),
        ("pc-8000", "NEC PC-8001", new[] { "pc80", "pc8000", "pc-8000" }),
        ("timex-sinclair-2068", "Timex Sinclair 2068", new[] { "ts2068", "timex-sinclair-2068" }),
        ("segacd32", "Sega CD 32X", new[] { "segacd32", "segacd32x" }),
        ("sega-pico", "Sega Pico", new[] { "segapico", "sega-pico" }),
        ("satellaview", "Satellaview", new[] { "satellaview" }),
        ("pc-booter", "PC Booter", new[] { "pcbooter", "pc-booter" }),
        ("pc-jr", "IBM PCjr", new[] { "pcjr", "pc-jr" }),
        ("pokemon-mini", "Pokémon Mini", new[] { "pokemini", "pokemon-mini" }),
        ("g-and-w", "Game & Watch", new[] { "gameandwatch", "gw", "g-and-w" }),
        ("supervision", "Watara Supervision", new[] { "supervision" }),
        ("mega-duck-slash-cougar-boy", "Mega Duck", new[] { "megaduck", "mega-duck-slash-cougar-boy" }),
        ("fairchild-channel-f", "Fairchild Channel F", new[] { "channelf", "fairchild-channel-f" }),
        ("vmu", "Dreamcast VMU", new[] { "vmu", "visual-memory-unit-slash-visual-memory-system" }),
        ("creativision", "CreatiVision", new[] { "crvision", "creativision" }),
        ("thomson-mo5", "Thomson MO5", new[] { "mo5", "thomson-mo5" }),
        ("thomson-to", "Thomson TO", new[] { "moto", "thomson", "thomson-to" }),
        ("x1", "Sharp X1", new[] { "x1", "sharpx1" }),
        ("enterprise", "Enterprise", new[] { "enterprise", "ep128" }),
        ("tvc", "Videoton TVC", new[] { "tvc" }),
        ("uzebox", "Uzebox", new[] { "uzebox" }),
        ("tic-80", "TIC-80", new[] { "tic80", "tic-80" }),
        ("wasm-4", "WASM-4", new[] { "wasm4", "wasm-4" }),
        ("arduboy", "Arduboy", new[] { "arduboy" }),
        ("lowresnx", "LowRes NX", new[] { "lowresnx" }),
        ("vircon32", "Vircon32", new[] { "vircon32" })
    };

    // Files that sit beside games but are not games. .md stays out of this list: it is a Mega Drive ROM.
    private static readonly HashSet<string> IgnoredExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".nfo", ".pdf", ".htm", ".html", ".url",
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".mp4", ".mkv", ".avi",
        ".xml", ".json", ".dat", ".ini", ".cfg", ".db", ".log", ".sav", ".srm", ".state", ".sha1", ".md5", ".sfv"
    };

    // Track files that a .ccd or .toc names only by sharing its base name.
    private static readonly HashSet<string> DiscTrackExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".bin", ".img", ".sub", ".raw"
    };

    private static readonly HashSet<string> IgnoredFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "media", "images", "videos", "manuals", "snap", "snaps", "screenshots", "covers", "boxart",
        "saves", "states", "savestates", "downloaded_media", "bios", "system"
    };

    private static readonly Regex TrailingTags = new Regex(@"(\s*[\(\[][^\)\]]*[\)\]])+\s*$", RegexOptions.Compiled);

    public static (string Slug, string Name)? MatchFolder(string folderName)
    {
        foreach (var system in KnownSystems)
        {
            if (system.Folders.Any(folder => string.Equals(folder, folderName, StringComparison.OrdinalIgnoreCase)))
            {
                return (system.Slug, system.Name);
            }
        }

        return null;
    }

    // Makes a folder for each system the root doesn't already have under any accepted name. The first
    // name listed for a system is the one ES-DE uses, so other frontends can share the folder.
    public static int CreateSystemFolders(string rootPath)
    {
        Directory.CreateDirectory(rootPath);

        var existing = new HashSet<string>(
            Directory.EnumerateDirectories(rootPath).Select(Path.GetFileName),
            StringComparer.OrdinalIgnoreCase);
        int created = 0;

        foreach (var system in KnownSystems)
        {
            if (system.Folders.Any(existing.Contains))
            {
                continue;
            }

            Directory.CreateDirectory(Path.Combine(rootPath, system.Folders[0]));
            created++;
        }

        return created;
    }

    public static LocalLibraryScan Scan(string rootPath)
    {
        var result = new LocalLibraryScan();

        if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
        {
            return result;
        }

        var systemFolders = new List<(string Path, string Slug, string Name)>();
        var rootMatch = MatchFolder(Path.GetFileName(Path.TrimEndingDirectorySeparator(rootPath)));

        // The chosen folder can itself be a system folder, such as .../roms/snes.
        if (rootMatch.HasValue)
        {
            systemFolders.Add((rootPath, rootMatch.Value.Slug, rootMatch.Value.Name));
        }
        else
        {
            foreach (string folder in SafeDirectories(rootPath).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                string folderName = Path.GetFileName(folder);
                var match = MatchFolder(folderName);

                if (match.HasValue)
                {
                    systemFolders.Add((folder, match.Value.Slug, match.Value.Name));
                }
                else if (!folderName.StartsWith(".") && !IgnoredFolders.Contains(folderName))
                {
                    result.UnrecognisedFolders.Add(folderName);
                }
            }
        }

        var usedGameIds = new HashSet<int>();

        // Two folders for one system, such as genesis and megadrive, merge into one system.
        foreach (var group in systemFolders.GroupBy(folder => folder.Slug))
        {
            var system = new GameSystem
            {
                Id = StableId("system:" + group.Key),
                Slug = group.Key,
                IgdbSlug = group.Key,
                Name = group.First().Name
            };

            var games = new List<Game>();

            foreach (var folder in group)
            {
                CollectGames(folder.Path, rootPath, system, games, usedGameIds, 0);
            }

            if (games.Count == 0)
            {
                continue;
            }

            DisambiguateNames(games);
            games.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
            system.RomCount = games.Count;
            result.Systems.Add(system);
            result.Games[system.Id] = games;
        }

        result.Systems.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private static void CollectGames(string folder, string rootPath, GameSystem system, List<Game> games, HashSet<int> usedGameIds, int depth)
    {
        string[] files = SafeFiles(folder);
        var skipped = FilesCoveredByDiscIndexes(folder, files);

        foreach (string file in files.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            string fileName = Path.GetFileName(file);
            string extension = Path.GetExtension(file);

            if (fileName.StartsWith(".") || string.IsNullOrEmpty(extension) || IgnoredExtensions.Contains(extension) || skipped.Contains(fileName))
            {
                continue;
            }

            // A Switch update or add-on file belongs to a game. It stays out of the list.
            if (system.Slug == SwitchSlug && IsSwitchGameFile(file) && IsSwitchAddOnFile(fileName))
            {
                continue;
            }

            string relativePath = Path.GetRelativePath(rootPath, file);
            int id = StableId(relativePath.Replace('\\', '/').ToLowerInvariant());

            while (!usedGameIds.Add(id))
            {
                id = id == int.MaxValue ? 1 : id + 1;
            }

            long size = 0;

            try
            {
                size = new FileInfo(file).Length;
            }
            catch (IOException)
            {
            }

            games.Add(new Game
            {
                Id = id,
                Name = CleanName(Path.GetFileNameWithoutExtension(fileName)),
                LocalFilename = fileName,
                LocalPath = Path.GetFullPath(file),
                FileSizeBytes = size,
                PlatformId = system.Id,
                PlatformSlug = system.Slug,
                PlatformDisplayName = system.Name,
                Files = new List<RomFile> { new RomFile { Id = id, FileName = fileName, FullPath = Path.GetFullPath(file) } },
                System = system
            });
        }

        if (depth >= MaximumFolderDepth)
        {
            return;
        }

        foreach (string subfolder in SafeDirectories(folder))
        {
            string name = Path.GetFileName(subfolder);

            if (name.StartsWith(".") || IgnoredFolders.Contains(name))
            {
                continue;
            }

            if (IsFolderGameCompanion(system.Slug, subfolder))
            {
                continue;
            }

            string folderGameBootFile = FindFolderGameBootFile(system.Slug, subfolder);

            if (folderGameBootFile != null)
            {
                games.Add(BuildFolderGame(subfolder, folderGameBootFile, rootPath, system, usedGameIds));
                continue;
            }

            CollectGames(subfolder, rootPath, system, games, usedGameIds, depth + 1);
        }
    }

    private const string PlayStation3Slug = "ps3";

    private const string PlayStation4Slug = "ps4";

    private const string WiiUSlug = "wiiu";

    private const string SwitchSlug = "switch";

    // The ending a folder game's name carries in place of a file extension, per console.
    public static string FolderGameExtensionFor(string systemSlug)
    {
        switch (systemSlug)
        {
            case WiiUSlug:
                return ".wiiu";

            case SwitchSlug:
                return ".switch";

            case PlayStation4Slug:
                return ".ps4";

            default:
                return ".ps3";
        }
    }

    // The program inside a game that is a folder of its own, or null when the folder holds loose
    // games. PS3, PS4 and Wii U are the consoles whose games come as folders. A Switch game is a
    // folder when its update and add-on files sit with it.
    public static string FindFolderGameBootFile(string systemSlug, string folder)
    {
        switch (systemSlug)
        {
            case SwitchSlug:
                return FindSwitchBootFile(folder);

            case PlayStation3Slug:
                return FindPlayStation3BootFile(folder);

            case PlayStation4Slug:
                return FindPlayStation4BootFile(folder);

            case WiiUSlug:
                return FindWiiUBootFile(folder);

            default:
                return null;
        }
    }

    // A PS3 game is often a folder: a disc copy keeps its program in PS3_GAME/USRDIR, and a game
    // from the PlayStation Store keeps it in USRDIR. The folder lists as one game, and RPCS3 is
    // handed the program inside it.
    public static string FindPlayStation3BootFile(string folder)
    {
        string[] candidates =
        {
            Path.Combine(folder, "PS3_GAME", "USRDIR", "EBOOT.BIN"),
            Path.Combine(folder, "USRDIR", "EBOOT.BIN")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    // True for a console whose game of several files keeps a folder of its own when it downloads,
    // even with the files side by side. A Switch game does: Eden is pointed at that folder and
    // loads the update and add-on files in it.
    public static bool KeepsDownloadedGameFolder(string systemSlug)
    {
        return systemSlug == SwitchSlug;
    }

    // The file to start in a downloaded game's folder. The library says the folder is one game,
    // so a Switch folder gives its most likely base game file.
    public static string FindDownloadedGameBootFile(string systemSlug, string folder)
    {
        return systemSlug == SwitchSlug ? FindSwitchBaseFile(folder) : FindFolderGameBootFile(systemSlug, folder);
    }

    // A Switch title ID is 16 hex digits starting 01. A base game's ID ends in 000, its update's
    // in 800, and each add-on has an ID of its own. Dumping tools write the ID into the file name.
    private static readonly Regex SwitchTitleId = new Regex(@"(?<![0-9A-Fa-f])01[0-9A-Fa-f]{14}(?![0-9A-Fa-f])", RegexOptions.Compiled);

    // Names that mark an update or add-on file when the name carries no title ID: a tag such as
    // [UPD], (Update 1.2) or [DLC], the words update or DLC, or a version tag above zero such as
    // [v65536].
    private static readonly Regex SwitchAddOnMarker = new Regex(
        @"[\[\(]\s*(upd|update|dlc|patch)\b[^\]\)]*[\]\)]|(?<![A-Za-z])(update|dlc)(?![A-Za-z])|[\[\(]v[1-9][0-9]*[\]\)]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static bool IsSwitchGameFile(string file)
    {
        string extension = Path.GetExtension(file);
        return string.Equals(extension, ".nsp", StringComparison.OrdinalIgnoreCase) || string.Equals(extension, ".xci", StringComparison.OrdinalIgnoreCase);
    }

    // True for a Switch update or add-on file, going by the title ID in its name, or by its name
    // when it has no ID.
    public static bool IsSwitchAddOnFile(string fileName)
    {
        Match titleId = SwitchTitleId.Match(fileName);

        if (titleId.Success)
        {
            return !titleId.Value.EndsWith("000", StringComparison.Ordinal);
        }

        return SwitchAddOnMarker.IsMatch(fileName);
    }

    private static string[] SwitchGameFilesIn(string folder, bool withSubfolders)
    {
        try
        {
            return Directory.GetFiles(folder, "*", withSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Where(IsSwitchGameFile)
                .ToArray();
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private static long SafeFileLength(string file)
    {
        try
        {
            return new FileInfo(file).Length;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    // The base game among the .nsp and .xci files of one Switch game's folder: a file that is no
    // update or add-on, a cartridge image before an eShop file, then the largest. Files at the
    // top of the folder come first, and folders below it are searched when the top holds none.
    public static string FindSwitchBaseFile(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        string[] files = SwitchGameFilesIn(folder, false);

        if (files.Length == 0)
        {
            files = SwitchGameFilesIn(folder, true);
        }

        return files
            .Where(file => !IsSwitchAddOnFile(Path.GetFileName(file)))
            .OrderByDescending(file => string.Equals(Path.GetExtension(file), ".xci", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(SafeFileLength)
            .ThenBy(file => file, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    // A local Switch folder is one game when it holds one base game file with update or add-on
    // files beside it or in folders below it. A folder holding several base games holds loose
    // games, and each lists by itself.
    public static string FindSwitchBootFile(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        string[] baseFiles = SwitchGameFilesIn(folder, true).Where(file => !IsSwitchAddOnFile(Path.GetFileName(file))).ToArray();

        if (baseFiles.Length != 1 || Path.GetDirectoryName(Path.GetFullPath(baseFiles[0])) != Path.GetFullPath(Path.TrimEndingDirectorySeparator(folder)))
        {
            return null;
        }

        return SwitchGameFilesIn(folder, true).Length > 1 ? baseFiles[0] : null;
    }

    // An extracted PS4 game is a folder holding eboot.bin, its program, beside sce_sys. The folder
    // lists as one game, and shadPS4 is handed the program inside it.
    public static string FindPlayStation4BootFile(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        return SafeFiles(folder)
            .FirstOrDefault(file => string.Equals(Path.GetFileName(file), "eboot.bin", StringComparison.OrdinalIgnoreCase));
    }

    // The endings shadPS4 looks for beside a game's folder: "Game-UPDATE" or "Game-patch" holds the
    // game's update and "Game-mods" its mods. shadPS4 lays them over the game by itself.
    private static readonly string[] PlayStation4CompanionEndings = { "-UPDATE", "-patch", "-mods" };

    // True for a folder that belongs to the game folder beside it, such as a PS4 game's update.
    // It stays out of the list, and the game it belongs to is the one entry.
    private static bool IsFolderGameCompanion(string systemSlug, string folder)
    {
        if (systemSlug != PlayStation4Slug)
        {
            return false;
        }

        string trimmedFolder = Path.TrimEndingDirectorySeparator(folder);

        foreach (string ending in PlayStation4CompanionEndings)
        {
            if (trimmedFolder.EndsWith(ending, StringComparison.Ordinal)
                && FindPlayStation4BootFile(trimmedFolder.Substring(0, trimmedFolder.Length - ending.Length)) != null)
            {
                return true;
            }
        }

        return false;
    }

    // An extracted Wii U game is a folder holding code, content and meta. Its program is the .rpx
    // file in code. A game kept as the eShop delivers it is a folder of .app files beside
    // title.tmd, and title.tmd is what Cemu opens. Either folder lists as one game.
    public static string FindWiiUBootFile(string folder)
    {
        string codeFolder = Path.Combine(folder, "code");

        if (Directory.Exists(codeFolder) && Directory.Exists(Path.Combine(folder, "content")) && Directory.Exists(Path.Combine(folder, "meta")))
        {
            string program = SafeFiles(codeFolder)
                .Where(file => string.Equals(Path.GetExtension(file), ".rpx", StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (program != null)
            {
                return program;
            }
        }

        string titleIndex = Path.Combine(folder, "title.tmd");

        return File.Exists(titleIndex) ? titleIndex : null;
    }

    private static Game BuildFolderGame(string folder, string bootFile, string rootPath, GameSystem system, HashSet<int> usedGameIds)
    {
        // ES-DE names PS3 folders "Game.ps3". The name is kept in that form, with the console's own
        // ending, so the code that reads a title out of a file name treats a folder the way it
        // treats a file.
        string folderGameExtension = FolderGameExtensionFor(system.Slug);
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        string title = folderName.EndsWith(folderGameExtension, StringComparison.OrdinalIgnoreCase)
            ? folderName.Substring(0, folderName.Length - folderGameExtension.Length)
            : folderName;
        string relativePath = Path.GetRelativePath(rootPath, folder);
        int id = StableId(relativePath.Replace('\\', '/').ToLowerInvariant());

        while (!usedGameIds.Add(id))
        {
            id = id == int.MaxValue ? 1 : id + 1;
        }

        return new Game
        {
            Id = id,
            Name = CleanName(title),
            LocalFilename = title + folderGameExtension,
            LocalPath = Path.GetFullPath(bootFile),
            PlatformId = system.Id,
            PlatformSlug = system.Slug,
            PlatformDisplayName = system.Name,
            Files = new List<RomFile> { new RomFile { Id = id, FileName = title + folderGameExtension, FullPath = Path.GetFullPath(bootFile) } },
            System = system
        };
    }

    // A disc lists once, through its .cue, .gdi, .ccd or .toc; the track files those point at are
    // not separate games. Discs listed in an .m3u play through the playlist. A .bin that nothing
    // points at stays, since Genesis and Atari ROMs often use that extension.
    private static HashSet<string> FilesCoveredByDiscIndexes(string folder, string[] files)
    {
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string file in files)
        {
            string extension = Path.GetExtension(file).ToLowerInvariant();

            switch (extension)
            {
                case ".cue":
                    foreach (string line in SafeLines(file))
                    {
                        string track = MatchedFileName(CueFileLine.Match(line));

                        if (track != null)
                        {
                            covered.Add(track);
                        }
                    }
                    break;

                case ".gdi":
                    foreach (string line in SafeLines(file).Skip(1))
                    {
                        string track = MatchedFileName(GdiTrackLine.Match(line));

                        if (track != null)
                        {
                            covered.Add(track);
                        }
                    }
                    break;

                case ".ccd":
                case ".toc":
                    string baseName = Path.GetFileNameWithoutExtension(file);

                    foreach (string trackExtension in DiscTrackExtensions)
                    {
                        covered.Add(baseName + trackExtension);
                    }
                    break;

                case ".m3u":
                    foreach (string line in SafeLines(file))
                    {
                        string entry = line.Trim();

                        if (entry.Length > 0 && !entry.StartsWith("#"))
                        {
                            covered.Add(Path.GetFileName(entry.Replace('\\', '/')));
                        }
                    }
                    break;
            }
        }

        return covered;
    }

    // The first file a .m3u, .cue or .gdi points at, beside that index file.
    public static string FirstDiscFile(string indexPath)
    {
        string folder = Path.GetDirectoryName(indexPath);
        string extension = Path.GetExtension(indexPath).ToLowerInvariant();

        foreach (string line in extension == ".gdi" ? SafeLines(indexPath).Skip(1) : SafeLines(indexPath))
        {
            string file = extension switch
            {
                ".cue" => MatchedFileName(CueFileLine.Match(line)),
                ".gdi" => MatchedFileName(GdiTrackLine.Match(line)),
                _ => line.Trim().Length > 0 && !line.TrimStart().StartsWith("#") ? line.Trim() : null
            };

            if (file != null)
            {
                return Path.Combine(folder, file);
            }
        }

        return null;
    }

    private static string MatchedFileName(Match match)
    {
        if (!match.Success)
        {
            return null;
        }

        string value = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        return Path.GetFileName(value.Replace('\\', '/'));
    }

    private static readonly Regex CueFileLine = new Regex("^\\s*FILE\\s+(?:\"([^\"]+)\"|(\\S+))", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // "1 0 4 2352 track01.bin 0", where the file name may be quoted.
    private static readonly Regex GdiTrackLine = new Regex("^\\s*\\d+\\s+\\d+\\s+\\d+\\s+\\d+\\s+(?:\"([^\"]+)\"|(\\S+))", RegexOptions.Compiled);

    private static string CleanName(string fileNameWithoutExtension)
    {
        string cleaned = TrailingTags.Replace(fileNameWithoutExtension, "").Trim();
        return cleaned.Length > 0 ? cleaned : fileNameWithoutExtension;
    }

    // Region and revision tags come off the names. Where that leaves two games with one name,
    // both keep their full file names.
    private static void DisambiguateNames(List<Game> games)
    {
        foreach (var duplicates in games.GroupBy(game => game.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            foreach (Game game in duplicates)
            {
                game.Name = Path.GetFileNameWithoutExtension(game.LocalFilename);
            }
        }
    }

    // FNV-1a, kept positive and non-zero, so a game keeps its id across scans.
    public static int StableId(string key)
    {
        uint hash = 2166136261;

        foreach (char character in key)
        {
            hash ^= character;
            hash *= 16777619;
        }

        int id = (int)(hash & 0x7FFFFFFF);
        return id == 0 ? 1 : id;
    }

    private static string[] SafeFiles(string folder)
    {
        try
        {
            return Directory.GetFiles(folder);
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            GD.PrintErr($"[Library] couldn't read {folder}: {exception.Message}");
            return Array.Empty<string>();
        }
    }

    private static string[] SafeDirectories(string folder)
    {
        try
        {
            return Directory.GetDirectories(folder);
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            GD.PrintErr($"[Library] couldn't read {folder}: {exception.Message}");
            return Array.Empty<string>();
        }
    }

    private static string[] SafeLines(string file)
    {
        try
        {
            return File.ReadAllLines(file);
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }
}
