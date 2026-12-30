using System;
using System.Collections.Generic;
using System.Linq;

// Finds the consoles a game on the request screens is already in the library on. The request server
// names games by IGDB id, and much of a library can be without one, so a game is also found by its
// name or its file's name. A name counts only on a console the game came out on, which keeps two
// different games of the same name apart.
public class LibraryGameIndex
{
    private readonly Dictionary<long, List<GameSystem>> byIgdbId = new Dictionary<long, List<GameSystem>>();
    private readonly Dictionary<long, List<GameSystem>> byLibraryId = new Dictionary<long, List<GameSystem>>();
    private readonly Dictionary<string, List<GameSystem>> byName = new Dictionary<string, List<GameSystem>>();

    public LibraryGameIndex(IEnumerable<GameSystem> systems, IReadOnlyDictionary<int, List<Game>> gamesBySystemId)
    {
        foreach (GameSystem system in systems ?? Enumerable.Empty<GameSystem>())
        {
            // Collections are groupings of the same games, under ids below zero.
            if (system.Id < 0 || gamesBySystemId == null || !gamesBySystemId.TryGetValue(system.Id, out List<Game> games) || games == null)
            {
                continue;
            }

            // An empty folder left by an import that failed is listed as a game of no size.
            foreach (Game game in games.Where(game => !game.MissingFromFs && game.FileSizeBytes > 0))
            {
                Add(byLibraryId, game.Id, system);

                if (game.IgdbId is long igdbId && igdbId > 0)
                {
                    Add(byIgdbId, igdbId, system);
                }

                Add(byName, RecompLibrary.BuildMatchName(game.Name), system);
                Add(byName, RecompLibrary.BuildMatchName(RecompLibrary.WithoutFileExtension(game.LocalFilename)), system);
            }
        }
    }

    public List<GameSystem> ConsolesWith(RequestableGame game)
    {
        var found = new List<GameSystem>();

        if (game == null)
        {
            return found;
        }

        if (long.TryParse(game.IgdbId, out long igdbId) && byIgdbId.TryGetValue(igdbId, out List<GameSystem> sameId))
        {
            found.AddRange(sameId);
        }

        if (game.LibraryId is long libraryId && byLibraryId.TryGetValue(libraryId, out List<GameSystem> sameEntry))
        {
            found.AddRange(sameEntry);
        }

        if (byName.TryGetValue(RecompLibrary.BuildMatchName(game.Title), out List<GameSystem> sameName))
        {
            found.AddRange(sameName.Where(system => game.Platforms.Any(platform => IsSameConsole(system, platform))));
        }

        return found.Distinct().ToList();
    }

    // Whether a console in the library is the one the request server gives this name.
    public static bool IsSameConsole(GameSystem system, string platformName)
    {
        RequestConsoles.Console wanted = RequestConsoles.Find(platformName);
        RequestConsoles.Console held = RequestConsoles.Find(system.Slug) ?? RequestConsoles.Find(system.Name);

        return wanted != null && held != null
            ? wanted.Slug == held.Slug
            : string.Equals(system.Name, platformName?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static void Add<TKey>(Dictionary<TKey, List<GameSystem>> lookup, TKey key, GameSystem system)
    {
        if (key is string name && name.Length == 0)
        {
            return;
        }

        if (!lookup.TryGetValue(key, out List<GameSystem> systems))
        {
            systems = new List<GameSystem>();
            lookup[key] = systems;
        }

        if (!systems.Contains(system))
        {
            systems.Add(system);
        }
    }
}
