using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

// One press of the main button installs everything a game needs: first its emulator, then the game.
public class MainSceneInstallHandler
{
    private const int EmulatorWaitMilliseconds = 250;

    private readonly MainScene mainScene;
    private readonly AppInstance appInstance;
    private readonly HashSet<int> installingGameIds = new HashSet<int>();

    public MainSceneInstallHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
    }

    // True when the new version is in place.
    public async Task<bool> UpdateEmulatorAsync(Game game, string emulatorName, ReleaseOption release)
    {
        if (!installingGameIds.Add(game.Id))
        {
            return false;
        }

        try
        {
            Task<bool> update = appInstance.emulatorManager.InstallEmulator(emulatorName, release);
            RefreshButtons(game);

            if (await update)
            {
                return true;
            }

            ShowNote($"{appInstance.emulatorManager.GetEmulatorDisplayName(emulatorName)} didn't update. Check your connection and try again.");
            return false;
        }

        finally
        {
            installingGameIds.Remove(game.Id);
            RefreshButtons(game);
        }
    }

    public bool IsInstalling(Game game)
    {
        return game != null && installingGameIds.Contains(game.Id);
    }

    public string InstallingLabel(Game game)
    {
        if (appInstance.downloadManager.IsDownloadingGame(game.Id.ToString()))
        {
            return appInstance.downloadManager.IsGameWaiting(game.Id.ToString()) ? "Waiting to Download" : "Downloading...";
        }

        string emulatorName = appInstance.emulatorManager.GetMappedEmulator(game.PlatformSlug);

        return appInstance.emulatorManager.IsEmulatorInstalling(emulatorName)
            ? $"Installing {appInstance.emulatorManager.GetEmulatorDisplayName(emulatorName)}..."
            : "Installing...";
    }

    // Installs the newest version of the emulator, then downloads the game when it isn't here yet.
    // The game is checked first, so nothing is installed for a game that can't be downloaded.
    public async Task InstallEmulatorAndGameAsync(Game game, string emulatorName)
    {
        if (game == null || string.IsNullOrEmpty(emulatorName) || !installingGameIds.Add(game.Id))
        {
            return;
        }

        try
        {
            RefreshButtons(game);
            bool needsGame = appInstance.Library.Has(LibraryFeatures.Downloads) && !mainScene.GameListHandler.CheckIfGameIsDownloaded(game);

            if (needsGame && await mainScene.DownloadHandler.WhyNotDownloadableAsync(game) is string problem)
            {
                ShowNote(problem);
                return;
            }

            if (!await InstallEmulatorAsync(game, emulatorName))
            {
                ShowNote($"{appInstance.emulatorManager.GetEmulatorDisplayName(emulatorName)} didn't install. Check your connection and try again.");
                return;
            }

            if (needsGame && IsMainSceneOpen && !appInstance.downloadManager.IsDownloadingGame(game.Id.ToString()))
            {
                await mainScene.DownloadHandler.DownloadGameAsync(game);
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"{game.Name} was not installed: {exception}");
            ShowNote($"{game.Name} didn't install. Try it again.");
        }

        finally
        {
            installingGameIds.Remove(game.Id);
            RefreshButtons(game);
        }
    }

    // Another game may be installing the same emulator already. This one waits for it and uses it.
    private async Task<bool> InstallEmulatorAsync(Game game, string emulatorName)
    {
        EmulatorManager emulators = appInstance.emulatorManager;
        bool waited = false;

        while (emulators.IsEmulatorInstalling(emulatorName))
        {
            waited = true;
            await Task.Delay(EmulatorWaitMilliseconds);
        }

        if (waited)
        {
            return emulators.IsEmulatorInstalled(emulatorName);
        }

        Task<bool> install = emulators.InstallEmulator(emulatorName);
        RefreshButtons(game);
        return await install;
    }

    // A recomp just installed for this game may read the player's copy of it. The copy is then
    // downloaded right away, so the next press can start the recomp. True when its download is on the way.
    public async Task<bool> DownloadGameForRecompAsync(Game game, string recompId)
    {
        if (!IsMainSceneOpen || !appInstance.Library.Has(LibraryFeatures.Downloads)
            || mainScene.GameListHandler.CheckIfGameIsDownloaded(game))
        {
            return false;
        }

        if (appInstance.downloadManager.IsDownloadingGame(game.Id.ToString()))
        {
            return true;
        }

        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, recompId);

        if (record == null)
        {
            return false;
        }

        RecompSetup.Plan(appInstance.configManager, record, RecompLibrary.FindCatalogEntry(recompId), game, out string failure);

        return failure != null && failure.Contains(RecompSetup.NeedsDownloadMessage) && await mainScene.DownloadHandler.DownloadGameAsync(game);
    }

    private bool IsMainSceneOpen => GodotObject.IsInstanceValid(mainScene) && mainScene.IsInsideTree();

    private void ShowNote(string message)
    {
        if (IsMainSceneOpen)
        {
            mainScene.LibraryHandler?.ShowNote(message, true);
        }
    }

    private void RefreshButtons(Game game)
    {
        if (IsMainSceneOpen)
        {
            mainScene.GameListHandler.UpdateDetailsPanelButtons(mainScene.GameListHandler.currentlySelectedGame ?? game);
        }
    }
}
