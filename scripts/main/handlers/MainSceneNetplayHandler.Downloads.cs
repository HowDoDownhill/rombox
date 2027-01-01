using System;
using System.Collections.Generic;
using System.Linq;

// What this player still downloads for the lobby's game: the game itself, its port or its emulator.
// The main button shows it, and the player's row tells everyone else.
public partial class MainSceneNetplayHandler
{
    // The other players hear about it in steps, so a download doesn't fill the lobby's connection.
    private const int PreparednessStep = 5;

    // The share done, 0 to 1, by the name each download has in Installs.
    private readonly Dictionary<string, float> lobbyDownloads = new Dictionary<string, float>();
    private int shownDownloadPercent = -1;
    private int reportedDownloadPercent = -1;

    private void OnLobbyDownloadProgress(string fileName, long currentBytes, long totalBytes, string gameId)
    {
        if (!IsLobbyVisible || !IsForLobbyGame(fileName, gameId))
        {
            return;
        }

        float share = totalBytes > 0 ? Math.Clamp((float)currentBytes / totalBytes, 0f, 1f) : 0f;
        bool isNew = !lobbyDownloads.ContainsKey(fileName);
        lobbyDownloads[fileName] = share;
        int percent = (int)(share * 100);

        if (isNew || percent / PreparednessStep != reportedDownloadPercent / PreparednessStep)
        {
            reportedDownloadPercent = percent;
            shownDownloadPercent = percent;
            ReportPreparednessIfInLobby();
        }
        else if (percent != shownDownloadPercent)
        {
            shownDownloadPercent = percent;
            RefreshLobbyActionButton();
        }
    }

    private bool IsForLobbyGame(string fileName, string gameId)
    {
        Game game = ResolveSelectedLobbyGame() ?? (IsLanSelection ? ResolveLanGame() : null);

        if (game != null && gameId == game.Id.ToString())
        {
            return true;
        }

        if (LanEmulatorName is string lanEmulator)
        {
            return fileName == ResolveEmulatorDisplayName(lanEmulator);
        }

        if (IsLanSelection)
        {
            return fileName == RecompLibrary.FindCatalogEntry(LanPortId)?.ProjectName;
        }

        return IsHostingLobby && game != null && fileName == ResolveEmulatorDisplayName(ResolveLobbyGameAction()?.EmulatorName);
    }

    private bool IsHostingLobby => appInstance.netplayLobby?.IsHosting == true;

    // Null when nothing for this game is on its way. step rounds the percentage down.
    private string DescribeLobbyDownload(out float share, int step = 1)
    {
        share = 0;

        if (IsLanSelection && LanPortId is { Length: > 0 } portId && appInstance.emulatorManager.IsRecompBuildInLine(portId))
        {
            EmulatorManager emulators = appInstance.emulatorManager;

            if (!string.Equals(emulators.RecompSetupId, portId, StringComparison.OrdinalIgnoreCase))
            {
                return "Waiting to build";
            }

            share = emulators.RecompSetupPercent / 100f;
            return share > 0 ? $"Building {emulators.RecompSetupPercent / step * step}%" : "Building";
        }

        // Another game may have been picked since.
        string name = lobbyDownloads.Keys.FirstOrDefault(IsStillForLobbyGame);

        if (name == null)
        {
            return null;
        }

        share = lobbyDownloads[name];

        if (appInstance.downloadManager.IsWaiting(name))
        {
            return "Waiting to download";
        }

        return share >= 1 ? "Installing" : $"Downloading {(int)(share * 100) / step * step}%";
    }

    private bool IsStillForLobbyGame(string name)
    {
        string gameId = (ResolveSelectedLobbyGame() ?? (IsLanSelection ? ResolveLanGame() : null))?.Id.ToString();
        return IsForLobbyGame(name, appInstance.downloadManager.GameIdOf(name) is string id && id == gameId ? id : null);
    }

    // The port this player lacks for a LAN game, when their own library offers it.
    private CatalogRecomp FindPortToInstall(out Game game)
    {
        game = null;
        string portId = LanPortId;

        if (string.IsNullOrEmpty(portId) || RecompInstaller.ReadRecord(appInstance.configManager, portId) != null)
        {
            return null;
        }

        CatalogRecomp Offered(Game candidate) => candidate?.AvailableRecomps?.FirstOrDefault(port => IsSamePort(port.Id, portId));
        Game selected = ResolveSelectedLobbyGame();
        game = Offered(selected) != null
            ? selected
            : appInstance.dataBus.gameCache.Where(cached => cached.Key >= 0 && cached.Value != null).SelectMany(cached => cached.Value).FirstOrDefault(candidate => Offered(candidate) != null);
        return Offered(game);
    }

    // The game this player's port still needs for a LAN game, when it can be downloaded.
    private Game FindGameToDownload()
    {
        string problem = IsLanSelection ? DescribeLanProblem() : null;
        Game game = problem == NeedsGame || problem?.Contains(HostHasAnother) == true ? ResolveLanGame() : null;

        // Another version than the host's wouldn't help.
        if (problem != NeedsGame && game != null && GameVersions.CompareLabels(GameVersions.LabelOf(game), appInstance.netplayLobby.SelectedGameVersion) != 0)
        {
            return null;
        }

        return game != null && appInstance.Library.Has(LibraryFeatures.Downloads) && !mainScene.GameListHandler.CheckIfGameIsDownloaded(game) ? game : null;
    }

    // The installed port that still has to be built on this PC, and isn't being built already.
    private RecompInstallRecord FindPortToBuild(out Game game)
    {
        game = null;

        if (LanPortId == null || DescribeLanProblem()?.StartsWith(NeedsBuild) != true || appInstance.emulatorManager.IsRecompBuildInLine(LanPortId))
        {
            return null;
        }

        game = ResolveLanGame();
        return RecompInstaller.ReadRecord(appInstance.configManager, LanPortId);
    }

    // The emulator this player lacks for a LAN game, unless it is being installed already.
    private string FindEmulatorToInstall()
    {
        string emulatorName = LanEmulatorName;
        return emulatorName != null && ResolveLanGame() != null && ReadEmulatorLan(emulatorName) != null && !appInstance.emulatorManager.IsEmulatorInstalled(emulatorName) && !appInstance.emulatorManager.IsEmulatorInstalling(emulatorName) ? emulatorName : null;
    }

    // The main button gets what this player lacks for a LAN game. False when there is nothing to get.
    private bool ShowLanInstall()
    {
        if (FindPortToInstall(out _) is CatalogRecomp port)
        {
            lobbyView.ShowAction($"Install {port.ProjectName}", true);
            return true;
        }

        if (FindEmulatorToInstall() is string emulatorName)
        {
            lobbyView.ShowAction($"Install {ResolveEmulatorDisplayName(emulatorName)}", true);
            return true;
        }

        if (FindGameToDownload() is Game game)
        {
            lobbyView.ShowAction($"Download {game.Name}", true);
            return true;
        }

        if (FindPortToBuild(out _) is RecompInstallRecord installed)
        {
            lobbyView.ShowAction($"Build {installed.ProjectName}", true);
            return true;
        }

        return false;
    }

    private bool StartLanInstall()
    {
        if (!IsLanSelection)
        {
            return false;
        }

        if (FindPortToInstall(out Game portGame) is CatalogRecomp port)
        {
            mainScene.InstallPickedRecomp(portGame, port.Id);
            return true;
        }

        if (FindEmulatorToInstall() is string emulatorName)
        {
            _ = appInstance.emulatorManager.InstallEmulator(emulatorName);
            RefreshLobbyPanel();
            return true;
        }

        if (FindGameToDownload() is Game game)
        {
            mainScene.DownloadHandler.DownloadGame(game);
            return true;
        }

        if (FindPortToBuild(out Game builtGame) is RecompInstallRecord installed)
        {
            _ = mainScene.BuildRecompForLobby(builtGame, installed.Id);
            return true;
        }

        return false;
    }
}
