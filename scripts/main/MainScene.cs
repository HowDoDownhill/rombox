using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class MainScene : Control
{
    [ExportGroup("Header")]
    [Export] public MarginContainer headerContainer;
    [Export] public SystemCarousel systemCarousel;

    [ExportGroup("GameList")]
    [Export] public Control gameList;
    [Export] public PackedScene gameListEntryScene;

    public readonly List<GameListView> gameListViews = new List<GameListView>();
    public GameListView ActiveGameList => gameList as GameListView;

    private const float ControllerLayerOfferDelaySeconds = 1.5f;

    public Button assignControllersButton => startMenuPanel?.assignControllersButton;

    [ExportGroup("DetailsPanel")]
    [Export] public Control detailsPanel;
    [Export] public VBoxContainer detailsPanelContainer;
    [Export] public Control lobbyPanel;
    [Export] public TextureRect gameCover;
    [Export] public TextureRect gameMarquee;
    [Export] public Label gameTitle;
    [Export] public RichTextLabel gameDescription;
    [Export] public TextureRect installedIcon;
    [Export] public ScrollContainer gameScreenshotsScroll;
    [Export] public GridContainer gameScreenshotsFlow;
    [Export] public ProgressBar gameDownloadProgressBar;

    [ExportGroup("Sections")]
    [Export] public UiPanel gameListSection;
    [Export] public UiPanel downloadsListContainer;
    [Export] public DownloadProgressUI downloadProgressUI;

    [ExportGroup("Footer Buttons & Containers")]
    [Export] public Control gameListFooter;
    [Export] public Control downloadsFooter;
    [Export] public Control settingsFooter;

    [Export] public Button actionBtn;
    [Export] public Button deleteBtn;
    [Export] public Button optionsBtn;
    [Export] public Button filterInstalledGamesBtn;
    [Export] public Button toggleDownloadsBtn;
    [Export] public Button downloadsToggleDownloadsBtn;
    [Export] public Button navHintBtn;
    [Export] public Button cancelDownloadBtn;
    [Export] public Button settingsSelectBtn;
    [Export] public Button settingsBackBtn;

    [ExportGroup("Update & Refresh UI")]
    [Export] public ChangelogPanel changelogPanel;

    [ExportGroup("Panel Frost")]
    [Export(PropertyHint.Range, "0,1,0.01")] public float panelLuminosityFloor = Appearance.DefaultLuminosityFloor;

    [ExportGroup("Panel Shadow")]
    [Export(PropertyHint.Range, "0,120,1")] public int panelShadowSize = MicaShadow.DefaultSize;
    [Export] public Color panelShadowColor = MicaShadow.DefaultColor;
    [Export] public Vector2 panelShadowOffset = MicaShadow.DefaultOffset;

    public AppInstance appInstance;
    public ImageTexture placeholderTexture;
    [Export] public ColorRect backgroundRect;
    [Export] public VBoxContainer mainVBoxContainer;

    [Export] public StartMenuPanel startMenuPanel;

    [Export] public SettingsPanel settingsMenuContainer;
    [Export] public VBoxContainer settingsSectionsTree;
    [Export] public VBoxContainer sectionOptionsContainer;

    public Button emulatorCloseHotkeysBtn;

    public MainSceneSettingsHandler SettingsHandler { get; private set; }
    public MainSceneSectionHandler SectionHandler { get; private set; }
    public MainSceneInputHandler InputHandler { get; private set; }
    public MainSceneGameListHandler GameListHandler { get; private set; }
    public MainSceneDownloadHandler DownloadHandler { get; private set; }
    public MainSceneInstallHandler InstallHandler { get; private set; }
    public EmulatorUpdates EmulatorUpdates { get; private set; }
    public MainSceneNetplayHandler NetplayHandler { get; private set; }

    public MainSceneFriendsHandler FriendsHandler { get; private set; }
    public MainSceneUpdaterHandler UpdaterHandler { get; private set; }
    public MainScenePopupHandler PopupHandler { get; private set; }
    public MainSceneSteamHandler SteamHandler { get; private set; }
    public MainSceneLibraryHandler LibraryHandler { get; private set; }

    public UiPanel fuzzySearchPopup;
    public Label fuzzySearchLabel;

    public SystemJumpPopup systemJumpPopup;
    public ReleasePickerPopup releasePickerPopup;
    private ReleasePickerPopup recompPickerPopup;
    private GameRequestPanel gameRequestPanel;
    public UiPanelStack panelStack = new UiPanelStack();

    // FishUI's overlays: questions, the quick panel and the radial menu. It reads its own input.
    public OverlayHost overlays;

    // Messages that need no answer. They never take focus.
    public MessageFeed feed;

    // Drawing order. The selected card and the carousel's items are raised by a few steps, and the
    // pickers and Game Requests sit at 200.
    private const int MenuLevel = 100;
    private const int MessageLevel = 300;
    private const int QuestionLevel = 400;
    private const int FeedLevel = 450;
    private ulong rightBumperPressedTime = 0;

    // When A and Start went down on a game that has something on the hold. 0 while they are up.
    private const ulong ButtonHoldMilliseconds = 500;
    private ulong selectPressedTime = 0;
    private ulong startPressedTime = 0;

    public override void _Ready()
    {
        var placeholderImage = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        placeholderImage.Fill(Colors.Transparent);
        placeholderTexture = ImageTexture.CreateFromImage(placeholderImage);
        appInstance = GetNode<AppInstance>("/root/AppInstance");

        SettingsHandler = new MainSceneSettingsHandler(this, appInstance);
        SectionHandler = new MainSceneSectionHandler(this);
        PopupHandler = new MainScenePopupHandler(this, appInstance);

        fuzzySearchPopup = new UiPanel { CloseOnOutsidePress = true, ZIndex = MenuLevel };
        AddChild(fuzzySearchPopup);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 20);
        margin.AddThemeConstantOverride("margin_right", 20);
        margin.AddThemeConstantOverride("margin_top", 10);
        margin.AddThemeConstantOverride("margin_bottom", 10);
        fuzzySearchLabel = new Label();
        margin.AddChild(fuzzySearchLabel);
        fuzzySearchPopup.ContentRoot.AddChild(margin);

        CreateGameListViews();
        GameListHandler = new MainSceneGameListHandler(this, appInstance);
        SetGameListView(System.Array.IndexOf(ConfigManager.GameListViews, appInstance.configManager.GameListView));
        DownloadHandler = new MainSceneDownloadHandler(this, appInstance);
        InstallHandler = new MainSceneInstallHandler(this, appInstance);
        EmulatorUpdates = new EmulatorUpdates(appInstance.emulatorManager);
        NetplayHandler = new MainSceneNetplayHandler(this, appInstance);
        NetplayHandler.Initialise();
        UpdaterHandler = new MainSceneUpdaterHandler(this, appInstance);
        LibraryHandler = new MainSceneLibraryHandler(this, appInstance);
        InputHandler = new MainSceneInputHandler(this, appInstance);
        SteamHandler = new MainSceneSteamHandler(this, appInstance);

        if (systemCarousel != null)
        {
            systemCarousel.SystemSelected += (index) =>
            {
                if (GameListHandler.gameSystems != null && index >= 0 && index < GameListHandler.gameSystems.Count)
                {
                    GameListHandler.SelectSystemByIndex(index);
                }
            };

            systemCarousel.JumpRequested += OpenSystemJumpPopup;

            systemCarousel.Cycled += GameListHandler.BeginQuickSwitchFade;
        }

        releasePickerPopup = new ReleasePickerPopup();
        AddChild(releasePickerPopup);
        releasePickerPopup.ReleaseChosen += OnEmulatorReleaseChosen;
        releasePickerPopup.Closed += OnReleasePickerClosed;

        panelStack.Register(releasePickerPopup);

        recompPickerPopup = new ReleasePickerPopup();
        AddChild(recompPickerPopup);
        recompPickerPopup.ReleaseChosen += OnRecompChosen;
        recompPickerPopup.Closed += OnReleasePickerClosed;
        panelStack.Register(recompPickerPopup);

        gameRequestPanel = new GameRequestPanel
        {
            ClientFactory = () => GameRequestsClient.FromConfig(appInstance.configManager),
            Library = () => new LibraryGameIndex(appInstance.dataBus?.systems, appInstance.dataBus?.gameCache),
            LibraryCoverPath = LibraryCoverPathAsync,
            PlayableSystems = appInstance.emulatorManager.GetPlayableSystems,
            ArtDirectory = appInstance.configManager.RequestArtPath
        };
        AddChild(gameRequestPanel);
        panelStack.Register(gameRequestPanel);

        systemJumpPopup = new SystemJumpPopup();
        AddChild(systemJumpPopup);
        panelStack.Register(systemJumpPopup);
        systemJumpPopup.SystemSelected += (index) =>
        {
            systemJumpPopup.Close();
            if (systemCarousel != null)
            {
                systemCarousel.SetSelectionSilently(index, true);
            }
            GameListHandler.SelectSystemByIndex(index);
        };

        appInstance.downloadManager.DownloadCompleted += DownloadHandler.OnDownloadCompleted;
        appInstance.downloadManager.DownloadProgressUpdated += DownloadHandler.OnDownloadProgress;
        appInstance.downloadManager.DownloadFailed += DownloadHandler.OnDownloadFailed;
        appInstance.emulatorManager.EmulatorInstallationCompleted += OnEmulatorInstallationCompleted;
        appInstance.emulatorManager.EmulatorLaunchStateChanged += OnEmulatorLaunchStateChanged;
        AddChild(new GameOverlay { Name = "GameOverlay" });

        if (changelogPanel != null) { changelogPanel.ZIndex = MessageLevel; }

        if (startMenuPanel != null)
        {
            startMenuPanel.ZIndex = MenuLevel;
            panelStack.Register(startMenuPanel);
            startMenuPanel.BiosViewRequested += PopupHandler.PopulateBiosSelector;
            startMenuPanel.NetplayCancelRequested += PopupHandler.OnNetplayCancelPressed;
            startMenuPanel.JoinCodeEntered += PopupHandler.OnJoinCodeEntered;
            startMenuPanel.Closed += ReturnFocusToGameList;

            if (startMenuPanel.launchEmulatorButton != null) startMenuPanel.launchEmulatorButton.Pressed += PopupHandler.OnLaunchEmulatorPressed;
            if (startMenuPanel.updateEmulatorButton != null) startMenuPanel.updateEmulatorButton.Pressed += PopupHandler.OnUpdateEmulatorPressed;
            if (startMenuPanel.uninstallEmulatorButton != null) startMenuPanel.uninstallEmulatorButton.Pressed += PopupHandler.OnUninstallEmulatorPressed;
            if (startMenuPanel.favoriteGameButton != null) startMenuPanel.favoriteGameButton.Pressed += PopupHandler.OnFavoriteGamePressed;
            if (startMenuPanel.hostNetplayButton != null) startMenuPanel.hostNetplayButton.Pressed += PopupHandler.OnHostNetplayPressed;
            if (startMenuPanel.joinNetplayButton != null) startMenuPanel.joinNetplayButton.Pressed += PopupHandler.OnJoinNetplayPressed;
            if (startMenuPanel.selectBiosButton != null) startMenuPanel.selectBiosButton.Pressed += PopupHandler.OnSelectBiosMenuPressed;
            if (startMenuPanel.updateBiosButton != null) startMenuPanel.updateBiosButton.Pressed += PopupHandler.OnUpdateBiosPressed;
            if (startMenuPanel.assignControllersButton != null) startMenuPanel.assignControllersButton.Pressed += InputHandler.BeginControllerAssignment;
            startMenuPanel.AboutToOpen += InputHandler.UpdateControllerAssignmentPrompt;
            if (startMenuPanel.settingsButton != null) startMenuPanel.settingsButton.Pressed += PopupHandler.OnSettingsMenuPressed;

            if (startMenuPanel.systemSettingsButton != null)
            {
                startMenuPanel.systemSettingsButton.Pressed += PopupHandler.OnSystemSettingsMenuPressed;
                startMenuPanel.AboutToOpen += PopupHandler.UpdateSystemSettingsMenuOption;
            }
            if (startMenuPanel.refreshAllGamesButton != null) startMenuPanel.refreshAllGamesButton.Pressed += PopupHandler.OnRefreshGamesPressed;
            if (startMenuPanel.refreshCurrentSystemButton != null) startMenuPanel.refreshCurrentSystemButton.Pressed += PopupHandler.OnRefreshCurrentSystemGamesPressed;
            if (startMenuPanel.refreshRecompsButton != null)
            {
                startMenuPanel.refreshRecompsButton.Pressed += OnRefreshRecompsPressed;
            }

            if (startMenuPanel.openRomsFolderButton != null)
            {
                startMenuPanel.openRomsFolderButton.Visible = !OS.HasFeature("android");
                startMenuPanel.openRomsFolderButton.Pressed += PopupHandler.OnOpenRomsFolderPressed;
            }

            if (!OS.HasFeature("android"))
            {
                RefreshRecompCatalog();
            }

            if (startMenuPanel.playWithButton != null)
            {
                startMenuPanel.playWithButton.Pressed += OnPlayWithPressed;
            }

            if (startMenuPanel.removeRecompButton != null)
            {
                startMenuPanel.removeRecompButton.Pressed += OnRemoveRecompPressed;
            }

            if (startMenuPanel.recompSettingsButton != null)
            {
                startMenuPanel.recompSettingsButton.Pressed += OnRecompSettingsPressed;
            }

            if (startMenuPanel.getRecompButton != null)
            {
                reportRecompButton = new Button { Text = "Report on This Port", ThemeTypeVariation = "ListButton", Alignment = HorizontalAlignment.Left, Visible = false };
                startMenuPanel.getRecompButton.AddSibling(reportRecompButton);
                reportRecompButton.Pressed += OnReportRecompPressed;

                portLauncherButton = new Button { Text = "Launch Port Launcher", ThemeTypeVariation = "ListButton", Alignment = HorizontalAlignment.Left, Visible = false };
                startMenuPanel.getRecompButton.AddSibling(portLauncherButton);
                portLauncherButton.Pressed += OnPortLauncherPressed;

                portRepliesButton = new Button { Text = "Report Replies", ThemeTypeVariation = "ListButton", Alignment = HorizontalAlignment.Left, Visible = false };
                reportRecompButton.AddSibling(portRepliesButton);
                portRepliesButton.Pressed += OnPortRepliesPressed;

                var portRepliesTimer = new Timer { WaitTime = 600, Autostart = true };
                portRepliesTimer.Timeout += CheckPortReplies;
                portRepliesTimer.Timeout += () =>
                {
                    // The list is drawn again when it changed, which waits until nothing is on top of it.
                    if (IsGameListInFront && !appInstance.emulatorManager.HasActiveSession)
                    {
                        RefreshRecompCatalog();
                    }
                };
                AddChild(portRepliesTimer);
                CheckPortReplies();
            }

            if (startMenuPanel.getRecompButton != null)
            {
                startMenuPanel.getRecompButton.Pressed += OnGetRecompPressed;
                AddGameVersionButton();
                startMenuPanel.AboutToOpen += UpdateRecompMenuOptions;
                UpdateRecompMenuOptions();
            }

            if (startMenuPanel.requestGameButton != null)
            {
                startMenuPanel.requestGameButton.Pressed += OnRequestGamePressed;
                startMenuPanel.AboutToOpen += UpdateRequestGameMenuOption;
                UpdateRequestGameMenuOption();
            }

            if (startMenuPanel.choosePcProgramButton != null)
            {
                startMenuPanel.choosePcProgramButton.Pressed += OnChoosePcProgramPressed;
                startMenuPanel.AboutToOpen += UpdatePcProgramMenuOption;
            }

            if (startMenuPanel.quitButton != null)
            {
                var reportProblemButton = new Button { Text = "Report a Problem", ThemeTypeVariation = "ListButton", Alignment = HorizontalAlignment.Left };
                startMenuPanel.quitButton.AddSibling(reportProblemButton);
                reportProblemButton.GetParent().MoveChild(reportProblemButton, startMenuPanel.quitButton.GetIndex());
                reportProblemButton.Pressed += OnReportProblemPressed;
            }

            if (startMenuPanel.quitButton != null) startMenuPanel.quitButton.Pressed += PopupHandler.OnQuitPressed;
            if (startMenuPanel.randomGameButton != null) startMenuPanel.randomGameButton.Pressed += PopupHandler.OnRandomGamePressed;
        }

        GetCache();

        if (settingsMenuContainer != null)
        {
            settingsMenuContainer.Handler = SettingsHandler;
            SettingsHandler.SetupSettingsTree();
        }

        SectionHandler.Initialise();

        if (changelogPanel != null)
        {
            panelStack.Register(changelogPanel);
            changelogPanel.Accepted += OnChangelogPanelAccepted;
            changelogPanel.Dismissed += OnChangelogPanelDismissed;
            changelogPanel.ChoiceMade += OnChangelogPanelChoiceMade;
            // The lobby's main button may have become usable while the question was open.
            changelogPanel.Closed += () => NetplayHandler?.RefreshLobbyPanel();
        }

        GameListHandler.SelectSystemByIndex(0);

        foreach (GameListView view in gameListViews)
        {
            view.ItemSelected += GameListHandler.OnGameSelected;
            view.ItemFocused += GameListHandler.OnGameSelected;
            view.ItemFocused += _ => UiSounds.Play(UiSounds.Sound.Move);
            view.ItemActivated += index => OnPlayDownloadButtonPressed();
            view.JumpSectionRequested += GameListHandler.OnJumpSectionRequested;
        }

        DownloadHandler.SetupDownloadsList();
        SetupFooterUI();
        UpdaterHandler.InitUpdater();
        ApplyTheme();

        PageLook.Bar(this, "Background/VBoxContainer/HeaderContainer/Panel", top: true);
        PageLook.Bar(this, "Background/VBoxContainer/FooterButtonsContainer/Panel", top: false);
        PageLook.Surface(this, "Background/VBoxContainer/GamesListContainer/HBoxContainer/Panel");
        PageLook.Surface(this, "Background/VBoxContainer/DownloadsPageContainer/DownloadsPage");
        PageLook.Surface(this, "Background/VBoxContainer/SettingsMenuContainer/HBoxContainer/SettingsTreePanel");
        PageLook.Surface(this, "Background/VBoxContainer/SettingsMenuContainer/HBoxContainer/Panel");

        var micaMaterial = GD.Load<ShaderMaterial>("res://addons/fishui/assets/materials/mica_panel.tres");
        MicaShadow.AttachToAll(this, micaMaterial, panelShadowColor, panelShadowSize, panelShadowOffset);

        overlays = new OverlayHost { ZIndex = QuestionLevel, RoutesInput = true, FocusFallback = () => ActiveGameList?.GrabFocus() };
        AddChild(overlays);
        feed = new MessageFeed { ZIndex = FeedLevel };
        AddChild(feed);
        FriendsHandler = new MainSceneFriendsHandler(this, appInstance);
        AddChords();

        if (appInstance.saveSyncManager != null)
        {
            appInstance.saveSyncManager.SaveNotMatched += OnSaveNotMatched;
            appInstance.saveSyncManager.SavesNotFetched += OnSavesNotFetched;
            appInstance.saveSyncManager.SavesNotUploaded += OnSavesNotUploaded;
        }

        appInstance.saveSyncManager?.UploadUnfinishedSessionInBackground();
        LibraryHandler.CheckServerIfDue();
        LibraryHandler.RunReportIfRequested();
        NetplayHandler.ApplyStartupSessionArguments();
        OfferControllerLayerOnceTheInterfaceHasSettled();
        CaptureLayoutIfRequested();
        RunRecompCommandIfRequested();
        RunSaveSyncIfRequested();
        RunBiosUpdateIfRequested();
        RunBenchmarkIfRequested();
        RunRedrawProbeIfRequested();
        WatchForUnknownControllers();
        WriteControllerReportIfRequested();
    }

    private const string RedrawProbeArgument = "--ui-redraw-probe";
    private const double RedrawProbeSettleSeconds = 8.0;
    private const double RedrawProbeSeconds = 5.0;

    // Logs how many frames Godot drew while the interface sat idle, then quits. Under the Simple
    // style low-processor mode should leave this near zero; Glass redraws every frame.
    private async void RunRedrawProbeIfRequested()
    {
        if (!OS.GetCmdlineUserArgs().Contains(RedrawProbeArgument))
        {
            return;
        }

        await ToSignal(GetTree().CreateTimer(RedrawProbeSettleSeconds), SceneTreeTimer.SignalName.Timeout);
        int framesBefore = Engine.GetFramesDrawn();
        await ToSignal(GetTree().CreateTimer(RedrawProbeSeconds), SceneTreeTimer.SignalName.Timeout);
        int framesDrawn = Engine.GetFramesDrawn() - framesBefore;

        GD.Print($"[Redraw] {ActiveStyleName}: {framesDrawn} frames drawn in {RedrawProbeSeconds} s idle (low-processor mode {OS.LowProcessorUsageMode})");
        GetTree().Quit();
    }

    private const string ControllerReportArgument = "--controller-report";
    private const double ControllerReportStartupDelaySeconds = 3.0;

    private async void WriteControllerReportIfRequested()
    {
        if (!OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).Contains(ControllerReportArgument))
        {
            return;
        }

        await ToSignal(GetTree().CreateTimer(ControllerReportStartupDelaySeconds), SceneTreeTimer.SignalName.Timeout);
        await appInstance.emulatorManager.WriteControllerReport();
    }

    private const string BenchmarkArgumentPrefix = "--ui-bench=";
    private const string DemoArgument = "--ui-demo";
    private const double BenchmarkSettleSeconds = 4.0;

    private async void RunBenchmarkIfRequested()
    {
        string[] userArguments = OS.GetCmdlineUserArgs();
        string benchmarkArgument = userArguments.FirstOrDefault(argument => argument.StartsWith(BenchmarkArgumentPrefix));
        bool demoRequested = userArguments.Contains(DemoArgument);

        if (benchmarkArgument == null && !demoRequested)
        {
            return;
        }

        ApplyCaptureWindowSize(userArguments);

        while (ActiveGameList == null || ActiveGameList.ItemCount == 0)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        ulong libraryReadyMilliseconds = Time.GetTicksMsec();
        await ToSignal(GetTree().CreateTimer(BenchmarkSettleSeconds), SceneTreeTimer.SignalName.Timeout);

        if (demoRequested)
        {
            var demo = new UiDemo();
            AddChild(demo);
            demo.Begin(this);
            return;
        }

        var benchmark = new UiBenchmark();
        AddChild(benchmark);
        benchmark.Begin(this, benchmarkArgument.Substring(BenchmarkArgumentPrefix.Length), libraryReadyMilliseconds);
    }

    private static void ApplyCaptureWindowSize(string[] userArguments)
    {
        string sizeArgument = userArguments.FirstOrDefault(argument => argument.StartsWith(LayoutCaptureSizeArgumentPrefix));
        string[] sizeParts = sizeArgument?.Substring(LayoutCaptureSizeArgumentPrefix.Length).Split('x');

        if (sizeParts != null && sizeParts.Length == 2 && int.TryParse(sizeParts[0], out int width) && int.TryParse(sizeParts[1], out int height))
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetSize(new Vector2I(width, height));

            // --ui-capture-position=x,y puts the capture window somewhere other than the corner
            // of the main screen, for captures taken while that screen is in use.
            string[] positionParts = CaptureArgument(LayoutCapturePositionArgumentPrefix)?.Split(',');
            bool hasPosition = positionParts != null && positionParts.Length == 2 && int.TryParse(positionParts[0], out int left) & int.TryParse(positionParts[1], out int top);
            DisplayServer.WindowSetPosition(hasPosition ? new Vector2I(int.Parse(positionParts[0]), int.Parse(positionParts[1])) : Vector2I.Zero);
        }
    }

    private const string LayoutCaptureArgumentPrefix = "--ui-capture=";
    private const string LayoutCaptureSizeArgumentPrefix = "--ui-capture-size=";
    private const string LayoutCapturePositionArgumentPrefix = "--ui-capture-position=";
    // With --ui-capture-view=settings: the settings section to show, by its name in the list.
    private const string LayoutCaptureSettingsSectionArgumentPrefix = "--ui-capture-settings=";
    private const string LayoutCaptureViewArgumentPrefix = "--ui-capture-view=";
    private const string LayoutCaptureSystemArgumentPrefix = "--ui-capture-system=";
    private const string LayoutCaptureThemeArgumentPrefix = "--ui-capture-theme=";
    private const string LayoutCaptureControllerArgument = "--ui-capture-controller";
    private const string LayoutCaptureGameViewArgumentPrefix = "--ui-capture-game-view=";
    private const string LayoutCaptureDetailsArgumentPrefix = "--ui-capture-details=";
    private const string LayoutCaptureBackgroundArgumentPrefix = "--ui-capture-background=";
    private const string LayoutCaptureStyleArgumentPrefix = "--ui-capture-style=";

    private string previewStyleName;
    private string previewThemeName;
    private string previewBackgroundName;

    private string ActiveThemeName => previewThemeName ?? CaptureArgument(LayoutCaptureThemeArgumentPrefix) ?? appInstance.configManager.AppTheme;

    private string ActiveBackgroundName => previewBackgroundName ?? CaptureArgument(LayoutCaptureBackgroundArgumentPrefix) ?? appInstance.configManager.AppBackground;

    private string ActiveStyleName => previewStyleName ?? CaptureArgument(LayoutCaptureStyleArgumentPrefix) ?? appInstance.configManager.AppStyle;

    public void PreviewAppearance(string themeName, string backgroundName)
    {
        previewThemeName = themeName;
        previewBackgroundName = backgroundName;
        ApplyTheme();
    }

    // For testing and for the daily check of the recipes: --recomp-install=<id> installs or updates
    // a recomp from the catalog (--recomp-install-file=<path> uses that file as the download, and
    // it must still match the catalog's checksum), --recomp-uninstall=<id> removes one, and --recomp-plan=<id> works
    // out how an installed one would start, writes its files and prints its commands without
    // running them (--recomp-game=<part of a name> picks the game, --recomp-rom=<path> the copy).
    // --recomp-play=<id> does what Play does for the library game --recomp-game names, with no
    // questions asked: it runs the setup step if it is due, or starts the game and waits for it to
    // close (--recomp-mode=<id> picks the way in, such as zm). GillCube then quits.
    private bool PrintRecompPlan(string recompId, string gameNamePart, string romPath)
    {
        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, recompId);
        CatalogRecomp entry = RecompCatalog.Entries.FirstOrDefault(candidate => string.Equals(candidate.Id, recompId, StringComparison.OrdinalIgnoreCase));

        if (record == null)
        {
            GD.PrintErr($"[Recomps] plan {recompId}: not installed by GillCube.");
            return false;
        }

        Game game = gameNamePart == null
            ? null
            : appInstance.dataBus?.gameCache?.Values.SelectMany(games => games)
                .Where(candidate => candidate.Name?.Contains(gameNamePart, StringComparison.OrdinalIgnoreCase) == true)
                .OrderBy(candidate => candidate.Name.Length)
                .FirstOrDefault();
        game ??= new Game { Name = entry?.GameName ?? record.GameName };

        GD.Print($"[Recomps] plan {recompId} for {game.Name}: needs a program choice: {RecompSetup.NeedsProgramChoice(appInstance.configManager, record, entry)}");
        RecompLaunchPlan plan = RecompSetup.Plan(appInstance.configManager, record, entry, game, out string failure, romPath);

        if (plan == null)
        {
            GD.Print($"[Recomps] plan {recompId}: can't start: {failure}");
            return false;
        }

        failure = RecompSetup.WriteFiles(plan);
        GD.Print($"[Recomps] plan {recompId}: files written: {failure ?? "ok"}");
        GD.Print($"[Recomps] plan {recompId}: the game's file, which its emulator would open: {romPath ?? RomLocation.For(appInstance.configManager, game) ?? "none"}");
        GD.Print($"[Recomps] plan {recompId}: game folder: {plan.GameFolder ?? "none, the game is one file"}");

        foreach (RecompResolvedInput input in plan.ResolvedInputs)
        {
            GD.Print($"[Recomps] plan {recompId}: {input.Role} input {input.Id}{(input.Optional ? " (optional)" : "")}: {input.Path ?? "none beside the game"}");
        }

        void Show(string label, RecompRun run)
        {
            if (run == null)
            {
                GD.Print($"[Recomps] plan {recompId}: {label}: worked out after the setup step, which makes the program");
                return;
            }

            GD.Print($"[Recomps] plan {recompId}: {label}: {run.Program}");
            GD.Print(appInstance.configManager.WithoutChosenPortFiles($"[Recomps]   args: {string.Join(" | ", run.Arguments)}"));
            GD.Print($"[Recomps]   cwd: {run.WorkingDirectory}");

            if (run.Follow != null)
            {
                GD.Print($"[Recomps]   follows: {run.Follow}");
            }

            if (run.RelaunchPrograms.Count > 0)
            {
                GD.Print($"[Recomps]   starts itself again as: {string.Join(" | ", run.RelaunchPrograms)}");
            }
            GD.Print($"[Recomps]   env: {string.Join(", ", run.Environment.Select(variable => variable.Key + "=" + variable.Value))}");
        }

        if (plan.GameChange != null)
        {
            GD.Print($"[Recomps] plan {recompId}: {plan.GameChange}{(plan.StartReadsGame ? " It reads the game while it runs." : "")}");
        }

        if (plan.Prepare != null && plan.PrepareConfirm != null)
        {
            GD.Print($"[Recomps] plan {recompId}: asks first: {plan.PrepareConfirm}");

            if (plan.PrepareConfirmTitle != null || plan.PrepareConfirmButton != null)
            {
                GD.Print($"[Recomps] plan {recompId}: under the title \"{plan.PrepareConfirmTitle}\", with the button \"{plan.PrepareConfirmButton}\"");
            }
        }

        if (plan.Parts.Count > 0)
        {
            GD.Print($"[Recomps] plan {recompId}: parts: {string.Join(", ", plan.Parts.Select(part => part.Id))}; wanted: {(plan.ChosenParts == null ? "all" : string.Join(", ", plan.ChosenParts))}");
        }

        if (plan.GameModeId != null)
        {
            GD.Print($"[Recomps] plan {recompId}: this game is {plan.GameModeId} in the result file");
        }

        if (plan.Prepare != null && plan.PrepareStageLabels != null)
        {
            GD.Print($"[Recomps] plan {recompId}: shows the stages {string.Join(", ", plan.PrepareStageLabels.Keys)}; setup exit messages for codes {string.Join(", ", plan.PrepareExitMessages.Keys)}; starts the game afterwards: {plan.StartAfterPrepare}");
        }

        if (plan.Modes.Count > 0)
        {
            GD.Print($"[Recomps] plan {recompId}: modes: {string.Join(", ", plan.Modes.Select(mode => $"{mode.Id} ({mode.Name})"))}; starting {plan.ModeId}");
        }

        if (plan.Prepare != null)
        {
            Show($"setup step \"{plan.PrepareLabel}\" (timeout {plan.PrepareTimeout.TotalMinutes:0} min, done when {string.Join(", ", plan.PrepareDoneFiles)})", plan.Prepare);
        }

        if (plan.HasOnlinePlay)
        {
            GD.Print($"[Recomps] plan {recompId}: online play {(record.OnlinePlay ? "on" : "off")}{(record.OnlineChoice == null ? ", as nobody has changed it" : ", as the player set it")}");
        }

        if (plan.Settings.Count > 0)
        {
            Dictionary<string, string> picks = RecompSettings.ReadPicks(plan.SettingsFolder, plan.ModeId);
            GD.Print($"[Recomps] plan {recompId}: settings: {string.Join(" | ", plan.Settings.Select(setting => $"{setting.Name}: {DescribeSetting(setting, picks)}"))}");
        }

        Show("start", plan.Start);
        GD.Print($"[Recomps] plan {recompId}: exit messages for codes {string.Join(", ", plan.ExitMessages.Keys)}");
        return failure == null;
    }

    private async System.Threading.Tasks.Task<bool> PlayRecompFromCommandLine(string recompId, string gameNamePart, string modeId)
    {
        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, recompId);
        Game game = gameNamePart == null
            ? null
            : appInstance.dataBus?.gameCache?.Values.SelectMany(games => games)
                .Where(candidate => candidate.System != null && candidate.Name?.Contains(gameNamePart, StringComparison.OrdinalIgnoreCase) == true)
                .OrderBy(candidate => candidate.Name.Length)
                .FirstOrDefault();

        if (record == null || game == null)
        {
            GD.PrintErr($"[Recomps] play {recompId}: {(record == null ? "not installed by GillCube" : "no library game matches --recomp-game")}.");
            return false;
        }

        if (modeId != null)
        {
            RecompSetup.RememberMode(appInstance.configManager, record, modeId);
        }

        // --recomp-parts=zm,cp builds those parts of a game that comes in several.
        if (CaptureArgument("--recomp-parts=") is string partIds)
        {
            RecompSetup.PickParts(record.Id, partIds.Split(',').ToList());
        }

        GD.Print($"[Recomps] play {recompId} for {game.Name}.");
        appInstance.emulatorManager.LaunchEmulatorWithGame(game, recompId);

        // A setup step runs with the launching state released, so it is waited for by its own status.
        while (appInstance.emulatorManager.IsEmulatorLaunching || appInstance.emulatorManager.HasActiveSession
            || appInstance.emulatorManager.RecompSetupStatus != null || appInstance.saveSyncManager?.IsUploading == true)
        {
            await ToSignal(GetTree().CreateTimer(0.5), "timeout");
        }

        GD.Print($"[Recomps] play {recompId}: over.");
        return true;
    }

    private async void RunRecompCommandIfRequested()
    {
        string installId = CaptureArgument("--recomp-install=");
        string uninstallId = CaptureArgument("--recomp-uninstall=");
        string planId = CaptureArgument("--recomp-plan=");
        string installFile = CaptureArgument("--recomp-install-file=");
        string playId = CaptureArgument("--recomp-play=");

        if (installId == null && uninstallId == null && planId == null && playId == null)
        {
            return;
        }

        int exitCode = 1;
        RecompCatalog.LoadFromDisk(appInstance.configManager);

        if (playId != null)
        {
            exitCode = await PlayRecompFromCommandLine(playId, CaptureArgument("--recomp-game="), CaptureArgument("--recomp-mode=")) ? 0 : 1;
        }

        else if (planId != null)
        {
            exitCode = PrintRecompPlan(planId, CaptureArgument("--recomp-game="), CaptureArgument("--recomp-rom=")) ? 0 : 1;
        }

        else if (uninstallId != null)
        {
            exitCode = RecompInstaller.Uninstall(appInstance.configManager, uninstallId, out string failure) ? 0 : 1;
            GD.Print($"[Recomps] uninstall {uninstallId}: {(exitCode == 0 ? "done" : failure)}");
        }

        else
        {
            CatalogRecomp entry = RecompCatalog.Entries.FirstOrDefault(candidate => string.Equals(candidate.Id, installId, StringComparison.OrdinalIgnoreCase));

            if (entry == null)
            {
                GD.PrintErr($"[Recomps] {installId} is not in the catalog.");
            }

            else
            {
                exitCode = await System.Threading.Tasks.Task.Run(() => RecompInstaller.InstallAsync(appInstance, entry, installFile)) == RecompInstallResult.Installed ? 0 : 1;
                GD.Print($"[Recomps] install {installId}: {(exitCode == 0 ? "done" : "failed")}");
            }
        }

        GetTree().Quit(exitCode);
    }

    // For testing save sync: --save-sync=<part of a game name, or RomM id@system[@name]> runs the sync GillCube does before the
    // game starts, and --save-sync-after then runs the upload it does after the game ends. GillCube
    // then quits. --save-sync-recomp=<recomp id> syncs the saves of that recomp of the game instead.
    private async void RunSaveSyncIfRequested()
    {
        string gameNamePart = CaptureArgument("--save-sync=");

        if (gameNamePart == null)
        {
            return;
        }

        int exitCode = 1;
        Game game = appInstance.dataBus?.gameCache?.Values.SelectMany(games => games)
            .Where(candidate => candidate.System != null && candidate.Name?.Contains(gameNamePart, StringComparison.OrdinalIgnoreCase) == true)
            .OrderBy(candidate => candidate.Name.Length)
            .FirstOrDefault();

        // <RomM id>@<system slug>[@<name>] stands for a game the cache has not loaded.
        string[] idAndSystem = gameNamePart.Split('@');

        if (idAndSystem.Length is 2 or 3 && int.TryParse(idAndSystem[0], out int rommId))
        {
            game = new Game { Id = rommId, Name = idAndSystem.Length == 3 ? idAndSystem[2] : $"RomM game {rommId}", System = new GameSystem { Slug = idAndSystem[1] } };
        }

        if (game == null || appInstance.saveSyncManager == null)
        {
            GD.PrintErr($"[Saves] test sync: no game matches {gameNamePart}.");
        }

        else
        {
            GD.Print($"[Saves] test sync for {game.Name} ({game.System.Slug}, RomM id {game.Id})");
            DateTime sessionStart = DateTime.UtcNow;
            string recompId = CaptureArgument("--save-sync-recomp=");

            if (recompId == null)
            {
                await appInstance.saveSyncManager.SyncBeforeLaunch(game);
            }

            else
            {
                RecompCatalog.LoadFromDisk(appInstance.configManager);
                SaveSyncManager.RecompStartSync recompSync = await appInstance.saveSyncManager.SyncRecompBeforeLaunch(game, recompId);
                game = recompSync.SaveGame;

                if (recompSync.Blocked)
                {
                    GD.PrintErr("[Saves] test sync: the saves are in use");
                }
            }

            if (game == null)
            {
                GD.PrintErr($"[Saves] test sync: the saves of {recompId} don't sync.");
            }

            else if (OS.GetCmdlineUserArgs().Contains("--save-sync-after"))
            {
                await appInstance.saveSyncManager.SyncAfterExit(game, sessionStart, DateTime.UtcNow);
            }

            else if (recompId != null)
            {
                appInstance.saveSyncManager.DiscardRecompSession(recompId);
            }

            else
            {
                appInstance.saveSyncManager.DiscardSession();
            }

            GD.Print("[Saves] test sync: done");
            exitCode = 0;
        }

        // A --ui-capture run takes its picture first and quits by itself.
        if (CaptureArgument(LayoutCaptureArgumentPrefix) == null)
        {
            GetTree().Quit(exitCode);
        }
    }

    // For testing Update BIOS Files: --bios-update=<system slug> runs it for that system as the
    // menu option does. --bios-update-apply then puts the files into the folder of the system's
    // emulator, as that emulator's next launch does. GillCube then quits.
    private async void RunBiosUpdateIfRequested()
    {
        string systemSlug = CaptureArgument(BiosUpdateArgumentPrefix);

        if (systemSlug == null)
        {
            return;
        }

        int exitCode = 1;
        GameSystem system = appInstance.dataBus?.systems?.FirstOrDefault(candidate => candidate.Slug == systemSlug);

        if (system == null)
        {
            GD.PrintErr($"[Firmware] test update: no system has the slug {systemSlug}.");
        }

        else
        {
            string resultLine = await PopupHandler.UpdateBiosAsync(system);
            GD.Print($"[Firmware] test update for {systemSlug}: {resultLine ?? "did not run"}");

            if (OS.GetCmdlineUserArgs().Contains("--bios-update-apply"))
            {
                await appInstance.emulatorManager.ApplyBiosFilesWithoutLaunch(system);
            }

            exitCode = resultLine == null ? 1 : 0;
        }

        GetTree().Quit(exitCode);
    }

    public const string BiosUpdateArgumentPrefix = "--bios-update=";

    private static string CaptureArgument(string prefix)
    {
        string argument = OS.GetCmdlineUserArgs().FirstOrDefault(candidate => candidate.StartsWith(prefix));
        return argument?.Substring(prefix.Length);
    }
    private const double LayoutCaptureSettleSeconds = 8.0;
    private const double LayoutCaptureViewDelaySeconds = 4.0;

    // --ui-capture-steps=ui_down,ui_accept presses those, one after the other. =to:<text> presses down
    // until an entry that starts with the text has focus. --ui-capture-wait=<seconds> then waits.
    private async System.Threading.Tasks.Task PressCaptureSteps()
    {
        foreach (string step in (CaptureArgument("--ui-capture-steps=") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            await ToSignal(GetTree().CreateTimer(0.6), SceneTreeTimer.SignalName.Timeout);
            string wantedEntry = step.StartsWith("to:") ? step.Substring(3) : null;
            string passed = "";
            var stepTimer = System.Diagnostics.Stopwatch.StartNew();

            // The question may still be on its way.
            while (wantedEntry != null && GetViewport().GuiGetFocusOwner() is not Button { Text.Length: > 0 } && stepTimer.Elapsed.TotalSeconds < 15)
            {
                await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
            }

            long waited = stepTimer.ElapsedMilliseconds;

            for (int press = 0; press < (wantedEntry == null ? 1 : 40); press++)
            {
                string focused = (GetViewport().GuiGetFocusOwner() as Button)?.Text ?? "";

                if (wantedEntry != null && focused.StartsWith(wantedEntry))
                {
                    break;
                }

                passed += $"{focused} | ";
                string action = wantedEntry == null ? step : "ui_down";
                Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
                Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
                await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout);
            }

            GD.Print($"[Capture] step {step}, after {waited} ms: {passed}");
        }

        if (double.TryParse(CaptureArgument("--ui-capture-wait="), out double playWaitSeconds))
        {
            await ToSignal(GetTree().CreateTimer(playWaitSeconds), SceneTreeTimer.SignalName.Timeout);
        }
    }

    private async void CaptureLayoutIfRequested()
    {
        string[] userArguments = OS.GetCmdlineUserArgs();
        string captureArgument = userArguments.FirstOrDefault(argument => argument.StartsWith(LayoutCaptureArgumentPrefix));

        if (captureArgument == null)
        {
            return;
        }

        ApplyCaptureWindowSize(userArguments);

        string capturePath = captureArgument.Substring(LayoutCaptureArgumentPrefix.Length);
        string viewArgument = userArguments.FirstOrDefault(argument => argument.StartsWith(LayoutCaptureViewArgumentPrefix));
        string systemArgument = userArguments.FirstOrDefault(argument => argument.StartsWith(LayoutCaptureSystemArgumentPrefix));
        await ToSignal(GetTree().CreateTimer(LayoutCaptureViewDelaySeconds), SceneTreeTimer.SignalName.Timeout);

        if (systemArgument != null)
        {
            string systemSlug = systemArgument.Substring(LayoutCaptureSystemArgumentPrefix.Length);
            int systemIndex = GameListHandler.gameSystems.FindIndex(system => system.Slug == systemSlug);

            if (systemIndex >= 0)
            {
                systemCarousel?.SetSelectionSilently(systemIndex);
                GameListHandler.SelectSystemByIndex(systemIndex);
                await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
            }
        }

        // --ui-capture-game=<part of a name> selects the first shown game whose name contains it.
        string gameNamePart = CaptureArgument("--ui-capture-game=");
        Game gameToSelect = gameNamePart == null ? null : GameListHandler.currentlyShownGames?.FirstOrDefault(game => game.Name?.Contains(gameNamePart, StringComparison.OrdinalIgnoreCase) == true);

        if (gameNamePart != null)
        {
            GD.Print($"[Capture] game matching '{gameNamePart}': {gameToSelect?.Name ?? "none"} among {GameListHandler.currentlyShownGames?.Count ?? 0} shown.");
        }

        if (gameToSelect != null)
        {
            GameListHandler.SelectGameById(gameToSelect.Id);
            await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        }

        string detailsLayoutName = CaptureArgument(LayoutCaptureDetailsArgumentPrefix);

        if (detailsLayoutName != null)
        {
            GameListHandler.ApplyDetailsLayout(detailsLayoutName);
        }

        string gameViewName = CaptureArgument(LayoutCaptureGameViewArgumentPrefix);
        int gameViewIndex = gameViewName == null ? -1 : Array.FindIndex(ConfigManager.GameListViews, view => view.Equals(gameViewName, StringComparison.OrdinalIgnoreCase));

        if (gameViewIndex >= 0)
        {
            SetGameListView(gameViewIndex);
            ActiveGameList?.GrabFocus();
            await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        }

        switch (viewArgument?.Substring(LayoutCaptureViewArgumentPrefix.Length))
        {
            case "settings":
                SectionHandler.ShowSection(MainSceneSectionHandler.Section.Settings, false);

                if (CaptureArgument(LayoutCaptureSettingsSectionArgumentPrefix) is string settingsSection)
                {
                    SettingsHandler.ShowSettingsSection(settingsSection);
                }

                break;
            case "downloads": SectionHandler.ShowSection(MainSceneSectionHandler.Section.Downloads, false); break;
            case "start": ToggleStartMenu(); await PressCaptureSteps(); break;
            case "requests": gameRequestPanel.OpenDiscover(); break;
            case "my-requests": gameRequestPanel.OpenMyRequests(); break;
            case "requests-search":
            case "requests-detail":
            case "requests-platform":
                // --ui-capture-query=<words> is what the search types.
                gameRequestPanel.OpenDiscover();
                await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
                string requestQuery = CaptureArgument("--ui-capture-query=") ?? "chrono";

                if (viewArgument.EndsWith("search")) await gameRequestPanel.CaptureSearchAsync(requestQuery);
                else await gameRequestPanel.CaptureDetailAsync(requestQuery, viewArgument.EndsWith("platform"));

                break;
            case "confirm": PopupHandler.OnUninstallEmulatorPressed(true); break;
            case "app-update": changelogPanel.ShowUpdate("9.9.9", string.Join("\n", Enumerable.Range(1, 30).Select(line => $"- Change {line} in this version."))); break;
            case "steam-fix": SteamHandler.OfferToFixEntryAndRestartSteam(); break;
            case "menu-chord":
                IsAutomatedInputRunning = true;
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.LeftShoulder, Pressed = true });
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.RightShoulder, Pressed = true });
                break;
            case "shoulder":
                // One shoulder button alone still changes system, after the short wait.
                IsAutomatedInputRunning = true;
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.RightShoulder, Pressed = true });
                await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.RightShoulder, Pressed = false });
                break;
            case "confirm-back":
                // The question opens, then B closes it. Focus should be back on the game list.
                IsAutomatedInputRunning = true;
                PopupHandler.OnUninstallEmulatorPressed(true);
                await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
                SimulateAction("ui_cancel");
                break;
            case "delete":
            case "delete-confirmed":
                // The question before the selected game is deleted. delete-confirmed also answers it by holding A.
                IsAutomatedInputRunning = true;
                OnDeleteButtonPressed();

                if (CaptureArgument("--ui-capture-view=") == "delete-confirmed")
                {
                    await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
                    SimulateAction("ui_down");
                    await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
                    Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true });
                    await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
                    Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false });
                }

                break;
            case "bios":
                // The menu's BIOS picker.
                ToggleStartMenu();
                await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
                startMenuPanel?.ShowBiosView();
                break;
            case "join-code":
                // The join view with a code typed in. --ui-capture-code=<code> types that code
                // and presses Enter, which joins; without it, two keys and a controller step up.
                ToggleStartMenu();
                await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
                startMenuPanel?.ShowJoinCodeEntry("", "Type the host's code, or press Ctrl+V to paste it. Then press Enter.");

                if (CaptureArgument("--ui-capture-code=") is string typedCode)
                {
                    foreach (char character in typedCode)
                    {
                        Input.ParseInputEvent(new InputEventKey { Unicode = char.ToLowerInvariant(character), Pressed = true });
                    }

                    Input.ParseInputEvent(new InputEventAction { Action = "ui_accept", Pressed = true });
                    break;
                }

                Input.ParseInputEvent(new InputEventKey { Keycode = Key.Key7, Unicode = '7', Pressed = true });
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.K, Unicode = 'k', Pressed = true });
                Input.ParseInputEvent(new InputEventAction { Action = "ui_up", Pressed = true });
                break;
            case "action":
                // Presses the Play, Download or Install button for the selected game, then waits
                // --ui-capture-wait=<seconds> so an install or a launch shows in the picture.
                // --ui-capture-steps= answers the questions on the way.
                OnPlayDownloadButtonPressed();
                await PressCaptureSteps();

                break;
            case "setup-output":
                // Starts the selected game's recomp with no questions asked, as --recomp-play
                // does, waits --ui-capture-wait=<seconds> for its setup step to print, then opens
                // the readout. --ui-capture-recomp=<id> names the recomp. GillCube stops the step
                // when it quits after the picture.
                if (GameListHandler.currentlySelectedGame != null && CaptureArgument("--ui-capture-recomp=") is string captureRecompId)
                {
                    appInstance.emulatorManager.LaunchEmulatorWithGame(GameListHandler.currentlySelectedGame, captureRecompId);
                    await ToSignal(GetTree().CreateTimer(double.TryParse(CaptureArgument("--ui-capture-wait="), out double setupWaitSeconds) ? setupWaitSeconds : 10.0), SceneTreeTimer.SignalName.Timeout);
                    // The setup is an item in the downloads list; Select on it opens the readout.
                    // --ui-capture-setup=details stays on the game, and =downloads stops at the list.
                    string setupShot = CaptureArgument("--ui-capture-setup=") ?? "log";

                    if (setupShot != "details")
                    {
                        SectionHandler.ShowSection(MainSceneSectionHandler.Section.Downloads, false);
                        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
                    }

                    if (setupShot == "log")
                    {
                        Input.ParseInputEvent(new InputEventAction { Action = "Select", Pressed = true });
                    }

                    // =cancel presses the list's Cancel button and waits to show the setup stopping.
                    if (setupShot == "cancel")
                    {
                        DownloadHandler.OnCancelDownloadPressed();
                        await ToSignal(GetTree().CreateTimer(6.0), SceneTreeTimer.SignalName.Timeout);
                        GD.Print($"[Capture] after Cancel the setup is {(appInstance.emulatorManager.RecompSetupStatus == null ? "stopped" : "still running")}.");
                    }

                    await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
                }

                break;
            case "recomp-settings":
                // The selected game's recomp settings. --ui-capture-settings-group=<name> opens that
                // page with --ui-capture-settings-at=<position> in focus, and
                // --ui-capture-settings-open=<id> opens one setting's values.
                if (FindRecompWithSettings(GameListHandler.currentlySelectedGame) is RecompInstallRecord settingsRecord
                    && RecompSetup.Plan(appInstance.configManager, settingsRecord, RecompLibrary.FindCatalogEntry(settingsRecord.Id), GameListHandler.currentlySelectedGame, out _) is RecompLaunchPlan settingsPlan)
                {
                    int.TryParse(CaptureArgument("--ui-capture-settings-at="), out int settingsAt);

                    // --ui-capture-settings-pick=<id>=<value> picks a value first, as the player would.
                    if (CaptureArgument("--ui-capture-settings-pick=") is string pickText && pickText.Split('=', 2) is { Length: 2 } pickParts
                        && settingsPlan.Settings.FirstOrDefault(setting => setting.Id == pickParts[0]) is RecompSetting pickSetting)
                    {
                        RecompSettings.Pick(settingsPlan.SettingsFolder, pickSetting, pickParts[1]);
                    }

                    if (CaptureArgument("--ui-capture-settings-open=") is string openId && settingsPlan.Settings.FirstOrDefault(setting => setting.Id == openId) is RecompSetting openSetting)
                    {
                        _ = ChangeSetting(openSetting, settingsPlan.SettingsFolder);
                    }

                    else if (CaptureArgument("--ui-capture-settings-group=") is string settingsGroup)
                    {
                        _ = ShowSettingsGroup(settingsRecord.ProjectName, settingsGroup, settingsPlan, settingsAt);
                    }

                    else
                    {
                        OnRecompSettingsPressed();
                        await PressCaptureSteps();
                    }
                }

                else
                {
                    GD.PrintErr("[Capture] the selected game has no recomp with settings.");
                }

                break;
            case "recomp-play":
                // Presses Play on the selected game's recomp, named by --ui-capture-recomp=<id>, to show what it asks.
                StartRecomp(GameListHandler.currentlySelectedGame, CaptureArgument("--ui-capture-recomp="));
                await PressCaptureSteps();
                break;
            case "recomp-install":
                // Presses Install on the selected game's port, named by --ui-capture-recomp=<id>.
                if (RecompLibrary.FindCatalogEntry(CaptureArgument("--ui-capture-recomp=")) is CatalogRecomp installEntry)
                {
                    _ = InstallRecomp(GameListHandler.currentlySelectedGame, installEntry);
                    await PressCaptureSteps();
                }

                break;
            case "setup-failed":
                ShowSetupFailure(CaptureArgument("--ui-capture-text=") ?? "The build failed partway. Press Play to try again. It carries on from where it stopped.");
                break;
            case "setup-packages":
                AskAboutPackages(new EmulatorManager.PackageRequest(GameListHandler.currentlySelectedGame, "none", CaptureArgument("--ui-capture-text=") ?? "OpenCE",
                    new List<string> { "lib32-libglvnd", "lib32-nvidia-utils", "lib32-libx11", "lib32-libxext", "lib32-libxi", "lib32-libpulse" }));
                break;
            case "download":
                // Downloads the selected game whatever its button says, then waits --ui-capture-wait=<seconds>.
                DownloadHandler.DownloadGame(GameListHandler.currentlySelectedGame);

                if (double.TryParse(CaptureArgument("--ui-capture-wait="), out double downloadWaitSeconds))
                {
                    await ToSignal(GetTree().CreateTimer(downloadWaitSeconds), SceneTreeTimer.SignalName.Timeout);
                }

                break;
            case "queue":
                // Downloads the first three games shown and opens Installs.
                foreach (Game queuedGame in GameListHandler.currentlyShownGames.Take(3).ToList())
                {
                    await DownloadHandler.DownloadGameAsync(queuedGame);
                }

                SectionHandler.ShowSection(MainSceneSectionHandler.Section.Downloads, false);
                break;
            case "port-queue":
                // Installs a port for each of the first three games shown and answers its question with a yes, then opens Installs.
                foreach (Game portGame in GameListHandler.currentlyShownGames.Where(shown => shown.HasAvailableRecomp).Take(3).ToList())
                {
                    _ = InstallRecomp(portGame, portGame.AvailableRecomps[0]);
                    await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
                    GD.Print($"[Capture] the question's focus is on '{(GetViewport().GuiGetFocusOwner() as Button)?.Text}'");
                    SimulateAction("ui_accept");
                    await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
                }

                SectionHandler.ShowSection(MainSceneSectionHandler.Section.Downloads, false);
                break;
            case "jump": OpenSystemJumpPopup(); break;
            case "friends": FriendsHandler.OpenPage(); break;
            case "refresh-games":
                PopupHandler.OnRefreshCurrentSystemGamesPressed();
                await ToSignal(GetTree().CreateTimer(double.TryParse(CaptureArgument("--ui-capture-wait="), out double refreshWaitSeconds) ? refreshWaitSeconds : 1.0), SceneTreeTimer.SignalName.Timeout);
                break;
            case "feed":
                // One message of each kind, as a refresh, a download and a port setup post them.
                feed.Begin("Xbox 360", "Refreshing games...");
                feed.Post("OpenCE", "The port is ready to play", MessageKind.Done);
                feed.Post("Fable II", "Download started");
                feed.Post("Halo 3", "Download finished", MessageKind.Done);
                feed.Post("Skate 3", "The download didn't finish. Try it again.", MessageKind.Problem);
                break;
            case "get-port": OpenRecompPicker(RecompPickerPurpose.GetRecomp); break;
            case "port-report-send":
                GD.Print("[Report] sent: " + await appInstance.rommApi.AddRomNoteAsync(GameListHandler.currentlySelectedGame.Id, $"Port report: Test, {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                    PortReportText(new InstalledRecomp { Id = "test-kit", ReleaseTag = "v0" }, "test", "sent by a test run"), new[] { "rombox-port-report", "test", "test-kit" }));
                break;
            case "port-launcher":
                UpdateRecompMenuOptions();
                GD.Print($"[Capture] launcher button: {(portLauncherButton.Visible ? portLauncherButton.Text : "none")}");
                OnPortLauncherPressed();
                break;
            case "app-report": OnReportProblemPressed(); break;
            case "app-report-file":
                // Writes the report on GillCube to a file and reads nothing else.
                GD.Print("[Report] saved: " + AppReport.Save(AppReport.Build(appInstance.configManager, "crash", GameListHandler.currentlySelectedGame, "test", "made by a test run")));
                break;
            case "map-controller": await MapPretendControllerAsync(); break;
            case "text-prompt": _ = overlays.PromptAsync("Details", CaptureArgument("--ui-capture-text=") ?? ""); break;
            case "title-update":
                // Gets the selected game's title update, as a port that lacks it does.
                GD.Print("[Capture] title update started: " + await DownloadHandler.DownloadTitleUpdateAsync(GameListHandler.currentlySelectedGame, inPlace => GD.Print("[Capture] title update in place: " + inPlace)));
                await ToSignal(GetTree().CreateTimer(8), SceneTreeTimer.SignalName.Timeout);
                break;
            case "port-replies":
            case "port-replies-list":
            {
                var sample = PortReplies.Read("""{"replies":[{"report":12,"for":"x","game":"Forza Motorsport 4","state":"fixed","text":"The setup stopped because a download it needs had moved. Update the port and set it up again.","at":"2026-12-30T04:32:00Z"},{"report":10,"for":"x","game":"Crimson Skies: High Road To Revenge","state":"question","text":"Do the menus skip with the stick, the D-pad, or both?","at":"2026-12-30T04:40:00Z"},{"report":9,"for":"y","game":"Someone else's","state":"fixed","text":"x","at":"2026-12-30T04:40:00Z"}]}""", "x");
                ShowPortReplies(sample, CaptureArgument("--ui-capture-view=") == "port-replies" ? sample : new List<PortReply>());
                if (CaptureArgument("--ui-capture-view=") == "port-replies-list") { OnPortRepliesPressed(); }
                break;
            }

            case "port-report": _ = overlays.ChooseAsync("Report on " + (CaptureArgument("--ui-capture-text=") ?? "OpenCE"), PortReportKinds.Select(kind => kind.Label).ToList()); break;
            case "carousel": CaptureGameListView(0, 3); break;
            case "glyphs": SimulateControllerInput(); break;
            case "next-system":
                Input.ParseInputEvent(new InputEventAction { Action = "CylceSystemUp", Pressed = true });
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Input.ParseInputEvent(new InputEventAction { Action = "CylceSystemUp", Pressed = false });
                break;
            case "grid": CaptureGameListView(1, 9); break;
            case "list": CaptureGameListView(2, 6); break;
        }

        if (userArguments.Contains(LayoutCaptureControllerArgument))
        {
            SimulateControllerInput();
        }

        // --ui-capture-hold=A or =Start holds that controller button past the hold time, as a player does.
        // With --ui-capture-tap it is let go at once.
        if (Enum.TryParse(CaptureArgument("--ui-capture-hold="), out JoyButton heldButton))
        {
            IsAutomatedInputRunning = true;
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = heldButton, Pressed = true, Device = 0 });
            await ToSignal(GetTree().CreateTimer(userArguments.Contains("--ui-capture-tap") ? 0.1 : 0.8), SceneTreeTimer.SignalName.Timeout);
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = heldButton, Pressed = false, Device = 0 });
            await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        }

        // --ui-capture-presses=ui_down,ui_accept presses those input actions in order, a moment apart.
        // pad-X is the controller's own button.
        if (CaptureArgument("--ui-capture-presses=") is string presses)
        {
            IsAutomatedInputRunning = true;

            foreach (string action in presses.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);

                if (action.Trim().StartsWith("pad-") && Enum.TryParse(action.Trim().Substring(4), out JoyButton padButton))
                {
                    Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = padButton, Pressed = true, Device = 0 });
                    Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = padButton, Pressed = false, Device = 0 });
                    await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
                }

                else
                {
                    SimulateAction(action.Trim());
                }

                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Control focusNow = GetViewport().GuiGetFocusOwner();
                GD.Print($"[Capture] {action.Trim()} -> {focusNow?.GetType().Name} '{(focusNow as Button)?.Text}'");
            }

            await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
            Control focusOwner = GetViewport().GuiGetFocusOwner();
            GD.Print($"[Capture] after presses focus is on {focusOwner?.GetType().Name} '{(focusOwner as Button)?.Text}' at {focusOwner?.GetPath()}");
        }

        // --ui-capture-mouse=600,700 moves the mouse to that point of the window, to show what hovering does.
        if (CaptureArgument("--ui-capture-mouse=")?.Split(',') is [string mouseX, string mouseY])
        {
            var point = new Vector2(float.Parse(mouseX, System.Globalization.CultureInfo.InvariantCulture), float.Parse(mouseY, System.Globalization.CultureInfo.InvariantCulture));
            GetViewport().PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, false);
            GD.Print($"[Capture] the mouse is over {GetViewport().GuiGetHoveredControl()?.GetType().Name}");
        }

        await CaptureLookTour();

        await ToSignal(GetTree().CreateTimer(LayoutCaptureSettleSeconds - LayoutCaptureViewDelaySeconds), SceneTreeTimer.SignalName.Timeout);
        // Low-processor mode (Simple style) draws nothing while the screen is still, so ask for a frame.
        QueueRedraw();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

        Image capturedFrame = GetViewport().GetTexture().GetImage();
        Error saveResult = capturedFrame.SavePng(capturePath);
        string openPanel = panelStack.TopPanel?.Name ?? overlays.Top?.GetType().Name ?? "none";
        string cardSizes = ActiveGameList == null ? "none" : string.Join(" ", ActiveGameList.BoundCards.Values.Select(card => $"{card.Size.X:0}x{card.Size.Y:0}").Distinct());
        GD.Print($"[Layout] card sizes {cardSizes}");
        GD.Print($"[Layout] captured {capturedFrame.GetWidth()}x{capturedFrame.GetHeight()} (canvas {GetViewportRect().Size}, carousel {gameList?.Size}, details {detailsPanel?.Size}, open panel {openPanel}, section {SectionHandler?.CurrentSection}) to {capturePath}: {saveResult}");
        GetTree().Quit();
    }

    private bool ClosesTopPanelFromOutside(Vector2 canvasPosition)
    {
        UiPanel topPanel = panelStack.TopPanel;

        if (topPanel == null || !topPanel.CloseOnOutsidePress || topPanel.State != UiPanel.PanelState.Open || !topPanel.IsOutsideContent(canvasPosition))
        {
            return false;
        }

        topPanel.Close();
        gameList?.GrabFocus();
        return true;
    }

    private static void SimulateAction(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest)
        {
            SimulateAction("Back");
        }

        if (what == NotificationApplicationFocusIn)
        {
            RefreshRecomps();
            RefreshRecompCatalog();
        }

        if (what == NotificationApplicationResumed && GameListHandler?.currentlySelectedGame != null)
        {
            GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame);
        }
    }

    private static void SimulateControllerInput()
    {
        Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.Misc1, Pressed = true, Device = 0 });
        Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.Misc1, Pressed = false, Device = 0 });
    }

    private void CaptureGameListView(int viewIndex, int selectedIndex)
    {
        SetGameListView(viewIndex);
        ActiveGameList?.GrabFocus();
        ActiveGameList?.SelectIndex(selectedIndex, true);
    }

    private void OnSavesNotFetched(Game game)
    {
        feed.Post(game.Name, "GillCube couldn't get your saves from the server, so your newest save may be missing", MessageKind.Problem);
    }

    private void OnSavesNotUploaded(Game game)
    {
        feed.Post(game.Name, "GillCube couldn't upload your saves. They're safe on this device and go up later", MessageKind.Problem);
    }

    private void OnSaveNotMatched(Game game)
    {
        feed.Post(game.Name, "GillCube couldn't tell which PSP save on the server is for this game", MessageKind.Problem);
    }

    public override void _ExitTree()
    {
        if (appInstance == null)
        {
            return;
        }

        FriendsHandler?.SayGoodbye();

        if (appInstance.saveSyncManager != null)
        {
            appInstance.saveSyncManager.SaveNotMatched -= OnSaveNotMatched;
            appInstance.saveSyncManager.SavesNotFetched -= OnSavesNotFetched;
            appInstance.saveSyncManager.SavesNotUploaded -= OnSavesNotUploaded;
        }

        if (appInstance.downloadManager != null && DownloadHandler != null)
        {
            appInstance.downloadManager.DownloadCompleted -= DownloadHandler.OnDownloadCompleted;
            appInstance.downloadManager.DownloadProgressUpdated -= DownloadHandler.OnDownloadProgress;
            appInstance.downloadManager.DownloadFailed -= DownloadHandler.OnDownloadFailed;
            appInstance.downloadManager.QueueChanged -= OnDownloadQueueChanged;
        }

        if (appInstance.emulatorManager != null)
        {
            appInstance.emulatorManager.EmulatorInstallationCompleted -= OnEmulatorInstallationCompleted;
            appInstance.emulatorManager.EmulatorLaunchStateChanged -= OnEmulatorLaunchStateChanged;
        }

        GameListHandler?.Detach();
        NetplayHandler?.Detach();
        UpdaterHandler?.Detach();
    }

    private async void OfferControllerLayerOnceTheInterfaceHasSettled()
    {
        await ToSignal(GetTree().CreateTimer(ControllerLayerOfferDelaySeconds), "timeout");

        // The controller question waits until the Steam offer is answered; see MainSceneSteamHandler.
        if (!SteamHandler.OfferIfUseful())
        {
            InputHandler.OfferControllerLayerIfNotYetAsked();
        }
    }

    public void ApplyTheme()
    {
        if (TryResolveThemeColors(out var colors))
        {
            ArtBackground.WallpaperPath = appInstance.configManager.AppWallpaper;
            Appearance.Apply(ActiveStyleName, ActiveBackgroundName, colors, panelLuminosityFloor);
            GameListHandler?.ShowFanArt();
            GameListHandler?.ShowCoverWall();
        }
    }

    private bool TryResolveThemeColors(out (Color Bg, Color Primary, Color Secondary, Color Panel) colors)
    {
        string currentTheme = ActiveThemeName;

        if (ConfigManager.IsSystemTheme(currentTheme))
        {
            var derived = SystemPalette.FromSystem(CurrentGameSystem);
            if (derived.HasValue)
            {
                colors = derived.Value;
                return true;
            }
            return ConfigManager.Themes.TryGetValue(ConfigManager.DefaultThemeName, out colors);
        }

        return ConfigManager.Themes.TryGetValue(currentTheme, out colors);
    }

    private GameSystem CurrentGameSystem
    {
        get
        {
            var systems = GameListHandler?.gameSystems;
            int index = GameListHandler?.currentGameSystemIndex ?? -1;
            if (systems == null || index < 0 || index >= systems.Count) return null;
            return systems[index];
        }
    }

    private void OnReleasePickerClosed()
    {
        if (GameListHandler.currentlySelectedGame != null)
        {
            GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame);
        }

        // The pick can open a question at once, such as whether to set a recomp up. The picker
        // finishes closing after that, and the question keeps the focus.
        if (!overlays.HasOverlay)
        {
            gameList?.GrabFocus();
        }
    }

    private void OnEmulatorInstallationCompleted(string emulatorName, bool wasSuccessful)
    {
        if (GameListHandler.currentlySelectedGame != null)
        {
            GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame);
        }
    }

    public async void OpenReleasePicker(string emulatorName)
    {
        if (releasePickerPopup == null) return;

        releasePickerPopup.ShowLoading(emulatorName);
        releasePickerPopup.Open();

        var releases = await appInstance.emulatorManager.GetAvailableReleases(emulatorName);

        if (!releasePickerPopup.IsOpen) return;

        if (releases.Count == 0)
        {
            releasePickerPopup.ShowError("No releases found. Check your connection and try again.");
            return;
        }

        releasePickerPopup.Populate(emulatorName, releases, appInstance.emulatorManager.GetInstalledVersion(emulatorName));
    }

    private void OnEmulatorReleaseChosen(int index)
    {
        if (releasePickerPopup == null || index < 0 || index >= releasePickerPopup.Releases.Count) return;

        var chosenRelease = releasePickerPopup.Releases[index];
        string emulatorName = releasePickerPopup.EmulatorName;
        releasePickerPopup.Close();

        _ = appInstance.emulatorManager.InstallEmulator(emulatorName, chosenRelease);
    }

    public bool IsBrowsingCollections { get; private set; }

    public bool HasCollections => appInstance.dataBus.collectionSystems != null && appInstance.dataBus.collectionSystems.Count > 0;

    public void ToggleBrowseMode()
    {
        if (!HasCollections && !IsBrowsingCollections)
        {
            return;
        }

        IsBrowsingCollections = !IsBrowsingCollections;
        GameListHandler.currentGameSystemIndex = -1;
        GetCache();
        GameListHandler.SelectSystemByIndex(0);

        GD.Print($"[Browse] mode={(IsBrowsingCollections ? "collections" : "systems")} entries={GameListHandler.gameSystems?.Count ?? -1} index={GameListHandler.currentGameSystemIndex}");
    }

    // Draws the library again after its games or consoles changed, and stays on the console and
    // game that were showing when they are still there.
    public void ShowLibraryAgain()
    {
        List<GameSystem> listed = GameListHandler.gameSystems;
        int shownIndex = GameListHandler.currentGameSystemIndex;
        GameSystem shown = listed != null && shownIndex >= 0 && shownIndex < listed.Count ? listed[shownIndex] : null;

        if (IsBrowsingCollections && !HasCollections)
        {
            IsBrowsingCollections = false;
        }

        GameListHandler.currentGameSystemIndex = -1;
        GetCache();

        // A collection's id is its place in the list, which can move. Its slug stays.
        int index = shown == null ? -1 : GameListHandler.gameSystems.FindIndex(system =>
            system.IsCollection == shown.IsCollection && (shown.IsCollection ? system.Slug == shown.Slug : system.Id == shown.Id));

        if (index < 0)
        {
            GameListHandler.SelectSystemByIndex(0);
            return;
        }

        GameListHandler.currentGameSystemIndex = index;
        systemCarousel?.SetSelectionSilently(index);
        UpdateHeaderLabel();
        GameListHandler.ApplyFiltersAndRefresh();
        GameListHandler.ShowSelectedGameAgain();
    }

    public void GetCache()
    {
        RecompLibrary.Merge(appInstance);

        if (IsBrowsingCollections)
        {
            GameListHandler.gameSystems = appInstance.dataBus.collectionSystems;
            GameListHandler.games = appInstance.dataBus.gameCache;

            if (systemCarousel != null)
            {
                systemCarousel.Populate(GameListHandler.gameSystems, GameListHandler.currentGameSystemIndex >= 0 ? GameListHandler.currentGameSystemIndex : 0);
            }

            return;
        }

        GameListHandler.gameSystems = FilterSystemsForNetplayHost(SystemsToList(out bool listsEveryGame));
        GameListHandler.listsEveryGame = listsEveryGame;

        GameListHandler.games = appInstance.dataBus.gameCache;
        if (systemCarousel != null)
        {
            systemCarousel.Populate(GameListHandler.gameSystems, GameListHandler.currentGameSystemIndex >= 0 ? GameListHandler.currentGameSystemIndex : 0);
        }
    }

    // The consoles GillCube can play, and each console with no emulator that has a game with a
    // recomp. Show All Systems lists every console and every game. So does a library where this
    // would leave nothing to show.
    private List<GameSystem> SystemsToList(out bool listsEveryGame)
    {
        List<GameSystem> everySystem = appInstance.dataBus.systems;
        listsEveryGame = true;

        if (appInstance.configManager.ShowAllSystems)
        {
            return everySystem;
        }

        List<GameSystem> listed = everySystem
            .Where(system => appInstance.emulatorManager.HasEmulatorFor(system.Slug) || HasGameWithRecomp(system))
            .ToList();

        if (listed.Count == 0)
        {
            return everySystem;
        }

        listsEveryGame = false;
        return listed;
    }

    private bool HasGameWithRecomp(GameSystem system)
    {
        return appInstance.dataBus.gameCache != null
            && appInstance.dataBus.gameCache.TryGetValue(system.Id, out List<Game> systemGames)
            && systemGames != null
            && systemGames.Any(game => game.HasRecomp);
    }

    private List<GameSystem> FilterSystemsForNetplayHost(List<GameSystem> candidateSystems)
    {
        if (appInstance.netplayLobby == null || !appInstance.netplayLobby.IsInLobby || appInstance.netplayManager == null)
        {
            return candidateSystems;
        }

        // A lobby streams the host's screen, so every system can be played in one.
        return candidateSystems;
    }

    public void SelectSystemFromCarousel(int systemIndex)
    {
        systemCarousel?.SetSelectionSilently(systemIndex);
        GameListHandler.SelectSystemByIndex(systemIndex);
    }

    public void RefreshBrowseSourceForLobby()
    {
        GameListHandler.currentGameSystemIndex = -1;
        GetCache();
        GameListHandler.SelectSystemByIndex(0);
    }

    public void SetupFooterUI()
    {
        SetupButton(actionBtn, "Select", "Play");
        if (actionBtn != null) actionBtn.Pressed += OnPlayDownloadButtonPressed;

        SetupButton(deleteBtn, "DeleteGame", "Delete");
        if (deleteBtn != null) deleteBtn.Pressed += OnDeleteButtonPressed;

        SetupButton(settingsSelectBtn, "Select", "Select");
        if (settingsSelectBtn != null) settingsSelectBtn.Pressed += () => SimulateAction("Select");

        SetupButton(settingsBackBtn, "Back", "Back");
        if (settingsBackBtn != null) settingsBackBtn.Pressed += SettingsHandler.ToggleSettingsMenu;

        SetupButton(optionsBtn, "ToggleSettings", "Options");
        if (optionsBtn != null) optionsBtn.Pressed += ToggleStartMenu;

        SetupButton(filterInstalledGamesBtn, "ToggleInstalled", "All Games");
        if (filterInstalledGamesBtn != null) filterInstalledGamesBtn.Pressed += OnFilterInstalledGamesPressed;

        SetupButton(toggleDownloadsBtn, "ToggleDownloadsPage", "Installs");
        if (toggleDownloadsBtn != null) toggleDownloadsBtn.Pressed += DownloadHandler.SwapLists;

        SetupButton(downloadsToggleDownloadsBtn, "ToggleDownloadsPage", "Games");
        if (downloadsToggleDownloadsBtn != null) downloadsToggleDownloadsBtn.Pressed += DownloadHandler.SwapLists;

        SetupButton(navHintBtn, "MoveUp", "Navigate");
        if (navHintBtn != null) navHintBtn.Disabled = true;

        AddLobbyChangeGameButton();
        AddSwitchSystemHint();
        AddMoveButtons();
        AddBuildLogButton();

        SetupButton(cancelDownloadBtn, "CancelDownload", "Cancel");
        if (cancelDownloadBtn != null) cancelDownloadBtn.Pressed += DownloadHandler.OnCancelDownloadPressed;
    }

    public Button lobbyChangeGameBtn;

    private void AddLobbyChangeGameButton()
    {
        var holder = (Control)filterInstalledGamesBtn.GetParent().Duplicate((int)DuplicateFlags.UseInstantiation);
        holder.Name = "LobbyChangeGameContainer";
        filterInstalledGamesBtn.GetParent().AddSibling(holder);
        lobbyChangeGameBtn = holder.GetChildren().OfType<Button>().First();
        SetupButton(lobbyChangeGameBtn, "Back", "Change Game");
        lobbyChangeGameBtn.Pressed += () => NetplayHandler?.HandleLobbyBackPressed();
        holder.Visible = false;
    }

    // In a lobby the footer names what the lobby's own buttons do.
    public void ShowLobbyFooter(bool isInLobby)
    {
        MainSceneGameListHandler.SetFooterButtonVisible(toggleDownloadsBtn, !isInLobby);
        MainSceneGameListHandler.SetFooterButtonVisible(optionsBtn, !isInLobby);

        if (GameListHandler?.currentlySelectedGame != null)
        {
            GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame);
        }
    }

    // The shoulder buttons change system. Their glyphs sit beside the header's arrows while a controller
    // is in use: the footer has no room for one more prompt at 1080p.
    private const float SwitchSystemHintInset = 56.0f;

    private Button[] switchSystemHints = System.Array.Empty<Button>();

    private void AddSwitchSystemHint()
    {
        Control header = systemCarousel?.GetParent()?.GetParent() as Control;
        if (header == null) return;

        switchSystemHints = new[] { SwitchSystemGlyph(PadInput.LB, false), SwitchSystemGlyph(PadInput.RB, true) };

        foreach (Button hint in switchSystemHints)
        {
            header.AddChild(hint);
        }
    }

    private static Button SwitchSystemGlyph(PadInput input, bool atRight)
    {
        var hint = new Button
        {
            Name = atRight ? "NextSystemHint" : "PreviousSystemHint",
            ThemeTypeVariation = "FlatButton",
            FocusMode = FocusModeEnum.None,
            MouseFilter = MouseFilterEnum.Ignore,
            Disabled = true
        };
        hint.AddThemeConstantOverride("icon_max_width", 40);
        ControllerGlyph.ApplyGroup(hint, input);
        hint.SetAnchorsAndOffsetsPreset(atRight ? LayoutPreset.CenterRight : LayoutPreset.CenterLeft, LayoutPresetMode.KeepSize);
        hint.GrowHorizontal = atRight ? GrowDirection.Begin : GrowDirection.End;
        hint.GrowVertical = GrowDirection.Both;
        hint.Position += new Vector2(atRight ? -SwitchSystemHintInset : SwitchSystemHintInset, 0);
        return hint;
    }

    private void SetupButton(Button btn, string iconPath, string defaultText)
    {
        if (btn == null) return;
        btn.Text = defaultText;
        btn.ThemeTypeVariation = "FlatButton";
        ControllerGlyph.Apply(btn, iconPath);
    }

    private void ToggleStartMenu()
    {
        if (settingsMenuContainer != null && settingsMenuContainer.IsOpen)
        {
            SettingsHandler.ToggleSettingsMenu();
            return;
        }

        if (startMenuPanel == null) return;

        if (startMenuPanel.IsOpen)
        {
            startMenuPanel.Close();
        }
        else if (downloadsListContainer == null || !downloadsListContainer.IsOpen)
        {
            startMenuPanel.ShowMenuView();
            PopupHandler.RefreshEmulatorMenuOptions();
            startMenuPanel.Open();
        }
    }

    // The shoulder buttons and triggers change system the moment they go down, so a press waits
    // a tenth of a second to see whether its partner follows.
    private const double ChordWindowSeconds = 0.1;

    // LB with RB opens the menu.
    private void AddChords()
    {
        ChordWatcher chords = new ChordWatcher { Window = ChordWindowSeconds, HoldsBackSingles = true, Enabled = ChordsAreAvailable };
        AddChild(chords);
        chords.Add(ToggleStartMenu, Key.F4, PadInput.LB, PadInput.RB);
    }

    private bool ChordsAreAvailable()
    {
        if (SectionHandler.IsTransitioning || ShouldFrontendIgnoreInput())
        {
            return false;
        }

        return !InputHandler.isListeningForControllerAssignment && !InputHandler.isListeningForEmulatorCloseHotkeys && !InputHandler.isListeningForInput;
    }

    private void OnFilterInstalledGamesPressed()
    {
        if (NetplayHandler is { IsLobbyVisible: true, IsBrowsingForLobbyGame: false })
        {
            return;
        }

        if (GameListHandler.IsFilterTransitioning) return;

        GameListHandler.showOnlyInstalledGames = !GameListHandler.showOnlyInstalledGames;
        if (filterInstalledGamesBtn != null)
        {
            filterInstalledGamesBtn.Text = GameListHandler.showOnlyInstalledGames ? "Installed" : "All Games";
        }
        GameListHandler.ApplyFiltersWithFade();
    }

    private void CreateGameListViews()
    {
        if (gameList is not GameListView carouselView)
        {
            return;
        }

        gameListViews.Add(carouselView);

        foreach (GameListView extraView in new GameListView[] { new GameGridView { Name = "GameGrid" }, new GameTextListView { Name = "GameTextList" } })
        {
            extraView.SizeFlagsHorizontal = carouselView.SizeFlagsHorizontal;
            extraView.SizeFlagsVertical = carouselView.SizeFlagsVertical;
            extraView.Visible = false;
            carouselView.AddSibling(extraView);
            gameListViews.Add(extraView);
        }
    }

    public void SetGameListView(int viewIndex)
    {
        if (viewIndex < 0 || viewIndex >= gameListViews.Count || gameListViews[viewIndex] == gameList)
        {
            return;
        }

        GameListView previousView = ActiveGameList;
        bool hadFocus = previousView != null && previousView.HasFocus();

        if (previousView != null)
        {
            previousView.ReloadItems(0, 0);
            previousView.Visible = false;
        }

        GameListView nextView = gameListViews[viewIndex];
        nextView.Visible = true;
        gameList = nextView;

        if (GameListHandler.currentlyShownGames != null)
        {
            GameListHandler.RefreshGameList();
        }

        if (hadFocus)
        {
            nextView.GrabFocus();
        }
    }

    private void OnPlayDownloadButtonPressed()
    {
        if (NetplayHandler != null && NetplayHandler.HandleGameConfirmedInLobby())
        {
            return;
        }

        if (GameListHandler.currentlySelectedGame == null) return;

        var gameAction = GameListHandler.ResolveGameAction(GameListHandler.currentlySelectedGame);

        if (gameAction.Disabled) return;

        if (NeedsVersionChoice(GameListHandler.currentlySelectedGame, gameAction))
        {
            PlayAfterVersionQuestion(GameListHandler.currentlySelectedGame);
            return;
        }

        switch (gameAction.Kind)
        {
            case GameActionKind.InstallEmulator:
                _ = InstallHandler.InstallEmulatorAndGameAsync(GameListHandler.currentlySelectedGame, gameAction.EmulatorName);
                return;

            case GameActionKind.DownloadGame:
                DownloadHandler.DownloadGame(GameListHandler.currentlySelectedGame);
                return;

            case GameActionKind.InstallPcGame:
                if (appInstance.Library.Has(LibraryFeatures.Downloads))
                {
                    DownloadHandler.DownloadGame(GameListHandler.currentlySelectedGame);
                }

                else
                {
                    DownloadHandler.InstallLocalPcGame(GameListHandler.currentlySelectedGame);
                }

                return;

            case GameActionKind.LaunchGame:
                PlayAfterUpdateQuestion(GameListHandler.currentlySelectedGame, gameAction.RecompId, gameAction.EmulatorName);
                return;

            case GameActionKind.ChoosePlayWith:
                OpenRecompPicker(RecompPickerPurpose.PlayWith);
                return;

            case GameActionKind.InstallRecomp:
                InstallPickedRecomp(GameListHandler.currentlySelectedGame, gameAction.RecompId);
                return;

            case GameActionKind.GetRecomp:
                OpenRecompPicker(RecompPickerPurpose.GetRecomp);
                return;
        }
    }

    // Request a Game shows once there is a request server and a login for it. With no address in
    // Settings, the RomM server is asked for one, and the entry appears when it answers.
    private async void UpdateRequestGameMenuOption()
    {
        ConfigManager config = appInstance.configManager;
        startMenuPanel.requestGameButton.Visible = GameRequestsClient.IsConfigured(config);
        await GameRequestsClient.DiscoverAsync(config);

        if (IsInstanceValid(startMenuPanel) && IsInstanceValid(startMenuPanel.requestGameButton))
        {
            startMenuPanel.requestGameButton.Visible = GameRequestsClient.IsConfigured(config);
        }
    }

    private void OnRequestGamePressed()
    {
        startMenuPanel?.Close();
        gameRequestPanel.OpenDiscover();
    }

    // A RomM game's cover already on this machine, by its RomM id. A local library numbers its
    // games differently, so it has none to offer.
    private async System.Threading.Tasks.Task<string> LibraryCoverPathAsync(long rommId)
    {
        if (appInstance.configManager.LibrarySource != LibrarySources.RomM || rommId <= 0 || rommId > int.MaxValue)
        {
            return null;
        }

        string coverPath = GameListHandler?.ResolveExistingCoverPath((int)rommId);
        Game game = coverPath != null ? null : appInstance.dataBus?.gameCache?.Values
            .Where(games => games != null).SelectMany(games => games).FirstOrDefault(candidate => candidate.Id == rommId);

        if (game == null)
        {
            return coverPath;
        }

        // The game's console hasn't been opened on this device yet, so its cover isn't here.
        appInstance.assetManager.RequestGameAssets(game);

        for (int check = 0; check < LibraryCoverChecks && coverPath == null; check++)
        {
            await ToSignal(GetTree().CreateTimer(0.25), SceneTreeTimer.SignalName.Timeout);
            coverPath = GameListHandler?.ResolveExistingCoverPath(game.Id);
        }

        return coverPath;
    }

    private const int LibraryCoverChecks = 60;

    private void UpdateRecompMenuOptions()
    {
        bool portsOffered = !OS.HasFeature("android") && ServerRecomps.AreOffered(appInstance?.configManager);

        if (startMenuPanel.refreshRecompsButton != null)
        {
            startMenuPanel.refreshRecompsButton.Visible = portsOffered;
        }

        if (portRepliesButton != null)
        {
            portRepliesButton.Visible = portsOffered && portReplies.Count > 0;
        }

        Game selectedGame = GameListHandler?.currentlySelectedGame;

        startMenuPanel.getRecompButton.Visible = selectedGame != null && RecompChoicesToGet(selectedGame).Count > 0;

        if (startMenuPanel.playWithButton != null)
        {
            startMenuPanel.playWithButton.Visible = selectedGame != null && selectedGame.HasRecomp && PlayWithOptionsFor(selectedGame).Count > 1;
        }

        if (startMenuPanel.removeRecompButton != null)
        {
            startMenuPanel.removeRecompButton.Visible = selectedGame != null && selectedGame.HasInstalledRecomp;
        }

        if (startMenuPanel.recompSettingsButton != null)
        {
            startMenuPanel.recompSettingsButton.Visible = FindRecompWithSettings(selectedGame) != null;
        }

        if (portLauncherButton != null)
        {
            EmulatorManager emulators = appInstance.emulatorManager;
            List<RecompLaunchPlan> launchers = PortLaunchersOf(selectedGame);
            portLauncherButton.Visible = launchers.Count > 0;
            portLauncherButton.Disabled = emulators.IsEmulatorLaunching || emulators.IsEmulatorRunning;
            portLauncherButton.Text = launchers.Count == 1 ? $"Launch {LauncherLabel(launchers[0])}" : "Launch Port Launcher";
        }

        if (reportRecompButton != null)
        {
            reportRecompButton.Visible = selectedGame != null && selectedGame.HasInstalledRecomp;
        }
    }

    private Button portLauncherButton;

    private static string LauncherLabel(RecompLaunchPlan plan) => WithNote(plan.LauncherName, plan.LauncherNeedsMouse ? "Needs a Mouse" : null);

    // The installed ports of a game that have a launcher of their own, ready to open. A port that is
    // being built or replaced is left out.
    private List<RecompLaunchPlan> PortLaunchersOf(Game game)
    {
        var plans = new List<RecompLaunchPlan>();

        foreach (InstalledRecomp installed in game?.InstalledRecomps ?? new List<InstalledRecomp>())
        {
            RecompInstallRecord record = installed.InstalledByGillCube ? RecompInstaller.ReadRecord(appInstance.configManager, installed.Id) : null;

            if (record != null && !recompsBeingInstalled.Contains(record.Id) && !appInstance.emulatorManager.IsRecompBuildInLine(record.Id)
                && RecompSetup.Plan(appInstance.configManager, record, RecompLibrary.FindCatalogEntry(record.Id), game, out _) is { Launcher: not null } plan)
            {
                plans.Add(plan);
            }
        }

        return plans;
    }

    private async void OnPortLauncherPressed()
    {
        Game game = GameListHandler?.currentlySelectedGame;
        List<RecompLaunchPlan> launchers = PortLaunchersOf(game);

        if (launchers.Count == 0)
        {
            return;
        }

        startMenuPanel?.Close();
        int pick = launchers.Count == 1 ? 0 : await overlays.ChooseAsync("Launch Port Launcher", launchers.Select(LauncherLabel).ToList());

        if (pick < 0)
        {
            return;
        }

        gameStartedAsRecomp = game;
        recompStartedWithGame = launchers[pick].Record.Id;
        appInstance.emulatorManager.LaunchEmulatorWithGame(game, launchers[pick].Record.Id, openLauncher: true);
    }

    // A port that runs is neither updated nor removed.
    private bool IsPortRunning(string recompId, string name)
    {
        if (!string.Equals(appInstance.emulatorManager.ActiveRecompId, recompId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        feed.Post(name, "The port is running. Close it first.", MessageKind.Problem);
        return true;
    }

    private Button reportRecompButton;

    // What a player can say about a port. The first word of each pair goes into the report.
    private static readonly (string Kind, string Label)[] PortReportKinds =
    {
        ("plays-well", "Plays Well"),
        ("setup-failed", "Setup Failed"),
        ("no-start", "Won't Start"),
        ("crash", "Crashes or Freezes"),
        ("graphics", "Graphics Problem"),
        ("slow", "Slow or Stuttering"),
        ("sound", "Sound Problem"),
        ("controller", "Controller Problem"),
        ("saves", "Save Problem"),
        ("other", "Something Else")
    };

    // Report on a port: which port, what kind of report, then optional typed details. The report is
    // saved as a private note on the game on the player's own server.
    private async void OnReportRecompPressed()
    {
        Game game = GameListHandler?.currentlySelectedGame;
        List<InstalledRecomp> ports = game?.InstalledRecomps?.ToList() ?? new List<InstalledRecomp>();

        if (ports.Count == 0)
        {
            return;
        }

        startMenuPanel?.Close();

        InstalledRecomp port = ports[0];

        if (ports.Count > 1)
        {
            int which = await overlays.ChooseAsync("Report on Which Port?", ports.Select(recomp => recomp.ProjectName).ToList());

            if (which < 0)
            {
                return;
            }

            port = ports[which];
        }

        int kindIndex = await overlays.ChooseAsync($"Report on {port.ProjectName}", PortReportKinds.Select(kind => kind.Label).ToList());

        if (kindIndex < 0)
        {
            return;
        }

        (string kind, string label) = PortReportKinds[kindIndex];
        string details = await AskForReportDetailsAsync(label);

        if (details == null)
        {
            return;
        }

        bool sent = await appInstance.rommApi.AddRomNoteAsync(game.Id, $"Port report: {label}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}", PortReportText(port, kind, details), new[] { "rombox-port-report", kind, port.Id });
        feed.Post(port.ProjectName, sent ? "Report sent" : "The report couldn't be sent. Try it again.", sent ? MessageKind.Done : MessageKind.Problem);
    }

    // Done in the text box sends the report. Cancel there comes back to this choice. Null means
    // the player changed their mind.
    private async System.Threading.Tasks.Task<string> AskForReportDetailsAsync(string label, string body = null)
    {
        while (true)
        {
            int next = await overlays.ChooseAsync(label, new List<string> { "Send", "Add Details" }, body);

            if (next <= 0)
            {
                return next == 0 ? "" : null;
            }

            string typed = await overlays.PromptAsync("Details");

            if (typed != null)
            {
                return typed;
            }
        }
    }

    // A report about GillCube itself. A server that offers ports has someone who reads reports, and
    // gets it as a private note. Everyone else is taken to GillCube's issue page.
    private async void OnReportProblemPressed()
    {
        startMenuPanel?.Close();

        int kindIndex = await overlays.ChooseAsync("Report a Problem", AppReport.Kinds.Select(kind => kind.Label).ToList());

        if (kindIndex < 0)
        {
            return;
        }

        (string kind, string label) = AppReport.Kinds[kindIndex];
        Game selected = GameListHandler?.currentlySelectedGame;
        string emulator = selected == null ? "" : appInstance.emulatorManager.GetMappedEmulator(selected.PlatformSlug) ?? "none";

        // RomM keeps notes on games only, so the report goes on the selected game, or on any game.
        Game noteGame = !ServerRecomps.AreOffered(appInstance.configManager) ? null
            : selected is { Id: > 0 } ? selected
            : GameListHandler?.games?.Values.Where(list => list != null).SelectMany(list => list).FirstOrDefault(game => game.Id > 0);

        if (noteGame == null)
        {
            await ReportOnGitHubAsync(kind, label, selected, emulator);
            return;
        }

        string details = await AskForReportDetailsAsync(label, "GillCube's log is sent with the report. The person who runs your server can read it.");

        if (details == null)
        {
            return;
        }

        string text = AppReport.Build(appInstance.configManager, kind, selected, emulator, details);
        bool sent = await appInstance.rommApi.AddRomNoteAsync(noteGame.Id, $"{AppReport.TitlePrefix}: {label}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}", text, new[] { AppReport.Tag, kind });
        feed.Post(label, sent ? "Report sent" : "The report couldn't be sent. Try it again.", sent ? MessageKind.Done : MessageKind.Problem);
    }

    private async System.Threading.Tasks.Task ReportOnGitHubAsync(string kind, string label, Game selected, string emulator)
    {
        int next = await overlays.ChooseAsync(label, new List<string> { "Open GitHub" }, "GillCube saves a report file for you to attach. Issues on GitHub are public.");

        if (next != 0)
        {
            return;
        }

        string saved = AppReport.Save(AppReport.Build(appInstance.configManager, kind, selected, emulator, ""));

        if (saved != null)
        {
            OS.ShellShowInFileManager(saved);
        }

        OS.ShellOpen(AppReport.IssueAddress(label));
        feed.Post(label, saved != null ? "Report file saved" : "The report file couldn't be saved.", saved != null ? MessageKind.Done : MessageKind.Problem);
    }

    private Button portRepliesButton;
    private List<PortReply> portReplies = new List<PortReply>();
    private bool isCheckingPortReplies;

    // Asks for answers to the player's port reports. New ones go in the message feed.
    private async void CheckPortReplies()
    {
        if (OS.HasFeature("android") || isCheckingPortReplies || !ServerRecomps.AreOffered(appInstance?.configManager) || !string.IsNullOrEmpty(CaptureArgument("--ui-capture=")))
        {
            return;
        }

        isCheckingPortReplies = true;

        try
        {
            List<PortReply> replies = await PortReplies.FetchAsync(appInstance.rommApi);

            if (replies == null || !IsInsideTree())
            {
                return;
            }

            ShowPortReplies(replies, PortReplies.TakeNew(appInstance.configManager, replies));
        }

        finally
        {
            isCheckingPortReplies = false;
        }
    }

    private void ShowPortReplies(List<PortReply> replies, List<PortReply> fresh)
    {
        portReplies = replies;
        portRepliesButton.Visible = replies.Count > 0;

        foreach (PortReply reply in fresh)
        {
            feed.Post($"{reply.Game}: {reply.StateName}", reply.Text, reply.State is "fixed" or "updated" ? MessageKind.Done : MessageKind.Info);
        }
    }

    // The answers so far, newest first. Picking one shows its text.
    private async void OnPortRepliesPressed()
    {
        startMenuPanel?.Close();
        List<PortReply> shown = portReplies;
        int picked = 0;

        while (shown.Count > 0)
        {
            picked = await overlays.ChooseAsync("Report Replies", shown.Select(reply => $"{reply.StateName}: {reply.Game}").ToList(), selected: picked);

            if (picked < 0)
            {
                return;
            }

            await overlays.ChooseAsync(shown[picked].Game, new List<string> { "Close" }, shown[picked].Text);
        }
    }

    private static string PortReportText(InstalledRecomp port, string kind, string details)
    {
        var lines = new List<string>
        {
            $"port: {port.Id}",
            $"version: {port.ReleaseTag}",
            $"installed by: {(port.InstalledByGillCube ? "GillCube" : "RecompLauncher")}",
            $"report: {kind}"
        };

        lines.AddRange(AppReport.AboutThisPc());
        lines.Add($"details: {details.Trim()}");
        return string.Join("\n", lines);
    }

    // The game's installed recomp that has settings, once it is set up. Null when there is none.
    private RecompInstallRecord FindRecompWithSettings(Game game)
    {
        // With several recomps installed, the one Play starts comes first.
        string pick = game == null ? null : GameListHandler.PlayPick(game);

        foreach (InstalledRecomp installed in (game?.InstalledRecomps ?? new List<InstalledRecomp>()).OrderBy(recomp => ConfigManager.PlayWithRecompPrefix + recomp.Id == pick ? 0 : 1))
        {
            RecompInstallRecord record = installed.InstalledByGillCube ? RecompInstaller.ReadRecord(appInstance.configManager, installed.Id) : null;

            if (record != null && RecompSetup.Plan(appInstance.configManager, record, RecompLibrary.FindCatalogEntry(record.Id), game, out _)is RecompLaunchPlan plan && (plan.HasOnlinePlay || plan.Settings.Count > 0 || plan.FileInputs.Count > 0))
            {
                return record;
            }
        }

        return null;
    }

    // The settings of a recomp, as a list of its options with their present values. Picking one
    // changes it, and the list comes back until the player is done.
    private async void OnRecompSettingsPressed()
    {
        Game game = GameListHandler?.currentlySelectedGame;
        RecompInstallRecord record = FindRecompWithSettings(game);

        if (record == null)
        {
            return;
        }

        startMenuPanel.Close();

        RecompLaunchPlan plan = RecompSetup.Plan(appInstance.configManager, record, RecompLibrary.FindCatalogEntry(record.Id), game, out _);

        string title = $"{record.ProjectName} Settings";
        int at = 0;

        while (plan != null)
        {
            List<string> groups = RecompSettings.Groups(plan.Settings);
            var extras = new List<string>();

            if (plan.HasOnlinePlay)
            {
                extras.Add($"Online Play: {(record.OnlinePlay ? "On" : "Off")}");
            }

            int firstFile = extras.Count;
            extras.AddRange(plan.FileInputs.Select(input => $"{input.Label}: {System.IO.Path.GetFileName(appInstance.configManager.ChosenPortFile(record.Id, input.Id)) ?? "None"}"));
            extras.Add("Done");

            // A list with several groups opens on its groups; any other list shows its settings.
            int count = groups.Count > 0 ? groups.Count : plan.Settings.Count;
            int answer = groups.Count > 0
                ? await overlays.ChooseAsync(title, groups.Concat(extras).ToList(), selected: at)
                : await ChooseSetting(title, plan.Settings, plan, extras, at);

            if (answer < 0 || answer == count + extras.Count - 1)
            {
                break;
            }

            at = answer;

            if (answer < count && groups.Count > 0)
            {
                await ShowSettingsGroup(record.ProjectName, groups[answer], plan);
            }

            else if (answer < count)
            {
                await ChangeSetting(plan.Settings[answer], plan.SettingsFolder);
            }

            else if (answer - count >= firstFile)
            {
                await ChoosePortFileAsync(record.Id, plan.FileInputs[answer - count - firstFile], game);
            }

            else if (record.OnlinePlay || await AgreesToOnlinePlay(game))
            {
                RecompSetup.SetOnlinePlay(appInstance.configManager, record, !record.OnlinePlay);
                GD.Print($"[Recomps] online play for {record.Id}: {(record.OnlinePlay ? "on" : "off")}");
            }
        }

        gameList?.GrabFocus();
    }

    // One page of a recomp's settings. It comes back after each change until the player leaves it.
    private async System.Threading.Tasks.Task ShowSettingsGroup(string projectName, string group, RecompLaunchPlan plan, int at = 0)
    {
        List<RecompSetting> settings = plan.Settings.Where(setting => string.Equals(RecompSettings.GroupOf(setting), group, StringComparison.OrdinalIgnoreCase)).ToList();

        while (true)
        {
            int answer = await ChooseSetting($"{projectName}: {group}", settings, plan, new List<string> { "Back" }, at);

            if (answer < 0 || answer >= settings.Count)
            {
                return;
            }

            at = answer;
            await ChangeSetting(settings[answer], plan.SettingsFolder);
        }
    }

    // Lists settings with their present values, then the extra choices. A setting that waits for
    // another one is dimmed. Gives the position picked, or -1.
    private System.Threading.Tasks.Task<int> ChooseSetting(string title, List<RecompSetting> settings, RecompLaunchPlan plan, List<string> extras, int selected)
    {
        Dictionary<string, string> picks = RecompSettings.ReadPicks(plan.SettingsFolder, plan.ModeId);
        var choices = settings.Select(setting => $"{setting.Name}: {DescribeSetting(setting, picks)}").Concat(extras).ToList();
        List<int> waiting = Enumerable.Range(0, settings.Count).Where(index => RecompSettings.WaitsFor(settings[index], plan.Settings, picks)).ToList();
        return overlays.ChooseAsync(title, choices, unavailable: waiting, selected: Math.Min(selected, choices.Count - 1));
    }

    private const string GamesOwnSetting = "Set in the Game";

    private static string DescribeSetting(RecompSetting setting, Dictionary<string, string> picks)
    {
        return RecompSettings.CurrentValue(setting, picks) is string value ? setting.NameOf(value) : GamesOwnSetting;
    }

    // Asks for the value of one setting. A setting the game can also change itself has a choice
    // that leaves it to the game.
    private async System.Threading.Tasks.Task ChangeSetting(RecompSetting setting, string folder)
    {
        List<string> choices = setting.Choices.Select(choice => choice.Name).ToList();

        if (!setting.SendDefault)
        {
            choices.Add(GamesOwnSetting);
        }

        int current = setting.Choices.FindIndex(choice => choice.Value == RecompSettings.CurrentValue(setting, RecompSettings.ReadPicks(folder, setting.ModeId)));
        // With nothing picked the list opens on "Set in the Game", so one press changes nothing.
        int opensOn = current >= 0 ? current : setting.SendDefault ? 0 : choices.Count - 1;
        int answer = await overlays.ChooseAsync(setting.Name, choices, selected: opensOn);

        if (answer < 0)
        {
            return;
        }

        string value = answer < setting.Choices.Count ? setting.Choices[answer].Value : null;
        RecompSettings.Pick(folder, setting, value);
        GD.Print($"[Recomps] {setting.Id}{(setting.ModeId == null ? "" : $" for {setting.ModeId}")} is now {value ?? "left to the game"}");
    }

    private async System.Threading.Tasks.Task<bool> AgreesToOnlinePlay(Game game)
    {
        string firewall = OperatingSystem.IsWindows()
            ? "The next time the game starts, Windows Firewall asks whether it may use the network. Choose Allow. That takes a mouse or keyboard, once for each of the game's programs."
            : "The game can then use your network.";

        return await overlays.ChooseAsync("Turn on online play?", new List<string> { "Turn On", "Not Now" }, $"{game.Name} can then connect to other players. {firewall}") == 0;
    }


    // The recomp list popup serves three menus. Each fills it with its own choices.
    private enum RecompPickerPurpose
    {
        GetRecomp,
        PlayWith,
        RemoveRecomp
    }

    private RecompPickerPurpose recompPickerPurpose;
    private Game recompPickerGame;
    private List<CatalogRecomp> availableRecompChoices = new List<CatalogRecomp>();
    private List<InstalledRecomp> installedRecompChoices = new List<InstalledRecomp>();

    // What the Play With list shows, in order: the pick each entry stands for and its text.
    private List<(string Pick, string Label)> playWithOptions = new List<(string Pick, string Label)>();

    private void OnGetRecompPressed() => OpenRecompPicker(RecompPickerPurpose.GetRecomp);

    private void OnPlayWithPressed() => OpenRecompPicker(RecompPickerPurpose.PlayWith);

    private void OnRemoveRecompPressed() => OpenRecompPicker(RecompPickerPurpose.RemoveRecomp);

    // Every way to play a game: its emulator first, then its recomps, installed ones before the rest.
    // Each entry says which of the two it is.
    private List<(string Pick, string Label)> PlayWithOptionsFor(Game game)
    {
        var options = new List<(string Pick, string Label)>();

        if (appInstance.emulatorManager.HasEmulatorFor(game))
        {
            string mappedEmulator = PcGames.IsPcGame(game) ? null : appInstance.emulatorManager.GetMappedEmulator(game.PlatformSlug);
            string label = mappedEmulator == null ? "PC Version" : $"{appInstance.emulatorManager.GetEmulatorDisplayName(mappedEmulator)} · Emulator";
            options.Add((ConfigManager.PlayWithEmulator, GameListHandler.CanPlayWithoutRecomp(game) ? $"{label} · Installed" : label));
        }

        foreach (InstalledRecomp recomp in (game.InstalledRecomps ?? new List<InstalledRecomp>()).OrderBy(recomp => RecompRecipes.RatingOrder(recomp.Id)))
        {
            options.Add((ConfigManager.PlayWithRecompPrefix + recomp.Id, $"{recomp.ProjectName} · {RecompKind(RecompLibrary.FindCatalogEntry(recomp.Id))} · Installed"));
        }

        foreach (CatalogRecomp recomp in RecompChoicesToGet(game).Where(recomp => !IsRecompUpdate(game, recomp)))
        {
            bool needsMouse = RecompRecipes.NeedsMouseAndKeyboard(recomp.Id, RecompInstaller.DownloadIsInstaller(recomp)) == true;
            options.Add((ConfigManager.PlayWithRecompPrefix + recomp.Id, $"{recomp.ProjectName} · {RecompKind(recomp)}{(needsMouse ? " · Needs a mouse and keyboard to set up" : "")}"));
        }

        return options;
    }

    private static string RecompKind(CatalogRecomp recomp) => (recomp?.IsExperimental == true ? "Experimental Port" : "Port") + UntestedSuffix(recomp);

    private static string UntestedSuffix(CatalogRecomp recomp) => recomp?.IsUntested == true ? " · Untested" : "";

    // The name of a recomp of this game that is being installed right now, or null.
    public string RecompBeingInstalledFor(Game game)
    {
        return recompsBeingInstalled.Count == 0 ? null : game.AvailableRecomps?.FirstOrDefault(recomp => recompsBeingInstalled.Contains(recomp.Id))?.ProjectName;
    }

    private bool isAskingAboutUpdate;

    // Starts the game. When its recomp or its emulator has a newer version, Play asks about it first.
    private async void PlayAfterUpdateQuestion(Game game, string recompId, string emulatorName)
    {
        if (isAskingAboutUpdate)
        {
            return;
        }

        isAskingAboutUpdate = true;

        try
        {
            // The port may have been updated on the server a moment ago.
            if (recompId != null && RecompLibrary.FindCatalogEntry(recompId)?.FromServer == true)
            {
                bool wasInFront = IsGameListInFront;
                bool listChanged = await System.Threading.Tasks.Task.Run(() => RecompCatalog.RefreshServerListAsync(appInstance.configManager, appInstance.rommApi));

                // The player may have gone elsewhere in the meantime.
                if (!IsInsideTree() || GameListHandler.currentlySelectedGame?.Id != game.Id || (wasInFront && !IsGameListInFront))
                {
                    return;
                }

                if (listChanged)
                {
                    RefreshRecomps();
                }
            }

            if (!await AskAboutGameUpdateAsync(game) || !IsInsideTree() || GameListHandler.currentlySelectedGame?.Id != game.Id)
            {
                return;
            }

            CatalogRecomp newerRecomp = recompId == null ? null : game.InstalledRecomps?.FirstOrDefault(recomp => recomp.Id == recompId)?.UpdateTo;
            ReleaseOption newerEmulator = recompId == null ? EmulatorUpdates.NewerRelease(emulatorName) : null;
            string name = newerRecomp?.ProjectName ?? (newerEmulator == null ? null : appInstance.emulatorManager.GetEmulatorDisplayName(emulatorName));
            string updateKey = recompId != null ? ConfigManager.PlayWithRecompPrefix + recompId : emulatorName;

            if (name != null && appInstance.configManager.MayAskAboutUpdate(updateKey))
            {
                string version = newerRecomp != null ? newerRecomp.Version ?? newerRecomp.ReleaseTag : newerEmulator.VersionLabel;
                int answer = await overlays.ChooseAsync($"Update {name} to {version}?", new List<string> { "Update and Play", "Play Without Updating" });

                if (answer < 0)
                {
                    return;
                }

                if (answer == 1)
                {
                    appInstance.configManager.PutOffUpdate(updateKey);
                }

                else if (!(newerRecomp != null ? await InstallRecomp(game, newerRecomp, true) : await InstallHandler.UpdateEmulatorAsync(game, emulatorName, newerEmulator)))
                {
                    return;
                }

                // An update takes a while. The game starts only when the player is still waiting for it.
                else if (!IsGameListInFront || appInstance.emulatorManager.IsEmulatorLaunching || appInstance.emulatorManager.IsEmulatorRunning)
                {
                    return;
                }

                if (!IsInsideTree() || GameListHandler.currentlySelectedGame?.Id != game.Id)
                {
                    return;
                }
            }
        }

        finally
        {
            isAskingAboutUpdate = false;
        }

        LaunchSelectedGame(recompId);
    }

    public void InstallPickedRecomp(Game game, string recompId)
    {
        CatalogRecomp recomp = game?.AvailableRecomps?.FirstOrDefault(available => available.Id == recompId);

        if (recomp != null)
        {
            _ = InstallRecomp(game, recomp);
        }
    }

    private void OpenRecompPicker(RecompPickerPurpose purpose)
    {
        Game selectedGame = GameListHandler?.currentlySelectedGame;

        if (selectedGame == null)
        {
            return;
        }

        var labels = new List<string>();
        string title;
        string subtitle;
        string optionLabel = null;
        bool optionChecked = false;
        int selected = 0;

        switch (purpose)
        {
            case RecompPickerPurpose.GetRecomp:
                availableRecompChoices = RecompChoicesToGet(selectedGame);
                if (availableRecompChoices.Count == 0) return;
                labels.AddRange(availableRecompChoices.Select(recomp => IsRecompUpdate(selectedGame, recomp)
                    ? $"Update {recomp.ProjectName} to {recomp.Version ?? recomp.ReleaseTag}"
                    : RecompRecipes.NameWithSetup(recomp.Id, recomp.ProjectName, RecompInstaller.DownloadIsInstaller(recomp)) + (recomp.IsExperimental ? " · Experimental" : "") + UntestedSuffix(recomp)));
                title = $"Ports of {selectedGame.Name}";
                subtitle = "Some ports need a mouse and keyboard the first time you set them up";
                break;

            case RecompPickerPurpose.PlayWith:
                playWithOptions = PlayWithOptionsFor(selectedGame);
                if (playWithOptions.Count == 0) return;
                labels.AddRange(playWithOptions.Select(option => option.Label));
                selected = Math.Max(playWithOptions.FindIndex(option => option.Pick == GameListHandler.PlayPick(selectedGame)), 0);
                title = $"Play {selectedGame.Name} With";
                subtitle = null;
                optionLabel = "Set as default for this title";
                optionChecked = appInstance.configManager.GetPlayWithChoice(selectedGame.Id) != null;
                break;

            default:
                if (!selectedGame.HasInstalledRecomp) return;
                installedRecompChoices = selectedGame.InstalledRecomps.ToList();
                labels.AddRange(installedRecompChoices.Select(recomp => recomp.ProjectName));
                title = $"Remove a Port of {selectedGame.Name}";
                subtitle = "Your own copy of the game stays";
                break;
        }

        recompPickerPurpose = purpose;
        recompPickerGame = selectedGame;
        startMenuPanel?.Close();
        recompPickerPopup.Open();
        recompPickerPopup.PopulateChoices(title, subtitle, labels, optionLabel, optionChecked, selected);
    }

    private async void OnRecompChosen(int index)
    {
        Game game = recompPickerGame;

        if (game == null || index < 0)
        {
            return;
        }

        switch (recompPickerPurpose)
        {
            case RecompPickerPurpose.GetRecomp:
                if (index >= availableRecompChoices.Count) return;
                recompPickerPopup.Close();
                await InstallRecomp(game, availableRecompChoices[index]);
                return;

            case RecompPickerPurpose.PlayWith:
                if (index >= playWithOptions.Count) return;

                string pick = playWithOptions[index].Pick;

                // The pick is kept only when the box is ticked. Unticked, it plays this once and
                // Play asks again next time.
                appInstance.configManager.SavePlayWithChoice(game.Id, recompPickerPopup.OptionChecked ? pick : null);
                recompPickerPopup.Close();

                if (GameListHandler.currentlySelectedGame == game)
                {
                    GameListHandler.PlayWithOnce = (game.Id, pick);

                    try
                    {
                        OnPlayDownloadButtonPressed();
                    }

                    finally
                    {
                        GameListHandler.PlayWithOnce = null;
                    }
                }

                return;

            case RecompPickerPurpose.RemoveRecomp:
                if (index >= installedRecompChoices.Count) return;
                recompPickerPopup.Close();
                await RemoveRecomp(game, installedRecompChoices[index]);
                return;
        }
    }

    private readonly HashSet<string> recompsBeingInstalled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    // The recomps the Get a Recomp list offers for a game: ones to install, then updates to ones
    // GillCube installed. A recomp already installing is left out.
    private List<CatalogRecomp> RecompChoicesToGet(Game game)
    {
        var choices = new List<CatalogRecomp>();

        if (game.HasAvailableRecomp)
        {
            choices.AddRange(game.AvailableRecomps);
        }

        if (game.HasInstalledRecomp)
        {
            choices.AddRange(game.InstalledRecomps.Where(installed => installed.UpdateTo != null).Select(installed => installed.UpdateTo));
        }

        return choices
            .Where(recomp => !recompsBeingInstalled.Contains(recomp.Id))
            .OrderBy(recomp => IsRecompUpdate(game, recomp) ? 1 : 0)
            .ThenBy(recomp => recomp.IsExperimental ? 1 : 0)
            .ThenBy(recomp => RecompRecipes.RatingOrder(recomp.Id, RecompInstaller.DownloadIsInstaller(recomp)))
            .ToList();
    }

    private static bool IsRecompUpdate(Game game, CatalogRecomp recomp)
    {
        return game.InstalledRecomps?.Any(installed => string.Equals(installed.Id, recomp.Id, StringComparison.OrdinalIgnoreCase)) == true;
    }

    // A port that is built on this PC asks about that before it downloads, and is then built as soon
    // as it and the game are here. playerIsWaiting is for an update that Play starts right after.
    private async System.Threading.Tasks.Task<bool> InstallRecomp(Game game, CatalogRecomp recomp, bool playerIsWaiting = false)
    {
        if (IsPortRunning(recomp.Id, NameOfPort(recomp.Id)))
        {
            return false;
        }

        // The port downloads the game once it is installed.
        if (!IsRecompUpdate(game, recomp) && NeedsVersionChoice(game, new GameActionState { Kind = GameActionKind.GetRecomp }))
        {
            if (!await AskForVersionAsync(game))
            {
                return false;
            }

            game = GameListHandler.ShownVersion(game);
        }

        if (recomp.IsExperimental && !IsRecompUpdate(game, recomp)
            && await overlays.ChooseAsync($"Install the experimental port of {game.Name}?", new List<string> { "Install", "Not Now" }, $"Known problems: {recomp.KnownProblems}") != 0)
        {
            return false;
        }

        if (recompsBeingInstalled.Contains(recomp.Id))
        {
            return false;
        }

        // An update replaces a recomp that already had its chance at the game's files.
        bool isUpdate = IsRecompUpdate(game, recomp);
        bool builds = false;

        if (!isUpdate && RecompSetup.BuildQuestion(recomp, game) is RecompLaunchPlan question)
        {
            bool? answer = await AskToBuildAsync(recomp.Id, recomp.ProjectName, question, true, "Install Only");

            if (answer == null)
            {
                return false;
            }

            builds = answer.Value;

            // Asked for now, while the player is here. The build may start long after.
            if (builds && !await ChoosePortFilesAsync(recomp, game))
            {
                RecompSetup.ForgetPickedParts(recomp.Id);
                return false;
            }
        }

        if (!recompsBeingInstalled.Add(recomp.Id))
        {
            return false;
        }
        RecompInstallResult result;
        GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame ?? game);

        try
        {
            result = await System.Threading.Tasks.Task.Run(() => RecompInstaller.InstallAsync(appInstance, recomp, null, playerIsWaiting));
        }

        finally
        {
            recompsBeingInstalled.Remove(recomp.Id);
        }

        if (result != RecompInstallResult.Installed)
        {
            // The lists may have been read again on the way.
            RefreshRecomps();
            GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame ?? game);

            if (builds)
            {
                RecompSetup.ForgetPickedParts(recomp.Id);
            }

            if (result == RecompInstallResult.Cancelled)
            {
                return false;
            }

            feed.Post(recomp.ProjectName, result == RecompInstallResult.DownloadMissing
                ? "The port didn't install. Its download is missing from the server. Try again later."
                : "The port didn't install. Check your connection and try again.", MessageKind.Problem);
            return false;
        }

        RefreshRecomps();
        GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame ?? game);

        if (!isUpdate)
        {
            bool gameIsComing = await InstallHandler.DownloadGameForRecompAsync(game, recomp.Id);

            if (builds)
            {
                appInstance.emulatorManager.QueueRecompBuild(game, recomp.Id, recomp.ProjectName, gameIsComing);
            }
        }

        else if (!playerIsWaiting)
        {
            await BuildAfterUpdateAsync(game, recomp);
        }

        return true;
    }

    // An update that changes what is built on this PC asks now, while the player is still here.
    private async System.Threading.Tasks.Task BuildAfterUpdateAsync(Game game, CatalogRecomp recomp)
    {
        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, recomp.Id);
        string failure = null;
        RecompLaunchPlan plan = record == null || !IsInsideTree() || !IsGameListInFront ? null : RecompSetup.Plan(appInstance.configManager, record, recomp, game, out failure);

        if (failure == RecompSetup.NeedsFileMessage && await ChoosePortFilesAsync(recomp, game))
        {
            plan = RecompSetup.Plan(appInstance.configManager, record, recomp, game, out _);
        }

        if (plan?.Prepare != null && (plan.PrepareConfirm != null || plan.GameChange != null) && await AskToBuildAsync(recomp.Id, record.ProjectName, plan, record.PreparedStamp == null, "Not Now") == true)
        {
            appInstance.emulatorManager.QueueRecompBuild(game, recomp.Id, record.ProjectName);
        }
    }

    private bool isRefreshingRecompCatalog;

    // Reads the recomp catalog on disk and downloads a newer one when it is over an hour old, away
    // from the main thread. The game list is rebuilt when the catalog changed.
    private async void RefreshRecompCatalog()
    {
        if (OS.HasFeature("android") || isRefreshingRecompCatalog || appInstance?.configManager == null)
        {
            return;
        }

        isRefreshingRecompCatalog = true;
        bool wereOffered = ServerRecomps.AreOffered(appInstance.configManager);
        bool catalogChanged = await System.Threading.Tasks.Task.Run(() => RecompCatalog.RefreshAsync(appInstance.configManager, appInstance.rommApi));
        isRefreshingRecompCatalog = false;

        if (!IsInsideTree())
        {
            return;
        }

        // The first list from this server brings the port entries, settings and replies with it.
        bool newlyOffered = !wereOffered && ServerRecomps.AreOffered(appInstance.configManager);

        if (newlyOffered)
        {
            SettingsHandler?.UpdatePortSettings();
            CheckPortReplies();
        }

        if (catalogChanged || newlyOffered)
        {
            RefreshRecomps();
        }
    }

    private bool isRefreshingRecompsNow;

    // Asks for the recomp lists right away, however recently they were asked for.
    private async void OnRefreshRecompsPressed()
    {
        startMenuPanel?.Close();

        if (isRefreshingRecompsNow || appInstance?.configManager == null)
        {
            return;
        }

        isRefreshingRecompsNow = true;
        FeedMessage message = feed.Begin("Refreshing ports...");
        string result;
        bool failed = false;

        try
        {
            bool catalogChanged = await System.Threading.Tasks.Task.Run(() => RecompCatalog.RefreshAsync(appInstance.configManager, appInstance.rommApi, true));
            failed = RecompCatalog.LastRefreshFailed;
            result = failed ? "The port list couldn't be downloaded. Check your connection and try again."
                : catalogChanged ? "Port list updated."
                : "The port list is up to date.";
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Recomps] the lists could not be refreshed: {exception.Message}");
            result = "The port list couldn't be refreshed.";
            failed = true;
        }

        finally
        {
            isRefreshingRecompsNow = false;
        }

        GD.Print($"[Recomps] refreshed from the menu: {result}");
        RefreshRecomps();
        message.Finish(result, kind: failed ? MessageKind.Problem : MessageKind.Done);
    }

    // Recomps installed or removed in RecompLauncher show up when GillCube is back in front.
    public void RefreshRecomps()
    {
        if (GameListHandler == null || appInstance?.dataBus == null || !RecompLibrary.Merge(appInstance))
        {
            return;
        }

        NetplayHandler?.OnPortsChanged();

        // A console with no emulator joins the list with its first recomp and leaves with its last.
        if (!IsBrowsingCollections && !SystemsToList(out _).SequenceEqual(GameListHandler.gameSystems ?? new List<GameSystem>()))
        {
            ShowLibraryAgain();
            return;
        }

        GameListHandler.games = appInstance.dataBus.gameCache;
        GameListHandler.ApplyFiltersAndRefresh();
    }

    private bool showingRecompSetupStatus;
    private Game gameStartedAsRecomp;
    private string recompStartedWithGame;

    // A port that needs the game's title update gets it from the server when the server has it, and
    // starts again once it is in place.
    // A build that waited in line goes back there instead.
    private async void GetTitleUpdateForRecomp(string recompFailure, bool wasQueued)
    {
        Game game = gameStartedAsRecomp;
        string recompId = recompStartedWithGame;
        string gameId = game?.Id.ToString();

        bool canGet = game != null && !string.IsNullOrEmpty(recompId)
            && appInstance.Library.Has(LibraryFeatures.Downloads)
            && !appInstance.downloadManager.IsDownloadingGame(gameId);

        bool started = canGet && await DownloadHandler.DownloadTitleUpdateAsync(game, inPlace =>
        {
            if (!inPlace)
            {
                feed.Post(game.Name, "The title update couldn't be put beside the game.", MessageKind.Problem, MainSceneDownloadHandler.MessageKey(game));
            }

            else if (wasQueued)
            {
                appInstance.emulatorManager.QueueRecompBuild(game, recompId, NameOfPort(recompId), true);
            }

            else if (GameListHandler.currentlySelectedGame?.Id == game.Id && !appInstance.emulatorManager.IsEmulatorLaunching && !appInstance.emulatorManager.IsEmulatorRunning)
            {
                StartRecomp(game, recompId);
            }

            else
            {
                feed.Post(game.Name, "The title update is ready. Press Play to start the port.", MessageKind.Done, MainSceneDownloadHandler.MessageKey(game));
            }
        });

        // The download itself says that it started.
        if (IsInsideTree() && !started)
        {
            feed.Post(recompFailure, kind: MessageKind.Problem);
        }
    }

    // A recomp that reads the player's copy of the game can't start without it. The copy is
    // downloaded here, on any console, with or without an emulator for it.
    private bool DownloadGameForRecomp(string recompFailure)
    {
        Game game = gameStartedAsRecomp;

        if (game == null || !recompFailure.Contains(RecompSetup.NeedsDownloadMessage)
            || !appInstance.Library.Has(LibraryFeatures.Downloads)
            || game.Files == null || !game.Files.Any()
            || GameListHandler.CheckIfGameIsDownloaded(game)
            || appInstance.downloadManager.IsDownloadingGame(game.Id.ToString()))
        {
            return false;
        }

        DownloadHandler.DownloadGame(game, "The port reads your copy of the game, so it is downloading now. Press Play when it finishes.");
        return true;
    }

    private string NameOfPort(string recompId) => RecompInstaller.ReadRecord(appInstance.configManager, recompId)?.ProjectName ?? recompId;

    // A build whose turn came while its game isn't here. The game is downloaded once, and the build
    // then takes its place in line again.
    private async void DownloadGameForBuild(Game game, string recompId)
    {
        if (await DownloadHandler.DownloadGameAsync(game, "The port reads your copy of the game, so it is downloading now.") && IsInsideTree())
        {
            appInstance.emulatorManager.QueueRecompBuild(game, recompId, NameOfPort(recompId), true);
        }
    }

    private void OnEmulatorLaunchStateChanged()
    {
        string setupStatus = appInstance.emulatorManager.RecompSetupStatus;

        // A setup step runs as an item in the Installs list, and the game's details panel shows its
        // progress. No message announces it.
        if (setupStatus != null && !showingRecompSetupStatus)
        {
            showingRecompSetupStatus = true;
            GameListHandler.RefreshRecompBadges();
        }

        else if (setupStatus == null && showingRecompSetupStatus)
        {
            showingRecompSetupStatus = false;
            GameListHandler.RefreshRecompBadges();
        }

        if (GameListHandler.currentlySelectedGame != null)
        {
            GameListHandler.UpdateDetailsDownloadIndicator(GameListHandler.currentlySelectedGame);
        }

        RefreshBuildLogButton();

        // A running setup reports every step through this signal. The library is read again once it ends.
        if (setupStatus == null && !appInstance.emulatorManager.IsEmulatorLaunching && !appInstance.emulatorManager.IsEmulatorRunning)
        {
            RefreshRecomps();

            if (appInstance.emulatorManager.TakeRecompPackageRequest() is EmulatorManager.PackageRequest packageRequest)
            {
                AskAboutPackages(packageRequest);
            }

            string recompFailure = appInstance.emulatorManager.TakeRecompStartFailure();
            var queuedBuild = appInstance.emulatorManager.TakeFailedQueuedBuild();

            if (queuedBuild != null)
            {
                gameStartedAsRecomp = queuedBuild.Value.Game;
                recompStartedWithGame = queuedBuild.Value.RecompId;
            }

            if (recompFailure != null && appInstance.emulatorManager.LastRecompSetupFailed)
            {
                ShowSetupFailure(recompFailure);
            }

            else if (recompFailure != null && queuedBuild != null && recompFailure.Contains(RecompSetup.NeedsDownloadMessage))
            {
                if (queuedBuild.Value.TriedDownload || !appInstance.Library.Has(LibraryFeatures.Downloads))
                {
                    feed.Post(NameOfPort(queuedBuild.Value.RecompId), "The port wasn't built, because its game isn't downloaded.");
                }

                else
                {
                    DownloadGameForBuild(queuedBuild.Value.Game, queuedBuild.Value.RecompId);
                }
            }

            else if (recompFailure != null && queuedBuild?.TriedDownload != true && (recompFailure.Contains(RecompSetup.NeedsUpdateMessage) || recompFailure.Contains(RecompSetup.WrongUpdateMessage)))
            {
                GetTitleUpdateForRecomp(recompFailure, queuedBuild != null);
            }

            else if (recompFailure != null && !DownloadGameForRecomp(recompFailure))
            {
                // Stopping a setup, or pressing Play while one runs, is no fault.
                bool isFault = !recompFailure.Contains("was stopped") && !recompFailure.Contains("still being set up");
                feed.Post(recompFailure, kind: isFault ? MessageKind.Problem : MessageKind.Info);
            }

            if (appInstance.emulatorManager.TakeRecompReadyName() is string readyName)
            {
                feed.Post(readyName, "The port is ready to play", MessageKind.Done);
            }
        }

        if (GameListHandler.currentlySelectedGame != null)
        {
            GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame);
        }

        PopupHandler.RefreshEmulatorMenuOptions();
    }

    private Button buildLogBtn;

    private bool SetupIsSelectedInDownloads()
    {
        string setupEntry = appInstance.emulatorManager.RecompSetupEntryName;
        return setupEntry != null && downloadsListContainer != null && downloadsListContainer.IsOpen
            && downloadProgressUI != null && downloadProgressUI.SelectedEntryName == setupEntry;
    }

    // A button left of Cancel, hidden until the selected item has a use for it.
    private Button AddDownloadsFooterButton(string name, string action, string text, Action pressed)
    {
        Node cancelContainer = cancelDownloadBtn?.GetParent();

        if (cancelContainer?.GetParent() is not Control footer)
        {
            return null;
        }

        var container = new MarginContainer { Name = name + "Container" };
        foreach (string side in new[] { "margin_left", "margin_top", "margin_right", "margin_bottom" })
        {
            container.AddThemeConstantOverride(side, 5);
        }

        var button = new Button { Name = name + "Button", FocusMode = FocusModeEnum.None, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        button.AddThemeConstantOverride("icon_max_width", 48);
        SetupButton(button, action, text);
        button.Pressed += pressed;
        container.AddChild(button);
        container.Visible = false;
        footer.AddChild(container);
        footer.MoveChild(container, cancelContainer.GetIndex());
        return button;
    }

    // The downloads footer offers the build log while a recomp's setup is the selected item.
    private void AddBuildLogButton()
    {
        buildLogBtn = AddDownloadsFooterButton("BuildLog", "Select", "Build Log", OpenSetupOutput);

        if (downloadProgressUI != null)
        {
            downloadProgressUI.SelectionChanged += RefreshBuildLogButton;
        }
    }

    private void RefreshBuildLogButton()
    {
        if (buildLogBtn?.GetParent() is Control container)
        {
            string setupEntry = appInstance.emulatorManager.RecompSetupEntryName;
            container.Visible = setupEntry != null && downloadProgressUI != null && downloadProgressUI.SelectedEntryName == setupEntry;
        }
    }

    private Button moveUpBtn;
    private Button moveDownBtn;

    // The downloads footer moves the selected item within its line, where it has room to move.
    private void AddMoveButtons()
    {
        moveUpBtn = AddDownloadsFooterButton("MoveUpInLine", "CylceSystemUp", "Move Up", () => downloadProgressUI.MoveSelected(-1));
        moveDownBtn = AddDownloadsFooterButton("MoveDownInLine", "CycleSystemDown", "Move Down", () => downloadProgressUI.MoveSelected(1));

        if (downloadProgressUI != null)
        {
            downloadProgressUI.SelectionChanged += RefreshMoveButtons;
        }

        // The buttons of the shown game say whether its download waits or runs.
        appInstance.downloadManager.QueueChanged += OnDownloadQueueChanged;
    }

    private void OnDownloadQueueChanged()
    {
        if (GameListHandler?.currentlySelectedGame != null)
        {
            GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame);
        }
    }

    private void RefreshMoveButtons()
    {
        if (moveUpBtn?.GetParent() is Control up && moveDownBtn?.GetParent() is Control down)
        {
            up.Visible = downloadProgressUI.CanMoveSelected(-1);
            down.Visible = downloadProgressUI.CanMoveSelected(1);
        }
    }

    // The readout of a setup step: every line its program prints, under the plain summary.
    private void OpenSetupOutput()
    {
        if (overlays.Top is SetupOutputOverlay)
        {
            return;
        }

        EmulatorManager emulatorManager = appInstance.emulatorManager;
        overlays.Open(new SetupOutputOverlay(emulatorManager.RecompSetupOutput, () => emulatorManager.RecompSetupStatus, () => emulatorManager.RecompSetupPercent));
    }

    // A setup needs packages the system lacks. After a yes it runs again and installs them.
    private async void AskAboutPackages(EmulatorManager.PackageRequest request)
    {
        string names = string.Join("\n", request.Packages);
        int answer = await overlays.ChooseAsync(request.Packages.Count == 1 ? "Install a missing package?" : "Install missing packages?",
            new List<string> { "Install", "Not Now" },
            $"{request.ProjectName} needs these on your system:\n\n{names}\n\nYour system may ask for your password.");

        if (answer != 0)
        {
            return;
        }

        if (appInstance.emulatorManager.IsEmulatorLaunching || appInstance.emulatorManager.IsEmulatorRunning)
        {
            feed.Post($"Close the running game, then press Play on {request.Game.Name} again.");
            return;
        }

        RecompSetup.AllowPackages(request.RecompId);

        if (appInstance.emulatorManager.IsRecompSetupBusy)
        {
            appInstance.emulatorManager.QueueRecompBuild(request.Game, request.RecompId, request.ProjectName, true);
            return;
        }

        gameStartedAsRecomp = request.Game;
        recompStartedWithGame = request.RecompId;
        appInstance.emulatorManager.LaunchEmulatorWithGame(request.Game, request.RecompId);
    }

    // A setup step that failed says why, and offers what its program printed.
    private async void ShowSetupFailure(string failure)
    {
        int answer = await overlays.ChooseAsync("The setup didn't finish", new List<string> { "OK", "Show Build Log" }, failure);

        if (answer == 1)
        {
            OpenSetupOutput();
        }
    }

    private async void OnDeleteButtonPressed()
    {
        Game game = GameListHandler.currentlySelectedGame;
        if (game == null) return;

        if (PcGames.IsPcGame(game))
        {
            await DeletePcGame(game);
            return;
        }

        List<InstalledRecomp> ports = PortsRemovedWith(game);
        bool sure = await overlays.ConfirmHoldAsync($"Delete {game.Name}?",
            ports.Count == 0
                ? "This removes the downloaded game from this device. Your saves stay, and you can download the game again."
                : $"This removes the downloaded game and {PortNames(ports)} from this device. Your saves stay, and you can download the game again.",
            "Hold to delete", "Keep It");

        if (!sure || !UninstallPorts(game, ports)) return;

        GameListHandler.DeleteLocalGame(game);
        ShowGameDeleted(ports);
    }

    private async System.Threading.Tasks.Task DeletePcGame(Game game)
    {
        List<InstalledRecomp> ports = PortsRemovedWith(game);
        bool sure = await overlays.ConfirmHoldAsync($"Uninstall {game.Name}?",
            (ports.Count == 0 ? "This removes the installed game from this device." : $"This removes the installed game and {PortNames(ports)} from this device.")
                + " Saves the game keeps inside its own folder go with it. You can install the game again.",
            "Hold to uninstall", "Keep It");

        if (!sure || !UninstallPorts(game, ports)) return;

        if (!PcGames.Uninstall(appInstance.configManager, game, out string failure))
        {
            feed.Post(game.Name, $"The game was not uninstalled. {failure}", MessageKind.Problem);
            return;
        }

        ShowGameDeleted(ports);
    }

    private void ShowGameDeleted(List<InstalledRecomp> removedPorts)
    {
        GameListHandler.ApplyFiltersAndRefresh();

        if (removedPorts.Count > 0)
        {
            RefreshRecomps();
        }

        GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame);
    }

    // The ports that go when this game is deleted. A port stays while another downloaded copy of
    // the game uses it. One installed through RecompLauncher stays too: its saves are in its folder.
    private List<InstalledRecomp> PortsRemovedWith(Game game)
    {
        if (!game.HasInstalledRecomp)
        {
            return new List<InstalledRecomp>();
        }

        var stillUsed = appInstance.dataBus.gameCache.Values
            .SelectMany(games => games)
            .Where(other => other.Id != game.Id && other.HasInstalledRecomp && GameListHandler.CheckIfGameIsDownloaded(other))
            .SelectMany(other => other.InstalledRecomps)
            .Select(port => port.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return game.InstalledRecomps.Where(port => port.InstalledByGillCube && !stillUsed.Contains(port.Id)).ToList();
    }

    private static string PortNames(List<InstalledRecomp> ports)
    {
        return (ports.Count == 1 ? "its port, " : "its ports, ") + string.Join(", ", ports.Select(port => port.ProjectName)) + ",";
    }

    // False when a port could not be removed. The game is then left alone, so nothing is half gone.
    private bool UninstallPorts(Game game, List<InstalledRecomp> ports)
    {
        if (ports.All(port => UninstallPort(game, port)))
        {
            return true;
        }

        RefreshRecomps();
        return false;
    }

    private bool UninstallPort(Game game, InstalledRecomp port)
    {
        if (IsPortRunning(port.Id, port.ProjectName))
        {
            return false;
        }

        appInstance.emulatorManager.CancelWaitingBuild(port.Id);
        string removalFailure = null;

        if (port.InstalledByGillCube)
        {
            RecompInstaller.Uninstall(appInstance.configManager, port.Id, out removalFailure);
        }

        else
        {
            var removal = RecompLauncher.UninstallRecomp(appInstance.configManager, port.Id);
            removalFailure = removal.Succeeded ? null : removal.Error ?? "";
        }

        if (removalFailure != null)
        {
            feed.Post(port.ProjectName, $"The port was not removed. {removalFailure}", MessageKind.Problem);
            return false;
        }

        // Kept as the default, a removed port would be installed again by the next press.
        if (appInstance.configManager.GetPlayWithChoice(game.Id) == ConfigManager.PlayWithRecompPrefix + port.Id)
        {
            appInstance.configManager.SavePlayWithChoice(game.Id, null);
        }

        return true;
    }

    private async System.Threading.Tasks.Task RemoveRecomp(Game game, InstalledRecomp recomp)
    {
        bool sure = await overlays.ConfirmHoldAsync($"Remove {recomp.ProjectName}?",
            recomp.InstalledByGillCube
                ? $"This removes the port of {game.Name} from this device. Your copy of the game, and the port's saves and settings, stay. Install it again to carry on."
                : $"This removes the port of {game.Name} from this device. Your own copy of the game stays, and you can install the port again.",
            "Hold to remove", "Keep It");

        if (!sure || !UninstallPort(game, recomp)) return;

        RefreshRecomps();
        GameListHandler.UpdateDetailsPanelButtons(GameListHandler.currentlySelectedGame ?? game);
    }

    public void UpdateHeaderLabel()
    {
        if (systemCarousel == null) return;

        // The shoulder buttons switch systems only while the game list is showing.
        foreach (Button hint in switchSystemHints)
        {
            hint.Visible = SectionHandler.CurrentSection == MainSceneSectionHandler.Section.GameList;
        }

        switch (SectionHandler.CurrentSection)
        {
            case MainSceneSectionHandler.Section.Settings:
                systemCarousel.SetOverrideText("Settings");
                break;
            case MainSceneSectionHandler.Section.Downloads:
                systemCarousel.SetOverrideText("Installs");
                break;
            default:
                systemCarousel.ClearOverride();
                break;
        }
    }

    private const string GameFolderAccessBody =
        "[b]Let emulators open your games[/b]\n\n" +
        "Games are saved in Documents/RomM. Emulators can only open them once you allow access to that folder.\n\n" +
        "On the next screen, open Documents, select the RomM folder, then tap Use This Folder and Allow. You only need to do this once.";

    private Game gameWaitingForFolderAccess;
    private Game gameWaitingForCoreSetup;
    private string coreWaitingForSetup;
    private Game gameWaitingForExitHint;
    private string emulatorWaitingForExitHint;

    private ReleasePickerPopup pcProgramPickerPopup;
    private Game gameWaitingForProgramChoice;
    private List<string> pcProgramChoices = new List<string>();
    private bool launchAfterProgramChoice;

    // A PC game folder can hold several programs. One that stands out is used without asking;
    // otherwise the player picks once and the choice is remembered.
    private bool EnsurePcProgramChosen(Game game)
    {
        if (PcGames.ChosenProgram(appInstance.configManager, game) != null)
        {
            return true;
        }

        string clearChoice = PcGames.PickProgramWithoutAsking(appInstance.configManager, game);

        if (clearChoice != null)
        {
            PcGames.RememberProgram(appInstance.configManager, game, clearChoice);
            return true;
        }

        OpenPcProgramPicker(game, true);
        return false;
    }

    private void OpenPcProgramPicker(Game game, bool launchAfterwards)
    {
        pcProgramChoices = PcGames.FindPrograms(appInstance.configManager, game);

        if (pcProgramChoices.Count == 0)
        {
            return;
        }

        if (pcProgramPickerPopup == null)
        {
            pcProgramPickerPopup = new ReleasePickerPopup();
            AddChild(pcProgramPickerPopup);
            pcProgramPickerPopup.ReleaseChosen += OnPcProgramChosen;
            pcProgramPickerPopup.Closed += OnReleasePickerClosed;
        }

        gameWaitingForProgramChoice = game;
        launchAfterProgramChoice = launchAfterwards;
        pcProgramPickerPopup.Open();
        pcProgramPickerPopup.PopulateChoices($"Which program starts {game.Name}?", "GillCube remembers your choice. Change it later from the menu.", pcProgramChoices);
    }

    private void OnPcProgramChosen(int index)
    {
        Game game = gameWaitingForProgramChoice;

        if (game == null || index < 0 || index >= pcProgramChoices.Count)
        {
            return;
        }

        PcGames.RememberProgram(appInstance.configManager, game, pcProgramChoices[index]);
        gameWaitingForProgramChoice = null;
        pcProgramPickerPopup.Close();

        if (launchAfterProgramChoice)
        {
            appInstance.emulatorManager.LaunchEmulatorWithGame(game);
        }
    }

    private void OnChoosePcProgramPressed()
    {
        Game selectedGame = GameListHandler?.currentlySelectedGame;

        if (selectedGame == null || !PcGames.IsPcGame(selectedGame) || !PcGames.IsInstalled(appInstance.configManager, selectedGame))
        {
            return;
        }

        startMenuPanel?.Close();
        OpenPcProgramPicker(selectedGame, false);
    }

    private void UpdatePcProgramMenuOption()
    {
        Game selectedGame = GameListHandler?.currentlySelectedGame;
        startMenuPanel.choosePcProgramButton.Visible = selectedGame != null
            && PcGames.IsPcGame(selectedGame)
            && PcGames.IsInstalled(appInstance.configManager, selectedGame)
            && PcGames.FindPrograms(appInstance.configManager, selectedGame).Count > 1;
    }

    private ReleasePickerPopup recompProgramPickerPopup;
    private RecompInstallRecord recompWaitingForProgramChoice;
    private Game gameWaitingForRecompProgram;
    private List<string> recompProgramChoices = new List<string>();

    // A recomp whose setup doesn't say which program starts it, and whose release has several, asks
    // the player once. One that stands out is used without asking.
    private bool EnsureRecompProgramChosen(Game game, string recompId)
    {
        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, recompId);
        CatalogRecomp entry = RecompCatalog.Entries.FirstOrDefault(candidate => string.Equals(candidate.Id, recompId, StringComparison.OrdinalIgnoreCase));

        if (record == null || !RecompSetup.NeedsProgramChoice(appInstance.configManager, record, entry))
        {
            return true;
        }

        recompProgramChoices = RecompSetup.ProgramChoices(appInstance.configManager, record, out string clearChoice);

        if (clearChoice != null)
        {
            RecompSetup.RememberProgram(appInstance.configManager, record, clearChoice);
            return true;
        }

        if (recompProgramPickerPopup == null)
        {
            recompProgramPickerPopup = new ReleasePickerPopup();
            AddChild(recompProgramPickerPopup);
            recompProgramPickerPopup.ReleaseChosen += OnRecompProgramChosen;
            recompProgramPickerPopup.Closed += OnReleasePickerClosed;
        }

        recompWaitingForProgramChoice = record;
        gameWaitingForRecompProgram = game;
        recompProgramPickerPopup.Open();
        recompProgramPickerPopup.PopulateChoices($"Which program starts {record.ProjectName}?", "GillCube remembers your choice.", recompProgramChoices);
        return false;
    }

    private void OnRecompProgramChosen(int index)
    {
        RecompInstallRecord record = recompWaitingForProgramChoice;
        Game game = gameWaitingForRecompProgram;

        if (record == null || game == null || index < 0 || index >= recompProgramChoices.Count)
        {
            return;
        }

        RecompSetup.RememberProgram(appInstance.configManager, record, recompProgramChoices[index]);
        recompWaitingForProgramChoice = null;
        gameWaitingForRecompProgram = null;
        recompProgramPickerPopup.Close();
        StartRecomp(game, record.Id);
    }

    // Asks before a port is built on this PC. True to build, false for the refusal, null for back.
    private async System.Threading.Tasks.Task<bool?> AskToBuildAsync(string recompId, string projectName, RecompLaunchPlan plan, bool isFirstBuild, string refusal, bool canPlayOldBuild = false)
    {
        if (plan.GameChange != null)
        {
            string explanation = plan.GameChange + " Building it again keeps your saves." + (plan.PrepareConfirm == null ? "" : "\n\n" + plan.PrepareConfirm);
            var options = new List<string> { "Build Again", refusal };

            if (canPlayOldBuild && (!plan.StartReadsGame || plan.OnlyAddOnsChanged))
            {
                options.Insert(1, "Play the Old Build");
            }

            int picked = await overlays.ChooseAsync($"Build {projectName} again?", options, explanation);

            if (picked == 1 && options.Count == 3)
            {
                RecompSetup.KeepBuild(plan);
            }

            return picked < 0 ? null : picked == 0;
        }

        // The first build of a game in several parts: all of it, or one part to begin with.
        if (plan.Parts.Count > 1 && isFirstBuild)
        {
            var choices = new List<string> { WithNote("Everything", plan.AllPartsNote) };
            choices.AddRange(plan.Parts.Select(part => WithNote($"{part.Name} only", part.Note)));
            choices.Add(refusal);
            int part = await overlays.ChooseAsync("What do you want to build?", choices, plan.PrepareConfirm);

            if (part < 0 || part > plan.Parts.Count)
            {
                return part < 0 ? null : false;
            }

            RecompSetup.PickParts(recompId, part == 0 ? null : new List<string> { plan.Parts[part - 1].Id });
            return true;
        }

        int answer = await overlays.ChooseAsync(plan.PrepareConfirmTitle ?? $"Build {projectName} on this PC?", new List<string> { plan.PrepareConfirmButton ?? "Build It", refusal }, plan.PrepareConfirm);
        return answer < 0 ? null : answer == 0;
    }

    private bool isAskingBeforeRecompStart;

    // Starts a recomp GillCube installed. One that is built on this PC first says what the build
    // takes and waits for a yes. One whose build made several ways in, such as Zombies and
    // Campaign, asks which, with the one played last on top.
    private async void StartRecomp(Game game, string recompId)
    {
        if (isAskingBeforeRecompStart || game == null)
        {
            return;
        }

        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, recompId);
        CatalogRecomp entry = RecompLibrary.FindCatalogEntry(recompId);
        string failure = null;
        RecompLaunchPlan plan = record == null ? null : RecompSetup.Plan(appInstance.configManager, record, entry, game, out failure);

        if (appInstance.emulatorManager.IsRecompBuildInLine(recompId))
        {
            bool isRunning = appInstance.emulatorManager.RecompSetupId != null && string.Equals(appInstance.emulatorManager.RecompSetupId, recompId, StringComparison.OrdinalIgnoreCase);
            feed.Post(record?.ProjectName ?? game.Name, isRunning ? "The port is still being set up. Its progress is in Installs." : "The port is waiting to be built. Its place is in Installs.");
            return;
        }

        bool builds;
        isAskingBeforeRecompStart = true;

        try
        {
            if (failure == RecompSetup.NeedsFileMessage)
            {
                if (!await ChoosePortFilesAsync(entry, game))
                {
                    return;
                }

                plan = RecompSetup.Plan(appInstance.configManager, record, entry, game, out _);
            }

            if (plan?.Prepare != null && (plan.PrepareConfirm != null || plan.GameChange != null)
                && await AskToBuildAsync(record.Id, record.ProjectName, plan, record.PreparedStamp == null, "Not Now", true) != true)
            {
                string change = plan.GameChange;
                plan = change == null ? null : RecompSetup.Plan(appInstance.configManager, record, entry, game, out _);

                // The player plays the old build, which makes the plan one without a setup step.
                if (plan?.Start == null || plan.Prepare != null)
                {
                    return;
                }
            }

            builds = plan?.Prepare != null;

            if (plan?.Start != null && plan.Modes.Count + plan.MissingParts.Count > 1)
            {
                // The built parts to play, then the ones that can still be built.
                List<RecompMode> modes = plan.Modes.OrderBy(mode => mode.Id == plan.ModeId ? 0 : 1).ToList();
                List<RecompPart> missing = plan.MissingParts;
                List<string> choices = modes.Select(mode => mode.Name).ToList();
                choices.AddRange(missing.Select(part => $"Build {part.Name}..."));
                int answer = await overlays.ChooseAsync($"Play {game.Name}", choices);

                if (answer < 0)
                {
                    return;
                }

                if (answer < modes.Count)
                {
                    RecompSetup.RememberMode(appInstance.configManager, record, modes[answer].Id);
                }

                else
                {
                    RecompPart part = missing[answer - modes.Count];
                    int sure = await overlays.ChooseAsync($"Build {part.Name}?", new List<string> { "Build It", "Not Now" },
                        $"This adds {part.Name} to {record.ProjectName} and takes {part.Note ?? "a while"}. What you have built stays.");

                    if (sure != 0)
                    {
                        return;
                    }

                    RecompSetup.PickParts(record.Id, plan.ChosenParts.Append(part.Id).ToList());
                    builds = true;
                }
            }
        }

        finally
        {
            isAskingBeforeRecompStart = false;
        }

        // Builds run one at a time.
        if (builds && appInstance.emulatorManager.IsRecompSetupBusy)
        {
            appInstance.emulatorManager.QueueRecompBuild(game, recompId, record.ProjectName);
            feed.Post(record.ProjectName, "Waiting to build");
            return;
        }

        if (entry?.XboxControllersOnly == true && ControllerMappings.OnlyMappedControllersConnected())
        {
            feed.Post(record?.ProjectName ?? game.Name, "This port only works with Xbox controllers. Your mapped controller needs Steam Input.", MessageKind.Problem);
        }

        gameStartedAsRecomp = game;
        recompStartedWithGame = recompId;
        appInstance.emulatorManager.LaunchEmulatorWithGame(game, recompId);
    }

    // For a lobby whose players each run their own copy of a port.
    public void StartRecompForLobby(Game game, string recompId) => StartRecomp(game, recompId);

    private static string WithNote(string name, string note) => string.IsNullOrEmpty(note) ? name : $"{name} ({note})";

    private void LaunchSelectedGame(string recompId = null)
    {
        Game selectedGame = GameListHandler.currentlySelectedGame;

        if (!string.IsNullOrEmpty(recompId))
        {
            if (EnsureRecompProgramChosen(selectedGame, recompId))
            {
                StartRecomp(selectedGame, recompId);
            }

            return;
        }

        if (PcGames.IsPcGame(selectedGame))
        {
            if (EnsurePcProgramChosen(selectedGame))
            {
                appInstance.emulatorManager.LaunchEmulatorWithGame(selectedGame);
            }

            return;
        }

        if (appInstance.emulatorManager.LaunchNeedsFolderAccess(selectedGame) && !AndroidStorage.HasAccessTo(appInstance.configManager.RomsPath))
        {
            gameWaitingForFolderAccess = selectedGame;
            changelogPanel?.ShowPrompt(ChangelogPanel.PromptSubject.GameFolderAccess, GameFolderAccessBody, "Choose Folder", "Not Now");
            return;
        }

        string coreNeedingSetup = appInstance.emulatorManager.FindAndroidCoreNeedingSetup(selectedGame, out string coreDisplayName);

        if (coreNeedingSetup != null)
        {
            gameWaitingForCoreSetup = selectedGame;
            coreWaitingForSetup = coreNeedingSetup;
            changelogPanel?.ShowPrompt(ChangelogPanel.PromptSubject.AndroidCoreSetup, BuildCoreSetupBody(coreDisplayName), "I've Installed It", "Open RetroArch");
            return;
        }

        LaunchAfterExitHint(selectedGame);
    }

    private void LaunchAfterExitHint(Game game)
    {
        string exitHint = appInstance.emulatorManager.FindAndroidExitHintToShow(game, out string emulatorName, out string emulatorDisplayName);

        if (exitHint != null)
        {
            gameWaitingForExitHint = game;
            emulatorWaitingForExitHint = emulatorName;
            changelogPanel?.ShowPrompt(ChangelogPanel.PromptSubject.AndroidExitHint, BuildExitHintBody(emulatorDisplayName, exitHint), "Play", "Not Now");
            return;
        }

        appInstance.emulatorManager.LaunchEmulatorWithGame(game);
    }

    private static string BuildExitHintBody(string emulatorDisplayName, string exitHint)
    {
        return $"[b]Leaving a game in {emulatorDisplayName}[/b]\n\n" +
            $"{exitHint}\n\n" +
            "Holding View to close a game works on Windows and Linux only.";
    }

    private void ConfirmExitHintAndPlay()
    {
        Game waitingGame = gameWaitingForExitHint;

        if (emulatorWaitingForExitHint != null)
        {
            appInstance.configManager.SaveAndroidExitHintShown(emulatorWaitingForExitHint);
        }

        gameWaitingForExitHint = null;
        emulatorWaitingForExitHint = null;

        if (waitingGame != null)
        {
            appInstance.emulatorManager.LaunchEmulatorWithGame(waitingGame);
        }
    }

    private static string BuildCoreSetupBody(string coreDisplayName)
    {
        return $"[b]Install the {coreDisplayName} core[/b]\n\n" +
            "RetroArch downloads its own cores, and Android does not let other apps add them for it.\n\n" +
            $"In RetroArch, open Main Menu, then Online Updater, then Core Downloader, and choose {coreDisplayName}. " +
            "The first time RetroArch opens it asks for All files access; allow it so it can read your games.\n\n" +
            "Then come back and choose I've Installed It. RetroArch shows a black screen if it is asked to start a game whose core is missing; " +
            "if that happens, turn off Installed in RetroArch for this core in the system's settings and this message comes back.";
    }

    private void ConfirmCoreSetupAndPlay()
    {
        Game waitingGame = gameWaitingForCoreSetup;

        if (coreWaitingForSetup != null)
        {
            appInstance.configManager.SaveAndroidCoreSetUp(coreWaitingForSetup);
        }

        gameWaitingForCoreSetup = null;
        coreWaitingForSetup = null;

        if (waitingGame != null)
        {
            LaunchAfterExitHint(waitingGame);
        }
    }

    private void OpenRetroArchForCoreSetup()
    {
        if (gameWaitingForCoreSetup?.System != null)
        {
            appInstance.emulatorManager.OpenEmulatorAppForSystem(gameWaitingForCoreSetup.System.Slug);
        }

        gameWaitingForCoreSetup = null;
        coreWaitingForSetup = null;
    }

    private void RequestGameFolderAccess()
    {
        Game waitingGame = gameWaitingForFolderAccess;
        gameWaitingForFolderAccess = null;

        AndroidStorage.RequestAccessTo(AndroidStorage.GamesRoot, granted =>
        {
            if (granted && waitingGame != null)
            {
                LaunchAfterExitHint(waitingGame);
            }
        });
    }

    private void OnChangelogPanelAccepted()
    {
        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.GameFolderAccess)
        {
            changelogPanel.Close();
            RequestGameFolderAccess();
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.AndroidCoreSetup)
        {
            changelogPanel.Close();
            ConfirmCoreSetupAndPlay();
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.AndroidExitHint)
        {
            changelogPanel.Close();
            ConfirmExitHintAndPlay();
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.SteamRestart)
        {
            changelogPanel.Close();
            SteamHandler.RestartSteamThenAddAndRelaunch();
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.SteamEntryFix)
        {
            changelogPanel.Close();
            SteamHandler.FixEntryAndRestartSteam();
            return;
        }

        UpdaterHandler.OnAcceptUpdatePressed();
    }

    private void OnChangelogPanelChoiceMade(int choiceIndex)
    {
        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.ControllerLayer)
        {
            changelogPanel.Close();
            InputHandler.OnControllerSetupMethodChosen(ControllerSetupMethod.All[choiceIndex]);
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.SteamLaunchOffer)
        {
            changelogPanel.Close();
            SteamHandler.OnOfferChoiceMade(choiceIndex);
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.GuestControllerSetup)
        {
            changelogPanel.Close();
            PopupHandler.OnGuestControllerSetupChosen(choiceIndex);
        }
    }

    private void OnChangelogPanelDismissed()
    {
        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.GameFolderAccess)
        {
            changelogPanel.Close();
            gameWaitingForFolderAccess = null;
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.AndroidCoreSetup)
        {
            changelogPanel.Close();
            OpenRetroArchForCoreSetup();
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.AndroidExitHint)
        {
            changelogPanel.Close();
            gameWaitingForExitHint = null;
            emulatorWaitingForExitHint = null;
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.ControllerLayer)
        {
            changelogPanel.Close();
            InputHandler.OnControllerSetupMethodChosen(ControllerSetupMethod.Manual);
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.SteamLaunchOffer)
        {
            changelogPanel.Close();
            SteamHandler.OnOfferChoiceMade(MainSceneSteamHandler.NotNowChoice);
            return;
        }

        if (changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.SteamRestart
            || changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.SteamEntryFix
            || changelogPanel.ActiveSubject == ChangelogPanel.PromptSubject.GuestControllerSetup)
        {
            changelogPanel.Close();
            return;
        }

        UpdaterHandler.OnCancelUpdatePressed();
    }

    private bool IsGameListInFront => SectionHandler.CurrentSection == MainSceneSectionHandler.Section.GameList && !HasOpenPanel
        && (NetplayHandler == null || !NetplayHandler.IsLobbyVisible);

    private bool SelectHasHold() => IsGameListInFront && GameListHandler.currentlySelectedGame is { HasRecomp: true } game && PlayWithOptionsFor(game).Count > 1;

    private bool StartHasHold() => IsGameListInFront && GameListHandler.currentlySelectedGame is { HasInstalledRecomp: true } game && FindRecompWithSettings(game) != null;

    // A button that does one thing on a press and another on a hold. Where the hold has a use, the
    // press waits for the release. Everywhere else the button answers at once, as before.
    private static bool HandleHeldButton(InputEvent @event, string action, JoyButton button, ref ulong pressedTime, Func<bool> hasHold, Action press)
    {
        if (@event is not InputEventJoypadButton joypadEvent || joypadEvent.ButtonIndex != button)
        {
            return false;
        }

        if (joypadEvent.IsActionPressed(action) && hasHold())
        {
            pressedTime = Time.GetTicksMsec();
            return true;
        }

        if (joypadEvent.IsActionReleased(action) && pressedTime > 0)
        {
            pressedTime = 0;
            press();
            return true;
        }

        return false;
    }

    private void OpenHeldButtonMenus(ulong currentTime)
    {
        if (selectPressedTime == 0 && startPressedTime == 0)
        {
            return;
        }

        if (!IsGameListInFront || ShouldFrontendIgnoreInput())
        {
            selectPressedTime = 0;
            startPressedTime = 0;
        }

        else if (selectPressedTime > 0 && currentTime - selectPressedTime >= ButtonHoldMilliseconds)
        {
            selectPressedTime = 0;
            OpenRecompPicker(RecompPickerPurpose.PlayWith);
        }

        else if (startPressedTime > 0 && currentTime - startPressedTime >= ButtonHoldMilliseconds)
        {
            startPressedTime = 0;
            OnRecompSettingsPressed();
        }
    }

    private bool ShouldFrontendIgnoreInput()
    {
        if (appInstance.IsControllerInUseElsewhere)
        {
            return true;
        }

        return !IsAutomatedInputRunning && GetWindow() != null && !GetWindow().HasFocus();
    }

    public bool IsAutomatedInputRunning { get; set; }

    public bool HasOpenPanel => panelStack.HasOpenPanel || overlays is { HasOverlay: true };

    public override void _Input(InputEvent @event)
    {
        if (SectionHandler.IsTransitioning)
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventMouseMotion)
        {
            UpdateMouseFocus();
        }

        if (@event is InputEventMouseButton wheelEvent && wheelEvent.Pressed
            && (wheelEvent.ButtonIndex == MouseButton.WheelUp || wheelEvent.ButtonIndex == MouseButton.WheelDown)
            && IsMouseOverGameList()
            && ActiveGameList is GameListView wheelView)
        {
            wheelView.ScrollStep(wheelEvent.ButtonIndex == MouseButton.WheelDown ? 1 : -1);
            GetViewport().SetInputAsHandled();
            return;
        }

        if (downloadsListContainer != null && downloadsListContainer.IsOpen && downloadProgressUI != null && !HasOpenPanel
            && (@event.IsActionPressed("CylceSystemUp") || @event.IsActionPressed("CycleSystemDown")))
        {
            downloadProgressUI.MoveSelected(@event.IsActionPressed("CylceSystemUp") ? -1 : 1);
            GetViewport().SetInputAsHandled();
            return;
        }

        // With a recomp's setup selected in the downloads list, Select opens the readout of its output.
        if (SetupIsSelectedInDownloads() && !overlays.HasOverlay && @event.IsActionPressed("Select"))
        {
            OpenSetupOutput();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (InputHandler.isListeningForControllerAssignment)
        {
            if (@event is InputEventJoypadButton assignmentButton && assignmentButton.Pressed)
            {
                InputHandler.RecordControllerAssignment(assignmentButton.Device);
            }

            else if (@event.IsActionPressed("ui_cancel") || @event.IsActionPressed("Back"))
            {
                InputHandler.CancelControllerAssignment();
            }

            GetViewport().SetInputAsHandled();
            return;
        }

        if (InputHandler.isListeningForEmulatorCloseHotkeys)
        {
            if (@event is InputEventJoypadButton listenJoyBtn && listenJoyBtn.Pressed)
            {
                int btnVal = (int)listenJoyBtn.ButtonIndex;
                if (!InputHandler.collectedEmulatorCloseHotkeys.Contains(btnVal))
                {
                    InputHandler.collectedEmulatorCloseHotkeys.Add(btnVal);
                    int currentCount = InputHandler.collectedEmulatorCloseHotkeys.Count;
                    if (emulatorCloseHotkeysBtn != null)
                    {
                        emulatorCloseHotkeysBtn.Text = $"Listening... ({currentCount}/{InputHandler.expectedEmulatorCloseHotkeysCount})";
                    }

                    if (currentCount >= InputHandler.expectedEmulatorCloseHotkeysCount)
                    {
                        InputHandler.isListeningForEmulatorCloseHotkeys = false;
                        appInstance.configManager.SaveInputSettings(InputHandler.expectedEmulatorCloseHotkeysCount, InputHandler.collectedEmulatorCloseHotkeys);
                        InputHandler.UpdateEmulatorCloseHotkeysBtnText();
                    }
                }
                GetViewport().SetInputAsHandled();
            }
            else if (@event is InputEventKey || @event is InputEventJoypadButton || @event is InputEventJoypadMotion)
            {
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        if (InputHandler.isListeningForInput)
        {
            if ((@event is InputEventKey listenKeyEvent && listenKeyEvent.Pressed) ||
                (@event is InputEventJoypadButton listenJoyBtn && listenJoyBtn.Pressed) ||
                (@event is InputEventJoypadMotion listenJoyMotion && Mathf.Abs(listenJoyMotion.AxisValue) > 0.5f))
            {
                string mappedInput = InputHandler.ConvertInputEventToStandardString(@event);
                if (mappedInput != null)
                {
                    InputHandler.isListeningForInput = false;
                    GetViewport().SetInputAsHandled();
                    InputHandler.inputListenCallback?.Invoke(mappedInput);
                }
                else
                {
                    GetViewport().SetInputAsHandled();
                }
            }
            else if (@event is InputEventKey || @event is InputEventJoypadButton || @event is InputEventJoypadMotion)
            {
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        if (ShouldFrontendIgnoreInput())
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        // An open overlay takes the input. The overlay layer reads it for itself.
        if (overlays is { HasOverlay: true })
        {
            return;
        }

        if (panelStack.HasOpenPanel)
        {
            // An open panel keeps its input to itself, so the prompts are told here which device is in use.
            ControllerIcons.CI?._Input(@event);

            if (@event is InputEventMouseButton { Pressed: true } outsidePress && ClosesTopPanelFromOutside(outsidePress.Position))
            {
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event is InputEventMouse) return;
            panelStack.HandleInput(@event);
            GetViewport().SetInputAsHandled();
            return;
        }

        // With a keyboard, Enter chooses the lobby's game and Escape goes back to the lobby.
        if (@event is InputEventKey && NetplayHandler is { IsBrowsingForLobbyGame: true } && !IsAnyMenuOpen())
        {
            if (@event.IsActionPressed("ui_cancel"))
            {
                NetplayHandler.HandleLobbyBackPressed();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event.IsActionPressed("ui_accept") && gameList?.HasFocus() == true)
            {
                NetplayHandler.HandleGameConfirmedInLobby();
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (HandleHeldButton(@event, "ToggleSettings", JoyButton.Start, ref startPressedTime, StartHasHold, ToggleStartMenu)
            || HandleHeldButton(@event, "Select", JoyButton.A, ref selectPressedTime, SelectHasHold, OnPlayDownloadButtonPressed))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed("ToggleSettings"))
        {
            ToggleStartMenu();
            GetViewport().SetInputAsHandled();
            return;
        }

        bool isAnyPopupVisible = panelStack.HasOpenPanel ||
                                 (settingsMenuContainer != null && settingsMenuContainer.IsOpen) ||
                                 (downloadsListContainer != null && downloadsListContainer.IsOpen);

        if (!isAnyPopupVisible && @event is InputEventKey keyEvent && keyEvent.Pressed)
        {
            ulong currentTime = Time.GetTicksMsec();

            if (keyEvent.Keycode == Key.Backspace)
            {
                if (GameListHandler.fuzzySearchBuffer.Length > 0)
                {
                    GameListHandler.fuzzySearchBuffer = GameListHandler.fuzzySearchBuffer.Substring(0, GameListHandler.fuzzySearchBuffer.Length - 1);
                }
                GameListHandler.lastKeystrokeTime = currentTime;
                GameListHandler.isFuzzySearchDirty = true;
            }
            else if (keyEvent.Unicode >= 32)
            {
                if (currentTime - GameListHandler.lastKeystrokeTime > 1500)
                {
                    GameListHandler.fuzzySearchBuffer = "";
                }

                GameListHandler.fuzzySearchBuffer += (char)keyEvent.Unicode;
                GameListHandler.fuzzySearchBuffer = GameListHandler.fuzzySearchBuffer.ToLower();
                GameListHandler.lastKeystrokeTime = currentTime;
                GameListHandler.isFuzzySearchDirty = true;
            }
        }

        if (settingsMenuContainer != null && settingsMenuContainer.IsOpen)
        {
            if (settingsMenuContainer.HandleInput(@event)) GetViewport().SetInputAsHandled();
            return;
        }

        if(@event.IsActionPressed("CylceSystemUp") && (downloadsListContainer == null || !downloadsListContainer.IsOpen))
        {
            // Holding the right bumper opens the system list. Every other way to press this switches at once.
            if (@event is InputEventJoypadButton { ButtonIndex: JoyButton.RightShoulder })
            {
                rightBumperPressedTime = Time.GetTicksMsec();
                return;
            }

            if (systemCarousel != null && systemCarousel.Next())
            {
                GameListHandler.BeginQuickSwitchFade();
            }

            GetViewport().SetInputAsHandled();
            return;
        }
        else if (@event.IsActionReleased("CylceSystemUp"))
        {
            if (rightBumperPressedTime > 0 && Time.GetTicksMsec() - rightBumperPressedTime < 250)
            {
                if (systemCarousel != null && systemCarousel.Next())
                {
                    GameListHandler.BeginQuickSwitchFade();
                }
            }
            rightBumperPressedTime = 0;
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed("CycleSystemDown") && (downloadsListContainer == null || !downloadsListContainer.IsOpen))
        {
            if (systemCarousel != null && systemCarousel.Previous())
            {
                GameListHandler.BeginQuickSwitchFade();
            }

            GetViewport().SetInputAsHandled();
            return;
        }

        if ((@event.IsActionPressed("Back") || @event.IsActionPressed("ui_cancel"))
            && (downloadsListContainer == null || !downloadsListContainer.IsOpen)
            && NetplayHandler != null
            && NetplayHandler.HandleLobbyBackPressed())
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (IsControllerEvent(@event))
        {
            if (@event.IsActionPressed("Select") && (downloadsListContainer == null || !downloadsListContainer.IsOpen))
            {
                OnPlayDownloadButtonPressed();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event.IsActionPressed("ToggleInstalled") && (downloadsListContainer == null || !downloadsListContainer.IsOpen))
            {
                OnFilterInstalledGamesPressed();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event.IsActionPressed("ToggleCollections") && (downloadsListContainer == null || !downloadsListContainer.IsOpen))
            {
                ToggleBrowseMode();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event.IsActionPressed("DeleteGame") && (downloadsListContainer == null || !downloadsListContainer.IsOpen))
            {
                if (deleteBtn != null && !deleteBtn.Disabled && deleteBtn.Visible)
                {
                    OnDeleteButtonPressed();
                }
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event.IsActionPressed("ToggleDownloadsPage"))
            {
                DownloadHandler.SwapLists();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (@event.IsActionPressed("CancelDownload"))
            {
                if (downloadsListContainer != null && downloadsListContainer.IsOpen)
                {
                    DownloadHandler.OnCancelDownloadPressed();
                    GetViewport().SetInputAsHandled();
                }
                return;
            }
        }

        if (@event.IsActionPressed("ui_up", true) || @event.IsActionPressed("MoveUp"))
        {
            if ((downloadsListContainer == null || !downloadsListContainer.IsOpen)
                && NetplayHandler != null
                && NetplayHandler.HandleLobbyNavigation(-1))
            {
                GetViewport().SetInputAsHandled();
                return;
            }

            if (downloadsListContainer != null && downloadsListContainer.IsOpen)
            {
                if (downloadProgressUI is DownloadProgressUI dpUI)
                {
                    dpUI.CycleSelection(-1);
                }
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        if (@event.IsActionPressed("ui_down", true) || @event.IsActionPressed("MoveDown"))
        {
            if ((downloadsListContainer == null || !downloadsListContainer.IsOpen)
                && NetplayHandler != null
                && NetplayHandler.HandleLobbyNavigation(1))
            {
                GetViewport().SetInputAsHandled();
                return;
            }

            if (downloadsListContainer != null && downloadsListContainer.IsOpen)
            {
                if (downloadProgressUI is DownloadProgressUI dpUI)
                {
                    dpUI.CycleSelection(1);
                }
                GetViewport().SetInputAsHandled();
            }
            return;
        }
    }

    private static bool IsControllerEvent(InputEvent @event)
    {
        return @event is InputEventJoypadButton || @event is InputEventJoypadMotion;
    }

    private void UpdateMouseFocus()
    {
        var viewport = GetViewport();
        var hovered = viewport.GuiGetHoveredControl();
        if (hovered == null) return;

        UiPanel topPanel = panelStack.TopPanel;
        if (topPanel != null && !topPanel.IsAncestorOf(hovered)) return;

        Control focusable = hovered;
        while (focusable != null && focusable.FocusMode != Control.FocusModeEnum.All)
        {
            focusable = focusable.GetParentOrNull<Control>();
        }

        if (focusable == null || !focusable.IsVisibleInTree()) return;

        if (focusable is BaseButton { Disabled: true }) return;

        if (gameList != null && (focusable == gameList || gameList.IsAncestorOf(focusable)))
        {
            if (IsAnyMenuOpen()) return;

            focusable = gameList;
        }

        if (focusable != viewport.GuiGetFocusOwner())
        {
            focusable.GrabFocus();
        }
    }

    private void ReturnFocusToGameList()
    {
        // A question opened from the menu keeps the focus while the menu finishes closing.
        if (overlays.HasOverlay)
        {
            return;
        }

        if (IsAnyMenuOpen())
        {
            return;
        }

        if (NetplayHandler?.TakeFocusInLobby() != true)
        {
            gameList?.GrabFocus();
        }
    }

    public bool IsAnyMenuOpen()
    {
        return panelStack.HasOpenPanel
            || (settingsMenuContainer != null && settingsMenuContainer.IsOpen)
            || (downloadsListContainer != null && downloadsListContainer.IsOpen);
    }

    private bool IsMouseOverGameList()
    {
        if (gameList == null || !gameList.IsVisibleInTree() || IsAnyMenuOpen())
        {
            return false;
        }

        var hovered = GetViewport().GuiGetHoveredControl();
        return hovered != null && (hovered == gameList || gameList.IsAncestorOf(hovered));
    }

    // The message feed ends at the Start menu while that is open, so messages line up beside it and
    // slide in and out at its edge.
    private void KeepFeedBesideStartMenu()
    {
        if (feed == null)
        {
            return;
        }

        bool isMenuOpen = startMenuPanel != null && startMenuPanel.IsOpen;
        feed.OffsetRight = isMenuOpen ? -startMenuPanel.Size.X : 0.0f;
        feed.ClipContents = isMenuOpen;
    }

    public override void _Process(double delta)
    {
        KeepFeedBesideStartMenu();
        GameListHandler?.PumpDecodedImages();
        GameListHandler?.ProcessPendingDetailsRefresh();
        GameListHandler?.ProcessPendingScreenshotLoads();
        GameListHandler?.ProcessPendingImageLoads();
        InputHandler?.UpdateEmulatorCloseHold();

        ulong currentTime = Time.GetTicksMsec();

        OpenHeldButtonMenus(currentTime);

        if (rightBumperPressedTime > 0 && currentTime - rightBumperPressedTime >= 250)
        {
            rightBumperPressedTime = 0;
            OpenSystemJumpPopup();
        }

        if (GameListHandler != null)
        {
            currentTime = Time.GetTicksMsec();
            if (GameListHandler.fuzzySearchBuffer.Length > 0 && currentTime - GameListHandler.lastKeystrokeTime > 1500)
            {
                GameListHandler.fuzzySearchBuffer = "";
                fuzzySearchPopup?.Close();
            }

            if (GameListHandler.isFuzzySearchDirty && currentTime - GameListHandler.lastKeystrokeTime > 400)
            {
                GameListHandler.isFuzzySearchDirty = false;

                if (!string.IsNullOrEmpty(GameListHandler.fuzzySearchBuffer))
                {
                    int matchIndex = GameListHandler.currentlyShownGames.FindIndex(g => GameVersions.DetailsOf(g).Name.ToLower().Contains(GameListHandler.fuzzySearchBuffer));

                    if (matchIndex != -1)
                    {
                        GameListHandler.OnGameSelected(matchIndex);
                        if (ActiveGameList != null)
                        {
                            ActiveGameList.SelectIndex(matchIndex, false);
                        }
                    }
                }
            }
            if (fuzzySearchPopup != null)
            {
                if (!string.IsNullOrEmpty(GameListHandler.fuzzySearchBuffer))
                {
                    if (fuzzySearchLabel != null) fuzzySearchLabel.Text = "Search: " + GameListHandler.fuzzySearchBuffer;
                    fuzzySearchPopup.Open();
                }
                else
                {
                    fuzzySearchPopup.Close();
                }
            }
        }
    }

    private void OpenSystemJumpPopup()
    {
        if (systemJumpPopup != null && !systemJumpPopup.IsOpen && (downloadsListContainer == null || !downloadsListContainer.IsOpen))
        {
            systemJumpPopup.Populate(GameListHandler.gameSystems, GameListHandler.currentGameSystemIndex);
            systemJumpPopup.Open();
            systemJumpPopup.FocusSystem(GameListHandler.currentGameSystemIndex >= 0 ? GameListHandler.currentGameSystemIndex : 0);
        }
    }
}
