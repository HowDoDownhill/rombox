using Godot;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;

public partial class MainSceneNetplayHandler
{
    private readonly MainScene mainScene;
    private readonly AppInstance appInstance;

    private string activeJoinCode;
    private bool isLocallyReady;
    private int lastPushedRomId;

    // The host's stream while its game runs, and the guest's view of it.
    private StreamHostNode streamHost;
    private StreamGuestView streamView;

    // The guests who joined the lobby from a web page, while this player hosts.
    private StreamBrowserGuests browserGuests;
    private LobbyView lobbyView;

    // Where the join page lives. A link to it ends in the host's address and the code that lets
    // the page trust this lobby's connection.
    private const string BrowserJoinPage = "https://howdodownhill.github.io/rombox/join/";

    public MainSceneNetplayHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
    }

    public bool IsLobbyVisible => appInstance.netplayLobby != null && appInstance.netplayLobby.IsInLobby;

    public void Initialise()
    {
        if (appInstance.netplayLobby != null)
        {
            appInstance.netplayLobby.MembersChanged += RefreshLobbyPanel;
            appInstance.netplayLobby.MembersChanged += ReportPreparednessIfInLobby;
            appInstance.netplayLobby.MembersChanged += AutoStartHostedGameIfRequested;
            appInstance.netplayLobby.MembersChanged += TellNewPlayersAboutBrowsing;
            appInstance.netplayLobby.GameSelectionChanged += OnGameSelectionChanged;
            appInstance.netplayLobby.HostBrowsingGameChanged += OnHostBrowsingGameChanged;
            appInstance.netplayLobby.StartRequested += OnStartRequested;
            appInstance.netplayLobby.StopRequested += CloseStreamView;
            appInstance.netplayLobby.LobbyClosed += OnLobbyClosed;
            appInstance.netplayLobby.RequiredRomHashChanged += OnRequiredRomHashChanged;
        }

        Input.JoyConnectionChanged += OnControllersChanged;

        lobbyView = new LobbyView(mainScene.lobbyPanel);
        lobbyView.Action.Pressed += OnLobbyActionPressed;
        lobbyView.Leave.Pressed += LeaveLobby;
        lobbyView.Code.Pressed += CopyJoinCodeToClipboard;
        lobbyView.BrowserLink.Pressed += CopyBrowserLinkToClipboard;
        lobbyView.Mode.Pressed += SwitchLobbyMode;
        lobbyView.Mode.Stepped += _ => SwitchLobbyMode();
        lobbyView.SelectionChanged += RefreshSelectPrompt;

        if (appInstance.downloadManager != null)
        {
            appInstance.downloadManager.DownloadCompleted += OnAnyDownloadCompleted;
            appInstance.downloadManager.DownloadProgressUpdated += OnLobbyDownloadProgress;
        }

        if (appInstance.emulatorManager != null)
        {
            appInstance.emulatorManager.EmulatorInstallationCompleted += OnEmulatorInstallationCompleted;
            appInstance.emulatorManager.EmulatorLaunchStateChanged += OnEmulatorLaunchStateChanged;
            appInstance.emulatorManager.BuildQueueChanged += ReportPreparednessIfInLobby;
        }

        appInstance.netplayDiscovery?.StartListening();

        ApplyLobbyVisibility();
    }

    public void Detach()
    {
        if (appInstance.netplayLobby != null)
        {
            appInstance.netplayLobby.MembersChanged -= RefreshLobbyPanel;
            appInstance.netplayLobby.MembersChanged -= ReportPreparednessIfInLobby;
            appInstance.netplayLobby.MembersChanged -= AutoStartHostedGameIfRequested;
            appInstance.netplayLobby.MembersChanged -= TellNewPlayersAboutBrowsing;
            appInstance.netplayLobby.GameSelectionChanged -= OnGameSelectionChanged;
            appInstance.netplayLobby.HostBrowsingGameChanged -= OnHostBrowsingGameChanged;
            appInstance.netplayLobby.StartRequested -= OnStartRequested;
            appInstance.netplayLobby.StopRequested -= CloseStreamView;
            appInstance.netplayLobby.LobbyClosed -= OnLobbyClosed;
            appInstance.netplayLobby.RequiredRomHashChanged -= OnRequiredRomHashChanged;
        }

        Input.JoyConnectionChanged -= OnControllersChanged;
        CloseLanTunnel();
        StopStreaming();
        CloseBrowserGuests();

        if (appInstance.downloadManager != null)
        {
            appInstance.downloadManager.DownloadCompleted -= OnAnyDownloadCompleted;
        }

        if (appInstance.emulatorManager != null)
        {
            appInstance.emulatorManager.EmulatorInstallationCompleted -= OnEmulatorInstallationCompleted;
            appInstance.emulatorManager.EmulatorLaunchStateChanged -= OnEmulatorLaunchStateChanged;
            appInstance.emulatorManager.BuildQueueChanged -= ReportPreparednessIfInLobby;
        }
    }

    private const string HostSessionArgument = "--netplay-host";
    private const string JoinSessionArgumentPrefix = "--netplay-join=";
    private const string AutoReadyArgument = "--netplay-auto-ready";
    private const string AutoStartArgument = "--netplay-auto-start";
    // --netplay-players=3 has the automatic start wait for that many players.
    private const string PlayersArgumentPrefix = "--netplay-players=";
    private const string AutoDownloadArgument = "--netplay-auto-download";
    private const string StartupGameArgumentPrefix = "--netplay-game=";

    private bool readiesAutomatically;
    private bool startsAutomatically;
    private bool downloadsAutomatically;
    private int startupRomId;

    public void ApplyStartupSessionArguments()
    {
        readiesAutomatically = OS.GetCmdlineUserArgs().Contains(AutoReadyArgument);
        startsAutomatically = OS.GetCmdlineUserArgs().Contains(AutoStartArgument);
        downloadsAutomatically = OS.GetCmdlineUserArgs().Contains(AutoDownloadArgument);
        startupRomId = ResolveStartupRomId();

        foreach (string startupArgument in OS.GetCmdlineUserArgs())
        {
            if (startupArgument == HostSessionArgument)
            {
                GD.Print("[Netplay] Hosting a session because of --netplay-host.");
                mainScene.PopupHandler.OnHostNetplayPressed();
                return;
            }

            if (startupArgument.StartsWith(JoinSessionArgumentPrefix))
            {
                string requestedHostAddress = startupArgument[JoinSessionArgumentPrefix.Length..];
                int lobbyPort = appInstance.netplayLobby?.ResolveLobbyPort() ?? 0;

                GD.Print($"[Netplay] Joining {requestedHostAddress}:{lobbyPort} because of --netplay-join.");

                if (!JoinLobby(requestedHostAddress, lobbyPort))
                {
                    GD.PrintErr($"[Netplay] Could not join {requestedHostAddress}:{lobbyPort}.");
                }

                return;
            }
        }
    }

    private static int ResolveStartupRomId()
    {
        string romArgument = OS.GetCmdlineUserArgs().FirstOrDefault(argument => argument.StartsWith(StartupGameArgumentPrefix));

        return romArgument != null && int.TryParse(romArgument[StartupGameArgumentPrefix.Length..], out int parsedRomId)
            ? parsedRomId
            : 0;
    }

    private void ApplyStartupGameSelection()
    {
        if (startupRomId <= 0)
        {
            return;
        }

        var startupGame = ResolveGameByRomId(startupRomId);

        if (startupGame == null)
        {
            GD.PrintErr($"[Netplay] --netplay-game={startupRomId} is not in this library's cache.");
            return;
        }

        GD.Print($"[Netplay] Setting {startupGame.Name} because of --netplay-game.");
        PushHostGameSelection(startupGame);
        ReturnFocusToLobby();
    }

    public bool HostLobby(string joinCode)
    {
        if (appInstance.netplayLobby == null || !appInstance.netplayLobby.HostLobby())
        {
            return false;
        }

        activeJoinCode = joinCode;
        isLocallyReady = false;
        lastPushedRomId = 0;
        lastReportedReadinessSignature = null;
        OpenBrowserGuests();

        appInstance.netplayDiscovery?.StartAdvertising(0, "", appInstance.netplayLobby.ResolveLobbyPort(), 1);

        CopyJoinCodeToClipboard();

        ApplyLobbyVisibility();
        mainScene.RefreshBrowseSourceForLobby();
        ReturnFocusToLobby();
        ApplyStartupGameSelection();

        return true;
    }

    public bool JoinLobby(string hostAddress, int lobbyPort)
    {
        if (appInstance.netplayLobby == null || !appInstance.netplayLobby.JoinLobby(hostAddress, lobbyPort))
        {
            return false;
        }

        activeJoinCode = null;
        isLocallyReady = false;
        lastReportedReadinessSignature = null;
        lobbyHostAddress = hostAddress;
        hostBrowsingRomId = 0;

        ApplyLobbyVisibility();
        mainScene.RefreshBrowseSourceForLobby();
        ReturnFocusToLobby();

        return true;
    }

    private string lobbyHostAddress;

    public void LeaveLobby()
    {
        StopStreaming();
        CloseBrowserGuests();
        appInstance.netplayLobby?.LeaveLobby();
        appInstance.netplayDiscovery?.StopAdvertising();
        appInstance.netplayManager?.EndSession();
        appInstance.netplayPortMapper?.ReleasePorts();

        activeJoinCode = null;
        isLocallyReady = false;
        lastReportedReadinessSignature = null;
        lobbyHostAddress = null;
        IsBrowsingForLobbyGame = false;

        ApplyLobbyVisibility();
        mainScene.RefreshBrowseSourceForLobby();
        mainScene.gameList?.GrabFocus();
    }

    public void PushHostGameSelection(Game selectedGame)
    {
        if (appInstance.netplayLobby == null || !appInstance.netplayLobby.IsHosting || selectedGame == null)
        {
            return;
        }

        if (selectedGame.Id == lastPushedRomId)
        {
            return;
        }

        lastPushedRomId = selectedGame.Id;
        isLocallyReady = false;

        (string lanSelection, string lanMatch) = ResolveLanSelection(selectedGame);
        string hostEmulatorName = lanSelection ?? appInstance.emulatorManager.GetMappedEmulator(selectedGame.System?.Slug ?? selectedGame.PlatformSlug);

        // Guests watch the stream, so no emulator version or game file has to match theirs. A game
        // that runs on every player's PC does ask for the same version.
        appInstance.netplayLobby.SelectGame(selectedGame.Id, GameVersions.DetailsOf(selectedGame).Name, hostEmulatorName, lanMatch ?? "", "", lanSelection == null ? null : PlayedVersion(selectedGame, lanSelection));
        appInstance.netplayDiscovery?.UpdateAdvertisement(selectedGame.Id, selectedGame.Name, appInstance.netplayLobby.Members.Count);

        RefreshLobbyPanel();
    }

    private int ResolveEmulatorNetplayPort(string emulatorName)
    {
        var emulatorMetadata = appInstance.emulatorManager.LoadEmulatorMetadataFromDisk(emulatorName);
        return appInstance.netplayManager.ResolveEmulatorNetplayPort(emulatorMetadata);
    }

    private async void MapEmulatorNetplayPort(string emulatorName)
    {
        var portMapper = appInstance.netplayPortMapper;

        if (portMapper == null || !portMapper.HasMappedPorts || string.IsNullOrEmpty(emulatorName))
        {
            return;
        }

        int emulatorPort = ResolveEmulatorNetplayPort(emulatorName);

        if (emulatorPort <= 0 || portMapper.IsPortMapped(emulatorPort))
        {
            return;
        }

        await portMapper.TryMapAdditionalPortAsync(emulatorPort);
    }

    private const double BrowsingBroadcastSettleSeconds = 0.2;

    private int pendingBrowsingRomId;
    private bool isBrowsingBroadcastScheduled;

    public void PushHostBrowsingGame(Game highlightedGame)
    {
        if (!IsLobbyVisible || !IsBrowsingForLobbyGame || highlightedGame == null)
        {
            return;
        }

        if (highlightedGame.Id == pendingBrowsingRomId)
        {
            return;
        }

        pendingBrowsingRomId = highlightedGame.Id;
        ScheduleBrowsingBroadcast();
    }

    private int playersToldAboutBrowsing;

    // Someone who joins while the host is in the list hears about it too, after the lobby's own state.
    private void TellNewPlayersAboutBrowsing()
    {
        int count = appInstance.netplayLobby.Members.Count;

        if (IsBrowsingForLobbyGame && count > playersToldAboutBrowsing)
        {
            ScheduleBrowsingBroadcast();
        }

        playersToldAboutBrowsing = count;
    }

    private void ScheduleBrowsingBroadcast()
    {
        if (isBrowsingBroadcastScheduled)
        {
            return;
        }

        isBrowsingBroadcastScheduled = true;
        BroadcastBrowsingGameOnceScrollingSettles();
    }

    private async void BroadcastBrowsingGameOnceScrollingSettles()
    {
        await mainScene.ToSignal(mainScene.GetTree().CreateTimer(BrowsingBroadcastSettleSeconds), SceneTreeTimer.SignalName.Timeout);

        isBrowsingBroadcastScheduled = false;

        if (IsLobbyVisible && IsBrowsingForLobbyGame)
        {
            appInstance.netplayLobby.BroadcastBrowsingGame(pendingBrowsingRomId);
        }
    }

    private bool isLobbyFooterShown;

    private void ApplyLobbyVisibility()
    {
        bool showLobby = IsLobbyVisible;

        if (showLobby != isLobbyFooterShown)
        {
            isLobbyFooterShown = showLobby;
            mainScene.ShowLobbyFooter(showLobby);
        }

        if (mainScene.lobbyPanel != null)
        {
            mainScene.lobbyPanel.Visible = showLobby;
        }

        if (mainScene.detailsPanelContainer != null)
        {
            mainScene.detailsPanelContainer.Visible = !showLobby;
        }
    }

    private Game ResolveSelectedLobbyGame()
    {
        return ResolveGameByRomId(appInstance.netplayLobby?.SelectedRomId ?? 0);
    }

    private Game ResolveGameByRomId(int selectedRomId)
    {
        if (selectedRomId <= 0)
        {
            return null;
        }

        foreach (var cachedGames in appInstance.dataBus.gameCache)
        {
            if (cachedGames.Key < 0 || cachedGames.Value == null)
            {
                continue;
            }

            var matchingGame = cachedGames.Value.FirstOrDefault(game => game.Id == selectedRomId);

            if (matchingGame != null)
            {
                return matchingGame;
            }
        }

        return null;
    }

    public bool IsBrowsingForLobbyGame { get; private set; }

    public void BeginBrowsingForLobbyGame()
    {
        if (!IsLobbyVisible || !appInstance.netplayLobby.IsHosting)
        {
            return;
        }

        IsBrowsingForLobbyGame = true;

        // The lobby can open while a menu is up. The list takes the selection when that closes.
        if (!mainScene.IsAnyMenuOpen())
        {
            mainScene.gameList?.GrabFocus();
        }

        pendingBrowsingRomId = 0;
        PushHostBrowsingGame(mainScene.GameListHandler.currentlySelectedGame);
        RefreshLobbyPanel();
        mainScene.GameListHandler.UpdateDetailsPanelButtons(mainScene.GameListHandler.currentlySelectedGame);
    }

    public bool HandleGameConfirmedInLobby()
    {
        if (!IsLobbyVisible)
        {
            return false;
        }

        // A game clicked in the list counts as chosen too, without Choose a Game first.
        if (!appInstance.netplayLobby.IsHosting || (!IsBrowsingForLobbyGame && mainScene.gameList?.HasFocus() != true))
        {
            PressFocusedLobbyButton();
            return true;
        }

        var selectedGame = mainScene.GameListHandler.currentlySelectedGame;

        if (selectedGame != null)
        {
            PushHostGameSelection(selectedGame);
        }

        ReturnFocusToLobby();

        return true;
    }

    private void PressFocusedLobbyButton()
    {
        if (mainScene.GetViewport().GuiGetFocusOwner() is BaseButton focusedButton && !focusedButton.Disabled)
        {
            focusedButton.EmitSignal(BaseButton.SignalName.Pressed);
        }
    }

    // From the list back to the lobby with nothing changed, or from the lobby to the list for another game.
    public bool HandleLobbyBackPressed()
    {
        if (!IsLobbyVisible)
        {
            return false;
        }

        if (IsBrowsingForLobbyGame)
        {
            ReturnFocusToLobby();
        }
        else if (HasChosenLobbyGame)
        {
            BeginBrowsingForLobbyGame();
        }

        return true;
    }

    // True for a host whose lobby has a game, which can be changed.
    public bool HasChosenLobbyGame => IsLobbyVisible && appInstance.netplayLobby.IsHosting && appInstance.netplayLobby.SelectedRomId > 0;

    private void ReturnFocusToLobby()
    {
        if (IsBrowsingForLobbyGame)
        {
            IsBrowsingForLobbyGame = false;
            appInstance.netplayLobby.BroadcastBrowsingGame(0);
        }

        RefreshLobbyPanel();
        mainScene.GameListHandler.UpdateDetailsPanelButtons(mainScene.GameListHandler.currentlySelectedGame);

        if (!mainScene.HasOpenPanel && !mainScene.IsAnyMenuOpen())
        {
            FocusFirstAvailableLobbyControl();
        }
    }

    // The row that got the focus because the main button couldn't take it, until the player moves.
    private Button focusedInPlaceOfAction;

    // True when the lobby takes the selection, for a menu that closed over it.
    public bool TakeFocusInLobby()
    {
        if (!IsLobbyVisible || IsBrowsingForLobbyGame)
        {
            return false;
        }

        FocusFirstAvailableLobbyControl();
        return true;
    }

    private void FocusFirstAvailableLobbyControl()
    {
        if (IsLobbyButtonUsable(lobbyView.Action))
        {
            lobbyView.Action.GrabFocus();
            return;
        }

        foreach (var lobbyButton in lobbyView.Buttons)
        {
            if (IsLobbyButtonUsable(lobbyButton))
            {
                lobbyButton.GrabFocus();
                focusedInPlaceOfAction = lobbyButton;
                return;
            }
        }
    }

    private bool IsLobbyControlFocused()
    {
        var focusOwner = mainScene.GetViewport().GuiGetFocusOwner();

        return focusOwner != null
            && mainScene.lobbyPanel != null
            && (focusOwner == mainScene.lobbyPanel || mainScene.lobbyPanel.IsAncestorOf(focusOwner));
    }

    private void CopyJoinCodeToClipboard()
    {
        if (string.IsNullOrEmpty(activeJoinCode))
        {
            return;
        }

        DisplayServer.ClipboardSet(activeJoinCode);
        GD.Print($"[Netplay] Join code {activeJoinCode} copied to the clipboard.");
        lobbyView.Code.Show(CopiedText, usable: true);
        RefreshLobbyPanelAfterCopy();
    }

    private void OpenBrowserGuests()
    {
        CloseBrowserGuests();

        if (!StreamBrowserGuests.IsSupported)
        {
            GD.Print("[Stream] browsers cannot join a lobby hosted here. That needs Windows 11, or libmsquic on Linux.");
            return;
        }

        try
        {
            browserGuests = new StreamBrowserGuests(StreamProtocol.DefaultPort + StreamProtocol.BrowserPortOffset, line => GD.Print(line));
        }
        catch (System.Exception failure)
        {
            GD.Print($"[Stream] browsers cannot join a lobby hosted here: {failure.Message}");
            return;
        }

        GD.Print($"[Stream] browser join code: {browserGuests.JoinCode}");

        // Raised on a worker thread; the lobby is redrawn on the main one.
        browserGuests.GuestsChanged += () => Callable.From(RefreshLobbyPanel).CallDeferred();
    }

    private void CloseBrowserGuests()
    {
        browserGuests?.Dispose();
        browserGuests = null;
    }

    // The link a guest opens in a browser. It names the host's internet address when the router
    // opened the port, and always its address on the home network: a guest in the same home
    // usually cannot reach the internet address, because many routers do not pass such a
    // connection back inside. The page tries both.
    private string BuildBrowserLink()
    {
        if (browserGuests == null)
        {
            return null;
        }

        var portMapper = appInstance.netplayPortMapper;
        var addresses = new System.Collections.Generic.List<string>();

        if (portMapper != null && portMapper.IsPortMapped(browserGuests.Port) && !string.IsNullOrEmpty(portMapper.ExternalAddress))
        {
            addresses.Add(portMapper.ExternalAddress);
        }

        string localAddress = appInstance.netplayManager?.ResolveLocalHostAddress();

        if (!string.IsNullOrEmpty(localAddress) && !addresses.Contains(localAddress))
        {
            addresses.Add(localAddress);
        }

        if (addresses.Count == 0)
        {
            return null;
        }

        // An IPv6 address goes in brackets, as in any web address.
        string hosts = string.Join(",", addresses.Select(address => address.Contains(':') ? $"[{address}]" : address));
        return $"{BrowserJoinPage}#{hosts}:{browserGuests.JoinCode}";
    }

    private void CopyBrowserLinkToClipboard()
    {
        string link = BuildBrowserLink();

        if (link == null)
        {
            return;
        }

        DisplayServer.ClipboardSet(link);
        GD.Print("[Netplay] Browser link copied to the clipboard.");
        lobbyView.BrowserLink.Show(CopiedText, usable: true);
        RefreshLobbyPanelAfterCopy();
    }

    private const string CopiedText = "Copied";
    private const double CopiedSeconds = 2.0;

    private async void RefreshLobbyPanelAfterCopy()
    {
        await mainScene.ToSignal(mainScene.GetTree().CreateTimer(CopiedSeconds), SceneTreeTimer.SignalName.Timeout);
        RefreshLobbyPanel();
    }

    private static string DescribeControllers(int count)
    {
        return count switch
        {
            0 => "no controller",
            1 => "1 controller",
            _ => $"{count} controllers"
        };
    }

    private GameActionState ResolveLobbyGameAction()
    {
        var selectedGame = ResolveSelectedLobbyGame();
        return selectedGame == null ? null : mainScene.GameListHandler.ResolveGameAction(selectedGame, ignoreRecomps: true);
    }

    private bool IsLocallyReadyOrHosting => isLocallyReady || (appInstance.netplayLobby?.IsHosting ?? false);

    private bool IsGuest => IsLobbyVisible && !appInstance.netplayLobby.IsHosting;

    // How many controllers this player brings, which is how many the host plugs in for them.
    private static int LocalControllerCount => System.Math.Min(Input.GetConnectedJoypads().Count, StreamProtocol.MaxPadsPerGuest);

    private void OnControllersChanged(long deviceId, bool connected)
    {
        ReportPreparednessIfInLobby();
    }

    private bool LocalPlayerHasGame()
    {
        if (DescribeVersionProblem() != null)
        {
            return false;
        }

        if (IsLanSelection)
        {
            return DescribeLanProblem() == null;
        }

        // A guest needs nothing but the host's choice; the game runs on the host.
        if (IsGuest)
        {
            return appInstance.netplayLobby.SelectedRomId > 0;
        }

        var lobbyGameAction = ResolveLobbyGameAction();

        return lobbyGameAction != null
            && lobbyGameAction.Kind == GameActionKind.LaunchGame
            && !NeedsEmulatorVersionChange()
            && isLocalRomMatchingHost
            && !isVerifyingLocalRom;
    }

    private string ResolvePublishedRomHash(Game game)
    {
        string storedHash = appInstance.cacheManager?.GetStoredRomHash(ResolveLocalRomPath(game));

        if (!string.IsNullOrEmpty(storedHash))
        {
            return storedHash;
        }

        return game?.Files == null || game.Files.Count == 0 ? null : game.Files[0].Md5Hash;
    }

    // Rules from when a session ran each player's own emulator against the others': everyone
    // needed the same emulator version and the same game file. A streamed session runs one copy
    // of the game, on the host, so neither is checked. The code for them stays until the old
    // netplay is removed as a whole.
    private static readonly bool AppliesEmulatorNetplayRules = false;

    private async void PublishHostRomHashWhenComputed(Game game)
    {
        if (!AppliesEmulatorNetplayRules)
        {
            return;
        }

        string localRomPath = ResolveLocalRomPath(game);

        if (localRomPath == null || !System.IO.File.Exists(localRomPath))
        {
            return;
        }

        if (!string.IsNullOrEmpty(appInstance.cacheManager?.GetStoredRomHash(localRomPath)))
        {
            return;
        }

        isVerifyingLocalRom = true;
        ReportPreparednessIfInLobby();

        string computedRomHash = await ResolveRomHashAsync(localRomPath);

        isVerifyingLocalRom = false;

        GD.Print($"[Netplay] Hashed {System.IO.Path.GetFileName(localRomPath)} as {computedRomHash} for the lobby.");
        appInstance.netplayLobby?.PublishRomHash(game.Id, computedRomHash);

        ReportPreparednessIfInLobby();
    }

    private string ResolveLocalRomPath(Game game)
    {
        return RomLocation.For(appInstance.configManager, game);
    }

    private string verifiedRomFilePath;
    private bool isLocalRomMatchingHost = true;
    private bool isVerifyingLocalRom;

    private void ResetLocalRomVerification()
    {
        verifiedRomFilePath = null;
        isLocalRomMatchingHost = true;
        isVerifyingLocalRom = false;
    }

    private async void VerifyLocalRomAgainstHost()
    {
        if (!AppliesEmulatorNetplayRules)
        {
            return;
        }

        string expectedRomHash = appInstance.netplayLobby?.RequiredRomHash;
        string localRomPath = ResolveLocalRomPath(ResolveSelectedLobbyGame());

        if (string.IsNullOrEmpty(expectedRomHash) || string.IsNullOrEmpty(localRomPath) || !System.IO.File.Exists(localRomPath))
        {
            return;
        }

        if (isVerifyingLocalRom || verifiedRomFilePath == localRomPath)
        {
            return;
        }

        isVerifyingLocalRom = true;
        RefreshLobbyPanel();

        string computedRomHash = await ResolveRomHashAsync(localRomPath);

        isVerifyingLocalRom = false;
        verifiedRomFilePath = localRomPath;
        isLocalRomMatchingHost = computedRomHash == null || string.Equals(computedRomHash, expectedRomHash, System.StringComparison.OrdinalIgnoreCase);

        if (!isLocalRomMatchingHost)
        {
            GD.PrintErr($"[Netplay] {System.IO.Path.GetFileName(localRomPath)} does not match the host: expected {expectedRomHash}, computed {computedRomHash}.");
        }

        ReportPreparednessIfInLobby();
    }

    private readonly System.Collections.Generic.Dictionary<string, System.Threading.Tasks.Task<string>> romHashComputationsByPath = new();

    private System.Threading.Tasks.Task<string> ResolveRomHashAsync(string romFilePath)
    {
        string storedHash = appInstance.cacheManager?.GetStoredRomHash(romFilePath);

        if (!string.IsNullOrEmpty(storedHash))
        {
            return System.Threading.Tasks.Task.FromResult(storedHash);
        }

        if (romHashComputationsByPath.TryGetValue(romFilePath, out var runningComputation))
        {
            return runningComputation;
        }

        var startedComputation = ComputeAndStoreRomHashAsync(romFilePath);
        romHashComputationsByPath[romFilePath] = startedComputation;

        return startedComputation;
    }

    private async System.Threading.Tasks.Task<string> ComputeAndStoreRomHashAsync(string romFilePath)
    {
        string computedRomHash = await System.Threading.Tasks.Task.Run(() => ComputeFileMd5(romFilePath));

        appInstance.cacheManager?.StoreRomHash(romFilePath, computedRomHash);
        romHashComputationsByPath.Remove(romFilePath);

        return computedRomHash;
    }

    private static string ComputeFileMd5(string filePath)
    {
        try
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            using var romStream = System.IO.File.OpenRead(filePath);

            return System.Convert.ToHexString(md5.ComputeHash(romStream)).ToLowerInvariant();
        }

        catch (System.Exception hashFailure)
        {
            GD.PrintErr($"[Netplay] could not hash {filePath}: {hashFailure.Message}");
            return null;
        }
    }

    private string ResolveRequiredEmulatorName()
    {
        string requiredEmulatorName = appInstance.netplayLobby?.RequiredEmulatorName;

        if (!string.IsNullOrEmpty(requiredEmulatorName))
        {
            return requiredEmulatorName;
        }

        var selectedGame = ResolveSelectedLobbyGame();
        return selectedGame == null ? null : appInstance.emulatorManager.GetMappedEmulator(selectedGame.System?.Slug ?? selectedGame.PlatformSlug);
    }

    private string ResolveLocalEmulatorVersion()
    {
        string requiredEmulatorName = ResolveRequiredEmulatorName();

        return string.IsNullOrEmpty(requiredEmulatorName) || !appInstance.emulatorManager.IsEmulatorInstalled(requiredEmulatorName)
            ? ""
            : appInstance.emulatorManager.GetInstalledVersion(requiredEmulatorName) ?? "";
    }

    private string ResolveTargetEmulatorVersion()
    {
        string targetVersion = appInstance.netplayLobby?.RequiredEmulatorVersion;
        string localVersion = ResolveLocalEmulatorVersion();

        if (!string.IsNullOrEmpty(localVersion) && (string.IsNullOrEmpty(targetVersion) || EmulatorVersions.Compare(localVersion, targetVersion) > 0))
        {
            targetVersion = localVersion;
        }

        foreach (var member in appInstance.netplayLobby?.Members ?? new System.Collections.Generic.List<NetplayLobby.LobbyMember>())
        {
            if (string.IsNullOrEmpty(member.EmulatorVersion))
            {
                continue;
            }

            if (string.IsNullOrEmpty(targetVersion) || EmulatorVersions.Compare(member.EmulatorVersion, targetVersion) > 0)
            {
                targetVersion = member.EmulatorVersion;
            }
        }

        return targetVersion;
    }

    private string DescribeVersionChange()
    {
        return EmulatorVersions.IsDowngrade(ResolveTargetEmulatorVersion(), ResolveLocalEmulatorVersion())
            ? "Downgrade"
            : "Update";
    }

    private bool NeedsEmulatorVersionChange()
    {
        if (!AppliesEmulatorNetplayRules)
        {
            return false;
        }

        string targetVersion = ResolveTargetEmulatorVersion();
        string requiredEmulatorName = ResolveRequiredEmulatorName();

        if (string.IsNullOrEmpty(targetVersion) || string.IsNullOrEmpty(requiredEmulatorName))
        {
            return false;
        }

        if (!appInstance.emulatorManager.IsEmulatorInstalled(requiredEmulatorName))
        {
            return false;
        }

        string installedVersion = ResolveLocalEmulatorVersion();

        if (string.IsNullOrEmpty(installedVersion))
        {
            return true;
        }

        return !string.Equals(installedVersion, targetVersion, System.StringComparison.OrdinalIgnoreCase);
    }

    private async void InstallRequiredEmulatorVersion()
    {
        string requiredEmulatorName = ResolveRequiredEmulatorName();
        string requiredVersion = ResolveTargetEmulatorVersion();

        if (string.IsNullOrEmpty(requiredEmulatorName) || string.IsNullOrEmpty(requiredVersion))
        {
            return;
        }

        var availableReleases = await appInstance.emulatorManager.GetAvailableReleases(requiredEmulatorName);
        var matchingRelease = availableReleases?.FirstOrDefault(release => string.Equals(release.VersionLabel, requiredVersion, System.StringComparison.OrdinalIgnoreCase));

        if (matchingRelease == null)
        {
            GD.PrintErr($"[Netplay] {requiredEmulatorName} {requiredVersion} is not available to install; the host may be on a build this client cannot reach.");
            return;
        }

        await appInstance.emulatorManager.InstallEmulator(requiredEmulatorName, matchingRelease);
    }

    private void OnAnyDownloadCompleted(string fileName, bool wasSuccessful)
    {
        lobbyDownloads.Remove(fileName);
        OnLocalRomLibraryChanged();
    }

    public void OnLocalRomLibraryChanged()
    {
        ResetLocalRomVerification();
        VerifyLocalRomAgainstHost();
        PublishHostRomHashIfHosting();
        ReportPreparednessIfInLobby();
    }

    public async void WarmRomHashForNetplay(Game downloadedGame)
    {
        if (!AppliesEmulatorNetplayRules)
        {
            return;
        }

        if (appInstance.netplayManager == null || !appInstance.netplayManager.SupportsNetplayForGame(downloadedGame))
        {
            return;
        }

        string localRomPath = ResolveLocalRomPath(downloadedGame);

        if (localRomPath == null || !System.IO.File.Exists(localRomPath))
        {
            return;
        }

        string computedRomHash = await ResolveRomHashAsync(localRomPath);

        GD.Print($"[Netplay] Cached hash {computedRomHash} for {System.IO.Path.GetFileName(localRomPath)}.");
    }

    private void OnRequiredRomHashChanged()
    {
        ResetLocalRomVerification();
        VerifyLocalRomAgainstHost();
        ReportPreparednessIfInLobby();
    }

    private void PublishHostRomHashIfHosting()
    {
        if (IsLobbyVisible && appInstance.netplayLobby.IsHosting)
        {
            PublishHostRomHashWhenComputed(ResolveSelectedLobbyGame());
        }
    }

    private void OnEmulatorInstallationCompleted(string emulatorName, bool wasSuccessful)
    {
        ReportPreparednessIfInLobby();
    }

    private void ReportPreparednessIfInLobby()
    {
        if (!IsLobbyVisible)
        {
            return;
        }

        if (RenewLanSelection())
        {
            return;
        }

        bool isPrepared = LocalPlayerHasGame();

        if (isPrepared && readiesAutomatically && !isLocallyReady)
        {
            isLocallyReady = true;
            GD.Print("[Netplay] Readying up because of --netplay-auto-ready.");
        }

        bool isReady = isPrepared && IsLocallyReadyOrHosting;
        string preparednessText = DescribeLocalPreparedness();
        string localVersion = IsGuest ? "" : ResolveLocalEmulatorVersion();
        int controllerCount = LocalControllerCount;
        string readinessSignature = $"{isPrepared}|{isReady}|{preparednessText}|{localVersion}|{controllerCount}";

        if (readinessSignature != lastReportedReadinessSignature)
        {
            lastReportedReadinessSignature = readinessSignature;
            GD.Print($"[Netplay] preparedness now \"{preparednessText}\" (prepared={isPrepared} ready={isReady}).");
            appInstance.netplayLobby.ReportLocalReadiness(isPrepared, isReady, preparednessText, localVersion, controllerCount);
        }

        RefreshLobbyPanel();
        AutoDownloadSelectedGameIfRequested();
        AutoStartHostedGameIfRequested();
    }

    private string lastReportedReadinessSignature;

    private void OnGameSelectionChanged(int romId)
    {
        isLocallyReady = false;
        lastReportedReadinessSignature = null;
        hasAutoStartedCurrentSelection = false;
        hasAutoDownloadedCurrentSelection = false;
        ResetLocalRomVerification();

        if (appInstance.netplayLobby != null && !appInstance.netplayLobby.IsHosting)
        {
            FollowHostGameSelection(romId);
        }

        ReportPreparednessIfInLobby();
    }

    private void FollowHostGameSelection(int romId)
    {
        lastPushedRomId = romId;
        hostBrowsingRomId = 0;
        MoveBrowsingToRom(romId);
    }

    // For a guest: the game the host has highlighted while they choose one. 0 when they aren't choosing.
    private int hostBrowsingRomId;

    private bool IsHostChoosing => IsGuest && hostBrowsingRomId > 0;

    // Game ids only mean the same on the same server.
    private Game ResolveHostBrowsingGame()
    {
        string hostServer = LobbyHost?.RommHost?.TrimEnd('/');
        string ownServer = appInstance.rommApi?.ApiHost?.TrimEnd('/');
        return !string.IsNullOrEmpty(hostServer) && string.Equals(hostServer, ownServer, System.StringComparison.OrdinalIgnoreCase) ? ResolveGameByRomId(hostBrowsingRomId) : null;
    }

    private NetplayLobby.LobbyMember LobbyHost => appInstance.netplayLobby.Members.FirstOrDefault(member => member.PeerId == NetplayLobby.HostPeerId);

    private void OnHostBrowsingGameChanged(int romId)
    {
        if (appInstance.netplayLobby == null || appInstance.netplayLobby.IsHosting)
        {
            return;
        }

        hostBrowsingRomId = romId;
        RefreshLobbyPanel();
    }

    private void MoveBrowsingToRom(int romId)
    {
        var browsedGame = ResolveGameByRomId(romId);

        if (browsedGame?.System == null)
        {
            return;
        }

        int systemIndex = mainScene.GameListHandler.gameSystems.FindIndex(system => system.Id == browsedGame.System.Id);

        if (systemIndex < 0)
        {
            return;
        }

        if (systemIndex != mainScene.GameListHandler.currentGameSystemIndex)
        {
            mainScene.GameListHandler.SelectGameOnceSystemSettles(romId);
            mainScene.SelectSystemFromCarousel(systemIndex);
            return;
        }

        mainScene.GameListHandler.SelectGameById(romId);
    }

    public void RefreshLobbyPanel()
    {
        ApplyLobbyVisibility();

        if (!IsLobbyVisible)
        {
            return;
        }

        var lobby = appInstance.netplayLobby;

        ShowLobbyGame();

        if (string.IsNullOrEmpty(activeJoinCode))
        {
            lobbyView.Code.Hide();
        }
        else
        {
            lobbyView.Code.Show(activeJoinCode, usable: true);
        }

        if (lobby.IsHosting && browserGuests != null && !IsLanMode)
        {
            lobbyView.BrowserLink.Show("Copy", usable: true);
        }
        else
        {
            lobbyView.BrowserLink.Hide();
        }

        var focusedBeforeRefresh = mainScene.GetViewport().GuiGetFocusOwner() as Button;

        bool wasActionUsable = IsLobbyButtonUsable(lobbyView.Action);
        ShowLobbyPlayers();
        RefreshLobbyActionButton();
        RefreshLobbyMode();
        RefreshSelectPrompt();

        // A menu over the lobby keeps the selection. TakeFocusInLobby runs when it closes.
        if (mainScene.HasOpenPanel || mainScene.IsAnyMenuOpen())
        {
            return;
        }

        // Another row only had the focus because the main button couldn't be pressed yet. A row the
        // player went to keeps it.
        if (!wasActionUsable && !IsBrowsingForLobbyGame && focusedBeforeRefresh != null && focusedBeforeRefresh == focusedInPlaceOfAction && IsLobbyButtonUsable(lobbyView.Action))
        {
            lobbyView.Action.GrabFocus();
            return;
        }

        if (IsBrowsingForLobbyGame || IsLobbyControlFocused())
        {
            return;
        }

        if (IsLobbyButtonUsable(focusedBeforeRefresh))
        {
            focusedBeforeRefresh.GrabFocus();
            return;
        }

        FocusFirstAvailableLobbyControl();
    }

    private bool hasAutoStartedCurrentSelection;

    private void AutoStartHostedGameIfRequested()
    {
        if (!startsAutomatically || hasAutoStartedCurrentSelection || hasHostedGameRunning || !IsLobbyVisible || !appInstance.netplayLobby.IsHosting)
        {
            return;
        }

        string wantedPlayers = OS.GetCmdlineUserArgs().FirstOrDefault(argument => argument.StartsWith(PlayersArgumentPrefix))?[PlayersArgumentPrefix.Length..];

        if (!appInstance.netplayLobby.AllMembersReady || (int.TryParse(wantedPlayers, out int players) && appInstance.netplayLobby.Members.Count < players))
        {
            return;
        }

        var selectedGame = ResolveSelectedLobbyGame();

        if (selectedGame == null || !LocalPlayerHasGame())
        {
            return;
        }

        GD.Print("[Netplay] Starting the game because of --netplay-auto-start.");
        hasAutoStartedCurrentSelection = true;

        if (IsLanSelection)
        {
            StartHostedLanGame();
            return;
        }

        StartHostedGame(selectedGame);
    }

    private bool hasAutoDownloadedCurrentSelection;

    private void AutoDownloadSelectedGameIfRequested()
    {
        if (!downloadsAutomatically || hasAutoDownloadedCurrentSelection || !IsLobbyVisible)
        {
            return;
        }

        var selectedGame = ResolveSelectedLobbyGame();

        if (selectedGame == null || appInstance.downloadManager.IsDownloadingGame(selectedGame.Id.ToString()))
        {
            return;
        }

        if (ResolveLobbyGameAction()?.Kind != GameActionKind.DownloadGame)
        {
            return;
        }

        GD.Print($"[Netplay] Downloading {selectedGame.Name} because of --netplay-auto-download.");
        hasAutoDownloadedCurrentSelection = true;
        mainScene.DownloadHandler.DownloadGame(selectedGame);
    }

    private bool IsLobbyButtonUsable(Button lobbyButton)
    {
        return lobbyButton != null
            && !lobbyButton.Disabled
            && lobbyButton.Visible
            && mainScene.lobbyPanel != null
            && mainScene.lobbyPanel.IsAncestorOf(lobbyButton);
    }

    public bool HandleLobbyNavigation(int direction)
    {
        if (!IsLobbyVisible || IsBrowsingForLobbyGame || !IsLobbyControlFocused())
        {
            return false;
        }

        var navigableButtons = lobbyView.Buttons.Where(IsLobbyButtonUsable).ToList();

        if (navigableButtons.Count == 0)
        {
            return false;
        }

        int focusedIndex = navigableButtons.IndexOf(mainScene.GetViewport().GuiGetFocusOwner() as Button);

        if (focusedIndex < 0)
        {
            navigableButtons[0].GrabFocus();
            return true;
        }

        focusedInPlaceOfAction = null;
        int targetIndex = (focusedIndex + direction + navigableButtons.Count) % navigableButtons.Count;
        navigableButtons[targetIndex].GrabFocus();

        return true;
    }

    private void ShowLobbyGame()
    {
        var lobby = appInstance.netplayLobby;
        Game game = IsHostChoosing ? ResolveHostBrowsingGame() : ResolveSelectedLobbyGame();

        if (IsHostChoosing)
        {
            string host = LobbyHost?.Username;
            lobbyView.ShowGame($"{(string.IsNullOrEmpty(host) ? "The host" : host)} is choosing a game", game?.Name, null);
        }
        else if (game == null && string.IsNullOrEmpty(lobby.SelectedGameName))
        {
            bool isConnecting = !lobby.IsHosting && lobby.Members.Count == 0;
            lobbyView.ShowGame(isConnecting ? "Connecting to the host" : lobby.IsHosting ? "Choose a Game" : "Waiting for the host", null, null);
        }
        else
        {
            lobbyView.ShowGame(game?.Name ?? lobby.SelectedGameName, game?.PlatformDisplayName ?? game?.System?.Name, DescribeLanMenu());
        }

        int gameId = game?.Id ?? 0;

        if (gameId == coverGameId)
        {
            return;
        }

        coverGameId = gameId;
        lobbyView.ShowCover(null);

        if (game != null)
        {
            mainScene.GameListHandler.RequestCover(game, picture =>
            {
                if (coverGameId == gameId)
                {
                    lobbyView.ShowCover(picture);
                }
            });
        }
    }

    // The game whose cover the lobby shows.
    private int coverGameId;

    private void ShowLobbyPlayers()
    {
        var lobby = appInstance.netplayLobby;

        // The host first, then everyone the lobby still waits for: a long list scrolls out of sight.
        var members = lobby.Members.OrderBy(member => member.PeerId == NetplayLobby.HostPeerId ? 0 : member.IsReady ? 2 : 1);
        var shown = members.Select(member => new LobbyView.Player(
            member.Username,
            member.PeerId == NetplayLobby.HostPeerId ? "Host" : member.PeerId == lobby.LocalPeerId ? "You" : null,
            DescribeMemberState(member),
            member.IsReady && !lobby.NeedsUpdate(member))).ToList();

        // Guests in a web browser. They need nothing installed, so they are always ready.
        StreamBrowserGuests.Guest[] inBrowsers = lobby.IsHosting && browserGuests != null && !IsLanSelection ? browserGuests.Snapshot() : System.Array.Empty<StreamBrowserGuests.Guest>();

        for (int index = 0; index < inBrowsers.Length; index++)
        {
            shown.Add(new LobbyView.Player($"Browser player {index + 1}", null, $"Ready  ·  {DescribeControllers(inBrowsers[index].ControllerCount)}", true));
        }

        lobbyView.ShowPlayers(shown);
    }

    // Who the host still waits for.
    private string DescribeWaiting()
    {
        var outdated = appInstance.netplayLobby.Members.Where(appInstance.netplayLobby.NeedsUpdate).ToList();

        if (outdated.Count > 0)
        {
            return outdated.Count == 1 ? $"Waiting for {outdated[0].Username} to update" : $"Waiting for {outdated.Count} players to update";
        }

        var waiting = appInstance.netplayLobby.Members.Where(member => !member.IsReady && member.PeerId != NetplayLobby.HostPeerId).ToList();
        return waiting.Count == 1 ? $"Waiting for {waiting[0].Username}" : waiting.Count > 1 ? $"Waiting for {waiting.Count} players" : "Waiting for players";
    }

    // False while the selected main button can't be pressed, such as during a download.
    public bool CanSelect => IsBrowsingForLobbyGame || !lobbyView.Action.Disabled || mainScene.GetViewport().GuiGetFocusOwner() != lobbyView.Action;

    // What A does on the selected row, for the footer.
    public string DescribeSelect()
    {
        if (IsBrowsingForLobbyGame)
        {
            return "Choose";
        }

        var focused = mainScene.GetViewport().GuiGetFocusOwner();
        return focused == lobbyView.Code || focused == lobbyView.BrowserLink ? "Copy"
            : focused == lobbyView.Mode ? "Change"
            : focused == lobbyView.Leave ? "Leave"
            : focused == lobbyView.Action && !lobbyView.Action.Disabled ? ShortenAction(lobbyView.Action.Text)
            : "Select";
    }

    // "Download Alpha One" reads "Download" in the footer.
    private static string ShortenAction(string text) => text.Length <= 12 ? text : text.Split(' ')[0];

    private void RefreshSelectPrompt()
    {
        if (IsLobbyVisible && mainScene.actionBtn != null)
        {
            mainScene.actionBtn.Text = DescribeSelect();
            mainScene.actionBtn.Disabled = !CanSelect;
        }
    }

    private string DescribeMemberState(NetplayLobby.LobbyMember member)
    {
        if (appInstance.netplayLobby.NeedsUpdate(member))
        {
            return NeedsAppUpdate;
        }

        // A status with controllers reads "Ready, 1 controller".
        if (!string.IsNullOrEmpty(member.Status) && (!member.IsReady || member.Status.StartsWith("Ready")))
        {
            return member.Status.StartsWith("Ready, ") || member.Status.StartsWith("Not ready, ") ? member.Status.Replace(", ", "  ·  ") : member.Status;
        }

        return member.IsReady ? "Ready" : "Waiting";
    }

    // Why this player can't play yet because of a GillCube version, or null. The host's own version
    // counts for everyone. An outdated guest only holds back the host's start.
    private string DescribeVersionProblem()
    {
        NetplayLobby lobby = appInstance.netplayLobby;
        return lobby.NeedsOwnUpdate ? NeedsAppUpdate : !lobby.IsHosting && lobby.HostNeedsUpdate ? "Waiting for the host to update" : null;
    }

    private const string NeedsAppUpdate = "Needs to update GillCube";

    private string DescribeLocalPreparedness()
    {
        if (DescribeVersionProblem() is string versionProblem)
        {
            return versionProblem;
        }

        if (DescribeLobbyDownload(out _, PreparednessStep) is string download)
        {
            return download;
        }

        if (IsLanSelection)
        {
            return DescribeLanProblem() ?? (IsLocallyReadyOrHosting ? "Ready" : "Not ready");
        }

        if (IsGuest)
        {
            if (appInstance.netplayLobby.SelectedRomId <= 0)
            {
                return "No game selected";
            }

            return $"{(isLocallyReady ? "Ready" : "Not ready")}, {DescribeControllers(LocalControllerCount)}";
        }

        var lobbyGameAction = ResolveLobbyGameAction();

        if (lobbyGameAction == null)
        {
            return "No game selected";
        }

        if (NeedsEmulatorVersionChange())
        {
            return $"Needs to {DescribeVersionChange().ToLowerInvariant()} {ResolveEmulatorDisplayName(ResolveRequiredEmulatorName())}";
        }

        if (isVerifyingLocalRom)
        {
            return "Checking game file";
        }

        if (!isLocalRomMatchingHost)
        {
            return "Game file does not match";
        }

        switch (lobbyGameAction.Kind)
        {
            case GameActionKind.InstallEmulator:
                return $"Needs {ResolveEmulatorDisplayName(lobbyGameAction.EmulatorName)}";

            case GameActionKind.DownloadGame:
                return "Needs game";

            case GameActionKind.Unavailable:
                return lobbyGameAction.Label;

            default:
                return IsLocallyReadyOrHosting ? "Ready" : "Not ready";
        }
    }

    private string ResolveEmulatorDisplayName(string emulatorName)
    {
        if (string.IsNullOrEmpty(emulatorName))
        {
            return "emulator";
        }

        string displayName = appInstance.emulatorManager.GetEmulatorDisplayName(emulatorName);
        return string.IsNullOrEmpty(displayName) ? emulatorName : displayName;
    }

    private void RefreshLobbyActionButton()
    {
        var lobby = appInstance.netplayLobby;

        if (DescribeVersionProblem() is string versionProblem)
        {
            bool canUpdate = lobby.NeedsOwnUpdate && MainSceneUpdaterHandler.CanUpdate;
            bool isUpdating = canUpdate && mainScene.UpdaterHandler.IsUpdating;
            lobbyView.ShowAction(isUpdating ? "Updating GillCube" : canUpdate ? "Update GillCube" : versionProblem, canUpdate && !isUpdating);
            return;
        }

        if (DescribeLobbyDownload(out float share) is string download)
        {
            lobbyView.ShowDownload(download, share);
            return;
        }

        if (!lobby.IsHosting)
        {
            bool hostHasChosen = lobby.SelectedRomId > 0 && !IsHostChoosing;

            if (hostHasChosen && IsLanSelection && DescribeLanProblem() is string guestProblem)
            {
                if (ShowLanInstall())
                {
                    return;
                }

                lobbyView.ShowAction(guestProblem, false);
                return;
            }

            lobbyView.ShowAction(!hostHasChosen ? "Waiting for the host" : isLocallyReady ? "Not Ready" : "Ready", hostHasChosen);
            return;
        }

        var selectedGame = ResolveSelectedLobbyGame();

        if (selectedGame == null)
        {
            lobbyView.ShowAction("Choose a Game", true);
            return;
        }

        if (IsLanSelection)
        {
            string problem = DescribeLanProblem();

            if (problem != null && ShowLanInstall())
            {
                return;
            }

            lobbyView.ShowAction(problem ?? (lobby.AllMembersReady ? "Start Game" : DescribeWaiting()), problem == null && lobby.AllMembersReady);
            return;
        }

        var lobbyGameAction = ResolveLobbyGameAction();

        if (NeedsEmulatorVersionChange())
        {
            lobbyView.ShowAction($"{DescribeVersionChange()} {ResolveEmulatorDisplayName(ResolveRequiredEmulatorName())}", true);
            return;
        }

        if (isVerifyingLocalRom)
        {
            lobbyView.ShowAction("Checking the game file", false);
            return;
        }

        if (!isLocalRomMatchingHost)
        {
            lobbyView.ShowAction($"Redownload {selectedGame.Name}", true);
            return;
        }

        if (lobbyGameAction.Kind == GameActionKind.InstallEmulator)
        {
            lobbyView.ShowAction(lobbyGameAction.Label, true);
            return;
        }

        if (lobbyGameAction.Kind == GameActionKind.DownloadGame)
        {
            lobbyView.ShowAction($"Download {selectedGame.Name}", true);
            return;
        }

        if (lobbyGameAction.Kind == GameActionKind.Unavailable)
        {
            lobbyView.ShowAction(lobbyGameAction.Label, false);
            return;
        }

        if (!lobby.IsHosting)
        {
            lobbyView.ShowAction(isLocallyReady ? "Not Ready" : "Ready", true);
            return;
        }

        lobbyView.ShowAction(CanStartHostedGame ? "Start Game" : DescribeWaiting(), CanStartHostedGame);
    }

    // The host can start once every guest with GillCube is ready. Guests in a browser have nothing
    // to get ready, so a lobby with only browser guests can start as soon as one has joined.
    private bool CanStartHostedGame
    {
        get
        {
            var lobby = appInstance.netplayLobby;
            bool hasBrowserGuests = browserGuests != null && browserGuests.Snapshot().Length > 0;
            return lobby.AllMembersReady || (hasBrowserGuests && lobby.Members.Count <= 1);
        }
    }

    // An update started from the lobby began or failed.
    public void RefreshAfterUpdateChange() => ReportPreparednessIfInLobby();

    private void OnLobbyActionPressed()
    {
        var lobby = appInstance.netplayLobby;

        if (lobby != null && DescribeVersionProblem() != null)
        {
            if (lobby.NeedsOwnUpdate)
            {
                mainScene.UpdaterHandler.UpdateForLobby(lobby.NewestVersion.ToString());
            }

            return;
        }

        if (StartLanInstall())
        {
            return;
        }

        if (lobby != null && !lobby.IsHosting)
        {
            if (lobby.SelectedRomId > 0 && (isLocallyReady || LocalPlayerHasGame()))
            {
                isLocallyReady = !isLocallyReady;
                ReportPreparednessIfInLobby();
            }

            return;
        }

        var selectedGame = ResolveSelectedLobbyGame();

        if (lobby == null)
        {
            return;
        }

        if (selectedGame == null)
        {
            BeginBrowsingForLobbyGame();
            return;
        }

        if (IsLanSelection)
        {
            if (lobby.AllMembersReady && LocalPlayerHasGame())
            {
                StartHostedLanGame();
            }

            return;
        }

        var lobbyGameAction = ResolveLobbyGameAction();

        if (NeedsEmulatorVersionChange())
        {
            InstallRequiredEmulatorVersion();
            RefreshLobbyPanel();
            return;
        }

        if (!isLocalRomMatchingHost)
        {
            ResetLocalRomVerification();
            mainScene.DownloadHandler.DownloadGame(selectedGame);
            RefreshLobbyPanel();
            return;
        }

        if (lobbyGameAction.Kind == GameActionKind.InstallEmulator)
        {
            _ = appInstance.emulatorManager.InstallEmulator(lobbyGameAction.EmulatorName);
            RefreshLobbyPanel();
            return;
        }

        if (lobbyGameAction.Kind == GameActionKind.DownloadGame)
        {
            mainScene.DownloadHandler.DownloadGame(selectedGame);
            RefreshLobbyPanel();
            return;
        }

        if (lobbyGameAction.Kind != GameActionKind.LaunchGame || !CanStartHostedGame)
        {
            return;
        }

        StartHostedGame(selectedGame);
    }

    private bool hasHostedGameRunning;

    // ---- For the in-game menu ----

    // True while this player hosts the game that is running.
    public bool IsHostingRunningGame => hasHostedGameRunning && appInstance.netplayLobby != null && appInstance.netplayLobby.IsHosting;

    public string ActiveJoinCode => activeJoinCode;

    public bool HasBrowserLink => BuildBrowserLink() != null;

    // Everyone playing besides the host: lobby members by name, then browser guests.
    public System.Collections.Generic.List<string> GuestNames()
    {
        var names = new System.Collections.Generic.List<string>();
        var lobby = appInstance.netplayLobby;

        if (lobby != null)
        {
            names.AddRange(lobby.Members.Where(member => member.PeerId != lobby.LocalPeerId).Select(member => string.IsNullOrEmpty(member.Username) ? "Player" : member.Username));
        }

        int browserGuestCount = browserGuests?.Snapshot().Length ?? 0;

        for (int guest = 1; guest <= browserGuestCount; guest++)
        {
            names.Add(browserGuestCount == 1 ? "Browser guest" : $"Browser guest {guest}");
        }

        return names;
    }

    public void CopyJoinCode() => CopyJoinCodeToClipboard();

    public void CopyBrowserLink() => CopyBrowserLinkToClipboard();

    private void OnEmulatorLaunchStateChanged()
    {
        // The game ended or didn't start, so its connection to the other players goes too.
        if (hasLanGameStarted && !appInstance.emulatorManager.IsEmulatorRunning && !appInstance.emulatorManager.IsEmulatorLaunching)
        {
            CloseLanTunnel();
        }

        if (!IsLobbyVisible || appInstance.emulatorManager.IsEmulatorRunning || appInstance.emulatorManager.IsEmulatorLaunching)
        {
            return;
        }

        isLocallyReady = false;
        lastReportedReadinessSignature = null;

        if (hasHostedGameRunning)
        {
            hasHostedGameRunning = false;
            StopStreaming();
            appInstance.netplayLobby?.ReleaseMembersToStop();
            appInstance.netplayLobby?.ClearMemberReadiness();
        }

        ReportPreparednessIfInLobby();
    }

    private const double ControllerArrivalTimeoutSeconds = 3.0;
    private const double EmulatorWindowTimeoutSeconds = 60.0;
    private const double EmulatorWindowSettleSeconds = 2.0;
    private const double LinuxWindowTimeoutSeconds = 15.0;

    // Starts the game for everyone: plugs in a controller for each of the guests' controllers,
    // launches the emulator so it sets up every player, then streams its window to the guests.
    private async void StartHostedGame(Game selectedGame)
    {
        var lobby = appInstance.netplayLobby;

        if (hasHostedGameRunning || lobby == null)
        {
            return;
        }

        hasHostedGameRunning = true;
        StopStreaming();

        streamHost = new StreamHostNode(StreamProtocol.DefaultPort, null, appInstance.configManager?.BuildStreamEncoderSettings()) { BrowserGuests = browserGuests };
        mainScene.AddChild(streamHost);

        int controllersBefore = Input.GetConnectedJoypads().Count;
        int controllersReserved = 0;

        foreach (var member in lobby.Members.Where(member => member.PeerId != lobby.LocalPeerId))
        {
            controllersReserved += streamHost.ReservePads((uint)member.PeerId, member.ControllerCount);
        }

        foreach (StreamBrowserGuests.Guest inBrowser in browserGuests?.Snapshot() ?? System.Array.Empty<StreamBrowserGuests.Guest>())
        {
            controllersReserved += streamHost.ReservePads(inBrowser.GuestId, inBrowser.ControllerCount);
        }

        // The emulator's controller settings are written from the controllers Godot can see, so
        // the new ones have to show up before the launch.
        double secondsWaited = 0.0;

        while (Input.GetConnectedJoypads().Count < controllersBefore + controllersReserved && secondsWaited < ControllerArrivalTimeoutSeconds)
        {
            await mainScene.ToSignal(mainScene.GetTree().CreateTimer(HostListeningPollSeconds), SceneTreeTimer.SignalName.Timeout);
            secondsWaited += HostListeningPollSeconds;
        }

        GD.Print($"[Stream] {controllersReserved} guest controller(s) plugged in after {secondsWaited:0.0}s; {Input.GetConnectedJoypads().Count} controller(s) in all.");

        if (appInstance.inputLayer != null)
        {
            appInstance.inputLayer.IsStreamSessionRequested = true;
        }

        appInstance.emulatorManager.LaunchEmulatorWithGame(selectedGame);

        StreamCaptureTarget target = await WaitForEmulatorWindow();

        if (target == null || streamHost == null)
        {
            GD.PrintErr("[Stream] the game did not open a window to stream.");
            return;
        }

        streamHost.StartCapture(target);

        string hostAddress = appInstance.netplayPortMapper?.ExternalAddress
            ?? appInstance.netplayManager?.ResolveLocalHostAddress();

        lobby.ReleaseMembersToStart(hostAddress, streamHost.Port);
    }

    private async System.Threading.Tasks.Task<StreamCaptureTarget> WaitForEmulatorWindow()
    {
        double secondsWaited = 0.0;

        while (secondsWaited < EmulatorWindowTimeoutSeconds && hasHostedGameRunning)
        {
            await mainScene.ToSignal(mainScene.GetTree().CreateTimer(HostListeningPollSeconds), SceneTreeTimer.SignalName.Timeout);
            secondsWaited += HostListeningPollSeconds;

            System.Diagnostics.Process emulator = appInstance.emulatorManager.ActiveEmulatorProcess;

            if (emulator == null)
            {
                continue;
            }

            // Linux: the game's own X11 window and its own sound. A game that opened no X11
            // window in time (one drawing straight to Wayland, say) gets the whole display.
            if (!System.OperatingSystem.IsWindows())
            {
                int emulatorId;

                try
                {
                    emulatorId = emulator.Id;
                }
                catch (System.Exception)
                {
                    continue;
                }

                X11Windows.Found? window = X11Windows.FindForProcess(emulatorId);

                if (window == null && secondsWaited < LinuxWindowTimeoutSeconds)
                {
                    continue;
                }

                // The first window can be a splash; the game window may also still be growing to full screen.
                await mainScene.ToSignal(mainScene.GetTree().CreateTimer(EmulatorWindowSettleSeconds), SceneTreeTimer.SignalName.Timeout);
                window = X11Windows.FindForProcess(emulatorId);
                GD.Print(window != null
                    ? $"[Stream] streaming the game's window, {window.Value.Width}x{window.Value.Height}, after {secondsWaited:0.0}s."
                    : $"[Stream] the whole display is streamed: {X11Windows.LastProblem}.");
                return new StreamCaptureTarget { X11WindowId = window?.WindowId ?? 0, X11Width = window?.Width ?? 0, X11Height = window?.Height ?? 0, ProcessId = emulatorId };
            }

            try
            {
                emulator.Refresh();

                if (emulator.MainWindowHandle == System.IntPtr.Zero)
                {
                    continue;
                }

                // The first window can be a splash or a console; give the game window time to appear.
                await mainScene.ToSignal(mainScene.GetTree().CreateTimer(EmulatorWindowSettleSeconds), SceneTreeTimer.SignalName.Timeout);
                GD.Print($"[Stream] streaming {emulator.ProcessName} after {secondsWaited:0.0}s.");
                return new StreamCaptureTarget { WindowExe = emulator.ProcessName + ".exe" };
            }
            catch (System.Exception)
            {
            }
        }

        return null;
    }

    private void StopStreaming()
    {
        if (streamHost != null)
        {
            streamHost.QueueFree();
            streamHost = null;
        }

        if (appInstance.inputLayer != null)
        {
            appInstance.inputLayer.IsStreamSessionRequested = false;
        }

        CloseStreamView();
    }

    private void CloseStreamView()
    {
        if (streamView != null && GodotObject.IsInstanceValid(streamView))
        {
            streamView.QueueFree();
        }

        streamView = null;
    }

    private const double HostListeningPollSeconds = 0.25;
    private const double HostListeningTimeoutSeconds = 60.0;

    private async void ReleaseMembersOnceHostIsListening(NetplayLobby lobby, string hostAddress, int netplayPort)
    {
        if (netplayPort <= 0)
        {
            GD.PrintErr("[Netplay] no netplay port was resolved for this session; releasing the other players immediately.");
            lobby.ReleaseMembersToStart(hostAddress, netplayPort);
            return;
        }

        double secondsWaited = 0.0;

        while (secondsWaited < HostListeningTimeoutSeconds && !IsAnythingListeningOn(netplayPort))
        {
            await mainScene.ToSignal(mainScene.GetTree().CreateTimer(HostListeningPollSeconds), SceneTreeTimer.SignalName.Timeout);
            secondsWaited += HostListeningPollSeconds;
        }

        if (IsAnythingListeningOn(netplayPort))
        {
            GD.Print($"[Netplay] the emulator is listening on {netplayPort} after {secondsWaited:0.0}s; releasing the other players.");
        }

        else
        {
            GD.PrintErr($"[Netplay] nothing started listening on {netplayPort}; releasing the other players anyway.");
        }

        lobby.ReleaseMembersToStart(hostAddress, netplayPort);
    }

    private static bool IsAnythingListeningOn(int port)
    {
        try
        {
            var networkProperties = IPGlobalProperties.GetIPGlobalProperties();

            return networkProperties.GetActiveTcpListeners().Any(listeningEndPoint => listeningEndPoint.Port == port)
                || networkProperties.GetActiveUdpListeners().Any(boundEndPoint => boundEndPoint.Port == port);
        }

        catch (System.Exception)
        {
            return false;
        }
    }

    // The host's game is up: show its stream. The guest joins with its lobby id, which is how
    // the host knows which reserved controllers are this guest's.
    private void OnStartRequested(string hostAddress, int streamPort)
    {
        // A host on 1.6.48 or earlier doesn't compare versions.
        if (DescribeVersionProblem() is string versionProblem)
        {
            GD.Print($"[Netplay] not joining the game: {versionProblem}.");
            return;
        }

        if (TryJoinLanGame(hostAddress, streamPort))
        {
            return;
        }

        string reachableHostAddress = string.IsNullOrEmpty(lobbyHostAddress) ? hostAddress : lobbyHostAddress;

        if (!IPAddress.TryParse(reachableHostAddress, out IPAddress address))
        {
            try
            {
                address = Dns.GetHostAddresses(reachableHostAddress).FirstOrDefault();
            }
            catch (System.Exception)
            {
                address = null;
            }
        }

        if (address == null)
        {
            GD.PrintErr($"[Stream] could not find the host at {reachableHostAddress}.");
            return;
        }

        GD.Print($"[Stream] opening the host's stream at {address}:{streamPort} (host advertised {hostAddress}).");

        CloseStreamView();
        streamView = new StreamGuestView(new IPEndPoint(address, streamPort), (uint)appInstance.netplayLobby.LocalPeerId)
        {
            SmoothsArrival = appInstance.configManager.StreamSmoothsArrival,
            ShowsDetails = appInstance.configManager.StreamShowsDetails
        };
        streamView.TreeExited += OnStreamViewClosed;
        mainScene.GetTree().Root.AddChild(streamView);
    }

    // The guest closed the view, or the host's game ended: back to the lobby, not ready.
    private void OnStreamViewClosed()
    {
        streamView = null;
        isLocallyReady = false;
        lastReportedReadinessSignature = null;
        ReportPreparednessIfInLobby();
    }

    private void OnLobbyClosed(string reason)
    {
        StopStreaming();
        CloseBrowserGuests();
        activeJoinCode = null;
        isLocallyReady = false;
        lastReportedReadinessSignature = null;
        lobbyHostAddress = null;
        IsBrowsingForLobbyGame = false;

        appInstance.netplayDiscovery?.StopAdvertising();
        appInstance.netplayManager?.EndSession();
        appInstance.netplayPortMapper?.ReleasePorts();

        ApplyLobbyVisibility();
        mainScene.RefreshBrowseSourceForLobby();
        mainScene.gameList?.GrabFocus();

        mainScene.feed?.Post("Lobby closed", reason);
        GD.Print($"[Netplay] Lobby closed: {reason}");
    }
}
