using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

// Brings the saved RomM library in line with the server. When little has changed it asks the
// server two small questions: which games it has, and which changed since the last check. Only
// the new and changed games are then read in full. docs/LIBRARY-SYNC.md describes it.
//
// A check works on its own copy of the library and never touches the one on screen, so it can
// run on a background thread. The caller swaps the result in.
public sealed class RomMLibrarySync
{
    public sealed class Result
    {
        public bool Succeeded;

        // Why the check stopped, for the log.
        public string Failure;

        // True when games or consoles differ from the library the check started with.
        public bool LibraryChanged;

        // The library after the check, by console id.
        public Dictionary<int, List<Game>> Games;

        // The server's consoles that have games, in the server's order.
        public List<GameSystem> Platforms;

        // What to save with the library.
        public LibraryState State;

        public int GamesAdded;
        public int GamesRemoved;
        public int GamesUpdated;
        public bool ReadWholeLibrary;

        public int Requests;
        public long BytesReceived;
        public long BytesSent;
        public double Seconds;

        // A line for the player, or null when no game came or went.
        public string Note
        {
            get
            {
                var parts = new List<string>();

                if (GamesAdded > 0)
                {
                    parts.Add(GamesAdded == 1 ? "1 new game" : $"{GamesAdded:N0} new games");
                }

                if (GamesRemoved > 0)
                {
                    string removed = GamesRemoved == 1 ? "1 game" : $"{GamesRemoved:N0} games";
                    parts.Add(parts.Count == 0 ? $"{removed} removed from your library" : $"{GamesRemoved:N0} removed");
                }

                return parts.Count == 0 ? null : string.Join(", ", parts);
            }
        }

        public string Describe()
        {
            string traffic = $"{Requests} request(s), {BytesReceived / 1024.0:F1} KB received, {BytesSent / 1024.0:F1} KB sent, {Seconds:F2} s";

            if (!Succeeded)
            {
                return $"stopped after {traffic}: {Failure}";
            }

            string outcome = LibraryChanged
                ? $"{GamesAdded} new, {GamesRemoved} removed, {GamesUpdated} updated"
                : "nothing changed";

            return $"{outcome}{(ReadWholeLibrary ? " (whole library read)" : "")}; {Games.Values.Sum(games => games.Count)} games on {Platforms.Count} consoles; {traffic}";
        }
    }

    // Games changed within this long before a check are read again by the next one. The server
    // stamps changes to the second, and a change can be saved a moment after it is stamped.
    private static readonly TimeSpan CutoffMargin = TimeSpan.FromSeconds(30);

    // Used when the server sends no Date header, so this device's clock stands in for the server's.
    private static readonly TimeSpan CutoffMarginWithoutServerClock = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SignInPlatformsMaximumAge = TimeSpan.FromMinutes(2);

    // RomM takes up to 500 ids in one request. 250 keeps the address well inside the 8 KB that
    // web servers commonly allow.
    private const int GamesPerRequest = 250;

    // With more games than this to read, and more than half the library, each console is read
    // from the top.
    private const int WholeLibraryGameCount = 3000;

    private readonly RomMAPI api;
    private readonly string host;
    private readonly string username;

    public RomMLibrarySync(RomMAPI api, string host, string username)
    {
        this.api = api;
        this.host = LibraryState.NormaliseHost(host);
        this.username = (username ?? "").Trim();
    }

    // The state for a library that has just been read in full. serverTimeAtStart is the server's
    // clock from before the first game was read.
    public LibraryState StateAfterFullRead(DateTimeOffset? serverTimeAtStart)
    {
        return new LibraryState { Host = host, Username = username, Cutoff = CutoffFrom(serverTimeAtStart) };
    }

    // savedGames and savedState are the library to check. The lists are read and never changed.
    public async Task<Result> CheckAsync(Dictionary<int, List<Game>> savedGames, List<GameSystem> savedSystems, LibraryState savedState)
    {
        var timer = Stopwatch.StartNew();
        long requestsBefore = api.ApiTransfer.Requests;
        long receivedBefore = api.ApiTransfer.BytesReceived;
        long sentBefore = api.ApiTransfer.BytesSent;
        Result result;

        try
        {
            result = await RunAsync(savedGames, savedSystems, savedState).ConfigureAwait(false);
        }

        catch (Exception exception) when (exception is HttpRequestException || exception is JsonException || exception is OperationCanceledException || exception is System.IO.IOException)
        {
            result = new Result { Failure = exception is OperationCanceledException ? "the server took too long to answer" : exception.Message };
        }

        result.Requests = (int)(api.ApiTransfer.Requests - requestsBefore);
        result.BytesReceived = api.ApiTransfer.BytesReceived - receivedBefore;
        result.BytesSent = api.ApiTransfer.BytesSent - sentBefore;
        result.Seconds = timer.Elapsed.TotalSeconds;
        return result;
    }

    private async Task<Result> RunAsync(Dictionary<int, List<Game>> savedGames, List<GameSystem> savedSystems, LibraryState savedState)
    {
        var games = new Dictionary<int, List<Game>>();
        var savedById = new Dictionary<int, Game>();

        foreach (var entry in savedGames)
        {
            if (entry.Key < 0 || entry.Value == null)
            {
                continue;
            }

            games[entry.Key] = new List<Game>(entry.Value);

            foreach (Game game in entry.Value)
            {
                savedById[game.Id] = game;
            }
        }

        // The cutoff can be trusted when the state describes this very copy of the library.
        string whyWholeLibrary = null;
        DateTimeOffset cutoff = default;

        if (savedState == null)
        {
            whyWholeLibrary = "nothing records when the saved library was read";
        }

        else if (!TryParseCutoff(savedState.Cutoff, out cutoff))
        {
            whyWholeLibrary = "the saved library has no cutoff time";
        }

        else if (!SameCounts(savedState.Counts, CacheManager.CountGames(games)))
        {
            whyWholeLibrary = "the saved library and its state file disagree";
        }

        List<GameSystem> platforms = api.TakeSignInPlatforms(SignInPlatformsMaximumAge);
        bool platformsAreFresh = false;
        DateTimeOffset? serverTime = null;
        bool everythingAddedUp = true;
        bool readEverythingForChanges = false;
        var knownDifferences = new Dictionary<int, int>();

        if (whyWholeLibrary == null)
        {
            WhatChanged answer = await AskWhatChangedAsync(cutoff).ConfigureAwait(false);
            serverTime = answer.ServerTime;

            var idsToRead = new HashSet<int>(answer.ChangedIds ?? Enumerable.Empty<int>());

            if (answer.ServerIds != null)
            {
                idsToRead.UnionWith(answer.ServerIds.Where(id => !savedById.ContainsKey(id)));
            }

            bool tooManyToReadOneByOne = answer.ServerIds != null && idsToRead.Count > Math.Max(WholeLibraryGameCount, answer.ServerIds.Count / 2);

            if (tooManyToReadOneByOne && !savedState.ReadEverythingForChanges)
            {
                whyWholeLibrary = $"{idsToRead.Count} games are new or changed";
                readEverythingForChanges = true;
            }

            else if (answer.ServerIds != null)
            {
                // The last check read the whole library for the same reason, and a server that
                // reports every game as changed would have it read at every start. New and deleted
                // games are still handled, and the changed ones wait for a later check.
                if (tooManyToReadOneByOne)
                {
                    GD.Print($"[Library] The server lists {answer.ChangedIds?.Count ?? 0} games as changed again. Leaving the changed ones for a later check.");
                    idsToRead.RemoveWhere(savedById.ContainsKey);
                    readEverythingForChanges = true;
                }

                // A game the server no longer lists was deleted there.
                foreach (var entry in games)
                {
                    entry.Value.RemoveAll(game => !answer.ServerIds.Contains(game.Id) && !idsToRead.Contains(game.Id));
                }

                var readIds = new HashSet<int>();

                foreach (Game game in await ReadGamesByIdAsync(idsToRead).ConfigureAwait(false))
                {
                    if (idsToRead.Contains(game.Id) && readIds.Add(game.Id))
                    {
                        Place(games, savedById, game);
                    }
                }

                foreach (int missingId in idsToRead.Where(id => !readIds.Contains(id)))
                {
                    if (!answer.ServerIds.Contains(missingId))
                    {
                        // Changed, then deleted before it could be read.
                        foreach (var entry in games)
                        {
                            entry.Value.RemoveAll(game => game.Id == missingId);
                        }
                    }

                    // The server still lists this saved game and didn't send its new details. The
                    // cutoff stays where it was, so the next check asks for it again.
                    else if (savedById.ContainsKey(missingId))
                    {
                        everythingAddedUp = false;
                    }
                }
            }
        }

        if (whyWholeLibrary == null)
        {
            // Each console's count is compared with the server's own. The console list from sign-in
            // is a few seconds old, so a disagreement is checked against a new one before it counts.
            if (platforms == null)
            {
                platforms = await ReadPlatformsAsync().ConfigureAwait(false);
                platformsAreFresh = true;
            }

            List<int> disagreeing = DisagreeingConsoles(platforms, games, savedState, knownDifferences);

            if (disagreeing.Count > 0 && !platformsAreFresh)
            {
                platforms = await ReadPlatformsAsync().ConfigureAwait(false);
                knownDifferences.Clear();
                disagreeing = DisagreeingConsoles(platforms, games, savedState, knownDifferences);
            }

            int consolesWithGames = platforms.Count(platform => platform.RomCount > 0);

            if (disagreeing.Count > Math.Max(2, consolesWithGames / 2))
            {
                whyWholeLibrary = $"{disagreeing.Count} of {consolesWithGames} consoles have a different number of games";
            }

            else
            {
                foreach (int platformId in disagreeing)
                {
                    GameSystem platform = platforms.FirstOrDefault(candidate => candidate.Id == platformId && candidate.RomCount > 0);

                    if (platform == null)
                    {
                        games.Remove(platformId);
                        continue;
                    }

                    GD.Print($"[Library] {platform.Name} has {platform.RomCount} games on the server and {(games.TryGetValue(platformId, out var held) ? held.Count : 0)} here. Reading it again.");
                    await ReadConsoleAsync(platform, games, savedById, knownDifferences).ConfigureAwait(false);
                }
            }
        }

        bool readWholeLibrary = whyWholeLibrary != null;

        if (readWholeLibrary)
        {
            GD.Print($"[Library] Reading the whole library again: {whyWholeLibrary}.");

            var platformsReply = await GetAsync("/api/platforms", RommJsonContext.Default.ListGameSystem).ConfigureAwait(false);
            platforms = platformsReply.Value ?? new List<GameSystem>();
            serverTime = platformsReply.ServerTime;
            everythingAddedUp = true;
            knownDifferences.Clear();
            games.Clear();

            foreach (GameSystem platform in platforms.Where(platform => platform.RomCount > 0))
            {
                await ReadConsoleAsync(platform, games, savedById, knownDifferences).ConfigureAwait(false);
            }
        }

        List<GameSystem> platformsWithGames = platforms.Where(platform => platform.RomCount > 0).ToList();
        var listedIds = new HashSet<int>(platformsWithGames.Select(platform => platform.Id));

        foreach (int platformId in games.Keys.Where(platformId => !listedIds.Contains(platformId)).ToList())
        {
            games.Remove(platformId);
        }

        var result = new Result
        {
            Succeeded = true,
            Games = games,
            Platforms = platformsWithGames,
            ReadWholeLibrary = readWholeLibrary
        };

        CountChanges(result, savedById, savedSystems);

        // The cutoff moves forward only when every changed game came back. Otherwise the next
        // check starts from the same point and asks for the same changes again.
        result.State = new LibraryState
        {
            Host = host,
            Username = username,
            Cutoff = everythingAddedUp || savedState?.Cutoff == null || readWholeLibrary ? CutoffFrom(serverTime) : savedState.Cutoff,
            Counts = CacheManager.CountGames(games),
            KnownDifferences = knownDifferences,
            ReadEverythingForChanges = readEverythingForChanges
        };

        return result;
    }

    private sealed class WhatChanged
    {
        // Every game the server has. Null when the server can't list them.
        public HashSet<int> ServerIds;

        // Games changed since the cutoff. Null when the server can't list them.
        public HashSet<int> ChangedIds;

        public DateTimeOffset? ServerTime;
    }

    // The two small questions. A server too old to answer one leaves that answer empty, and the
    // check goes on with the console counts alone.
    private async Task<WhatChanged> AskWhatChangedAsync(DateTimeOffset cutoff)
    {
        // One game is the fewest a page can hold. The index beside it lists every changed game.
        string changedQuery = $"/api/roms?updated_after={FormatTime(cutoff)}&limit=1&offset=0&order_by=id&with_rom_id_index=true&with_char_index=false&with_filter_values=false";
        Task<RomMAPI.ApiReply<List<int>>> identifiersRequest = GetIfSupportedAsync("/api/roms/identifiers", RommJsonContext.Default.ListInt32);
        Task<RomMAPI.ApiReply<GameResponse>> changedRequest = GetIfSupportedAsync(changedQuery, RommJsonContext.Default.GameResponse);
        await Task.WhenAll(identifiersRequest, changedRequest).ConfigureAwait(false);

        var answer = new WhatChanged { ServerTime = Earlier(identifiersRequest.Result?.ServerTime, changedRequest.Result?.ServerTime) };

        if (identifiersRequest.Result?.Value != null)
        {
            answer.ServerIds = new HashSet<int>(identifiersRequest.Result.Value);
        }

        GameResponse changed = changedRequest.Result?.Value;

        if (changed?.RomIdIndex != null && changed.RomIdIndex.Count >= (changed.Total ?? 0))
        {
            answer.ChangedIds = new HashSet<int>(changed.RomIdIndex);
        }

        if (answer.ServerIds == null || answer.ChangedIds == null)
        {
            GD.Print("[Library] This server can't list its games or the ones that changed. Checking the number of games on each console only.");
        }

        return answer;
    }

    // Null when the server doesn't know the request (404, 405 or 422).
    private async Task<RomMAPI.ApiReply<T>> GetIfSupportedAsync<T>(string pathAndQuery, JsonTypeInfo<T> typeInfo) where T : class
    {
        try
        {
            return await GetAsync(pathAndQuery, typeInfo).ConfigureAwait(false);
        }

        catch (HttpRequestException exception) when (exception.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed or System.Net.HttpStatusCode.UnprocessableEntity)
        {
            return null;
        }
    }

    // Consoles whose number of games here differs from the server's count for them.
    private static List<int> DisagreeingConsoles(List<GameSystem> platforms, Dictionary<int, List<Game>> games, LibraryState savedState, Dictionary<int, int> knownDifferences)
    {
        var serverCounts = new Dictionary<int, int>();

        foreach (GameSystem platform in platforms)
        {
            if (platform.RomCount > 0)
            {
                serverCounts[platform.Id] = platform.RomCount;
            }
        }

        var disagreeing = new List<int>();

        foreach (int platformId in serverCounts.Keys.Union(games.Keys).OrderBy(id => id))
        {
            int onServer = serverCounts.TryGetValue(platformId, out int serverCount) ? serverCount : 0;
            int here = games.TryGetValue(platformId, out List<Game> held) ? held.Count : 0;

            if (onServer == here)
            {
                continue;
            }

            // This console's full list already came back with this many games against this server
            // count. Reading it again would give the same answer.
            bool alreadyKnown = savedState?.KnownDifferences != null
                && savedState.KnownDifferences.TryGetValue(platformId, out int knownServerCount) && knownServerCount == onServer
                && savedState.Counts != null && savedState.Counts.TryGetValue(platformId, out int knownHere) && knownHere == here;

            if (alreadyKnown)
            {
                knownDifferences[platformId] = onServer;
                continue;
            }

            disagreeing.Add(platformId);
        }

        return disagreeing;
    }

    // Reads one console from the top and puts its games in place of what was held. Games that
    // come or go on the server while the pages are read can be missed or kept. The next check's
    // list of the server's games catches both.
    private async Task ReadConsoleAsync(GameSystem platform, Dictionary<int, List<Game>> games, Dictionary<int, Game> savedById, Dictionary<int, int> knownDifferences)
    {
        var consoleGames = new List<Game>();
        var seenIds = new HashSet<int>();
        int? total = null;
        int offset = 0;

        while (true)
        {
            GameResponse page = (await GetAsync($"/api/roms?platform_ids={platform.Id}&limit={GamesPerRequest}&offset={offset}&{RomMAPI.GameListOptions}", RommJsonContext.Default.GameResponse).ConfigureAwait(false)).Value;

            if (page?.Games == null || page.Games.Count == 0)
            {
                break;
            }

            foreach (Game game in page.Games)
            {
                if (seenIds.Add(game.Id))
                {
                    consoleGames.Add(KeepSavedIfSame(savedById, game));
                }
            }

            total = page.Total;
            offset += page.Games.Count;

            if (page.Games.Count < GamesPerRequest || (total is int knownTotal && offset >= knownTotal))
            {
                break;
            }
        }

        games[platform.Id] = consoleGames;

        // The whole list came back and still differs from the server's own count for the console.
        if (consoleGames.Count == (total ?? consoleGames.Count) && consoleGames.Count != platform.RomCount)
        {
            knownDifferences[platform.Id] = platform.RomCount;
        }
    }

    private async Task<List<Game>> ReadGamesByIdAsync(HashSet<int> ids)
    {
        var read = new List<Game>();
        List<int> ordered = ids.OrderBy(id => id).ToList();

        for (int start = 0; start < ordered.Count; start += GamesPerRequest)
        {
            IEnumerable<int> batch = ordered.Skip(start).Take(GamesPerRequest);
            string query = $"/api/roms?{string.Join("&", batch.Select(id => $"rom_ids={id}"))}&limit={GamesPerRequest}&{RomMAPI.GameListOptions}";
            GameResponse page = (await GetAsync(query, RommJsonContext.Default.GameResponse).ConfigureAwait(false)).Value;

            if (page?.Games != null)
            {
                read.AddRange(page.Games);
            }
        }

        return read;
    }

    private async Task<List<GameSystem>> ReadPlatformsAsync()
    {
        return (await GetAsync("/api/platforms", RommJsonContext.Default.ListGameSystem).ConfigureAwait(false)).Value ?? new List<GameSystem>();
    }

    // One request, tried a second time when the server answers with an error of its own (5xx).
    private async Task<RomMAPI.ApiReply<T>> GetAsync<T>(string pathAndQuery, JsonTypeInfo<T> typeInfo)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var timeout = new CancellationTokenSource(RequestTimeout);

            try
            {
                return await api.GetJsonAsync(pathAndQuery, typeInfo, timeout.Token).ConfigureAwait(false);
            }

            catch (HttpRequestException exception) when (attempt == 0 && exception.StatusCode is System.Net.HttpStatusCode status && (int)status >= 500)
            {
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
    }

    // Puts a game read from the server into its console's list, in the server's order.
    private static void Place(Dictionary<int, List<Game>> games, Dictionary<int, Game> savedById, Game game)
    {
        if (savedById.TryGetValue(game.Id, out Game saved) && games.TryGetValue(saved.PlatformId, out List<Game> savedList))
        {
            // An unchanged game stays where it is.
            if (ReferenceEquals(KeepSavedIfSame(savedById, game), saved) && savedList.Contains(saved))
            {
                return;
            }

            savedList.Remove(saved);
        }

        if (!games.TryGetValue(game.PlatformId, out List<Game> consoleGames))
        {
            consoleGames = new List<Game>();
            games[game.PlatformId] = consoleGames;
        }

        int index = consoleGames.BinarySearch(game, ServerOrder.Instance);
        consoleGames.Insert(index < 0 ? ~index : index, game);
    }

    // The saved copy of a game when the server's copy says the same, so an unchanged game keeps
    // the object the screen already holds.
    private static Game KeepSavedIfSame(Dictionary<int, Game> savedById, Game fromServer)
    {
        if (!savedById.TryGetValue(fromServer.Id, out Game saved))
        {
            return fromServer;
        }

        ReadOnlySpan<byte> savedJson = JsonSerializer.SerializeToUtf8Bytes(saved, CacheJsonContext.Default.Game);
        return savedJson.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(fromServer, CacheJsonContext.Default.Game)) ? saved : fromServer;
    }

    private static void CountChanges(Result result, Dictionary<int, Game> savedById, List<GameSystem> savedSystems)
    {
        var heldIds = new HashSet<int>();

        foreach (Game game in result.Games.Values.SelectMany(consoleGames => consoleGames))
        {
            heldIds.Add(game.Id);

            if (!savedById.TryGetValue(game.Id, out Game saved))
            {
                // A game with no file on the server stays hidden, so it isn't announced.
                result.GamesAdded += game.MissingFromFs ? 0 : 1;
                result.LibraryChanged = true;
            }

            else if (!ReferenceEquals(saved, game))
            {
                result.GamesUpdated++;
            }
        }

        result.GamesRemoved = savedById.Keys.Count(id => !heldIds.Contains(id));

        bool sameConsoles = savedSystems != null
            && savedSystems.Count == result.Platforms.Count
            && savedSystems.Zip(result.Platforms, (saved, fresh) => saved.Id == fresh.Id && saved.Name == fresh.Name && saved.Slug == fresh.Slug && saved.RomCount == fresh.RomCount && saved.LogoUrl == fresh.LogoUrl).All(same => same);

        result.LibraryChanged |= result.GamesRemoved > 0 || result.GamesUpdated > 0 || !sameConsoles;
    }

    private static bool SameCounts(Dictionary<int, int> recorded, Dictionary<int, int> held)
    {
        return recorded != null
            && recorded.Count == held.Count
            && recorded.All(entry => held.TryGetValue(entry.Key, out int count) && count == entry.Value);
    }

    private static DateTimeOffset? Earlier(DateTimeOffset? first, DateTimeOffset? second)
    {
        if (first == null || second == null)
        {
            return null;
        }

        return first < second ? first : second;
    }

    private static string CutoffFrom(DateTimeOffset? serverTime)
    {
        return FormatTime(serverTime != null ? serverTime.Value - CutoffMargin : DateTimeOffset.UtcNow - CutoffMarginWithoutServerClock);
    }

    // RomM reads a time ending in Z. A "+00:00" ending would need its plus sign escaped.
    private static string FormatTime(DateTimeOffset time)
    {
        return time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    private static bool TryParseCutoff(string text, out DateTimeOffset cutoff)
    {
        return DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out cutoff);
    }

    // The order RomM lists a console's games in: by its sorting name, with spaces and punctuation
    // ahead of digits and digits ahead of letters, then by id.
    private sealed class ServerOrder : IComparer<Game>
    {
        public static readonly ServerOrder Instance = new ServerOrder();

        private const string CharacterOrder = " _-,;:!?.'\"()[]{}@*/\\&#%`^+<=>|~$0123456789abcdefghijklmnopqrstuvwxyz";
        private static readonly int[] Ranks = BuildRanks();

        private static int[] BuildRanks()
        {
            var ranks = new int[128];

            for (int character = 0; character < ranks.Length; character++)
            {
                int position = CharacterOrder.IndexOf(char.ToLowerInvariant((char)character));
                ranks[character] = position >= 0 ? position : CharacterOrder.Length + character;
            }

            return ranks;
        }

        private static int Rank(char character)
        {
            return character < 128 ? Ranks[character] : 1000 + character;
        }

        public int Compare(Game first, Game second)
        {
            string firstKey = first.NameSortKey ?? first.Name ?? "";
            string secondKey = second.NameSortKey ?? second.Name ?? "";
            int shared = Math.Min(firstKey.Length, secondKey.Length);

            for (int index = 0; index < shared; index++)
            {
                int difference = Rank(firstKey[index]) - Rank(secondKey[index]);

                if (difference != 0)
                {
                    return difference;
                }
            }

            return firstKey.Length != secondKey.Length ? firstKey.Length - secondKey.Length : first.Id.CompareTo(second.Id);
        }
    }
}
