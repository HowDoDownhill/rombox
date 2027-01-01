using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

public class MainScenePopupHandler
{
    private MainScene mainScene;
    private AppInstance appInstance;

    public MainScenePopupHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
    }

    public void OnLaunchEmulatorPressed()
    {
        var system = GetCurrentPlatformSystem();

        if (system == null)
        {
            return;
        }

        string mappedEmulator = appInstance.emulatorManager.GetMappedEmulator(system.Slug);

        if (string.IsNullOrEmpty(mappedEmulator))
        {
            return;
        }

        if (!appInstance.emulatorManager.IsEmulatorInstalled(mappedEmulator))
        {
            mainScene.startMenuPanel?.Close();
            mainScene.OpenReleasePicker(mappedEmulator);
            return;
        }

        appInstance.emulatorManager.LaunchEmulatorWithoutGame(mappedEmulator, system);

        mainScene.startMenuPanel?.Close();

        mainScene.gameList?.GrabFocus();
    }

    private GameSystem GetCurrentPlatformSystem()
    {
        var selectedGame = mainScene.GameListHandler.currentlySelectedGame;

        if (selectedGame?.System != null)
        {
            return selectedGame.System;
        }

        if (mainScene.GameListHandler.gameSystems == null || mainScene.GameListHandler.currentGameSystemIndex < 0 || mainScene.GameListHandler.currentGameSystemIndex >= mainScene.GameListHandler.gameSystems.Count)
        {
            return null;
        }

        var system = mainScene.GameListHandler.gameSystems[mainScene.GameListHandler.currentGameSystemIndex];

        return system.IsCollection ? null : system;
    }

    private string GetCurrentEmulator()
    {
        var platformSystem = GetCurrentPlatformSystem();

        if (platformSystem != null)
        {
            return appInstance.emulatorManager.GetMappedEmulator(platformSystem.Slug);
        }

        string platformSlug = mainScene.GameListHandler.currentlySelectedGame?.PlatformSlug;

        return string.IsNullOrEmpty(platformSlug) ? null : appInstance.emulatorManager.GetMappedEmulator(platformSlug);
    }

    public void RefreshEmulatorMenuOptions()
    {
        string mappedEmulator = GetCurrentEmulator();
        bool isInstalled = !string.IsNullOrEmpty(mappedEmulator) && appInstance.emulatorManager.IsEmulatorInstalled(mappedEmulator);
        bool isInstalling = !string.IsNullOrEmpty(mappedEmulator) && appInstance.emulatorManager.IsEmulatorInstalling(mappedEmulator);

        Button launchBtn = mainScene.startMenuPanel?.launchEmulatorButton;
        Button updateBtn = mainScene.startMenuPanel?.updateEmulatorButton;
        Button uninstallBtn = mainScene.startMenuPanel?.uninstallEmulatorButton;

        bool isLaunching = appInstance.emulatorManager.IsEmulatorLaunching;
        bool isRunning = appInstance.emulatorManager.IsEmulatorRunning;
        bool isBusy = isInstalling || isLaunching || isRunning;

        // PC games run without an emulator, so the menu's Emulator group has nothing to offer there.
        bool showsEmulatorGroup = FindCurrentSystemWithSettings()?.Slug != PcGames.SystemSlug;

        foreach (Control emulatorEntry in new Control[]
        {
            launchBtn?.GetParent()?.GetNodeOrNull<Control>("EmulatorHeading"), launchBtn, updateBtn, uninstallBtn, mainScene.startMenuPanel?.selectBiosButton
        })
        {
            if (emulatorEntry != null)
            {
                emulatorEntry.Visible = showsEmulatorGroup;
            }
        }

        if (launchBtn != null)
        {
            string emulatorDisplayName = string.IsNullOrEmpty(mappedEmulator) ? null : appInstance.emulatorManager.GetEmulatorDisplayName(mappedEmulator);

            launchBtn.Disabled = string.IsNullOrEmpty(mappedEmulator) || isBusy;

            if (isInstalling)
            {
                launchBtn.Text = $"Installing {emulatorDisplayName}...";
            }

            else if (isLaunching)
            {
                launchBtn.Text = "Starting...";
            }

            else if (isRunning)
            {
                launchBtn.Text = "Running";
            }

            else if (string.IsNullOrEmpty(mappedEmulator))
            {
                launchBtn.Text = "No Emulator For This System";
            }

            else
            {
                launchBtn.Text = isInstalled ? $"Launch {emulatorDisplayName}" : $"Install {emulatorDisplayName}";
            }
        }

        string emulatorLabelName = string.IsNullOrEmpty(mappedEmulator) ? null : appInstance.emulatorManager.GetEmulatorDisplayName(mappedEmulator);

        if (updateBtn != null)
        {
            updateBtn.Disabled = !isInstalled || isBusy;

            if (isInstalling)
            {
                updateBtn.Text = $"Installing {emulatorLabelName}...";
            }

            else
            {
                updateBtn.Text = string.IsNullOrEmpty(emulatorLabelName) ? "Update Emulator" : $"Update {emulatorLabelName}";
            }
        }

        if (uninstallBtn != null)
        {
            uninstallBtn.Disabled = !isInstalled || isBusy;
            uninstallBtn.Text = string.IsNullOrEmpty(emulatorLabelName) ? "Uninstall Emulator" : $"Uninstall {emulatorLabelName}";
        }

        RefreshUpdateBiosMenuOption(showsEmulatorGroup, isLaunching || isRunning);
        RefreshFavoriteMenuOption();
        RefreshNetplayMenuOption();
    }

    private bool isUpdatingBios;


    // Update BIOS Files shows for every console of a RomM library. A local library's BIOS folder
    // is the source itself, so there is nothing to download.
    private void RefreshUpdateBiosMenuOption(bool showsEmulatorGroup, bool gameIsOpen)
    {
        Button updateBiosBtn = mainScene.startMenuPanel?.updateBiosButton;

        if (updateBiosBtn == null)
        {
            return;
        }

        GameSystem system = GetCurrentPlatformSystem();
        updateBiosBtn.Visible = showsEmulatorGroup && system != null && system.Slug != PcGames.SystemSlug && appInstance.Library.Has(LibraryFeatures.Firmware);

        var platformsWithFirmware = appInstance.dataBus.platformsWithServerFirmware;
        bool serverHasNone = system != null && platformsWithFirmware != null && !platformsWithFirmware.Contains(system.Id);

        updateBiosBtn.Disabled = isUpdatingBios || gameIsOpen || serverHasNone;

        if (isUpdatingBios)
        {
            updateBiosBtn.Text = "Updating BIOS Files...";
        }

        else if (serverHasNone)
        {
            updateBiosBtn.Text = "No BIOS Files on RomM";
        }

        else if (gameIsOpen)
        {
            updateBiosBtn.Text = "Update BIOS Files (Close the Game First)";
        }

        else
        {
            updateBiosBtn.Text = "Update BIOS Files";
        }
    }

    public async void OnUpdateBiosPressed()
    {
        GameSystem system = GetCurrentPlatformSystem();

        if (system == null)
        {
            return;
        }

        mainScene.startMenuPanel?.Close();
        await UpdateBiosAsync(system);
        mainScene.gameList?.GrabFocus();
    }

    // Downloads the system's BIOS files from RomM again and shows how it went. Returns the line
    // shown at the end, or null when the update did not run.
    public async System.Threading.Tasks.Task<string> UpdateBiosAsync(GameSystem system)
    {
        if (system == null || isUpdatingBios || !appInstance.Library.Has(LibraryFeatures.Firmware))
        {
            return null;
        }

        string resultLine;
        MessageKind resultKind = MessageKind.Problem;
        string title = $"{system.Name} BIOS Files";
        FeedMessage message = null;

        // An emulator reads its BIOS files while a game runs, so they stay as they are until it closes.
        if (appInstance.emulatorManager.IsEmulatorLaunching || appInstance.emulatorManager.IsEmulatorRunning)
        {
            resultLine = "Close the game first, then update the BIOS files.";
            resultKind = MessageKind.Info;
        }

        else
        {
            isUpdatingBios = true;
            message = mainScene.feed?.Begin(title, "Checking RomM...");
            string shownStatus = null;

            try
            {
                BiosUpdateResult result = await BiosUpdate.RunAsync(appInstance, system, (status, percent) =>
                {
                    string line = percent >= 1 ? $"{status} {(int)percent}%" : status;

                    if (line != shownStatus)
                    {
                        shownStatus = line;
                        message?.Update(title, line);
                    }
                });

                if (result.ReachedServer && appInstance.dataBus.platformsWithServerFirmware != null)
                {
                    if (result.ServerFileCount > 0) appInstance.dataBus.platformsWithServerFirmware.Add(system.Id);
                    else appInstance.dataBus.platformsWithServerFirmware.Remove(system.Id);
                }

                resultLine = DescribeBiosUpdate(system, result);
                resultKind = !result.ReachedServer || result.FailedCount > 0 ? MessageKind.Problem
                    : result.ServerFileCount == 0 ? MessageKind.Info
                    : MessageKind.Done;
            }

            catch (Exception exception)
            {
                GD.PrintErr($"[Firmware] the BIOS update for {system.Slug} stopped: {exception}");
                resultLine = $"The {system.Name} BIOS files couldn't be updated. The files you had are still there.";
            }

            isUpdatingBios = false;
        }

        GD.Print($"[Firmware] {resultLine}");

        if (message != null)
        {
            message.Finish(title, resultLine, resultKind);
        }

        else
        {
            mainScene.feed?.Post(title, resultLine, resultKind);
        }

        return resultLine;
    }

    private static string DescribeBiosUpdate(GameSystem system, BiosUpdateResult result)
    {
        if (!result.ReachedServer)
        {
            return "Couldn't reach RomM. Your BIOS files are unchanged.";
        }

        if (result.ServerFileCount == 0)
        {
            return $"RomM has no BIOS files for {system.Name}.";
        }

        int changedCount = result.ChangedFiles.Count;
        string changedFiles = changedCount == 1 ? "1 BIOS file" : $"{changedCount} BIOS files";
        string failedFiles = result.FailedCount == 1 ? "1 file" : $"{result.FailedCount} files";

        if (result.FailedCount > 0 && changedCount == 0)
        {
            return $"Couldn't download {failedFiles} for {system.Name}. The files you had are still there.";
        }

        if (result.FailedCount > 0)
        {
            return $"Updated {changedFiles} for {system.Name}. {failedFiles} couldn't be downloaded, so try again later.";
        }

        if (changedCount == 0)
        {
            return $"{system.Name} already has the latest BIOS files.";
        }

        return $"Updated {changedFiles} for {system.Name}. Games use {(changedCount == 1 ? "it" : "them")} the next time they start.";
    }

    public void RefreshNetplayMenuOption()
    {
        Button hostNetplayBtn = mainScene.startMenuPanel?.hostNetplayButton;

        if (hostNetplayBtn == null)
        {
            return;
        }

        bool isAlreadyInSession = isOpeningLobby || (appInstance.netplayLobby != null && appInstance.netplayLobby.IsInLobby);

        // A session streams the host's game, so it works with any library source.
        bool sourceSupportsNetplay = true;

        hostNetplayBtn.Text = "Host Session";
        hostNetplayBtn.Disabled = isAlreadyInSession;
        hostNetplayBtn.Visible = sourceSupportsNetplay;

        Button joinNetplayBtn = mainScene.startMenuPanel?.joinNetplayButton;

        if (joinNetplayBtn != null)
        {
            joinNetplayBtn.Text = "Join Session";
            joinNetplayBtn.Disabled = isAlreadyInSession;
            joinNetplayBtn.Visible = sourceSupportsNetplay;
        }
    }

    private const int InstallDriverChoice = 0;

    // Hosting starts here. If this computer cannot plug in controllers for guests, the player is
    // told why first and chooses what to do; nothing is installed without that choice.
    public void OnHostNetplayPressed()
    {
        if (appInstance.netplayManager == null || appInstance.netplayLobby == null || appInstance.netplayLobby.IsInLobby || isOpeningLobby)
        {
            return;
        }

        mainScene.startMenuPanel?.Close();

        // A LAN lobby streams nothing. The check comes when the host switches it to Stream.
        bool streamsNothing = appInstance.configManager.LobbyGamesRunOnEveryPc && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux());

        if (!streamsNothing && !CheckCanStream())
        {
            return;
        }

        string missing = StreamVirtualPadBackends.FindMissingRequirement();

        if (missing == null || mainScene.changelogPanel == null)
        {
            HostSession();
            return;
        }

        GD.Print($"[Stream] guest controllers are unavailable: {missing}");

        if (VirtualPadDriverInstaller.IsSupportedPlatform)
        {
            mainScene.changelogPanel.ShowChoices(
                ChangelogPanel.PromptSubject.GuestControllerSetup,
                "[b]Install a controller driver?[/b]\n\n"
                + "For guests to play with their own controllers, this PC needs a small driver called ViGEmBus. "
                + "It lets GillCube plug in a controller for each guest. GillCube downloads it from its maker, Nefarius, "
                + "and Windows asks for your permission once.\n\n"
                + "Guests don't need it. Without it, guests can watch and listen but can't play.",
                new[] { "Install the Driver (Recommended)", "Host Without Guest Controllers", "Cancel" },
                InstallDriverChoice);
            return;
        }

        mainScene.changelogPanel.ShowChoices(
            ChangelogPanel.PromptSubject.GuestControllerSetup,
            "[b]Guests won't be able to use controllers.[/b]\n\n"
            + "GillCube isn't allowed to add controllers on this computer. Installing Steam, or the steam-devices package, "
            + "allows it; then host again.\n\n"
            + "You can host now anyway. Guests can watch and listen but can't play.",
            new[] { "Host Without Guest Controllers", "Cancel" },
            0);
    }

    // False after telling the player why this computer can't send a game to guests.
    public bool CheckCanStream()
    {
        string cannotHost = StreamSupport.WhyCannotHost(AppDirectory);

        if (cannotHost == null)
        {
            return true;
        }

        GD.Print($"[Stream] cannot host: {cannotHost}");
        mainScene.feed?.Post(CouldNotHostTitle, cannotHost, MessageKind.Problem, HostingMessageKey);
        return false;
    }

    public async void OnGuestControllerSetupChosen(int choiceIndex)
    {
        bool canInstall = VirtualPadDriverInstaller.IsSupportedPlatform;
        int hostAnywayChoice = canInstall ? 1 : 0;

        if (choiceIndex == hostAnywayChoice)
        {
            HostSession();
            return;
        }

        if (!canInstall || choiceIndex != InstallDriverChoice)
        {
            return;
        }

        string lastStatus = "";
        FeedMessage message = mainScene.feed?.Begin(DriverTitle);
        bool installed = await VirtualPadDriverInstaller.DownloadAndInstall(
            appInstance,
            () => StreamVirtualPadBackends.FindMissingRequirement() == null,
            status =>
            {
                lastStatus = status;
                message?.Update(DriverTitle, status);
            });

        if (installed)
        {
            message?.Finish(DriverTitle, "Installed");
            HostSession();
            return;
        }

        message?.Finish(DriverTitle, $"{lastStatus} Choose Host Session to try again, or to host without guest controllers.", MessageKind.Problem);
    }

    private const string DriverTitle = "Controller Driver";

    private const string CouldNotHostTitle = "Couldn't Host";
    private const string HostingMessageKey = "hosting";

    // The router can take a few seconds to answer. The menu is closed by then, so nothing else may host or join.
    private bool isOpeningLobby;

    private async void HostSession()
    {
        if (appInstance.netplayManager == null || appInstance.netplayLobby == null || appInstance.netplayLobby.IsInLobby || isOpeningLobby)
        {
            return;
        }

        isOpeningLobby = true;
        FeedMessage message = mainScene.feed?.Begin("Hosting", "Opening the lobby...", HostingMessageKey);

        try
        {
            string problem = await OpenHostedLobby();

            if (problem == null)
            {
                // The lobby itself shows that it worked.
                message?.Dismiss();
            }

            else
            {
                message?.Finish(CouldNotHostTitle, problem, MessageKind.Problem);
            }
        }
        catch (Exception exception)
        {
            GD.PrintErr($"[Netplay] Hosting failed: {exception}");
            message?.Finish(CouldNotHostTitle, "The lobby couldn't be opened. Try it again.", MessageKind.Problem);
        }
        finally
        {
            isOpeningLobby = false;
            RefreshNetplayMenuOption();
        }
    }

    // Null when the lobby is open; otherwise a sentence saying why it isn't.
    private async Task<string> OpenHostedLobby()
    {

        // The port guests receive the stream on. The join code carries it.
        int hostPort = StreamProtocol.DefaultPort;

        string localAddress = appInstance.netplayManager.ResolveLocalHostAddress();

        if (string.IsNullOrEmpty(localAddress))
        {
            return "This device isn't connected to a network.";
        }

        int lobbyPort = appInstance.netplayLobby.ResolveLobbyPort();

        // --netplay-local-only leaves the router alone, for tests on the home network.
        bool asksRouter = !TestPorts.IsLocalOnly && !OS.GetCmdlineUserArgs().Contains("--netplay-local-only");
        bool portsMapped = asksRouter && appInstance.netplayPortMapper != null && await appInstance.netplayPortMapper.TryMapPortsAsync(hostPort, lobbyPort, hostPort + StreamProtocol.BrowserPortOffset, LanTunnel.DefaultPort);
        string externalAddress = portsMapped ? appInstance.netplayPortMapper.ExternalAddress : null;
        bool isInternetReachable = portsMapped
            && !string.IsNullOrEmpty(externalAddress)
            && appInstance.netplayPortMapper.IsPortMapped(hostPort)
            && appInstance.netplayPortMapper.IsPortMapped(lobbyPort);

        string codeAddress = isInternetReachable ? externalAddress : localAddress;
        string joinCode = appInstance.netplayManager.BuildJoinCode(codeAddress, hostPort);

        if (string.IsNullOrEmpty(joinCode))
        {
            appInstance.netplayManager.EndSession();
            appInstance.netplayPortMapper?.ReleasePorts();
            GD.PrintErr($"[Netplay] Could not build a join code for {codeAddress}.");
            return "The join code couldn't be made.";
        }

        string reachabilityNote = isInternetReachable
            ? $"Reachable from the internet at {externalAddress}:{hostPort}."
            : $"Local network only. For internet play, forward ports {lobbyPort}, {hostPort}, {hostPort + StreamProtocol.BrowserPortOffset} and {LanTunnel.DefaultPort} (UDP and TCP) to {localAddress}. {appInstance.netplayPortMapper?.LastFailureReason}";

        if (mainScene.NetplayHandler == null || !mainScene.NetplayHandler.HostLobby(joinCode))
        {
            appInstance.netplayManager.EndSession();
            appInstance.netplayPortMapper?.ReleasePorts();
            GD.PrintErr($"[Netplay] Could not open the lobby on port {lobbyPort}; not handing out a join code.");
            return "The lobby couldn't be opened. Another copy of GillCube may already be hosting.";
        }

        // The menu may have been opened again while the router answered.
        mainScene.startMenuPanel?.Close();

        GD.Print($"[Netplay] Lobby open with code {joinCode}. {reachabilityNote}");
        return null;
    }

    private static string AppDirectory => System.IO.Path.GetDirectoryName(OS.GetExecutablePath());

    public void OnJoinNetplayPressed()
    {
        if (appInstance.netplayManager == null || appInstance.netplayLobby == null)
        {
            return;
        }

        string cannotJoin = StreamSupport.WhyCannotJoin(AppDirectory);

        if (cannotJoin != null)
        {
            GD.Print($"[Stream] cannot join: {cannotJoin}");
            mainScene.startMenuPanel?.ShowNetplayView("Can't Join", $"{cannotJoin}\nPress Back to return.");
            return;
        }

        var discoveredSession = appInstance.netplayDiscovery?.Sessions.FirstOrDefault();

        if (discoveredSession != null)
        {
            JoinResolvedLobby(discoveredSession.HostAddress, discoveredSession.LobbyPort, $"{discoveredSession.Username} on this network");
            return;
        }

        // A code already copied is filled in, ready to confirm.
        string clipboardText = DisplayServer.ClipboardGet();
        bool hasCopiedCode = appInstance.netplayManager.TryParseJoinCode(clipboardText, out _, out _);
        mainScene.startMenuPanel?.ShowJoinCodeEntry(hasCopiedCode ? clipboardText : "", hasCopiedCode ? CopiedCodeHelp : JoinCodeEntryHelp);
    }

    private const string JoinCodeEntryHelp = "Type the host's code, or press Ctrl+V to paste it. Then press Enter.\n"
        + "With a controller: Left and Right move along the code, Up and Down change the character, and Select joins.";
    private const string CopiedCodeHelp = "This is the code you copied. Press Enter or Select to join, or change it first.";

    public void OnJoinCodeEntered(string joinCode)
    {
        if (appInstance.netplayManager == null || appInstance.netplayLobby == null)
        {
            return;
        }

        if (!appInstance.netplayManager.TryParseJoinCode(joinCode, out string hostAddress, out int netplayPort))
        {
            mainScene.startMenuPanel?.ShowJoinCodeEntry(joinCode, "That code doesn't lead to a host. Check it with the host and try again.\n" + JoinCodeEntryHelp);
            return;
        }

        JoinResolvedLobby(hostAddress, appInstance.netplayLobby.ResolveLobbyPort(), $"{hostAddress}:{netplayPort}");
    }

    // A sentence saying why this player can't join a friend's lobby now, or null.
    public string WhyCannotJoinFriend()
    {
        if (appInstance.netplayManager == null || appInstance.netplayLobby == null || mainScene.NetplayHandler == null)
        {
            return "This device can't join sessions.";
        }

        return isOpeningLobby || appInstance.netplayLobby.IsInLobby ? "Leave your lobby first." : StreamSupport.WhyCannotJoin(AppDirectory);
    }

    // Joins the lobby a friend let this player into. Null when it is connecting, otherwise a sentence saying why it can't.
    public string JoinFriend(string joinCode)
    {
        string cannotJoin = WhyCannotJoinFriend();

        if (cannotJoin != null)
        {
            return cannotJoin;
        }

        if (!appInstance.netplayManager.TryParseJoinCode(joinCode, out string hostAddress, out _)
            || !mainScene.NetplayHandler.JoinLobby(hostAddress, appInstance.netplayLobby.ResolveLobbyPort()))
        {
            return "Their lobby couldn't be reached.";
        }

        GD.Print("[Netplay] Joining a friend's lobby.");
        return null;
    }

    private void JoinResolvedLobby(string hostAddress, int lobbyPort, string description)
    {
        if (mainScene.NetplayHandler == null || !mainScene.NetplayHandler.JoinLobby(hostAddress, lobbyPort))
        {
            mainScene.startMenuPanel?.ShowNetplayView("----------", $"Could not connect to {description}.");
            return;
        }

        mainScene.startMenuPanel?.ShowMenuView();
        mainScene.startMenuPanel?.Close();

        GD.Print($"[Netplay] Joining lobby: {description}");
    }

    public void OnNetplayCancelPressed()
    {
        appInstance.netplayManager?.EndSession();
        appInstance.netplayPortMapper?.ReleasePorts();
        mainScene.startMenuPanel?.ShowMenuView();
    }

    public void RefreshFavoriteMenuOption()
    {
        Button favoriteBtn = mainScene.startMenuPanel?.favoriteGameButton;

        if (favoriteBtn == null)
        {
            return;
        }

        var selectedGame = mainScene.GameListHandler.currentlySelectedGame;
        favoriteBtn.Visible = appInstance.Library.Has(LibraryFeatures.Favorites);

        if (!appInstance.dataBus.HasFavoriteCollection)
        {
            favoriteBtn.Disabled = true;
            favoriteBtn.Text = "No Favorites Collection On Server";
            return;
        }

        favoriteBtn.Disabled = selectedGame == null;

        if (selectedGame == null)
        {
            favoriteBtn.Text = "Add to Favorites";
            return;
        }

        favoriteBtn.Text = appInstance.dataBus.IsFavorite(selectedGame.Id) ? "Remove from Favorites" : "Add to Favorites";
    }

    public async void OnFavoriteGamePressed()
    {
        var selectedGame = mainScene.GameListHandler.currentlySelectedGame;

        if (selectedGame == null || !appInstance.dataBus.HasFavoriteCollection)
        {
            return;
        }

        Button favoriteBtn = mainScene.startMenuPanel?.favoriteGameButton;
        bool shouldBecomeFavorite = !appInstance.dataBus.IsFavorite(selectedGame.Id);

        if (favoriteBtn != null)
        {
            favoriteBtn.Disabled = true;
            favoriteBtn.Text = shouldBecomeFavorite ? "Adding..." : "Removing...";
        }

        bool changeSucceeded = await appInstance.rommApi.SetRomInCollectionAsync(appInstance.dataBus.favoriteCollectionId, selectedGame.Id, shouldBecomeFavorite);

        if (changeSucceeded)
        {
            appInstance.dataBus.ApplyFavoriteChange(selectedGame, shouldBecomeFavorite);
        }

        RefreshFavoriteMenuOption();
    }

    public void OnUpdateEmulatorPressed()
    {
        string mappedEmulator = GetCurrentEmulator();

        if (string.IsNullOrEmpty(mappedEmulator) || appInstance.emulatorManager.IsEmulatorInstalling(mappedEmulator))
        {
            return;
        }

        mainScene.startMenuPanel?.Close();

        mainScene.OpenReleasePicker(mappedEmulator);
    }

    public void OnUninstallEmulatorPressed() => OnUninstallEmulatorPressed(false);

    // asksEvenIfMissing shows the question with no emulator installed, for a layout capture.
    public async void OnUninstallEmulatorPressed(bool asksEvenIfMissing)
    {
        string mappedEmulator = GetCurrentEmulator();
        bool isInstalled = !string.IsNullOrEmpty(mappedEmulator) && appInstance.emulatorManager.IsEmulatorInstalled(mappedEmulator);

        if (!isInstalled && !asksEvenIfMissing)
        {
            return;
        }

        string emulatorName = string.IsNullOrEmpty(mappedEmulator) ? "the emulator" : appInstance.emulatorManager.GetEmulatorDisplayName(mappedEmulator);
        mainScene.startMenuPanel?.Close();

        bool sure = await mainScene.overlays.ConfirmHoldAsync($"Uninstall {emulatorName}?",
            "Your saves stay. Games that use it need it installed again before they start.",
            "Hold to uninstall", "Keep It");

        if (!sure || !isInstalled)
        {
            mainScene.gameList?.GrabFocus();
            return;
        }

        appInstance.emulatorManager.UninstallEmulator(mappedEmulator);

        if (mainScene.GameListHandler.currentlySelectedGame != null)
        {
            mainScene.GameListHandler.UpdateDetailsPanelButtons(mainScene.GameListHandler.currentlySelectedGame);
        }

        mainScene.gameList?.GrabFocus();
    }

    public void OnSelectBiosMenuPressed()
    {
        if (mainScene.GameListHandler.CurrentSystemIsCollection)
        {
            return;
        }

        mainScene.startMenuPanel?.ShowBiosView();
    }

    public void PopulateBiosSelector()
    {
        VBoxContainer biosList = mainScene.startMenuPanel?.biosList;

        if (biosList == null)
        {
            return;
        }

        foreach (Node child in biosList.GetChildren())
        {
            biosList.RemoveChild(child);
            child.QueueFree();
        }

        if (mainScene.GameListHandler.gameSystems == null || mainScene.GameListHandler.currentGameSystemIndex < 0 || mainScene.GameListHandler.currentGameSystemIndex >= mainScene.GameListHandler.gameSystems.Count)
        {
            return;
        }

        var system = mainScene.GameListHandler.gameSystems[mainScene.GameListHandler.currentGameSystemIndex];

        var firmwareDir = appInstance.configManager.BiosPath.PathJoin(system.Slug);
        var localFiles = new string[0];

        if (Godot.FileAccess.FileExists(firmwareDir) || Godot.DirAccess.DirExistsAbsolute(firmwareDir))
        {
            if (Godot.DirAccess.DirExistsAbsolute(firmwareDir))
            {
                localFiles = Godot.DirAccess.GetFilesAt(firmwareDir);
            }
        }

        if (localFiles.Length > 0)
        {
            foreach (var fileName in localFiles)
            {
                Button btn = new Button();
                btn.Text = fileName;
                btn.Alignment = HorizontalAlignment.Left;
                btn.ThemeTypeVariation = "ListButton";
                btn.Pressed += () =>
                {
                    system.PrefferedFirmware = firmwareDir.PathJoin(fileName);
                    mainScene.startMenuPanel?.ShowMenuView();
                };
                biosList.AddChild(btn);
            }
        }
        else
        {
            Label lbl = new Label();
            lbl.Text = "No bios/firmware found.";
            biosList.AddChild(lbl);
        }

        if (biosList.GetChildCount() > 0 && biosList.GetChild(0) is Control firstChild)
        {
            firstChild.GrabFocus();
        }
    }

    public void OnSettingsMenuPressed()
    {
        mainScene.startMenuPanel?.Close();

        mainScene.SettingsHandler.ToggleSettingsMenu();
    }

    // The system whose games are showing, or null on a collection such as Favorites.
    private GameSystem FindCurrentSystemWithSettings()
    {
        var gameSystems = mainScene.GameListHandler.gameSystems;
        int index = mainScene.GameListHandler.currentGameSystemIndex;

        if (gameSystems == null || index < 0 || index >= gameSystems.Count || gameSystems[index].IsCollection)
        {
            return null;
        }

        return gameSystems[index];
    }

    public void UpdateSystemSettingsMenuOption()
    {
        GameSystem currentSystem = FindCurrentSystemWithSettings();
        mainScene.startMenuPanel.systemSettingsButton.Visible = currentSystem != null;

        if (currentSystem != null)
        {
            mainScene.startMenuPanel.systemSettingsButton.Text = currentSystem.Name + " Settings";
        }
    }

    public void OnSystemSettingsMenuPressed()
    {
        GameSystem currentSystem = FindCurrentSystemWithSettings();

        if (currentSystem == null)
        {
            return;
        }

        mainScene.startMenuPanel?.Close();
        mainScene.SettingsHandler.OpenSettingsSection(currentSystem.Name);
    }

    public void OnRefreshGamesPressed()
    {
        appInstance.cacheManager?.RebuildGameCache();
    }

    public async void OnRefreshCurrentSystemGamesPressed()
    {
        if (mainScene.GameListHandler.gameSystems == null || mainScene.GameListHandler.currentGameSystemIndex < 0 || mainScene.GameListHandler.currentGameSystemIndex >= mainScene.GameListHandler.gameSystems.Count)
        {
            return;
        }

        GameSystem currentSystem = mainScene.GameListHandler.gameSystems[mainScene.GameListHandler.currentGameSystemIndex];

        if (currentSystem.IsCollection)
        {
            return;
        }

        mainScene.startMenuPanel?.Close();

        if (isRefreshingGames)
        {
            return;
        }

        isRefreshingGames = true;
        FeedMessage message = mainScene.feed?.Begin(currentSystem.Name, "Refreshing games...");

        try
        {
            await RefreshGamesOf(currentSystem, count => message?.Update(currentSystem.Name, $"Found {count} games..."));
            message?.Finish(currentSystem.Name, "Games refreshed");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Library] {currentSystem.Slug} could not be refreshed: {exception.Message}");
            message?.Finish(currentSystem.Name, "The games couldn't be refreshed. Check your connection and try again.", MessageKind.Problem);
        }

        finally
        {
            isRefreshingGames = false;
        }
    }

    private bool isRefreshingGames;

    private async System.Threading.Tasks.Task RefreshGamesOf(GameSystem currentSystem, Action<int> onFound)
    {
        ILibraryBackend library = appInstance.Library;

        // A local scan reads the folders again, so the system's games come from a fresh scan.
        if (!library.Has(LibraryFeatures.Cache))
        {
            await library.ConnectAsync(appInstance.configManager);
        }

        List<Game> allGamesForSystem = await library.GetGamesAsync(currentSystem,
            onFound);

        appInstance.dataBus.gameCache[currentSystem.Id] = allGamesForSystem;

        if (library.Has(LibraryFeatures.Cache))
        {
            appInstance.cacheManager?.SaveCache(appInstance.dataBus.systems, appInstance.dataBus.gameCache);
        }

        RecompLibrary.Merge(appInstance);
        mainScene.GameListHandler.games = appInstance.dataBus.gameCache;
        mainScene.GameListHandler.ApplyFiltersAndRefresh();
    }

    public void OnOpenRomsFolderPressed()
    {
        mainScene.startMenuPanel?.Close();

        ConfigManager config = appInstance.configManager;
        bool isLocal = config.LibrarySource == LibrarySources.Local;
        string folder = isLocal ? config.LocalLibraryPath : config.RomsPath;

        if (!isLocal)
        {
            System.IO.Directory.CreateDirectory(folder);
        }

        if (System.IO.Directory.Exists(folder) && OS.ShellShowInFileManager(folder, true) == Error.Ok)
        {
            return;
        }

        GD.PrintErr($"[Menu] Could not open the ROMs folder: {folder}");
        mainScene.feed?.Post("That folder couldn't be opened.", kind: MessageKind.Problem);
    }

    public void OnQuitPressed()
    {
        mainScene.GetTree().Quit();
    }

    public void OnRandomGamePressed()
    {
        if (mainScene.GameListHandler.currentlyShownGames.Count > 0)
        {
            int randomIndex = new Random().Next(mainScene.GameListHandler.currentlyShownGames.Count);
            mainScene.GameListHandler.OnGameSelected(randomIndex);

            if (mainScene.ActiveGameList != null)
            {
                mainScene.ActiveGameList.SelectIndex(randomIndex, false);
            }

            mainScene.startMenuPanel?.Close();

            mainScene.gameList?.GrabFocus();
        }
    }
}
