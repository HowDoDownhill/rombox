using System;
using System.Collections.Generic;
using System.Linq;

// Attaches recomps to the games in the library they convert. An installed recomp becomes a Play
// With choice on its game's card; one in the catalog that is not installed marks the card with
// Recomp Available. A recomp is only ever shown on a game the player has.
public static class RecompLibrary
{
    // RecompLauncher's console ids, and the system slugs a library may use for the same console.
    private static readonly Dictionary<string, string[]> SystemSlugsByOrigin = new Dictionary<string, string[]>
    {
        { "n64", new[] { "n64" } },
        { "x360", new[] { "xbox360", "x360" } },
        { "xbox", new[] { "xbox" } },
        { "xone", new[] { "xboxone", "xone" } },
        { "xseries", new[] { "series-x-s", "xboxseries" } },
        { "ps1", new[] { "psx", "ps", "ps1" } },
        { "ps2", new[] { "ps2" } },
        { "ps3", new[] { "ps3" } },
        { "ps4", new[] { "ps4", "ps4--1" } },
        { "ps5", new[] { "ps5" } },
        { "psp", new[] { "psp" } },
        { "vita", new[] { "psvita", "vita" } },
        { "gc", new[] { "ngc", "gc", "gamecube" } },
        { "wii", new[] { "wii" } },
        { "wiiu", new[] { "wiiu" } },
        { "switch", new[] { "switch" } },
        { "switch2", new[] { "switch-2", "switch2" } },
        { "mobile", new[] { "android", "ios" } },
        { "nes", new[] { "nes", "famicom" } },
        { "snes", new[] { "snes", "sfam" } },
        { "gb", new[] { "gb" } },
        { "gbc", new[] { "gbc" } },
        { "gba", new[] { "gba" } },
        { "ds", new[] { "nds", "ds" } },
        { "3ds", new[] { "3ds", "n3ds", "new-nintendo-3ds" } },
        { "vb", new[] { "virtualboy", "virtual-boy", "vb" } },
        { "dc", new[] { "dc", "dreamcast" } },
        { "saturn", new[] { "saturn" } },
        { "genesis", new[] { "genesis", "genesis-slash-megadrive", "megadrive" } },
        { "segacd", new[] { "segacd", "sega-cd" } },
        { "sms", new[] { "sms", "mastersystem" } },
        { "s32x", new[] { "sega32", "sega32x" } },
        { "pce", new[] { "tg16", "pce" } },
        { "gg", new[] { "gamegear", "game-gear", "gg" } },
        { "arcade", new[] { "arcade" } },
        { "neogeo", new[] { "neogeoaes", "neogeomvs" } },
        { "neogeocd", new[] { "neo-geo-cd" } },
        { "cdi", new[] { "philips-cd-i", "cdi" } },
        { "amiga", new[] { "amiga" } },
        { "atari2600", new[] { "atari2600" } },
        { "jaguar", new[] { "jaguar" } },
        { "3do", new[] { "3do" } },
        { "pc", new[] { "win", "pc", "dos" } }
    };

    public static string OriginForSystemSlug(string systemSlug)
    {
        return SystemSlugsByOrigin.FirstOrDefault(entry => entry.Value.Contains(systemSlug, StringComparer.OrdinalIgnoreCase)).Key;
    }

    private static HashSet<string> lastAttachments = new HashSet<string>();
    private static string lastSummary;

    // Returns true when a game gained or lost a recomp, so the list needs drawing again.
    public static bool Merge(AppInstance appInstance)
    {
        DataBus dataBus = appInstance?.dataBus;

        if (dataBus?.gameCache == null || dataBus.systems == null)
        {
            return false;
        }

        GameVersions.Index(dataBus.gameCache);
        var attachments = new HashSet<string>();

        if (AndroidApps.IsAvailable || !ServerRecomps.AreOffered(appInstance.configManager))
        {
            ClearAll(dataBus);
            return SwapAttachments(attachments);
        }

        // Each installed recomp is matched through its catalog entry, which knows its game's IGDB id.
        // One the catalog has never heard of is matched by the name and console RecompLauncher gives.
        var installedById = new Dictionary<CatalogRecomp, InstalledRecomp>();
        var installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // GillCube's own installs come first; a recomp installed both ways is started from GillCube's copy.
        var installedRecomps = RecompInstaller.ReadInstalled(appInstance.configManager)
            .Select(record => new InstalledRecomp
            {
                Id = record.Id,
                ProjectName = record.ProjectName,
                GameName = record.GameName,
                Origin = record.Origin,
                InstalledByGillCube = true,
                ReleaseTag = record.ReleaseTag
            })
            .ToList();

        var gillCubeIds = new HashSet<string>(installedRecomps.Select(installed => installed.Id), StringComparer.OrdinalIgnoreCase);
        installedRecomps.AddRange(RecompLauncher.ReadInstalledRecomps(appInstance.configManager).Where(installed => !gillCubeIds.Contains(installed.Id)));

        foreach (InstalledRecomp installed in installedRecomps)
        {
            CatalogRecomp entry = FindCatalogEntry(installed.Id) ?? new CatalogRecomp
            {
                Id = installed.Id,
                ProjectName = installed.ProjectName,
                GameName = installed.GameName,
                Origin = installed.Origin,
                GameNames = string.IsNullOrEmpty(installed.GameName) ? new List<string>() : new List<string> { installed.GameName }
            };

            if (!string.IsNullOrEmpty(entry.ProjectName))
            {
                installed.ProjectName = entry.ProjectName;
            }

            installed.UpdateTo = installed.InstalledByGillCube
                && !string.IsNullOrEmpty(entry.ReleaseTag)
                && !string.Equals(entry.ReleaseTag, installed.ReleaseTag, StringComparison.Ordinal)
                && RecompInstaller.CanInstall(entry)
                    ? entry
                    : null;

            installedIds.Add(installed.Id);
            installedIds.Add(entry.Id);

            if (!string.IsNullOrEmpty(entry.Origin))
            {
                installedById[entry] = installed;
            }
        }

        var installedByOrigin = installedById.Keys
            .GroupBy(entry => entry.Origin)
            .ToDictionary(sameOrigin => sameOrigin.Key, sameOrigin => new OriginIndex(sameOrigin));

        var availableByOrigin = RecompCatalog.Entries
            .Where(entry => !installedIds.Contains(entry.Id) && RecompInstaller.CanInstall(entry))
            .Where(entry => !entry.IsExperimental || appInstance.configManager.ShowExperimentalRecomps)
            .GroupBy(entry => entry.Origin)
            .ToDictionary(sameOrigin => sameOrigin.Key, sameOrigin => new OriginIndex(sameOrigin));

        var attachedInstalledIds = new HashSet<string>();
        int gamesWithInstalled = 0;
        int gamesWithAvailable = 0;
        int turnedDown = 0;

        foreach (GameSystem system in dataBus.systems)
        {
            if (!dataBus.gameCache.TryGetValue(system.Id, out List<Game> systemGames))
            {
                continue;
            }

            string origin = OriginForSystemSlug(system.Slug);
            OriginIndex installedIndex = null;
            OriginIndex availableIndex = null;

            if (origin != null)
            {
                installedByOrigin.TryGetValue(origin, out installedIndex);
                availableByOrigin.TryGetValue(origin, out availableIndex);
            }

            foreach (Game game in systemGames)
            {
                game.InstalledRecomps = null;
                game.AvailableRecomps = null;

                List<CatalogRecomp> installedMatches = AcceptedFor(game, installedIndex, ref turnedDown);
                List<CatalogRecomp> availableMatches = AcceptedFor(game, availableIndex, ref turnedDown);

                if (installedMatches.Count > 0)
                {
                    game.InstalledRecomps = installedMatches.Select(entry => installedById[entry]).ToList();
                    gamesWithInstalled++;

                    foreach (InstalledRecomp installed in game.InstalledRecomps)
                    {
                        attachments.Add($"{game.Id}:installed:{installed.Id}:{installed.ReleaseTag}:{installed.UpdateTo?.ReleaseTag}");
                        attachedInstalledIds.Add(installed.Id);
                    }
                }

                if (availableMatches.Count > 0)
                {
                    game.AvailableRecomps = availableMatches;
                    gamesWithAvailable++;

                    foreach (CatalogRecomp available in availableMatches)
                    {
                        attachments.Add($"{game.Id}:available:{available.Id}");
                    }
                }
            }
        }

        var unattached = installedById.Values.Where(installed => !attachedInstalledIds.Contains(installed.Id)).Select(installed => installed.ProjectName).ToList();
        string summary = $"[Recomps] {gamesWithInstalled} game(s) have an installed port and {gamesWithAvailable} have one to install. {turnedDown} match(es) were left out because they need a different copy of the game."
            + (unattached.Count > 0 ? $" Installed with no game of theirs in this library: {string.Join(", ", unattached)}." : "");

        if (summary != lastSummary)
        {
            lastSummary = summary;
            Godot.GD.Print(summary);
        }

        return SwapAttachments(attachments);
    }

    private static bool SwapAttachments(HashSet<string> attachments)
    {
        bool changed = !attachments.SetEquals(lastAttachments);
        lastAttachments = attachments;
        return changed;
    }

    private static void ClearAll(DataBus dataBus)
    {
        foreach (Game game in dataBus.gameCache.Values.SelectMany(games => games))
        {
            game.InstalledRecomps = null;
            game.AvailableRecomps = null;
        }
    }

    // The recomps in an index that are for this game and accept this copy of it.
    private static List<CatalogRecomp> AcceptedFor(Game game, OriginIndex index, ref int turnedDown)
    {
        if (index == null)
        {
            return new List<CatalogRecomp>();
        }

        List<CatalogRecomp> candidates = index.Find(game);
        List<CatalogRecomp> accepted = candidates.Where(entry => entry.CheckGame(game) != RecompRomCheck.Rejected).ToList();
        turnedDown += candidates.Count - accepted.Count;
        return accepted;
    }

    // A recomp's catalog entry, following the catalog's renames.
    public static CatalogRecomp FindCatalogEntry(string recompId)
    {
        if (string.IsNullOrEmpty(recompId))
        {
            return null;
        }

        string currentId = RecompCatalog.ReplacedIds.TryGetValue(recompId, out string renamedTo) ? renamedTo : recompId;
        return RecompCatalog.Entries.FirstOrDefault(entry => string.Equals(entry.Id, currentId, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] RomanNumerals = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV", "XVI" };

    private static readonly Dictionary<string, string> matchNamesByGameName = new Dictionary<string, string>();

    // A game's file name without its ending. A folder's name has none and stays as it is.
    public static string WithoutFileExtension(string fileName)
    {
        return System.Text.RegularExpressions.Regex.Replace(fileName ?? "", @"\.[A-Za-z0-9]{2,4}$", "");
    }

    // Lower case, no accents, no tags in brackets, no punctuation, and a trailing ", The" moved
    // to the front, so "Legend of Zelda, The - Majora's Mask (USA)" matches the catalog's name.
    // Roman numerals of two letters or more become digits, so "Black Ops II" matches "Black Ops 2".
    // A lone I, V or X is as often a letter ("Mega Man X"), so those stay.
    public static string BuildMatchName(string gameName)
    {
        if (string.IsNullOrEmpty(gameName))
        {
            return "";
        }

        if (matchNamesByGameName.TryGetValue(gameName, out string cachedMatchName))
        {
            return cachedMatchName;
        }

        string withoutTags = System.Text.RegularExpressions.Regex.Replace(gameName, @"\s*[\(\[][^\)\]]*[\)\]]", "");
        withoutTags = System.Text.RegularExpressions.Regex.Replace(withoutTags, @"^(.*?), (The|A|An)\b", "$2 $1", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        withoutTags = System.Text.RegularExpressions.Regex.Replace(withoutTags, @"\b(?:II|III|IV|VI|VII|VIII|IX|XI|XII|XIII|XIV|XV|XVI)\b",
            numeral => (System.Array.IndexOf(RomanNumerals, numeral.Value) + 1).ToString());

        var matchName = new System.Text.StringBuilder();

        foreach (char character in withoutTags.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(character))
            {
                matchName.Append(char.ToLowerInvariant(character));
            }

            else if (character == '&')
            {
                matchName.Append("and");
            }
        }

        string result = matchName.ToString();

        if (result.StartsWith("the"))
        {
            result = result.Substring(3);
        }

        matchNamesByGameName[gameName] = result;
        return result;
    }

    // The catalog's recomps for one console, looked up by IGDB id, by name, and by the checksums of
    // the copies of the game they accept.
    private class OriginIndex
    {
        private readonly Dictionary<long, List<CatalogRecomp>> byIgdbId = new Dictionary<long, List<CatalogRecomp>>();
        private readonly Dictionary<string, List<CatalogRecomp>> byMatchName = new Dictionary<string, List<CatalogRecomp>>();
        private readonly Dictionary<string, List<CatalogRecomp>> byChecksum = new Dictionary<string, List<CatalogRecomp>>();

        public OriginIndex(IEnumerable<CatalogRecomp> recomps)
        {
            foreach (CatalogRecomp recomp in recomps)
            {
                foreach (long igdbId in recomp.IgdbIds)
                {
                    Add(byIgdbId, igdbId, recomp);
                }

                foreach (string gameName in recomp.GameNames)
                {
                    string matchName = BuildMatchName(gameName);

                    if (matchName.Length > 0)
                    {
                        Add(byMatchName, matchName, recomp);
                    }
                }

                foreach (RecompAcceptedDump dump in RecompRecipes.AcceptedDumps(recomp.Id) ?? recomp.AcceptedDumps)
                {
                    Add(byChecksum, dump.Crc32, recomp);
                }
            }
        }

        // A game with an IGDB id is matched by it alone, so two games that share a name stay apart.
        // A game without one, or whose id no recomp names, is matched by its name, then by its
        // file's name, which the server's own naming can differ from. A recomp that lists
        // this exact copy of the game by checksum is a match too, whatever the names say.
        public List<CatalogRecomp> Find(Game game)
        {
            List<CatalogRecomp> found;

            if (game.IgdbId is long igdbId && igdbId > 0 && byIgdbId.TryGetValue(igdbId, out List<CatalogRecomp> byId))
            {
                found = byId;
            }

            else
            {
                found = FindByName(game.Name)
                    ?? FindByName(WithoutFileExtension(game.LocalFilename))
                    ?? new List<CatalogRecomp>();
            }

            if (byChecksum.Count == 0)
            {
                return found;
            }

            var byFile = (game.Files ?? new List<RomFile>())
                .Select(file => CatalogRecomp.NormaliseCrc32(file.CrcHash))
                .Append(CatalogRecomp.NormaliseCrc32(game.CrcHash))
                .Where(checksum => checksum != null && byChecksum.ContainsKey(checksum))
                .SelectMany(checksum => byChecksum[checksum])
                .Where(recomp => !found.Contains(recomp))
                .Distinct()
                .ToList();

            return byFile.Count == 0 ? found : found.Concat(byFile).ToList();
        }

        private List<CatalogRecomp> FindByName(string gameName)
        {
            string matchName = BuildMatchName(gameName);
            return matchName.Length > 0 && byMatchName.TryGetValue(matchName, out List<CatalogRecomp> recomps) ? recomps : null;
        }

        private static void Add<TKey>(Dictionary<TKey, List<CatalogRecomp>> lookup, TKey key, CatalogRecomp recomp)
        {
            if (!lookup.TryGetValue(key, out List<CatalogRecomp> recomps))
            {
                recomps = new List<CatalogRecomp>();
                lookup[key] = recomps;
            }

            if (!recomps.Contains(recomp))
            {
                recomps.Add(recomp);
            }
        }
    }
}
