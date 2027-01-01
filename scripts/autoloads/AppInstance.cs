using Godot;
using System;
using System.Threading.Tasks;

public partial class AppInstance : Node
{
    public ConfigManager configManager;
    public RomMAPI rommApi; 
    public DownloadManager downloadManager;
    public CacheManager cacheManager;
    public EmulatorManager emulatorManager;
    public DataBus dataBus;
    public AssetManager assetManager;
    public SaveSyncManager saveSyncManager;
    public ControllerManager controllerManager;
    public NetplayManager netplayManager;
    public NetplayLobby netplayLobby;
    public NetplayDiscovery netplayDiscovery;
    public NetplayPortMapper netplayPortMapper;
    public InputLayer inputLayer;

    // A running game, controller session or stream from a host has the controller. GillCube still
    // receives its events.
    public bool IsControllerInUseElsewhere =>
        (emulatorManager != null && emulatorManager.IsEmulatorRunning)
        || (inputLayer != null && inputLayer.IsSessionActive)
        || StreamGuestView.IsOpen;

    private ILibraryBackend library;

    // The source the library comes from, following the saved setting.
    public ILibraryBackend Library
    {
        get
        {
            string source = configManager?.LibrarySource ?? LibrarySources.RomM;

            if (library == null || library.SourceId != source)
            {
                library = LibrarySources.Create(source, this);
            }

            return library;
        }
    }

    public override void _Ready()
    {
        StartupTimeline.Mark("first autoload");
        configManager = GetNode<ConfigManager>("/root/ConfigManager");
        rommApi = GetNode<RomMAPI>("/root/RomMAPI");
        downloadManager = GetNode<DownloadManager>("/root/DownloadManager");
        cacheManager = GetNode<CacheManager>("/root/CacheManager");
        emulatorManager = GetNode<EmulatorManager>("/root/EmulatorManager");
        SelectionHighlighter.Attach(GetViewport());
        dataBus = GetNode<DataBus>("/root/DataBus");
        controllerManager = GetNode<ControllerManager>("/root/ControllerManager");

        // FishUI names this variable after the app. Test copies still set the old one, and without it they
        // would work on the real Steam.
        if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("GILLCUBE_STEAM_ROOT")))
        {
            System.Environment.SetEnvironmentVariable("GILLCUBE_STEAM_ROOT", System.Environment.GetEnvironmentVariable("ROMBOX_STEAM_ROOT"));
        }

        SteamShortcuts.Configure(AppIdentity.DisplayName, AppIdentity.FileBaseName, "res://assets/icons/gillcube.png", "res://assets/steam/",
            AppIdentity.LegacyDisplayName, AppIdentity.LegacyFileBaseName);

        LegacyNameMigration.MoveUserData();

        if (LegacyNameMigration.RelaunchUnderNewNameIfNeeded())
        {
            GetTree().Quit();
            return;
        }

        if (SteamShortcuts.RunCommandLineAddIfRequested() || SteamShortcuts.RunCommandLineFixIfRequested())
        {
            GetTree().Quit();
            return;
        }

        // Closing the window, or Windows or Steam asking GillCube to close, waits for a running game
        // to close and its saves to upload. QuitOnceTheGameHasClosed then quits.
        GetTree().AutoAcceptQuit = false;

        LegacyNameMigration.RemoveLegacyFilesInBackground();
        UiSounds.SelectActions.Add("Select");
        UiSounds.BackActions.Add("Back");
        UiSounds.InputBelongsElsewhere = () => IsControllerInUseElsewhere;
        AddChild(new UiSounds());
        AddChild(new SteamKeyboardHook());
        StreamCommandLine.StartIfRequested(this);
        Callable.From(ApplyDiscreteGpuPreference).CallDeferred();
    }

    private const ulong GameCloseWaitMilliseconds = 8000;
    private const ulong SaveUploadWaitMilliseconds = 15000;

    private bool isQuitting;

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest)
        {
            QuitOnceTheGameHasClosed();
        }
    }

    // A game killed along with GillCube loses what it had not saved, and its saves would wait until the
    // next start to upload. Asking the emulator to close first lets it save on its way out.
    private async void QuitOnceTheGameHasClosed()
    {
        if (isQuitting)
        {
            return;
        }

        isQuitting = true;

        try
        {
            if (emulatorManager != null && emulatorManager.HasActiveSession)
            {
                GD.Print("[Quit] asked to close during a game. Closing the game first so it can save.");
                emulatorManager.CloseEmulator();
                await WaitWhile(() => emulatorManager.HasActiveSession, GameCloseWaitMilliseconds);
            }

            if (saveSyncManager != null && saveSyncManager.IsUploading)
            {
                GD.Print("[Quit] waiting for saves to finish uploading.");
                await WaitWhile(() => saveSyncManager.IsUploading, SaveUploadWaitMilliseconds);
            }
        }

        finally
        {
            GetTree().Quit();
        }
    }

    private async Task WaitWhile(Func<bool> condition, ulong timeoutMilliseconds)
    {
        ulong deadline = Time.GetTicksMsec() + timeoutMilliseconds;

        while (condition() && Time.GetTicksMsec() < deadline)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private void ApplyDiscreteGpuPreference()
    {
        DiscreteGpuPreference.RegisterWindowsGpuPreference(OS.GetExecutablePath(), configManager.PreferDiscreteGpu);

        bool relaunchOnDiscreteGpu = DiscreteGpuPreference.ShouldRelaunchOnDiscreteGpu(configManager.PreferDiscreteGpu);
        bool relaunchOnX11 = SteamDisplayDriver.ShouldRelaunchOnX11();

        if ((relaunchOnDiscreteGpu || relaunchOnX11)
            && DiscreteGpuPreference.Relaunch(relaunchOnDiscreteGpu, relaunchOnX11 ? SteamDisplayDriver.X11DriverName : DisplayServer.GetName().ToLower()))
        {
            GetTree().Quit();
        }
    }
}
