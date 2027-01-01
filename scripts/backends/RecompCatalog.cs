using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// One release file of a recomp, as the catalog names it, with the checksum it must match.
public class RecompReleaseFile
{
    public string FileName { get; set; }

    // Where to download it, for recomps released outside GitHub. GitHub files are found from the
    // recomp's repository and tag.
    public string Url { get; set; }

    public string Sha256 { get; set; }

    // The catalog's virus check of the file: green (clean), yellow (flagged), red (flagged as
    // harmful) or pending (not checked yet).
    public string Scan { get; set; }

    // A yellow file the catalog's team looked at and cleared.
    public bool Reviewed { get; set; }

    // Only files that came out clean, or were flagged and then cleared by hand, are installed.
    public bool PassedScan => Scan == "green" || (Scan == "yellow" && Reviewed);
}

// A copy of a game a recomp accepts: its size and its CRC32, for one region, revision or byte order.
public class RecompAcceptedDump
{
    public string Name { get; set; }

    public long SizeBytes { get; set; }

    public string Crc32 { get; set; }
}

// Whether a player's copy of a game is one a recomp accepts.
public enum RecompRomCheck
{
    // The recomp accepts this copy.
    Accepted,

    // Either the recomp does not say which copies it accepts, or GillCube has no checksum for the copy.
    Unknown,

    // The recomp names the copies it accepts, and this is none of them.
    Rejected
}

// One recomp in the catalog, installed or not.
public class CatalogRecomp
{
    public string Id { get; set; }

    // The recomp project's own name, such as "Zelda 64: Recompiled".
    public string ProjectName { get; set; }

    // The original game's name, such as "The Legend of Zelda: Majora's Mask".
    public string GameName { get; set; }

    // The catalog's id for the console the game came from, such as n64 or x360.
    public string Origin { get; set; }

    public string Author { get; set; }

    public string Summary { get; set; }

    // What the player has to own, in the catalog's words.
    public string Needs { get; set; }

    // The GitHub project, as owner/name.
    public string Repository { get; set; }

    // The release tag of the newest version, such as v1.2.2.
    public string ReleaseTag { get; set; }

    public string Version { get; set; }

    // Offered by the player's own server, which also holds its files. See ServerRecomps.
    public bool FromServer { get; set; }

    // What is known to go wrong in a recomp that didn't pass GillCube's tests, in a sentence for the
    // player. Null for a recomp that passed. See ConfigManager.ShowExperimentalRecomps.
    public string KnownProblems { get; set; }

    public bool IsExperimental => KnownProblems != null;

    // Nobody has played this port on this system yet, by the server's word. Each system has its own
    // entry, so a port played on Windows can still be untested on Linux.
    public bool IsUntested { get; set; }

    // Reads only Xbox controllers (XInput), so a mapping made in GillCube does nothing in it.
    public bool XboxControllersOnly { get; set; }

    // IGDB ids of the games this recomp plays. Most recomps play one game; a few play several.
    public HashSet<long> IgdbIds { get; set; } = new HashSet<long>();

    // The names of the games this recomp plays, for matching when a game has no IGDB id.
    public List<string> GameNames { get; set; } = new List<string>();

    // The operating systems a build exists for: windows, linux, macos.
    public HashSet<string> Systems { get; set; } = new HashSet<string>();

    // The release file per operating system, when the catalog names it exactly.
    public Dictionary<string, RecompReleaseFile> ReleaseFiles { get; set; } = new Dictionary<string, RecompReleaseFile>();

    // The release file's name pattern per operating system, with * for the version.
    public Dictionary<string, string> ReleaseFilePatterns { get; set; } = new Dictionary<string, string>();

    // The recomp's own description of its setup and start (RecompLauncher's recomplauncher.json
    // format), when it has one. Kept as text until something needs it.
    public string ManifestJson { get; set; }

    public bool HasManifest => !string.IsNullOrEmpty(ManifestJson);

    // The copies of the game this recomp accepts. Empty when the catalog does not say.
    public List<RecompAcceptedDump> AcceptedDumps { get; set; } = new List<RecompAcceptedDump>();

    // Checks a game's files against the copies this recomp accepts. A checksum decides when both
    // sides have one. Otherwise a demo, prototype, hack or other special release is turned down by
    // the tags in its name, since recomps are built from the retail game.
    public RecompRomCheck CheckGame(Game game)
    {
        if (game == null)
        {
            return RecompRomCheck.Unknown;
        }

        var fileChecksums = (game.Files ?? new List<RomFile>())
            .Select(file => NormaliseCrc32(file.CrcHash))
            .Append(NormaliseCrc32(game.CrcHash))
            .Where(checksum => checksum != null)
            .ToList();

        // GillCube's recipe for the recomp, when it lists copies, knows better than the manifest.
        List<RecompAcceptedDump> acceptedDumps = RecompRecipes.AcceptedDumps(Id) ?? AcceptedDumps;

        if (acceptedDumps.Count > 0 && fileChecksums.Count > 0)
        {
            return fileChecksums.Any(checksum => acceptedDumps.Any(dump => dump.Crc32 == checksum))
                ? RecompRomCheck.Accepted
                : RecompRomCheck.Rejected;
        }

        return IsSpecialRelease(game.Name) || IsSpecialRelease(game.LocalFilename)
            ? RecompRomCheck.Rejected
            : RecompRomCheck.Unknown;
    }

    // No-Intro and Redump tags in brackets, such as (Demo) or (Beta 2), and GoodTools flags such as
    // [b1] for a bad dump or [h] for a hack.
    private static readonly System.Text.RegularExpressions.Regex SpecialReleaseTag = new System.Text.RegularExpressions.Regex(
        @"\([^)]*\b(Demo|Sample|Beta|Proto|Prototype|Kiosk|LodgeNet|Debug|Hack|Pirate|Unl|Aftermarket|Promo|Preview|Arcade)\b[^)]*\)|\[(b|h|t|o|p)\d*[^\]]*\]",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private bool IsSpecialRelease(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        // An arcade recomp is built from the arcade release, so the tag says nothing there.
        foreach (System.Text.RegularExpressions.Match tag in SpecialReleaseTag.Matches(name))
        {
            if (Origin == "arcade" && tag.Groups[1].Value.Equals("Arcade", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    // Lower case and eight digits, so "0198B9E0E" and "198b9e0e" read the same.
    public static string NormaliseCrc32(string checksum)
    {
        if (string.IsNullOrWhiteSpace(checksum))
        {
            return null;
        }

        string digits = checksum.Trim().ToLowerInvariant();

        if (digits.StartsWith("0x"))
        {
            digits = digits.Substring(2);
        }

        if (digits.Length > 8 || !digits.All(Uri.IsHexDigit))
        {
            return null;
        }

        return digits.PadLeft(8, '0');
    }

    public bool RunsHere => Systems.Contains(RecompCatalog.CurrentOperatingSystem);
}

// The list of recomps that exist, synced from the catalog RecompLauncher publishes. GillCube uses its
// download and setup details and leaves out its artwork: a recomp shows the art of the game it
// converts, from the player's own library.
public static class RecompCatalog
{
    // GillCube's own list, built by tools/recomps/build_index.py and published to gh-pages.
    private const string CatalogUrl = "https://howdodownhill.github.io/rombox/recomps/index.json";
    private const string CatalogFileName = "index.json";

    // The catalog changes a few times a day at most. It is asked for again after this long, and a
    // request for an unchanged catalog costs a few bytes.
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);

    // The server's own list is one small file. Play asks for it every time, so a port updated there
    // reaches the player at once.
    private static readonly TimeSpan ServerRefreshInterval = TimeSpan.FromMinutes(1);

    // How long Play waits for the server's list. An unreachable server is left alone for the
    // interval above, so it holds up one Play and lets the next ones through.
    private static readonly TimeSpan PlayPatience = TimeSpan.FromSeconds(3);
    private static DateTime serverLastSilent = DateTime.MinValue;

    private static readonly HttpClient httpClient = CreateHttpClient();
    private static readonly SemaphoreSlim refreshTurn = new SemaphoreSlim(1, 1);

    private static string loadedStamp;
    private static volatile IReadOnlyList<CatalogRecomp> entries = Array.Empty<CatalogRecomp>();
    private static volatile IReadOnlyDictionary<string, string> replacedIds = new Dictionary<string, string>();

    public static string CurrentOperatingSystem => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

    // Every recomp in the catalog, from the last copy read. Empty until a copy is on disk.
    public static IReadOnlyList<CatalogRecomp> Entries => entries;

    // Recomps the catalog has renamed, old id to new id.
    public static IReadOnlyDictionary<string, string> ReplacedIds => replacedIds;

    // Changes each time a different copy of the catalog is read, so lists built from it know to rebuild.
    public static string LoadedStamp => loadedStamp;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(HttpHandlers.CreateForApi()) { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GillCube/1.0");
        return client;
    }

    public static string CatalogDirectory(ConfigManager configManager)
    {
        return Path.Combine(RecompInstallDirectory(configManager), "_catalog");
    }

    // Where GillCube keeps the recomps it installs, one folder each, and its copy of the catalog.
    public static string RecompInstallDirectory(ConfigManager configManager)
    {
        return Path.Combine(configManager.ApplicationRootDirectory, "recomps");
    }

    // Reads the copy on disk, if it is newer than the one already read. Safe to call often.
    public static bool LoadFromDisk(ConfigManager configManager)
    {
        bool recipesChanged = RecompRecipes.LoadFromDisk(configManager);
        return LoadCatalogFromDisk(configManager) || recipesChanged;
    }

    private static bool LoadCatalogFromDisk(ConfigManager configManager)
    {
        string catalogFilePath = Path.Combine(CatalogDirectory(configManager), CatalogFileName);

        if (!File.Exists(catalogFilePath))
        {
            return false;
        }

        string stamp = StampOf(catalogFilePath) + ServerRecomps.Stamp(configManager);

        if (stamp == loadedStamp)
        {
            return false;
        }

        try
        {
            using FileStream catalogFile = File.OpenRead(catalogFilePath);
            using JsonDocument catalogDocument = JsonDocument.Parse(catalogFile);
            var (parsedEntries, parsedReplacedIds) = Parse(catalogDocument.RootElement);
            int fromServer = AddServerEntries(configManager, parsedEntries);

            entries = parsedEntries;
            replacedIds = parsedReplacedIds;
            loadedStamp = stamp;
            Godot.GD.Print($"[Recomps] the catalog lists {parsedEntries.Count} recomp(s), {parsedEntries.Count(entry => entry.RunsHere)} with a build for this computer.{(fromServer > 0 ? $" {fromServer} come from the server." : "")}");
            return true;
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Recomps] could not read the recomp catalog: {exception.Message}");
            return false;
        }
    }

    // Puts the server's own recomps in the list, each in place of the public one of the same id.
    private static int AddServerEntries(ConfigManager configManager, List<CatalogRecomp> parsedEntries)
    {
        string text = ServerRecomps.ReadText(configManager);

        if (text == null)
        {
            return 0;
        }

        try
        {
            using JsonDocument serverDocument = JsonDocument.Parse(text);
            List<CatalogRecomp> serverEntries = Parse(serverDocument.RootElement).Entries;
            var serverIds = new HashSet<string>(serverEntries.Select(entry => entry.Id), StringComparer.OrdinalIgnoreCase);

            foreach (CatalogRecomp entry in serverEntries)
            {
                entry.FromServer = true;
            }

            parsedEntries.RemoveAll(entry => serverIds.Contains(entry.Id));
            parsedEntries.AddRange(serverEntries);
            return serverEntries.Count;
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Recomps] could not read the server's recomps: {exception.Message}");
            return 0;
        }
    }

    // Whether the last refresh couldn't read the public list or the server's.
    public static bool LastRefreshFailed { get; private set; }

    // Downloads the catalog when the copy on disk is older than an hour, or when forced. The server's
    // own list is asked for after a minute. Returns true
    // when a different catalog was read. A failed download leaves the copy on disk in use.
    public static async Task<bool> RefreshAsync(ConfigManager configManager, RomMAPI romMAPI, bool force = false)
    {
        await refreshTurn.WaitAsync();

        try
        {
            Directory.CreateDirectory(CatalogDirectory(configManager));
            File.WriteAllText(Path.Combine(RecompInstallDirectory(configManager), ".gdignore"), "");

            bool serverAnswered = await ServerRecomps.RefreshAsync(configManager, romMAPI, ServerRefreshInterval, force);

            // Without a server that offers recomps none are shown, so the public lists aren't needed.
            if (!ServerRecomps.AreOffered(configManager))
            {
                LastRefreshFailed = !serverAnswered;
                return false;
            }

            // A catalog that does not read is thrown away, and the last good copy stays.
            CachedDownload.Outcome outcome = await CachedDownload.RefreshAsync(
                httpClient, CatalogUrl, Path.Combine(CatalogDirectory(configManager), CatalogFileName), RefreshInterval, force,
                downloadedPath =>
                {
                    using FileStream downloadedFile = File.OpenRead(downloadedPath);
                    using JsonDocument downloadedDocument = JsonDocument.Parse(downloadedFile);

                    if (!downloadedDocument.RootElement.TryGetProperty("apps", out JsonElement appsElement) || appsElement.ValueKind != JsonValueKind.Array)
                    {
                        throw new InvalidDataException("the download has no list of recomps");
                    }
                },
                "[Recomps]");

            if (outcome == CachedDownload.Outcome.Replaced)
            {
                Godot.GD.Print("[Recomps] downloaded a new copy of the recomp catalog.");
            }

            LastRefreshFailed = outcome == CachedDownload.Outcome.Failed || !serverAnswered;
            bool recipesChanged = await RecompRecipes.RefreshAsync(configManager, httpClient, force);
            return LoadFromDisk(configManager) || recipesChanged;
        }

        finally
        {
            refreshTurn.Release();
        }
    }

    // Reads the server's own list again before a port starts. Returns true when it changed.
    public static async Task<bool> RefreshServerListAsync(ConfigManager configManager, RomMAPI romMAPI)
    {
        // A refresh already running may be downloading the big public list, which Play doesn't need.
        if (DateTime.UtcNow - serverLastSilent < ServerRefreshInterval || !await refreshTurn.WaitAsync(PlayPatience))
        {
            return false;
        }

        try
        {
            if (!await ServerRecomps.RefreshAsync(configManager, romMAPI, ServerRefreshInterval, true, PlayPatience))
            {
                serverLastSilent = DateTime.UtcNow;
            }

            return LoadFromDisk(configManager);
        }

        finally
        {
            refreshTurn.Release();
        }
    }

    private static string StampOf(string catalogFilePath)
    {
        return $"{catalogFilePath}|{File.GetLastWriteTimeUtc(catalogFilePath).Ticks}|{new FileInfo(catalogFilePath).Length}";
    }

    private static (List<CatalogRecomp> Entries, Dictionary<string, string> ReplacedIds) Parse(JsonElement root)
    {
        var parsedEntries = new List<CatalogRecomp>();
        var parsedReplacedIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("replaced", out JsonElement replacedElement) && replacedElement.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty replacedEntry in replacedElement.EnumerateObject())
            {
                if (replacedEntry.Value.ValueKind == JsonValueKind.String)
                {
                    parsedReplacedIds[replacedEntry.Name] = replacedEntry.Value.GetString();
                }
            }
        }

        if (!root.TryGetProperty("apps", out JsonElement appsElement) || appsElement.ValueKind != JsonValueKind.Array)
        {
            return (parsedEntries, parsedReplacedIds);
        }

        foreach (JsonElement appElement in appsElement.EnumerateArray())
        {
            CatalogRecomp entry = ParseEntry(appElement);

            if (entry != null)
            {
                parsedEntries.Add(entry);
            }
        }

        return (parsedEntries, parsedReplacedIds);
    }

    private static CatalogRecomp ParseEntry(JsonElement appElement)
    {
        string id = ReadString(appElement, "id");
        string origin = ReadString(appElement, "origin");

        // Announced recomps with nothing to download yet are left out.
        if (id == null || origin == null || ReadBool(appElement, "soon"))
        {
            return null;
        }

        var entry = new CatalogRecomp
        {
            Id = id,
            Origin = origin,
            ProjectName = ReadString(appElement, "name") ?? id,
            GameName = ReadString(appElement, "game"),
            Author = ReadString(appElement, "author"),
            Summary = AppIdentity.InShownText(ReadString(appElement, "blurb")),
            Needs = AppIdentity.InShownText(ReadString(appElement, "needs")),
            Repository = ReadString(appElement, "repo"),
            ReleaseTag = ReadString(appElement, "tag"),
            Version = ReadString(appElement, "version"),
            KnownProblems = AppIdentity.InShownText(ReadString(appElement, "experimental")),
            IsUntested = ReadBool(appElement, "untested"),
            XboxControllersOnly = ReadBool(appElement, "xbox_controllers_only")
        };

        AddGame(entry, entry.GameName, appElement);

        if (appElement.TryGetProperty("games", out JsonElement gamesElement) && gamesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement gameElement in gamesElement.EnumerateArray())
            {
                AddGame(entry, ReadString(gameElement, "name"), gameElement);
            }
        }

        if (appElement.TryGetProperty("systems", out JsonElement systemsElement) && systemsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement systemElement in systemsElement.EnumerateArray())
            {
                if (systemElement.ValueKind == JsonValueKind.String)
                {
                    entry.Systems.Add(systemElement.GetString());
                }
            }
        }

        // Files a recomp's setup needs a newer GillCube for are listed under newer_files, with the
        // version they need, so an older GillCube doesn't offer them.
        string neededVersion = ReadString(appElement, "needs_rombox");
        string filesKey = neededVersion == null ? "files" : AppUpdater.IsAtLeast(neededVersion) ? "newer_files" : null;

        if (filesKey != null && appElement.TryGetProperty(filesKey, out JsonElement filesElement) && filesElement.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty fileEntry in filesElement.EnumerateObject())
            {
                string fileName = ReadString(fileEntry.Value, "name");

                if (fileName != null)
                {
                    entry.ReleaseFiles[fileEntry.Name] = new RecompReleaseFile
                    {
                        FileName = fileName,
                        Url = ReadString(fileEntry.Value, "url"),
                        Sha256 = ReadString(fileEntry.Value, "sha256"),
                        Scan = ReadString(fileEntry.Value, "scan"),
                        Reviewed = fileEntry.Value.TryGetProperty("reviewed", out JsonElement reviewedElement) && reviewedElement.ValueKind == JsonValueKind.True
                    };
                }
            }
        }

        if (appElement.TryGetProperty("assets", out JsonElement assetsElement) && assetsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty assetEntry in assetsElement.EnumerateObject())
            {
                if (assetEntry.Value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(assetEntry.Value.GetString()))
                {
                    entry.ReleaseFilePatterns[assetEntry.Name] = assetEntry.Value.GetString();
                }
            }
        }

        if (appElement.TryGetProperty("launcher", out JsonElement manifestElement) && manifestElement.ValueKind == JsonValueKind.Object)
        {
            entry.ManifestJson = manifestElement.GetRawText();
            ReadAcceptedDumps(entry, manifestElement);
        }

        return entry;
    }

    // The copies the manifest's game input accepts. A recomp that plays from several discs or files
    // lists the first disc's copies here.
    private static void ReadAcceptedDumps(CatalogRecomp entry, JsonElement manifestElement)
    {
        if (!manifestElement.TryGetProperty("inputs", out JsonElement inputsElement) || inputsElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        JsonElement gameInput = inputsElement.EnumerateArray()
            .Where(input => input.ValueKind == JsonValueKind.Object)
            .FirstOrDefault(input => ReadString(input, "role") == "game" || ReadString(input, "id") == "game" || ReadString(input, "id") == "disc1");

        if (gameInput.ValueKind != JsonValueKind.Object
            || !gameInput.TryGetProperty("dumps", out JsonElement dumpsElement)
            || dumpsElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement dumpElement in dumpsElement.EnumerateArray())
        {
            string checksum = CatalogRecomp.NormaliseCrc32(ReadString(dumpElement, "crc32"));

            if (checksum == null)
            {
                continue;
            }

            entry.AcceptedDumps.Add(new RecompAcceptedDump
            {
                Name = ReadString(dumpElement, "name"),
                Crc32 = checksum,
                SizeBytes = dumpElement.TryGetProperty("size", out JsonElement sizeElement) && sizeElement.ValueKind == JsonValueKind.Number && sizeElement.TryGetInt64(out long size) ? size : 0
            });
        }
    }

    // A game the recomp plays: its name, and its IGDB id when the catalog has one.
    private static void AddGame(CatalogRecomp entry, string gameName, JsonElement element)
    {
        if (!string.IsNullOrEmpty(gameName) && !entry.GameNames.Contains(gameName))
        {
            entry.GameNames.Add(gameName);
        }

        if (element.TryGetProperty("about", out JsonElement aboutElement)
            && aboutElement.ValueKind == JsonValueKind.Object
            && aboutElement.TryGetProperty("igdb", out JsonElement igdbElement)
            && igdbElement.ValueKind == JsonValueKind.Number
            && igdbElement.TryGetInt64(out long igdbId)
            && igdbId > 0)
        {
            entry.IgdbIds.Add(igdbId);
        }
    }

    private static string ReadString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrEmpty(value.GetString())
            ? value.GetString()
            : null;
    }

    private static bool ReadBool(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out JsonElement value)
            && value.ValueKind == JsonValueKind.True;
    }
}
