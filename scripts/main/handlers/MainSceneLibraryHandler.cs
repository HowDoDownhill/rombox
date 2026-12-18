using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

// Once the saved library is on screen, asks the server what is new, changed or gone, and shows
// the result. docs/LIBRARY-SYNC.md describes the check.
public class MainSceneLibraryHandler
{
    private const double NoteVisibleSeconds = 4.0;
    private const double NoteWaitSeconds = 15.0;

    public const string ReportArgument = "--library-sync-report";

    private readonly MainScene mainScene;
    private readonly AppInstance appInstance;

    // Finishes when the check at start has finished and its result is saved. Already finished
    // when no check was due.
    public Task CheckAtStart { get; private set; } = Task.CompletedTask;

    public MainSceneLibraryHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
    }

    public static bool IsReportRequested => OS.GetCmdlineUserArgs().Any(argument => argument.StartsWith(ReportArgument));

    public void CheckServerIfDue()
    {
        DataBus dataBus = appInstance.dataBus;

        if (!dataBus.libraryCheckIsDue || appInstance.Library.SourceId != LibrarySources.RomM)
        {
            return;
        }

        dataBus.libraryCheckIsDue = false;
        CheckAtStart = CheckServerAsync();
    }

    private async Task CheckServerAsync()
    {
        try
        {
            DataBus dataBus = appInstance.dataBus;
            Dictionary<int, List<Game>> libraryOnScreen = dataBus.gameCache;

            // The check works on its own copy, so the lists on screen can change while it runs.
            var savedGames = new Dictionary<int, List<Game>>();

            foreach (var entry in libraryOnScreen)
            {
                if (entry.Key >= 0 && entry.Value != null)
                {
                    savedGames[entry.Key] = new List<Game>(entry.Value);
                }
            }

            var savedSystems = new List<GameSystem>(dataBus.systems);
            LibraryState savedState = appInstance.cacheManager.LoadLibraryState();
            var sync = new RomMLibrarySync(appInstance.rommApi, appInstance.rommApi.ApiHost, appInstance.configManager.RomMUsername);

            RomMLibrarySync.Result result = await Task.Run(() => sync.CheckAsync(savedGames, savedSystems, savedState));
            GD.Print($"[Library] Check for new games: {result.Describe()}");

            // A failed check changes nothing. The next start tries again.
            if (!result.Succeeded)
            {
                return;
            }

            // The library was read again while the check ran, so the answer is for an older one.
            if (!ReferenceEquals(appInstance.dataBus.gameCache, libraryOnScreen) || !GodotObject.IsInstanceValid(mainScene) || !mainScene.IsInsideTree())
            {
                return;
            }

            if (!result.LibraryChanged)
            {
                appInstance.cacheManager.SaveLibraryState(result.State);
                return;
            }

            Show(result);
            ShowNote(result.Note);
            await appInstance.cacheManager.SaveCacheInBackground(dataBus.systems, dataBus.gameCache, result.State);
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Library] The check for new games stopped: {exception}");
        }
    }

    private void Show(RomMLibrarySync.Result result)
    {
        DataBus dataBus = appInstance.dataBus;

        // A console that was already listed keeps its object, which carries its emulator and BIOS
        // choices. A new console gets its BIOS files at the next start.
        Dictionary<int, GameSystem> listedById = dataBus.systems.ToDictionary(system => system.Id);
        var systems = new List<GameSystem>();

        foreach (GameSystem fromServer in result.Platforms)
        {
            if (listedById.TryGetValue(fromServer.Id, out GameSystem listed))
            {
                listed.Name = fromServer.Name;
                listed.Slug = fromServer.Slug;
                listed.IgdbSlug = fromServer.IgdbSlug;
                listed.LogoUrl = fromServer.LogoUrl;
                listed.RomCount = fromServer.RomCount;
                systems.Add(listed);
                continue;
            }

            string mappedEmulator = appInstance.emulatorManager.GetMappedEmulator(fromServer.Slug);

            if (mappedEmulator != "")
            {
                fromServer.MappedEmulator = mappedEmulator;
            }

            systems.Add(fromServer);
        }

        foreach (GameSystem system in systems)
        {
            if (result.Games.TryGetValue(system.Id, out List<Game> systemGames))
            {
                foreach (Game game in systemGames)
                {
                    game.System = system;
                }
            }
        }

        dataBus.systems = systems;
        dataBus.gameCache = result.Games;
        dataBus.collectionSystems = CollectionProjection.Project(dataBus.collections, dataBus.gameCache);

        mainScene.ShowLibraryAgain();
    }

    // Shows the note in the message box for a few seconds. The box is left alone while something
    // else is using it, and focus stays where it is.
    private async void ShowNote(string note)
    {
        ProgressPanel messageBox = mainScene.progressPanel;

        if (string.IsNullOrEmpty(note) || messageBox == null)
        {
            return;
        }

        for (double waited = 0; messageBox.IsOpen && waited < NoteWaitSeconds; waited += 0.5)
        {
            await mainScene.ToSignal(mainScene.GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        }

        if (!GodotObject.IsInstanceValid(mainScene) || !mainScene.IsInsideTree() || messageBox.IsOpen)
        {
            return;
        }

        messageBox.ShowStatus(note, 100f);
        await mainScene.ToSignal(mainScene.GetTree().CreateTimer(NoteVisibleSeconds), SceneTreeTimer.SignalName.Timeout);

        if (GodotObject.IsInstanceValid(mainScene) && messageBox.statusLabel?.Text == note)
        {
            messageBox.Close();
        }
    }

    // For testing: --library-sync-report waits for the check at start, compares the library on
    // screen and the saved copy with the server, logs the result and quits. Sign-in skips the
    // password check on this run, so RomBox sends the server nothing but GET requests.
    // --library-sync-report=<png> also saves a picture of the screen two seconds after the check,
    // while its note is up.
    public async void RunReportIfRequested()
    {
        if (!IsReportRequested)
        {
            return;
        }

        int exitCode = 1;

        try
        {
            await CheckAtStart;

            string picturePath = OS.GetCmdlineUserArgs().First(argument => argument.StartsWith(ReportArgument)).Substring(ReportArgument.Length).TrimStart('=');

            if (picturePath != "")
            {
                await mainScene.ToSignal(mainScene.GetTree().CreateTimer(2.0), SceneTreeTimer.SignalName.Timeout);
                mainScene.QueueRedraw();
                await mainScene.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                GD.Print($"[LibraryReport] picture {picturePath}: {mainScene.GetViewport().GetTexture().GetImage().SavePng(picturePath)}");
            }

            exitCode = await CompareWithServerAsync() ? 0 : 1;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[LibraryReport] stopped: {exception}");
        }

        mainScene.GetTree().Quit(exitCode);
    }

    private async Task<bool> CompareWithServerAsync()
    {
        DataBus dataBus = appInstance.dataBus;
        using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));

        List<GameSystem> platforms = (await appInstance.rommApi.GetJsonAsync("/api/platforms", RommJsonContext.Default.ListGameSystem, timeout.Token)).Value;
        List<int> serverIds = (await appInstance.rommApi.GetJsonAsync("/api/roms/identifiers", RommJsonContext.Default.ListInt32, timeout.Token)).Value;
        Dictionary<int, int> serverCounts = platforms.Where(platform => platform.RomCount > 0).ToDictionary(platform => platform.Id, platform => platform.RomCount);

        Dictionary<int, int> shownCounts = CacheManager.CountGames(dataBus.gameCache);
        var shownIds = new HashSet<int>(dataBus.gameCache.Where(entry => entry.Key >= 0).SelectMany(entry => entry.Value).Select(game => game.Id));

        var (savedSystems, savedGames) = await Task.Run(() => appInstance.cacheManager.LoadCache());
        Dictionary<int, int> savedCounts = savedGames == null ? new Dictionary<int, int>() : CacheManager.CountGames(savedGames);
        LibraryState state = appInstance.cacheManager.LoadLibraryState();

        bool shownMatches = SameCounts(serverCounts, shownCounts) && shownIds.SetEquals(serverIds);
        bool savedMatches = SameCounts(serverCounts, savedCounts);
        bool systemsMatch = dataBus.systems.Select(system => system.Id).SequenceEqual(platforms.Where(platform => platform.RomCount > 0).Select(platform => platform.Id))
            && savedSystems != null && savedSystems.Select(system => system.Id).SequenceEqual(dataBus.systems.Select(system => system.Id));
        bool stateMatches = state != null && SameCounts(state.Counts, savedCounts) && state.BelongsTo(appInstance.rommApi.ApiHost, appInstance.configManager.RomMUsername);
        int filesWithChecksum = dataBus.gameCache.Where(entry => entry.Key >= 0).SelectMany(entry => entry.Value).Count(game => game.Files != null && game.Files.Any(file => !string.IsNullOrEmpty(file.CrcHash)));
        int withoutFiles = dataBus.gameCache.Where(entry => entry.Key >= 0).SelectMany(entry => entry.Value).Count(game => game.Files == null || game.Files.Count == 0);
        int hidden = dataBus.gameCache.Where(entry => entry.Key >= 0).SelectMany(entry => entry.Value).Count(game => game.MissingFromFs);

        GD.Print($"[LibraryReport] server: {serverIds.Count} games on {serverCounts.Count} consoles");
        GD.Print($"[LibraryReport] on screen: {shownIds.Count} games on {dataBus.systems.Count} consoles, {(shownMatches ? "same games and counts as the server" : "DIFFERENT from the server")}");
        GD.Print($"[LibraryReport] saved copy: {savedCounts.Values.Sum()} games on {savedCounts.Count} consoles, {(savedMatches ? "same counts as the server" : "DIFFERENT from the server")}; console list {(systemsMatch ? "matches" : "DIFFERS")}");
        GD.Print($"[LibraryReport] state file: {(state == null ? "MISSING" : $"cutoff {state.Cutoff}, {(stateMatches ? "describes the saved copy" : "DOES NOT describe the saved copy")}")}");
        GD.Print($"[LibraryReport] games with a file checksum: {filesWithChecksum}; with no files: {withoutFiles}; missing on the server and hidden: {hidden}");

        foreach (int platformId in serverCounts.Keys.Union(shownCounts.Keys).OrderBy(id => id))
        {
            serverCounts.TryGetValue(platformId, out int onServer);
            shownCounts.TryGetValue(platformId, out int shown);

            if (onServer != shown)
            {
                GD.Print($"[LibraryReport]   console {platformId}: server {onServer}, on screen {shown}");
            }
        }

        bool passed = shownMatches && savedMatches && systemsMatch && stateMatches;
        GD.Print($"[LibraryReport] result: {(passed ? "PASS" : "FAIL")}");
        return passed;
    }

    private static bool SameCounts(Dictionary<int, int> first, Dictionary<int, int> second)
    {
        return first.Count == second.Count && first.All(entry => second.TryGetValue(entry.Key, out int count) && count == entry.Value);
    }
}
