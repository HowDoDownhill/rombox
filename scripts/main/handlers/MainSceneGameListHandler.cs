using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class MainSceneGameListHandler
{
    private MainScene mainScene;
    private AppInstance appInstance;

    public List<GameSystem> gameSystems = new List<GameSystem>();
    public Dictionary<int, List<Game>> games { get; set; } = new Dictionary<int, List<Game>>();
    public List<Game> currentlyShownGames = null;
    public bool showOnlyInstalledGames = false;

    // False when a console with no emulator lists only its games that have a recomp.
    public bool listsEveryGame = true;
    public int currentGameSystemIndex;
    public Game currentlySelectedGame;
    public bool isTransitioningSystem = false;
    public bool IsFilterTransitioning { get; private set; } = false;
    private bool preFadedForQuickSwitch = false;
    public string fuzzySearchBuffer = "";
    public ulong lastKeystrokeTime = 0;
    public bool isFuzzySearchDirty = false;

    public MainSceneGameListHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
        appInstance.downloadManager.DownloadProgressUpdated += OnDownloadProgressUpdated;
        appInstance.assetManager.AssetDownloaded += OnAssetDownloaded;
        appInstance.assetManager.GameInfo.Updated += OnGameInfoUpdated;
        appInstance.assetManager.FanArtChanged += ArtBackground.Display;

        foreach (GameListView view in mainScene.gameListViews)
        {
            view.ItemFactory = view switch
            {
                GameTextListView => CreateGameRow,
                GameGridView => CreateGridCard,
                _ => CreateGameCard
            };
            view.ItemBound += OnCarouselItemBound;
            view.ItemReleased += OnCarouselItemReleased;
        }
    }

    public void Detach()
    {
        foreach (GameListView view in mainScene.gameListViews)
        {
            view.ItemFactory = null;
            view.ItemBound -= OnCarouselItemBound;
            view.ItemReleased -= OnCarouselItemReleased;
        }

        if (appInstance.downloadManager != null)
        {
            appInstance.downloadManager.DownloadProgressUpdated -= OnDownloadProgressUpdated;
        }

        if (appInstance.assetManager != null)
        {
            appInstance.assetManager.AssetDownloaded -= OnAssetDownloaded;
            appInstance.assetManager.GameInfo.Updated -= OnGameInfoUpdated;
            appInstance.assetManager.FanArtChanged -= ArtBackground.Display;
        }
    }

    private bool marqueeRefreshPending;
    private bool coverRefreshPending;
    private bool screenshotsRefreshPending;

    private void OnGameInfoUpdated(Game game)
    {
        if (game == currentlySelectedGame && mainScene.detailsPanelContainer != null)
        {
            UpdateDetailsTitleAndDescription(game);
            UpdateDetailsFacts(game);
        }
    }

    private GameDetailsLayout detailsLayout;

    private GameDetailsLayout DetailsLayout => detailsLayout ??= new GameDetailsLayout(mainScene, appInstance.configManager.DetailsLayout);

    public void ApplyDetailsLayout(string layout)
    {
        DetailsLayout.Apply(layout);
    }

    private void UpdateDetailsFacts(Game game)
    {
        string status = null;
        bool hasEmulator = PcGames.IsPcGame(game) || appInstance.emulatorManager.HasEmulatorFor(game);
        DetailsLayout.SetNote(hasEmulator ? null : NoEmulatorNote(game));

        if (hasEmulator && (appInstance.Library.Has(LibraryFeatures.Downloads) || PcGames.IsPcGame(game)))
        {
            status = CheckIfGameIsDownloaded(game) ? "Installed" : "Not Installed";
        }

        // The game itself may not be on this device, and the recomp still plays.
        if (game.HasInstalledRecomp && status != "Installed")
        {
            status = "Port Installed";
        }

        // A disc index is only a few bytes, which says nothing about the game's size.
        string extension = System.IO.Path.GetExtension(game.LocalFilename ?? "").ToLowerInvariant();
        bool sizeIsMeaningful = game.FileSizeBytes > 0 && extension != ".cue" && extension != ".m3u" && extension != ".gdi";
        string mappedEmulator = PcGames.IsPcGame(game) ? null : appInstance.emulatorManager.GetMappedEmulator(game.PlatformSlug);

        DetailsLayout.SetFacts(status, status == "Installed" || status == "Port Installed", new[]
        {
            ("System", game.PlatformDisplayName ?? game.System?.Name),
            ("Version", GameVersions.Of(game).Count < 2 ? null : GameVersions.ShownLabelOf(game) + (mainScene.NewerVersionOf(game) is Game newer ? $" ({GameVersions.ShownLabelOf(newer)} available)" : "")),
            ("Not Downloaded", mainScene.DownloadHandler?.MissingFilesOf(game) is { Count: > 0 } missing ? MainSceneDownloadHandler.DescribeFiles(game, missing) : null),
            ("Released", game.ReleaseYear ?? GameVersions.DetailsOf(game).ReleaseYear),
            ("Company", game.Company ?? GameVersions.DetailsOf(game).Company),
            ("Size", sizeIsMeaningful ? DownloadProgressDisplay.FormatBytes(game.FileSizeBytes) : null),
            ("Emulator", !hasEmulator || string.IsNullOrEmpty(mappedEmulator) ? null : appInstance.emulatorManager.GetEmulatorDisplayName(mappedEmulator)),
            PortFact("Port Installed", game.InstalledRecomps?.Select(recomp => (recomp.ProjectName, RecompLibrary.FindCatalogEntry(recomp.Id)))),
            PortFact("Port Available", game.AvailableRecomps?.Take(3).Select(recomp => (recomp.ProjectName, recomp)))
        });
    }

    // The mark goes in front when it holds for every port named, since a long line is cut at the end.
    private static (string Label, string Value) PortFact(string label, IEnumerable<(string Name, CatalogRecomp Entry)> ports)
    {
        List<(string Name, CatalogRecomp Entry)> named = ports?.ToList();

        if (named == null || named.Count == 0)
        {
            return (label, null);
        }

        bool allUntested = named.All(port => port.Entry?.IsUntested == true);
        string names = string.Join(", ", named.Select(port => !allUntested && port.Entry?.IsUntested == true ? $"{port.Name} (Untested)" : port.Name));
        return (allUntested ? "Untested " + label : label, names);
    }

    // What the details say about a game whose console GillCube cannot play.
    private static string NoEmulatorNote(Game game)
    {
        string console = game.PlatformDisplayName ?? game.System?.Name ?? "this console";
        string noEmulator = $"GillCube has no emulator for {console} yet.";

        if (game.HasInstalledRecomp)
        {
            return $"{noEmulator} Play starts the port, a version of this game made for PC.";
        }

        return game.HasAvailableRecomp
            ? $"{noEmulator} Get a port to play a version of this game made for PC."
            : noEmulator;
    }

    private void OnAssetDownloaded(int gameId, string assetType)
    {
        InvalidateCachedAssetTextures(gameId);
        OnCoverForWallDownloaded(assetType);

        if ((assetType == "box3d" || assetType == "box2d") && cardByGameId.TryGetValue(gameId, out Control card))
        {
            cardsWithLoadedCover.Remove(card);

            if (card.Visible)
            {
                RequestImageLoad(card);
            }
        }

        if (GameVersions.DetailsOf(currentlySelectedGame)?.Id != gameId)
        {
            return;
        }

        if (assetType == "marquee")
        {
            marqueeRefreshPending = true;
            screenshotsRefreshPending = true;
        }
        else if (assetType == "box3d" || assetType == "box2d")
        {
            coverRefreshPending = true;
            screenshotsRefreshPending = true;
        }
        else if (assetType == "screenshot")
        {
            screenshotsRefreshPending = true;
        }
    }

    private int pendingRomIdToSelect;

    private bool IsFollowingALobby => appInstance.netplayLobby != null
        && appInstance.netplayLobby.IsInLobby
        && !appInstance.netplayLobby.IsHosting;

    public void SelectGameById(int romId)
    {
        if (currentlyShownGames == null)
        {
            return;
        }

        int gameIndex = FindShownIndex(romId);

        if (gameIndex < 0)
        {
            return;
        }

        pendingRomIdToSelect = 0;
        ScrollGameListTo(gameIndex);
        OnGameSelected(gameIndex);
    }

    // After the library changed: the selected game may have been replaced by a newer copy of
    // itself, or be gone. Its details are shown again in the first case and the first game's in
    // the second.
    public void ShowSelectedGameAgain()
    {
        if (currentlyShownGames == null || currentlyShownGames.Count == 0)
        {
            currentlySelectedGame = null;
            ShowFanArt();
            return;
        }

        int index = currentlySelectedGame == null ? -1 : FindShownIndex(currentlySelectedGame.Id);

        if (index >= 0 && ReferenceEquals(currentlyShownGames[index], currentlySelectedGame))
        {
            return;
        }

        OnGameSelected(Math.Max(index, 0));
    }

    private void ScrollGameListTo(int gameIndex)
    {
        mainScene.ActiveGameList?.SelectIndex(gameIndex, true);
    }

    public void SelectGameOnceSystemSettles(int romId)
    {
        pendingRomIdToSelect = romId;
        SelectGameById(romId);
    }

    private long ResolveInitialGameIndex()
    {
        if (pendingRomIdToSelect <= 0)
        {
            return 0L;
        }

        int requestedIndex = FindShownIndex(pendingRomIdToSelect);
        pendingRomIdToSelect = 0;

        return requestedIndex < 0 ? 0L : requestedIndex;
    }

    public bool CurrentSystemIsCollection
    {
        get
        {
            if (gameSystems == null || currentGameSystemIndex < 0 || currentGameSystemIndex >= gameSystems.Count)
            {
                return false;
            }

            return gameSystems[currentGameSystemIndex].IsCollection;
        }
    }

    public void ProcessPendingDetailsRefresh()
    {
        if (!marqueeRefreshPending && !coverRefreshPending && !screenshotsRefreshPending)
        {
            return;
        }

        if (currentlySelectedGame == null)
        {
            marqueeRefreshPending = false;
            coverRefreshPending = false;
            screenshotsRefreshPending = false;
            return;
        }

        if (marqueeRefreshPending)
        {
            marqueeRefreshPending = false;
            UpdateDetailsMarquee(GameVersions.DetailsOf(currentlySelectedGame));
        }

        if (coverRefreshPending)
        {
            coverRefreshPending = false;
            UpdateDetailsCover(GameVersions.DetailsOf(currentlySelectedGame));
        }

        if (screenshotsRefreshPending)
        {
            screenshotsRefreshPending = false;
            BeginDetailsScreenshotsLoad(GameVersions.DetailsOf(currentlySelectedGame));
        }
    }

    public void BeginQuickSwitchFade()
    {
        if (mainScene.gameList == null) return;
        if (isTransitioningSystem || preFadedForQuickSwitch) return;

        preFadedForQuickSwitch = true;

        float duration = 0.15f;

        Tween fadeOutTween = mainScene.CreateTween();
        Color glColorOut = mainScene.gameList.Modulate; glColorOut.A = 0.0f;
        fadeOutTween.TweenProperty(mainScene.gameList, "modulate", glColorOut, duration);
        if (mainScene.detailsPanel != null)
        {
            Color dpcColorOut = mainScene.detailsPanel.Modulate; dpcColorOut.A = 0.0f;
            fadeOutTween.Parallel().TweenProperty(mainScene.detailsPanel, "modulate", dpcColorOut, duration);
            CentreDetailsPivot();
            if (mainScene.detailsPanel != null) fadeOutTween.Parallel().TweenProperty(mainScene.detailsPanel, "scale", DetailsRestingScale, duration);
        }
    }

    private static readonly Vector2 DetailsRestingScale = new Vector2(0.98f, 0.98f);

    private void CentreDetailsPivot()
    {
        if (mainScene.detailsPanel == null) return;
        mainScene.detailsPanel.PivotOffset = mainScene.detailsPanel.Size / 2.0f;
    }

    // The server can add or remove a console while the page fades, which moves the others in the
    // list. The switch follows its console to the new place, and the header goes with it.
    private int PlaceAfterFade(GameSystem target, int place)
    {
        if (place < gameSystems.Count && ReferenceEquals(gameSystems[place], target))
        {
            return place;
        }

        int moved = gameSystems.FindIndex(system => system.IsCollection == target.IsCollection
            && (target.IsCollection ? system.Slug == target.Slug : system.Id == target.Id));
        int next = moved >= 0 ? moved : System.Math.Max(0, currentGameSystemIndex);
        mainScene.systemCarousel?.SetSelectionSilently(next);
        return next;
    }

    public async void TransitionToSystem(int targetIndex)
    {
        if (isTransitioningSystem)
        {
            return;
        }

        isTransitioningSystem = true;
        GameSystem target = gameSystems[targetIndex];

        float duration = 0.2f;

        if (!preFadedForQuickSwitch)
        {
        Tween fadeOutTween = mainScene.CreateTween();

        Color glColorOut = mainScene.gameList.Modulate; glColorOut.A = 0.0f;
        fadeOutTween.TweenProperty(mainScene.gameList, "modulate", glColorOut, duration);

        if (mainScene.detailsPanel != null) {
            Color dpcColorOut = mainScene.detailsPanel.Modulate; dpcColorOut.A = 0.0f;
            fadeOutTween.Parallel().TweenProperty(mainScene.detailsPanel, "modulate", dpcColorOut, duration);
            CentreDetailsPivot();
            if (mainScene.detailsPanel != null) fadeOutTween.Parallel().TweenProperty(mainScene.detailsPanel, "scale", DetailsRestingScale, duration);
        }

        await mainScene.ToSignal(fadeOutTween, Tween.SignalName.Finished);
        }

        preFadedForQuickSwitch = false;

        var glModOut = mainScene.gameList.Modulate; glModOut.A = 0.0f; mainScene.gameList.Modulate = glModOut;

        if (mainScene.detailsPanel != null) { var dpcMod = mainScene.detailsPanel.Modulate; dpcMod.A = 0.0f; mainScene.detailsPanel.Modulate = dpcMod; }

        DoSelectSystemByIndex(PlaceAfterFade(target, targetIndex));

        await mainScene.ToSignal(mainScene.GetTree(), "process_frame");
        await mainScene.ToSignal(mainScene.GetTree(), "process_frame");

        Tween fadeInTween = mainScene.CreateTween();

        Color glColorIn = mainScene.gameList.Modulate; glColorIn.A = 1.0f;
        fadeInTween.TweenProperty(mainScene.gameList, "modulate", glColorIn, duration);

        if (mainScene.detailsPanel != null) {
            Color dpcColorIn = mainScene.detailsPanel.Modulate; dpcColorIn.A = 1.0f;
            fadeInTween.Parallel().TweenProperty(mainScene.detailsPanel, "modulate", dpcColorIn, duration);
            CentreDetailsPivot();
            if (mainScene.detailsPanel != null)
            {
                mainScene.detailsPanel.Scale = DetailsRestingScale;
                fadeInTween.Parallel().TweenProperty(mainScene.detailsPanel, "scale", Vector2.One, duration);
            }
        }

        await mainScene.ToSignal(fadeInTween, Tween.SignalName.Finished);

        var glModIn = mainScene.gameList.Modulate; glModIn.A = 1.0f; mainScene.gameList.Modulate = glModIn;

        if (mainScene.detailsPanel != null) { var dpcMod = mainScene.detailsPanel.Modulate; dpcMod.A = 1.0f; mainScene.detailsPanel.Modulate = dpcMod; }

        isTransitioningSystem = false;
    }

    public void CancelQuickSwitchFade()
    {
        if (!preFadedForQuickSwitch)
        {
            return;
        }

        preFadedForQuickSwitch = false;

        if (mainScene.gameList != null)
        {
            Color restoredListColor = mainScene.gameList.Modulate;
            restoredListColor.A = 1.0f;
            mainScene.gameList.Modulate = restoredListColor;
        }

        if (mainScene.detailsPanel != null)
        {
            Color restoredPanelColor = mainScene.detailsPanel.Modulate;
            restoredPanelColor.A = 1.0f;
            mainScene.detailsPanel.Modulate = restoredPanelColor;
            mainScene.detailsPanel.Scale = Vector2.One;
        }
    }

    public void SelectSystemByIndex(int index)
    {
        if (index < 0 || index >= gameSystems.Count)
        {
            CancelQuickSwitchFade();
            return;
        }

        if (index == currentGameSystemIndex)
        {
            if (currentlyShownGames == null)
            {
                DoSelectSystemByIndex(index);
            }

            CancelQuickSwitchFade();
            return;
        }

        TransitionToSystem(index);
    }

    private void DoSelectSystemByIndex(int index)
    {
        if (index < 0 || index >= gameSystems.Count)
        {
            return;
        }

        currentGameSystemIndex = index;
        var selectedSystem = gameSystems[index];

        mainScene.UpdateHeaderLabel();

        if (ConfigManager.IsSystemTheme(appInstance.configManager.AppTheme))
        {
            mainScene.ApplyTheme();
        }

        OnSystemSelected(selectedSystem);
    }

    private Texture2D FindPlatformIcon(string stub, string basePath, string[] extensions)
    {
        foreach (var ext in extensions)
        {
            string path = $"{basePath}{stub}{ext}";

            if (ResourceLoader.Exists(path))
            {
                return (Texture2D)ResourceLoader.Load(path);
            }
        }

        return null;
    }

    public void OnSystemSelected(GameSystem system)
    {
        if (mainScene.gameList == null)
        {
            return;
        }

        currentlySelectedGame = null;

        ApplyFiltersAndRefresh();

        if (currentlyShownGames.Any())
        {
            long initialGameIndex = ResolveInitialGameIndex();
            ScrollGameListTo((int)initialGameIndex);
            OnGameSelected(initialGameIndex);

            if (mainScene.downloadsListContainer != null && !mainScene.downloadsListContainer.IsOpen &&
                (mainScene.settingsMenuContainer == null || !mainScene.settingsMenuContainer.IsOpen))
            {
                if (mainScene.NetplayHandler?.TakeFocusInLobby() != true)
                {
                    mainScene.gameList.GrabFocus();
                }
            }

            mainScene.UpdateHeaderLabel();
        }
        else
        {
            ShowFanArt();
            GD.Print($"No games found in cache for system {system.Name}");
        }
    }

    public void ApplyFiltersAndRefresh()
    {
        if (currentGameSystemIndex < 0 || currentGameSystemIndex >= gameSystems.Count)
        {
            return;
        }

        var system = gameSystems[currentGameSystemIndex];

        if (games.TryGetValue(system.Id, out List<Game> cachedGames))
        {
            cachedGames = OneOfEachGame(cachedGames);

            // The filter reads the server's art paths, which a source without artwork never fills in.
            if (appInstance.configManager.HideGamesWithoutBoxArt && appInstance.Library.Has(LibraryFeatures.Artwork))
            {
                currentlyShownGames = cachedGames.Select(g => (Game: g, Details: GameVersions.DetailsOf(g))).Where(g => !string.IsNullOrEmpty(g.Details.PathCover3d) || !string.IsNullOrEmpty(g.Details.PathCoverLarge) || !string.IsNullOrEmpty(g.Details.CoverArtUrl)).Select(g => g.Game).ToList();
            }
            else
            {
                currentlyShownGames = cachedGames;
            }

            // On a console with no emulator, a game shows when it has a recomp to play it with.
            if (!listsEveryGame && !system.IsCollection && !appInstance.emulatorManager.HasEmulatorFor(system.Slug))
            {
                currentlyShownGames = currentlyShownGames.Where(g => g.HasRecomp).ToList();
            }

            // A game whose file is gone from the server can't be downloaded. It shows only when a
            // copy is already on this device.
            if (currentlyShownGames.Any(g => g.MissingFromFs))
            {
                currentlyShownGames = currentlyShownGames.Where(g => !g.MissingFromFs || CheckIfGameIsDownloaded(g) || g.HasInstalledRecomp).ToList();
            }

            if (showOnlyInstalledGames && !IsFollowingALobby)
            {
                currentlyShownGames = currentlyShownGames.Where(g => CheckIfGameIsDownloaded(g) || g.HasInstalledRecomp || GameVersions.Of(g).Any(CheckIfGameIsDownloaded)).ToList();
            }

            GD.Print($"[Filter] index={currentGameSystemIndex} id={system.Id} name=\"{system.Name}\" cached={cachedGames.Count} shown={currentlyShownGames.Count} hideNoArt={appInstance.configManager.HideGamesWithoutBoxArt} installedOnly={showOnlyInstalledGames}");

            RefreshGameList();
        }
        else
        {
            GD.Print($"[Filter] index={currentGameSystemIndex} id={system.Id} name=\"{system.Name}\" NO CACHE ENTRY");
            currentlyShownGames = new List<Game>();
            RefreshGameList();
        }
    }

    // A game in several versions takes one place in the list, where its first version stands.
    private List<Game> OneOfEachGame(List<Game> listed)
    {
        if (!GameVersions.HasAny)
        {
            return listed;
        }

        var seen = new HashSet<int>();
        return listed.Select(ShownVersion).Where(game => seen.Add(game.Id)).ToList();
    }

    // The versions that can be played or downloaded, newest first.
    public IReadOnlyList<Game> VersionsToChooseFrom(Game game) =>
        GameVersions.Of(game).Where(version => !version.MissingFromFs || CheckIfGameIsDownloaded(version)).ToList();

    // The version the player chose. Before that it is one that is on this device, then the one the
    // library recognised, then the newest.
    public Game ShownVersion(Game game)
    {
        if (GameVersions.Of(game).Count == 0)
        {
            return game;
        }

        IReadOnlyList<Game> versions = VersionsToChooseFrom(game);
        string chosen = appInstance.configManager.ChosenGameVersion(GameVersions.KeyOf(game));

        return (chosen == null ? null : versions.FirstOrDefault(version => version.LocalFilename == chosen))
            ?? versions.FirstOrDefault(CheckIfGameIsDownloaded)
            ?? versions.FirstOrDefault(version => version.IgdbId != null)
            ?? versions.FirstOrDefault()
            ?? game;
    }

    public void ChooseVersion(Game version)
    {
        ConfigManager config = appInstance.configManager;

        // How the player plays the game goes along to a version that has no choice of its own.
        if (currentlySelectedGame != null && config.GetPlayWithChoice(version.Id) == null && GameVersions.AreVersionsOfOneGame(currentlySelectedGame, version))
        {
            config.SavePlayWithChoice(version.Id, config.GetPlayWithChoice(currentlySelectedGame.Id));
        }

        config.SaveChosenGameVersion(GameVersions.KeyOf(version), version.LocalFilename);

        // Picking an older one answers the question about the newer one.
        if (mainScene.NewerVersionOf(version) is Game newer)
        {
            config.SkipGameUpdate(GameVersions.KeyOf(version), newer.LocalFilename);
        }

        ApplyFiltersAndRefresh();
        SelectGameById(version.Id);
    }

    // Where the list shows this game, or another version of it.
    private int FindShownIndex(int romId)
    {
        int index = currentlyShownGames.FindIndex(game => game.Id == romId);
        return index >= 0 || !GameVersions.HasAny ? index : currentlyShownGames.FindIndex(game => GameVersions.Of(game).Any(version => version.Id == romId));
    }

    public async void ApplyFiltersWithFade()
    {
        if (mainScene.gameList == null)
        {
            ApplyFiltersAndRefresh();
            return;
        }

        IsFilterTransitioning = true;
        float duration = 0.15f;

        Tween fadeOut = mainScene.CreateTween();
        Color glOut = mainScene.gameList.Modulate; glOut.A = 0.0f;
        fadeOut.TweenProperty(mainScene.gameList, "modulate", glOut, duration);
        if (mainScene.detailsPanelContainer != null)
        {
            Color dpcOut = mainScene.detailsPanelContainer.Modulate; dpcOut.A = 0.0f;
            fadeOut.Parallel().TweenProperty(mainScene.detailsPanelContainer, "modulate", dpcOut, duration);
        }
        await mainScene.ToSignal(fadeOut, Tween.SignalName.Finished);

        ApplyFiltersAndRefresh();

        await mainScene.ToSignal(mainScene.GetTree(), "process_frame");
        await mainScene.ToSignal(mainScene.GetTree(), "process_frame");

        Tween fadeIn = mainScene.CreateTween();
        Color glIn = mainScene.gameList.Modulate; glIn.A = 1.0f;
        fadeIn.TweenProperty(mainScene.gameList, "modulate", glIn, duration);
        if (mainScene.detailsPanelContainer != null)
        {
            Color dpcIn = mainScene.detailsPanelContainer.Modulate; dpcIn.A = 1.0f;
            fadeIn.Parallel().TweenProperty(mainScene.detailsPanelContainer, "modulate", dpcIn, duration);
        }
        await mainScene.ToSignal(fadeIn, Tween.SignalName.Finished);

        mainScene.gameList.Modulate = new Color(mainScene.gameList.Modulate, 1.0f);
        if (mainScene.detailsPanelContainer != null)
        {
            mainScene.detailsPanelContainer.Modulate = new Color(mainScene.detailsPanelContainer.Modulate, 1.0f);
        }

        IsFilterTransitioning = false;
    }

    private const double ImageLoadBudgetMs = 4.0;
    private readonly List<Control> pendingImageLoads = new List<Control>();

    private void RequestImageLoad(Control entry)
    {
        if (entry == null || pendingImageLoads.Contains(entry))
        {
            return;
        }
        pendingImageLoads.Add(entry);
    }

    public void ProcessPendingImageLoads()
    {
        if (pendingImageLoads.Count == 0)
        {
            return;
        }

        var frameBudget = System.Diagnostics.Stopwatch.StartNew();

        while (pendingImageLoads.Count > 0)
        {
            Control entry = TakeTopmostPending();

            if (entry == null)
            {
                break;
            }

            LoadCoverForCard(entry);

            if (frameBudget.Elapsed.TotalMilliseconds >= ImageLoadBudgetMs)
            {
                break;
            }
        }
    }

    private Control TakeTopmostPending()
    {
        pendingImageLoads.RemoveAll(candidate => !GodotObject.IsInstanceValid(candidate) || !candidate.Visible);

        if (pendingImageLoads.Count == 0)
        {
            return null;
        }

        int topmost = 0;
        for (int i = 1; i < pendingImageLoads.Count; i++)
        {
            if (pendingImageLoads[i].Position.Y < pendingImageLoads[topmost].Position.Y)
            {
                topmost = i;
            }
        }

        Control entry = pendingImageLoads[topmost];
        pendingImageLoads.RemoveAt(topmost);
        return entry;
    }

    public void RefreshGameList()
    {
        // The shown games stay null while the library has no system to show.
        if (mainScene.gameList == null || currentlyShownGames == null)
        {
            return;
        }

        appInstance.assetManager.ClearPendingAssetDownloads();

        pendingImageLoads.Clear();

        currentSystemControllerIcon = ResolveSystemControllerIcon();

        if (mainScene.ActiveGameList is GameListView gameCarousel)
        {
            int targetIndex = 0;
            if (currentlySelectedGame != null)
            {
                targetIndex = FindShownIndex(currentlySelectedGame.Id);
                if (targetIndex == -1) targetIndex = 0;
            }

            gameCarousel.ReloadItems(currentlyShownGames.Count, targetIndex);
        }

        if (mainScene.detailsPanelContainer != null)
        {
            bool lobbyOwnsPanel = mainScene.NetplayHandler != null && mainScene.NetplayHandler.IsLobbyVisible;
            mainScene.detailsPanelContainer.Visible = currentlyShownGames.Count > 0 && !lobbyOwnsPanel;
        }
    }

    private readonly Dictionary<Control, Game> gameByCard = new Dictionary<Control, Game>();
    private readonly Dictionary<int, Control> cardByGameId = new Dictionary<int, Control>();
    private readonly HashSet<Control> cardsWithLoadedCover = new HashSet<Control>();
    private readonly Dictionary<string, Texture2D> platformIconsBySlug = new Dictionary<string, Texture2D>();
    private Texture2D currentSystemControllerIcon;

    private Texture2D ResolveSystemControllerIcon()
    {
        if (currentGameSystemIndex < 0 || currentGameSystemIndex >= gameSystems.Count)
        {
            return null;
        }

        var system = gameSystems[currentGameSystemIndex];
        string searchSlug = !string.IsNullOrEmpty(system.IgdbSlug) ? system.IgdbSlug : system.Slug;

        if (string.IsNullOrEmpty(searchSlug))
        {
            return null;
        }

        if (platformIconsBySlug.TryGetValue(searchSlug, out Texture2D cachedIcon))
        {
            return cachedIcon;
        }

        Texture2D icon = FindPlatformIcon(searchSlug, "res://assets/platforms/", new[] { ".svg", ".png" });
        platformIconsBySlug[searchSlug] = icon;
        return icon;
    }

    private Control CreateGameCard()
    {
        if (mainScene.gameListEntryScene == null)
        {
            return null;
        }

        GameCard card = mainScene.gameListEntryScene.Instantiate<GameCard>();
        card.FocusMode = Control.FocusModeEnum.All;
        card.MouseFilter = Control.MouseFilterEnum.Pass;
        return card;
    }

    private Control CreateGridCard()
    {
        Control card = CreateGameCard();

        if (card is GameCard gameCard)
        {
            GameGridView.ConfigureCard(gameCard);
        }

        return card;
    }

    private Control CreateGameRow()
    {
        return new GameListRow();
    }

    private void OnCarouselItemBound(Control boundControl, int itemIndex)
    {
        if (boundControl is not IGameListItem || currentlyShownGames == null || itemIndex < 0 || itemIndex >= currentlyShownGames.Count)
        {
            return;
        }

        BindCardToGame(boundControl, currentlyShownGames[itemIndex]);
    }

    private void OnCarouselItemReleased(Control releasedControl)
    {
        if (releasedControl is not IGameListItem item)
        {
            return;
        }

        Control card = releasedControl;

        pendingImageLoads.Remove(card);

        if (gameByCard.Remove(card, out Game game))
        {
            int detailsId = GameVersions.DetailsOf(game).Id;
            appInstance.assetManager.CancelGameAssets(detailsId);

            if (cardByGameId.TryGetValue(detailsId, out Control mappedCard) && mappedCard == card)
            {
                cardByGameId.Remove(detailsId);
            }
        }

        if (cardsWithLoadedCover.Remove(card))
        {
            item.SetCover(mainScene.placeholderTexture, true);
        }
    }

    // The tag follows a recomp as it is put in place: the game's own copy downloads, the recomp is
    // built, and then it is installed.
    private string RecompBadgeFor(Game game)
    {
        if (appInstance.emulatorManager.RecompSetupGameId == game.Id)
        {
            return "Port Building";
        }

        if (game.HasInstalledRecomp)
        {
            return appInstance.downloadManager.IsDownloadingGame(game.Id.ToString()) ? "ROM Downloading"
                : game.InstalledRecomps.All(recomp => RecompLibrary.FindCatalogEntry(recomp.Id)?.IsUntested == true) ? "Port Installed · Untested" : "Port Installed";
        }

        return AvailableBadgeFor(game);
    }

    // A game with one played port on offer isn't marked untested.
    private static string AvailableBadgeFor(Game game)
    {
        return !game.HasAvailableRecomp ? null : game.AvailableRecomps.All(recomp => recomp.IsUntested) ? "Port Available · Untested" : "Port Available";
    }

    private readonly HashSet<string> gamesSeenDownloading = new HashSet<string>();

    // Sets the tag again on every card now on screen.
    public void RefreshRecompBadges()
    {
        gamesSeenDownloading.RemoveWhere(gameId => !appInstance.downloadManager.IsDownloadingGame(gameId));

        foreach (KeyValuePair<Control, Game> bound in gameByCard)
        {
            if (GodotObject.IsInstanceValid(bound.Key) && bound.Key is IGameListItem item)
            {
                item.Badge = RecompBadgeFor(bound.Value);
            }
        }
    }

    private void BindCardToGame(Control card, Game game)
    {
        var item = (IGameListItem)card;
        gameByCard[card] = game;
        Game details = GameVersions.DetailsOf(game);
        cardByGameId[details.Id] = card;
        cardsWithLoadedCover.Remove(card);

        item.Title = details.Name;
        item.Badge = RecompBadgeFor(game);
        // Cards are reused, so the second tag is set for every game.
        item.SecondBadge = game.HasInstalledRecomp ? AvailableBadgeFor(game) : null;
        item.Selected = currentlySelectedGame != null && currentlySelectedGame.Id == game.Id;
        item.SetCover(mainScene.placeholderTexture, true);
        item.SetInstalledIcon(null);
        item.ResetReveal();

        RequestImageLoad(card);
    }

    private void LoadCoverForCard(Control card)
    {
        if (!GodotObject.IsInstanceValid(card) || cardsWithLoadedCover.Contains(card) || card is not IGameListItem item)
        {
            return;
        }

        if (!gameByCard.TryGetValue(card, out Game game))
        {
            return;
        }

        item.SetInstalledIcon(CheckIfGameIsDownloaded(game) ? currentSystemControllerIcon : null);

        if (!item.ShowsCover)
        {
            cardsWithLoadedCover.Add(card);
            item.Reveal();
            return;
        }

        string coverPath = ResolveExistingCoverPath(GameVersions.DetailsOf(game).Id);

        if (coverPath == null)
        {
            appInstance.assetManager.RequestGameAssets(GameVersions.DetailsOf(game));
            item.Reveal();
            return;
        }

        RequestAssetTexture(coverPath, CoverMaximumWidth, coverTexture => ApplyCoverToCard(card, game, coverTexture));
    }

    private void ApplyCoverToCard(Control card, Game game, ImageTexture coverTexture)
    {
        if (!GodotObject.IsInstanceValid(card) || card is not IGameListItem item || !gameByCard.TryGetValue(card, out Game boundGame) || boundGame.Id != game.Id)
        {
            return;
        }

        if (coverTexture == null)
        {
            appInstance.assetManager.RequestGameAssets(GameVersions.DetailsOf(game));
            item.Reveal();
            return;
        }

        item.SetCover(coverTexture, false);
        cardsWithLoadedCover.Add(card);
        item.Reveal();

        mainScene.ActiveGameList?.RequestCardRefresh();
    }

    public bool CheckIfGameIsDownloaded(Game game)
    {
        if (PcGames.IsPcGame(game))
        {
            return PcGames.IsInstalled(appInstance.configManager, game);
        }

        if (game.Files == null || !game.Files.Any())
        {
            return false;
        }

        return RomLocation.IsPresent(appInstance.configManager, game);
    }

    public async void OnGameSelected(long index)
    {
        if (index < 0 || index >= currentlyShownGames.Count)
        {
            return;
        }

        currentlySelectedGame = currentlyShownGames[(int)index];
        ShowGameDetails(currentlySelectedGame);
        ShowFanArt();
        mainScene.NetplayHandler?.PushHostBrowsingGame(currentlySelectedGame);
        mainScene.LookUpSelectedGame();

        await mainScene.ToSignal(mainScene.GetTree(), "process_frame");

        foreach (var boundCard in gameByCard)
        {
            if (GodotObject.IsInstanceValid(boundCard.Key))
            {
                ((IGameListItem)boundCard.Key).Selected = currentlySelectedGame != null && boundCard.Value.Id == currentlySelectedGame.Id;
            }
        }
    }

    // Puts the selected game's fan art behind the window while the background is Artwork. Under any
    // other background no picture is downloaded.
    public void ShowFanArt()
    {
        if (ArtBackground.Showing)
        {
            appInstance.assetManager.SelectFanArt(GameVersions.DetailsOf(currentlySelectedGame));
        }
    }

    public void ShowGameDetails(Game game)
    {
        appInstance.assetManager.RequestGameAssets(GameVersions.DetailsOf(game));

        if (appInstance.Library.SourceId == LibrarySources.Local)
        {
            appInstance.assetManager.GameInfo.Request(game);
        }

        if (mainScene.detailsPanelContainer == null)
        {
            return;
        }

        UpdateGameDetailsUI(game);
    }

    private void UpdateGameDetailsUI(Game game)
    {
        _ = DetailsLayout;
        Game details = GameVersions.DetailsOf(game);
        UpdateDetailsTitleAndDescription(details);
        UpdateDetailsMarquee(details);
        UpdateDetailsCover(details);
        BeginDetailsScreenshotsLoad(details);
        UpdateDetailsDownloadIndicator(game);
        UpdateDetailsPanelButtons(game);
    }

    private void UpdateDetailsTitleAndDescription(Game game)
    {
        if (mainScene.gameTitle != null)
        {
            mainScene.gameTitle.Text = game.Name;
            mainScene.gameTitle.Visible = true;
        }

        if (mainScene.gameDescription == null)
        {
            return;
        }

        mainScene.gameDescription.Text = System.Net.WebUtility.HtmlDecode(game.Description ?? "");

        var descScroller = mainScene.gameDescription.GetNodeOrNull<AutoScrollHelper>("AutoScrollHelper");
        if (descScroller == null)
        {
            descScroller = new AutoScrollHelper {
                RichText = mainScene.gameDescription,
                IsVertical = true,
                ScrollSpeed = 10f,
                StartDelay = 5f,
                Name = "AutoScrollHelper"
            };
            mainScene.gameDescription.AddChild(descScroller);
        }
        descScroller.Restart();
    }

    private void UpdateDetailsMarquee(Game game)
    {
        if (mainScene.gameMarquee == null)
        {
            return;
        }

        mainScene.gameMarquee.Visible = false;

        string marqueePath = MarqueeAssetPath(game.Id);

        if (!System.IO.File.Exists(marqueePath))
        {
            return;
        }

        RequestAssetTexture(marqueePath, MarqueeMaximumWidth, marqueeTexture =>
        {
            if (marqueeTexture == null || GameVersions.DetailsOf(currentlySelectedGame)?.Id != game.Id)
            {
                return;
            }

            mainScene.gameMarquee.Texture = marqueeTexture;
            mainScene.gameMarquee.Visible = true;
        });
    }

    private void UpdateDetailsCover(Game game)
    {
        if (mainScene.gameCover == null)
        {
            return;
        }

        // A cover that arrives late may be the only image this game has.
        featuredFallbackGameId = -1;
        string coverPath = ResolveExistingCoverPath(game.Id);

        if (coverPath == null)
        {
            DetailsLayout.SetCover(null);
            return;
        }

        if (!TryGetCachedAssetTexture(coverPath, out _))
        {
            DetailsLayout.SetCover(null);
        }

        RequestAssetTexture(coverPath, CoverMaximumWidth, coverTexture =>
        {
            if (GameVersions.DetailsOf(currentlySelectedGame)?.Id == game.Id)
            {
                DetailsLayout.SetCover(coverTexture);
            }
        });
    }

    // The bar's margins go with it, so a panel without one keeps the room for its text.
    private void ShowDetailsProgressBar(bool visible)
    {
        mainScene.gameDownloadProgressBar.Visible = visible;
        mainScene.gameDownloadProgressBar.GetParent<Control>().Visible = visible;
    }

    public void UpdateDetailsDownloadIndicator(Game game)
    {
        if (mainScene.gameDownloadProgressBar != null)
        {
            // A game whose recomp is being set up shows that progress here too.
            ShowDetailsProgressBar(appInstance.downloadManager.IsDownloadingGame(game.Id.ToString())
                || appInstance.emulatorManager.RecompSetupGameId == game.Id);
        }
    }

    private const int MaximumCachedAssetTextures = 64;
    private readonly Dictionary<string, ImageTexture> assetTexturesByPath = new Dictionary<string, ImageTexture>();
    private readonly LinkedList<string> assetTextureUsageOrder = new LinkedList<string>();

    private readonly AsyncImageLoader imageLoader = new AsyncImageLoader();
    private const int CoverMaximumWidth = 1024;
    private const int MarqueeMaximumWidth = 1920;
    private const double DecodedImageUploadBudgetMs = 4.0;

    public void PumpDecodedImages()
    {
        imageLoader.Pump(DecodedImageUploadBudgetMs);
    }

    private bool TryGetCachedAssetTexture(string path, out ImageTexture texture)
    {
        texture = null;

        if (string.IsNullOrEmpty(path) || !assetTexturesByPath.TryGetValue(path, out ImageTexture cachedTexture))
        {
            return false;
        }

        if (!GodotObject.IsInstanceValid(cachedTexture))
        {
            assetTexturesByPath.Remove(path);
            assetTextureUsageOrder.Remove(path);
            return false;
        }

        assetTextureUsageOrder.Remove(path);
        assetTextureUsageOrder.AddLast(path);
        texture = cachedTexture;
        return true;
    }

    private void StoreAssetTexture(string path, ImageTexture texture)
    {
        assetTexturesByPath[path] = texture;
        assetTextureUsageOrder.Remove(path);
        assetTextureUsageOrder.AddLast(path);

        while (assetTextureUsageOrder.Count > MaximumCachedAssetTextures)
        {
            string evictedPath = assetTextureUsageOrder.First.Value;
            assetTextureUsageOrder.RemoveFirst();
            assetTexturesByPath.Remove(evictedPath);
        }
    }

    private void RequestAssetTexture(string path, int maximumWidth, Action<ImageTexture> onReady)
    {
        if (TryGetCachedAssetTexture(path, out ImageTexture cachedTexture))
        {
            onReady(cachedTexture);
            return;
        }

        imageLoader.Request(path, maximumWidth, texture =>
        {
            if (texture != null)
            {
                StoreAssetTexture(path, texture);
            }

            onReady(texture);
        });
    }

    // The game's cover, when it is on disk.
    public void RequestCover(Game game, Action<ImageTexture> onReady)
    {
        if (ResolveExistingCoverPath(GameVersions.DetailsOf(game).Id) is string coverPath)
        {
            RequestAssetTexture(coverPath, CoverMaximumWidth, onReady);
        }
    }

    public string ResolveExistingCoverPath(int gameId)
    {
        if (System.IO.File.Exists(CoverTwoDimensionalAssetPath(gameId)))
        {
            return CoverTwoDimensionalAssetPath(gameId);
        }

        return CoverFallbackAssetPaths(gameId).FirstOrDefault(System.IO.File.Exists);
    }

    private void InvalidateCachedAssetTextures(int gameId)
    {
        foreach (string path in DetailsPanelAssetPaths(gameId))
        {
            if (assetTexturesByPath.Remove(path))
            {
                assetTextureUsageOrder.Remove(path);
            }

            if (screenshotThumbnailsByPath.Remove(path))
            {
                screenshotThumbnailUsageOrder.Remove(path);
            }

            failedScreenshotPaths.Remove(path);
        }
    }

    private const int MaximumCachedScreenshotThumbnails = 320;
    private const float ScreenshotThumbnailWidth = 200.0f;
    private const double ScreenshotRotationSeconds = 5.0;
    private readonly Dictionary<string, ImageTexture> screenshotThumbnailsByPath = new Dictionary<string, ImageTexture>();
    private readonly LinkedList<string> screenshotThumbnailUsageOrder = new LinkedList<string>();

    private ImageTexture GetOrBuildScreenshotThumbnail(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (screenshotThumbnailsByPath.TryGetValue(path, out ImageTexture cachedThumbnail))
        {
            if (GodotObject.IsInstanceValid(cachedThumbnail))
            {
                screenshotThumbnailUsageOrder.Remove(path);
                screenshotThumbnailUsageOrder.AddLast(path);
                return cachedThumbnail;
            }

            screenshotThumbnailsByPath.Remove(path);
            screenshotThumbnailUsageOrder.Remove(path);
        }

        return null;
    }

    private int ScreenshotThumbnailPixelWidth => Mathf.Max(1, Mathf.RoundToInt(ScreenshotThumbnailWidth));

    private void RequestScreenshotThumbnail(string path)
    {
        if (screenshotThumbnailsByPath.ContainsKey(path) || failedScreenshotPaths.Contains(path) || imageLoader.IsPending(path, ScreenshotThumbnailPixelWidth))
        {
            return;
        }

        imageLoader.Request(path, ScreenshotThumbnailPixelWidth, thumbnailTexture =>
        {
            if (thumbnailTexture == null || thumbnailTexture.GetWidth() == 0 || thumbnailTexture.GetHeight() == 0)
            {
                failedScreenshotPaths.Add(path);
                return;
            }

            screenshotThumbnailsByPath[path] = thumbnailTexture;
            screenshotThumbnailUsageOrder.Remove(path);
            screenshotThumbnailUsageOrder.AddLast(path);

            while (screenshotThumbnailUsageOrder.Count > MaximumCachedScreenshotThumbnails)
            {
                string evictedPath = screenshotThumbnailUsageOrder.First.Value;
                screenshotThumbnailUsageOrder.RemoveFirst();
                screenshotThumbnailsByPath.Remove(evictedPath);
            }
        });
    }

    private readonly HashSet<string> failedScreenshotPaths = new HashSet<string>();

    private string MarqueeAssetPath(int gameId)
    {
        return System.IO.Path.Combine(appInstance.configManager.AssetsPath, "marquees", $"{gameId}.png");
    }

    private string CoverTwoDimensionalAssetPath(int gameId)
    {
        return System.IO.Path.Combine(appInstance.configManager.AssetsPath, "covers_2d", $"{gameId}.png");
    }

    private string CoverThreeDimensionalAssetPath(int gameId)
    {
        return System.IO.Path.Combine(appInstance.configManager.AssetsPath, "covers_3d", $"{gameId}.png");
    }

    private List<string> CoverFallbackAssetPaths(int gameId)
    {
        string assetsPath = appInstance.configManager.AssetsPath;
        var paths = new List<string>();

        foreach (string extension in new[] { ".png", ".jpg", ".webp" })
        {
            paths.Add(System.IO.Path.Combine(assetsPath, "covers_fallback", $"{gameId}{extension}"));
        }

        return paths;
    }

    private List<string> ScreenshotAssetPaths(int gameId)
    {
        string assetsPath = appInstance.configManager.AssetsPath;
        var paths = new List<string> { System.IO.Path.Combine(assetsPath, "screenshots", $"{gameId}.jpg") };

        for (int screenshotIndex = 0; screenshotIndex < 5; screenshotIndex++)
        {
            paths.Add(System.IO.Path.Combine(assetsPath, "screenshots", $"{gameId}_{screenshotIndex}.jpg"));
        }

        return paths;
    }

    private List<string> DetailsPanelAssetPaths(int gameId)
    {
        string assetsPath = appInstance.configManager.AssetsPath;

        var paths = new List<string>
        {
            CoverThreeDimensionalAssetPath(gameId),
            CoverTwoDimensionalAssetPath(gameId),
            MarqueeAssetPath(gameId)
        };

        paths.AddRange(CoverFallbackAssetPaths(gameId));
        paths.Add(System.IO.Path.Combine(assetsPath, "screenshots", $"{gameId}.jpg"));

        for (int screenshotIndex = 0; screenshotIndex < 5; screenshotIndex++)
        {
            paths.Add(System.IO.Path.Combine(assetsPath, "screenshots", $"{gameId}_{screenshotIndex}.jpg"));
        }

        return paths;
    }

    private readonly List<string> pendingScreenshotPaths = new List<string>();
    private readonly HashSet<string> displayedScreenshotPaths = new HashSet<string>();
    private int pendingScreenshotsGameId = -1;

    private void BeginDetailsScreenshotsLoad(Game game)
    {
        if (pendingScreenshotsGameId != game.Id)
        {
            pendingScreenshotsGameId = game.Id;
            pendingScreenshotPaths.Clear();
            displayedScreenshotPaths.Clear();
            featuredScreenshotPaths.Clear();
            featuredFallbackGameId = -1;
            DetailsLayout.ClearThumbnails();
            screenshotRotationTimer?.Stop();

            if (mainScene.gameScreenshotsFlow != null)
            {
                foreach (Node child in mainScene.gameScreenshotsFlow.GetChildren())
                {
                    mainScene.gameScreenshotsFlow.RemoveChild(child);
                    child.QueueFree();
                }
            }

            pendingScreenshotPaths.AddRange(ScreenshotAssetPaths(game.Id));
            return;
        }

        foreach (string path in ScreenshotAssetPaths(game.Id))
        {
            if (displayedScreenshotPaths.Contains(path) || pendingScreenshotPaths.Contains(path))
            {
                continue;
            }

            pendingScreenshotPaths.Add(path);
        }
    }

    private readonly List<string> featuredScreenshotPaths = new List<string>();
    private int featuredScreenshotIndex;
    private int featuredFallbackGameId = -1;
    private Timer screenshotRotationTimer;

    private void ShowFeaturedScreenshot(int index)
    {
        Game game = currentlySelectedGame;
        featuredScreenshotIndex = index;
        DetailsLayout.SelectThumbnail(index);
        string path = featuredScreenshotPaths[index];

        RequestAssetTexture(path, CoverMaximumWidth, texture =>
        {
            bool isStillWanted = game == currentlySelectedGame && featuredScreenshotIndex == index
                && index < featuredScreenshotPaths.Count && featuredScreenshotPaths[index] == path;

            if (isStillWanted && texture != null)
            {
                DetailsLayout.SetFeaturedImage(texture, true);
            }
        });
    }

    private void StartScreenshotRotation()
    {
        if (screenshotRotationTimer == null)
        {
            screenshotRotationTimer = new Timer { WaitTime = ScreenshotRotationSeconds };
            screenshotRotationTimer.Timeout += () =>
            {
                if (featuredScreenshotPaths.Count > 1)
                {
                    ShowFeaturedScreenshot((featuredScreenshotIndex + 1) % featuredScreenshotPaths.Count);
                }
            };
            mainScene.AddChild(screenshotRotationTimer);
        }

        screenshotRotationTimer.Start();
    }

    // With every screenshot checked and none found, the cover or a plain backdrop takes the large spot.
    private void ResolveFeaturedFallback()
    {
        Game game = GameVersions.DetailsOf(currentlySelectedGame);

        if (game == null || detailsLayout == null || featuredScreenshotPaths.Count > 0 || featuredFallbackGameId == game.Id)
        {
            return;
        }

        featuredFallbackGameId = game.Id;
        string coverPath = ResolveExistingCoverPath(game.Id);

        if (coverPath == null)
        {
            DetailsLayout.SetFeaturedImage(null, false);
            return;
        }

        RequestAssetTexture(coverPath, CoverMaximumWidth, coverTexture =>
        {
            if (game == GameVersions.DetailsOf(currentlySelectedGame) && featuredScreenshotPaths.Count == 0)
            {
                DetailsLayout.SetFeaturedImage(coverTexture, false);
            }
        });
    }

    public void ProcessPendingScreenshotLoads()
    {
        if (pendingScreenshotPaths.Count == 0)
        {
            ResolveFeaturedFallback();
            return;
        }

        if (GameVersions.DetailsOf(currentlySelectedGame)?.Id != pendingScreenshotsGameId)
        {
            pendingScreenshotPaths.Clear();
            return;
        }

        foreach (string path in pendingScreenshotPaths)
        {
            RequestScreenshotThumbnail(path);
        }

        while (pendingScreenshotPaths.Count > 0)
        {
            string path = pendingScreenshotPaths[0];
            ImageTexture thumbnail = GetOrBuildScreenshotThumbnail(path);

            if (thumbnail == null && !failedScreenshotPaths.Contains(path))
            {
                break;
            }

            pendingScreenshotPaths.RemoveAt(0);

            if (thumbnail != null)
            {
                AppendScreenshotToFlow(path, thumbnail);
            }
        }
    }

    private void AppendScreenshotToFlow(string path, ImageTexture texture)
    {
        if (mainScene.gameScreenshotsFlow == null)
        {
            return;
        }

        displayedScreenshotPaths.Add(path);

        if (featuredScreenshotPaths.Count >= GameDetailsLayout.MaximumScreenshots)
        {
            return;
        }

        DetailsLayout.AddThumbnail(texture);
        featuredScreenshotPaths.Add(path);

        if (featuredScreenshotPaths.Count == 1)
        {
            ShowFeaturedScreenshot(0);
        }
        else
        {
            DetailsLayout.SelectThumbnail(featuredScreenshotIndex);
            StartScreenshotRotation();
        }
    }

    private void OnDownloadProgressUpdated(string fileName, long currentBytes, long totalBytes, string gameId)
    {
        // The first word of a game's download turns its card's tag.
        if (!string.IsNullOrEmpty(gameId) && gamesSeenDownloading.Add(gameId))
        {
            RefreshRecompBadges();
        }

        if (currentlySelectedGame != null && currentlySelectedGame.Id.ToString() == gameId)
        {
            if (mainScene.gameDownloadProgressBar != null)
            {
                ShowDetailsProgressBar(true);
                DownloadProgressDisplay.ApplyTo(mainScene.gameDownloadProgressBar, currentBytes, totalBytes);
            }
        }
    }

    private partial class AutoScrollHelper : Node
    {
        public ScrollContainer ScrollContainer;
        public RichTextLabel RichText;
        public bool IsVertical = false;
        public float ScrollSpeed = 50f;
        public float StartDelay = 0f;
        private float scrollAccumulator;
        private float delayTimer;

        public void Restart()
        {
            delayTimer = StartDelay;
            scrollAccumulator = 0f;
            if (RichText != null && RichText.GetVScrollBar() != null)
            {
                RichText.GetVScrollBar().Value = 0;
            }
            else if (ScrollContainer != null)
            {
                ScrollContainer.ScrollVertical = 0;
                ScrollContainer.ScrollHorizontal = 0;
            }
        }

        public override void _Process(double delta)
        {
            if (delayTimer > 0f)
            {
                delayTimer -= (float)delta;
                return;
            }

            if (RichText != null)
            {
                var vbar = RichText.GetVScrollBar();
                if (vbar != null)
                {
                    var maxScroll = vbar.MaxValue - vbar.Page;
                    if (maxScroll > 0)
                    {
                        scrollAccumulator += ScrollSpeed * (float)delta;
                        if (scrollAccumulator >= 1.0f)
                        {
                            vbar.Value += (int)scrollAccumulator;
                            scrollAccumulator -= (int)scrollAccumulator;
                        }
                        if (vbar.Value >= maxScroll)
                        {
                            vbar.Value = 0;
                        }
                    }
                }
                return;
            }

            if (ScrollContainer != null)
            {
                if (IsVertical && ScrollContainer.GetVScrollBar() != null)
                {
                    var maxScroll = ScrollContainer.GetVScrollBar().MaxValue - ScrollContainer.GetVScrollBar().Page;
                    if (maxScroll > 0)
                    {
                        scrollAccumulator += ScrollSpeed * (float)delta;
                        if (scrollAccumulator >= 1.0f)
                        {
                            ScrollContainer.ScrollVertical += (int)scrollAccumulator;
                            scrollAccumulator -= (int)scrollAccumulator;
                        }
                        if (ScrollContainer.ScrollVertical >= maxScroll)
                        {
                            ScrollContainer.ScrollVertical = 0;
                        }
                    }
                }
                else if (!IsVertical && ScrollContainer.GetHScrollBar() != null)
                {
                    var maxScroll = ScrollContainer.GetHScrollBar().MaxValue - ScrollContainer.GetHScrollBar().Page;
                    if (maxScroll > 0)
                    {
                        scrollAccumulator += ScrollSpeed * (float)delta;
                        if (scrollAccumulator >= 1.0f)
                        {
                            ScrollContainer.ScrollHorizontal += (int)scrollAccumulator;
                            scrollAccumulator -= (int)scrollAccumulator;
                        }
                        if (ScrollContainer.ScrollHorizontal >= maxScroll)
                        {
                            ScrollContainer.ScrollHorizontal = 0;
                        }
                    }
                }
            }
        }
    }

    private GameActionState ResolveRecompAction(InstalledRecomp recomp)
    {
        if (appInstance.emulatorManager.IsEmulatorLaunching)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Starting...", Disabled = true };
        }

        if (appInstance.emulatorManager.IsEmulatorRunning)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Running", Disabled = true };
        }

        return new GameActionState { Kind = GameActionKind.LaunchGame, Label = "Play", Disabled = false, RecompId = recomp.Id };
    }

    // A pick made in the Play With list for one start, when it is not kept as the default.
    public (int GameId, string Choice)? PlayWithOnce;

    // What the main button uses for this game: the emulator or one of its recomps, installed or not.
    // Null when nothing was picked, or when the pick is no longer on offer. Then the button asks.
    public string PlayPick(Game game)
    {
        string pick = PlayWithOnce?.GameId == game.Id ? PlayWithOnce.Value.Choice : appInstance.configManager.GetPlayWithChoice(game.Id);

        if (pick == ConfigManager.PlayWithEmulator)
        {
            return appInstance.emulatorManager.HasEmulatorFor(game) ? pick : null;
        }

        return PickedInstalledRecomp(game, pick) != null || PickedAvailableRecomp(game, pick) != null ? pick : null;
    }

    private string DownloadingLabel(Game game) => appInstance.downloadManager.IsGameWaiting(game.Id.ToString()) ? "Waiting to Download" : "Downloading...";

    private static string RecompIdOf(string pick)
    {
        return pick != null && pick.StartsWith(ConfigManager.PlayWithRecompPrefix) ? pick.Substring(ConfigManager.PlayWithRecompPrefix.Length) : null;
    }

    private static InstalledRecomp PickedInstalledRecomp(Game game, string pick)
    {
        string recompId = RecompIdOf(pick);
        return recompId == null ? null : game.InstalledRecomps?.FirstOrDefault(recomp => recomp.Id == recompId);
    }

    private static CatalogRecomp PickedAvailableRecomp(Game game, string pick)
    {
        string recompId = RecompIdOf(pick);
        return recompId == null ? null : game.AvailableRecomps?.FirstOrDefault(recomp => recomp.Id == recompId);
    }

    // The main button of a game that has recomps. Null when the emulator was picked, and when the
    // game has no recomp to start or choose here.
    private GameActionState ResolveRecompGameAction(Game game, bool hasEmulator)
    {
        // A recomp that reads the game's file waits for the file to arrive.
        if (appInstance.downloadManager.IsDownloadingGame(game.Id.ToString()))
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = DownloadingLabel(game), Disabled = true };
        }

        if (mainScene.RecompBeingInstalledFor(game) is string recompName)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = $"Installing {recompName}...", Disabled = true };
        }

        string pick = PlayPick(game);

        if (pick == ConfigManager.PlayWithEmulator)
        {
            return null;
        }

        InstalledRecomp installed = PickedInstalledRecomp(game, pick);

        // With no emulator to pick, a game's only installed recomp starts without a question.
        if (installed == null && pick == null && !hasEmulator && game.InstalledRecomps?.Count == 1)
        {
            installed = game.InstalledRecomps[0];
        }

        if (installed != null)
        {
            return ResolveRecompAction(installed);
        }

        if (appInstance.emulatorManager.IsEmulatorLaunching || appInstance.emulatorManager.IsEmulatorRunning)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = appInstance.emulatorManager.IsEmulatorLaunching ? "Starting..." : "Running", Disabled = true };
        }

        if (PickedAvailableRecomp(game, pick) is CatalogRecomp available)
        {
            return new GameActionState { Kind = GameActionKind.InstallRecomp, Label = "Install", Disabled = false, RecompId = available.Id };
        }

        if (!hasEmulator && !game.HasInstalledRecomp)
        {
            return null;
        }

        return new GameActionState { Kind = GameActionKind.ChoosePlayWith, Label = game.HasInstalledRecomp || CanPlayWithoutRecomp(game) ? "Play" : "Install", Disabled = false };
    }

    // Whether the game's emulator, or the PC game itself, is installed together with its files.
    public bool CanPlayWithoutRecomp(Game game)
    {
        return PcGames.IsPcGame(game)
            ? PcGames.IsInstalled(appInstance.configManager, game)
            : appInstance.emulatorManager.IsEmulatorInstalled(appInstance.emulatorManager.GetMappedEmulator(game.PlatformSlug)) && CheckIfGameIsDownloaded(game);
    }

    // A PC game needs no emulator: it is installed from its archive, then started directly.
    private GameActionState ResolvePcGameAction(Game game)
    {
        if (!PcGames.IsSupportedHere)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = PcGames.WhyUnsupportedHere(), Disabled = true };
        }

        if (appInstance.emulatorManager.IsEmulatorLaunching)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Starting...", Disabled = true };
        }

        if (appInstance.emulatorManager.IsEmulatorRunning)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Running", Disabled = true };
        }

        if (mainScene.DownloadHandler.IsInstallingPcGame(game))
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Installing...", Disabled = true };
        }

        if (appInstance.downloadManager.IsDownloadingGame(game.Id.ToString()))
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = DownloadingLabel(game), Disabled = true };
        }

        if (!PcGames.IsInstalled(appInstance.configManager, game))
        {
            return new GameActionState { Kind = GameActionKind.InstallPcGame, Label = "Install", Disabled = false };
        }

        return new GameActionState { Kind = GameActionKind.LaunchGame, Label = "Play", Disabled = false };
    }

    // Playing together runs the game in its emulator, so the lobby asks with ignoreRecomps.
    public GameActionState ResolveGameAction(Game game, bool ignoreRecomps = false)
    {
        if (game == null)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Play", Disabled = true };
        }

        bool hasEmulator = appInstance.emulatorManager.HasEmulatorFor(game);

        if (!ignoreRecomps && mainScene.InstallHandler != null && mainScene.InstallHandler.IsInstalling(game))
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = mainScene.InstallHandler.InstallingLabel(game), Disabled = true };
        }

        if (game.HasRecomp && !ignoreRecomps && ResolveRecompGameAction(game, hasEmulator) is GameActionState recompAction)
        {
            return recompAction;
        }

        // The game's own file has nothing to run it, so the main button offers a recomp of the
        // game. The file is downloaded when an installed recomp asks for it.
        if (!hasEmulator && game.HasAvailableRecomp && !ignoreRecomps)
        {
            return new GameActionState { Kind = GameActionKind.GetRecomp, Label = "Get a Port", Disabled = false };
        }

        if (PcGames.IsPcGame(game))
        {
            return ResolvePcGameAction(game);
        }

        if (!hasEmulator)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "No Emulator For This System", Disabled = true };
        }

        string mappedEmulator = appInstance.emulatorManager.GetMappedEmulator(game.PlatformSlug);
        string emulatorDisplayName = appInstance.emulatorManager.GetEmulatorDisplayName(mappedEmulator);

        bool needsDownload = appInstance.Library.Has(LibraryFeatures.Downloads) && !CheckIfGameIsDownloaded(game);

        // Another game of this console is already installing the emulator. This game can join in: its
        // download starts once the emulator is there. The lobby waits for the emulator by itself.
        if (appInstance.emulatorManager.IsEmulatorInstalling(mappedEmulator) && (ignoreRecomps || !needsDownload))
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = $"Installing {emulatorDisplayName}...", Disabled = true };
        }

        if (appInstance.emulatorManager.IsEmulatorLaunching)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Starting...", Disabled = true };
        }

        if (appInstance.emulatorManager.IsEmulatorRunning)
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Running", Disabled = true };
        }

        if (appInstance.downloadManager.IsDownloadingGame(game.Id.ToString()))
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = DownloadingLabel(game), Disabled = true };
        }

        if (!appInstance.emulatorManager.CanLaunchGamesOnThisPlatform(mappedEmulator))
        {
            return new GameActionState { Kind = GameActionKind.Unavailable, Label = "Not on Android Yet", Disabled = true, EmulatorName = mappedEmulator };
        }

        if (appInstance.emulatorManager.IsUnusableAndroidBuildInstalled(mappedEmulator))
        {
            return new GameActionState { Kind = GameActionKind.InstallEmulator, Label = $"Replace {emulatorDisplayName}", Disabled = false, EmulatorName = mappedEmulator };
        }

        if (!appInstance.emulatorManager.IsEmulatorInstalled(mappedEmulator))
        {
            return new GameActionState { Kind = GameActionKind.InstallEmulator, Label = needsDownload && !ignoreRecomps ? "Install" : $"Install {emulatorDisplayName}", Disabled = false, EmulatorName = mappedEmulator };
        }

        if (!CheckIfGameIsDownloaded(game))
        {
            return appInstance.Library.Has(LibraryFeatures.Downloads)
                ? new GameActionState { Kind = GameActionKind.DownloadGame, Label = "Install", Disabled = false, EmulatorName = mappedEmulator }
                : new GameActionState { Kind = GameActionKind.Unavailable, Label = "File Missing", Disabled = true, EmulatorName = mappedEmulator };
        }


        if (!appInstance.emulatorManager.IsSelectedCoreInstalled(mappedEmulator, game.PlatformSlug))
        {
            return new GameActionState { Kind = GameActionKind.InstallEmulator, Label = $"Repair {emulatorDisplayName}", Disabled = false, EmulatorName = mappedEmulator };
        }

        return new GameActionState { Kind = GameActionKind.LaunchGame, Label = "Play", Disabled = false, EmulatorName = mappedEmulator };
    }

    public void UpdateDetailsPanelButtons(Game game)
    {
        if (game != null && !PcGames.IsPcGame(game))
        {
            mainScene.EmulatorUpdates?.CheckInBackground(appInstance.emulatorManager.GetMappedEmulator(game.PlatformSlug));
        }

        UpdateDetailsFacts(game);
        bool isGameDownloadedLocally = CheckIfGameIsDownloaded(game);

        if (mainScene.installedIcon != null)
        {
            mainScene.installedIcon.Visible = isGameDownloadedLocally;
        }

        bool isInLobby = mainScene.NetplayHandler != null && mainScene.NetplayHandler.IsLobbyVisible;
        bool isChoosingLobbyGame = isInLobby && mainScene.NetplayHandler.IsBrowsingForLobbyGame;

        if (mainScene.actionBtn != null)
        {
            if (isInLobby)
            {
                mainScene.actionBtn.Text = mainScene.NetplayHandler.DescribeSelect();
                mainScene.actionBtn.Disabled = !mainScene.NetplayHandler.CanSelect;
            }

            else
            {
                var gameAction = ResolveGameAction(game);
                mainScene.actionBtn.Text = gameAction.Label;
                mainScene.actionBtn.Disabled = gameAction.Disabled;
            }
        }

        if (mainScene.filterInstalledGamesBtn != null)
        {
            mainScene.filterInstalledGamesBtn.Text = showOnlyInstalledGames ? "Installed" : "All Games";

            mainScene.filterInstalledGamesBtn.Disabled = false;

            // Every game in a local library is already on disk, so the filter and Delete have nothing to do.
            SetFooterButtonVisible(mainScene.filterInstalledGamesBtn, (!isInLobby || isChoosingLobbyGame) && appInstance.Library.Has(LibraryFeatures.Downloads));
        }

        SetFooterButtonVisible(mainScene.lobbyChangeGameBtn, isChoosingLobbyGame || mainScene.NetplayHandler?.HasChosenLobbyGame == true);

        if (mainScene.lobbyChangeGameBtn != null)
        {
            mainScene.lobbyChangeGameBtn.Text = isChoosingLobbyGame ? "Back" : "Change Game";
        }

        if (mainScene.deleteBtn != null)
        {
            SetFooterButtonVisible(mainScene.deleteBtn, !isInLobby && (appInstance.Library.Has(LibraryFeatures.Downloads) || PcGames.IsPcGame(game)));
            mainScene.deleteBtn.Disabled = isInLobby
                || !isGameDownloadedLocally
                || appInstance.emulatorManager.IsEmulatorLaunching
                || appInstance.emulatorManager.IsEmulatorRunning;
        }
    }

    // Footer buttons sit in margin containers, which would leave a gap behind a hidden button.
    public static void SetFooterButtonVisible(Button button, bool visible)
    {
        // The first game is shown before the footer's own buttons are made.
        if (button == null)
        {
            return;
        }

        button.Visible = visible;

        if (button.GetParent() is MarginContainer container)
        {
            container.Visible = visible;
        }
    }

    public void OnJumpSectionRequested(int direction)
    {
        if (currentlyShownGames == null || currentlyShownGames.Count == 0 || mainScene.ActiveGameList == null)
        {
            return;
        }

        int currentIndex = mainScene.ActiveGameList.SelectedIndex;

        if (currentIndex < 0 || currentIndex >= currentlyShownGames.Count)
        {
            return;
        }

        char GetSectionChar(string name)
        {
            if (string.IsNullOrEmpty(name)) return '#';

            string sortName = name.TrimStart();
            string[] articles = { "The ", "A ", "An " };

            foreach (string article in articles)
            {
                if (sortName.StartsWith(article, System.StringComparison.OrdinalIgnoreCase))
                {
                    sortName = sortName.Substring(article.Length).TrimStart();
                    break;
                }
            }

            if (string.IsNullOrEmpty(sortName)) return '#';

            char first = char.ToUpper(sortName[0]);
            return char.IsLetter(first) ? first : '#';
        }

        char currentLetter = GetSectionChar(currentlyShownGames[currentIndex].Name);
        int targetIndex = currentIndex;

        if (direction > 0)
        {
            for (int i = currentIndex + 1; i < currentlyShownGames.Count; i++)
            {
                char letter = GetSectionChar(currentlyShownGames[i].Name);
                if (letter != currentLetter)
                {
                    targetIndex = i;
                    break;
                }
            }
        }
        else
        {
            char targetLetter = '\0';
            for (int i = currentIndex - 1; i >= 0; i--)
            {
                char letter = GetSectionChar(currentlyShownGames[i].Name);
                if (letter != currentLetter)
                {
                    targetLetter = letter;
                    break;
                }
            }

            if (targetLetter != '\0')
            {
                for (int i = 0; i <= currentIndex; i++)
                {
                    if (GetSectionChar(currentlyShownGames[i].Name) == targetLetter)
                    {
                        targetIndex = i;
                        break;
                    }
                }
            }
            else
            {
                targetIndex = 0;
            }
        }

        if (targetIndex != currentIndex)
        {
            mainScene.ActiveGameList.SelectIndex(targetIndex, true);
            OnGameSelected(targetIndex);
        }
    }

    public void DeleteLocalGame(Game game)
    {
        // A local library's files are the user's own collection. Setup promises they stay untouched.
        if (!appInstance.Library.Has(LibraryFeatures.Downloads))
        {
            return;
        }

        if (RomLocation.IsFolderGame(game))
        {
            string folder = RomLocation.FolderFor(appInstance.configManager, game);

            if (System.IO.Directory.Exists(folder))
            {
                System.IO.Directory.Delete(folder, true);
            }

            else if (RomLocation.FileFromBeforeTheFolder(appInstance.configManager, game) is string earlierFile)
            {
                System.IO.File.Delete(earlierFile);
            }

            return;
        }

        // The downloaded files, where the download put them. RomM's own paths describe its server.
        string systemFolder = System.IO.Path.Combine(appInstance.configManager.RomsPath, game.System?.Slug ?? game.PlatformSlug ?? "");

        foreach (RomFile file in game.Files ?? new List<RomFile>())
        {
            string downloaded = System.IO.Path.Combine(systemFolder, file.FileName ?? "");

            if (!string.IsNullOrEmpty(file.FileName) && System.IO.File.Exists(downloaded))
            {
                System.IO.File.Delete(downloaded);
            }
        }
    }

    public Image SafeLoadImage(string path)
    {
        try
        {
            return AsyncImageLoader.Decode(path);
        }

        catch (Exception)
        {
            return null;
        }
    }

    public ImageTexture SafeLoadTexture(string path)
    {
        Image img = SafeLoadImage(path);
        return img != null ? ImageTexture.CreateFromImage(img) : null;
    }
}

public enum GameActionKind
{
    Unavailable,
    InstallEmulator,
    DownloadGame,
    InstallPcGame,
    LaunchGame,

    // The game has recomps, and the button has not been told yet whether to use one of them or the
    // emulator.
    ChoosePlayWith,

    // The recomp picked for this game is not installed yet.
    InstallRecomp,

    // The game's console has no emulator, and a recomp of the game can be installed.
    GetRecomp
}

public class GameActionState
{
    public GameActionKind Kind { get; set; }

    public string Label { get; set; }

    public bool Disabled { get; set; }

    public string EmulatorName { get; set; }

    // Set when the button starts or installs a recomp of the game.
    public string RecompId { get; set; }
}
