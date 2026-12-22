using Godot;
using System;
using System.Linq;

public class MainSceneDownloadHandler
{
    private MainScene mainScene;
    private AppInstance appInstance;

    public MainSceneDownloadHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
    }

    public void SetupDownloadsList()
    {
        mainScene.downloadsListContainer?.Close(false);
    }

    public void SwapLists()
    {
        mainScene.SectionHandler.ToggleDownloads();
    }

    public void OnCancelDownloadPressed()
    {
        if (mainScene.downloadProgressUI != null)
        {
            mainScene.downloadProgressUI.CancelSelectedDownload();
        }
    }

    private readonly System.Collections.Generic.HashSet<int> gamesBeingAskedAbout = new System.Collections.Generic.HashSet<int>();

    public async void DownloadGame(Game game)
    {
        if (game == null || !gamesBeingAskedAbout.Add(game.Id))
        {
            return;
        }

        try
        {
            await TakeCurrentFilesAsync(game);

            if (GodotObject.IsInstanceValid(mainScene) && mainScene.IsInsideTree())
            {
                StartDownload(game);
            }
        }

        catch (System.Exception exception)
        {
            GD.PrintErr($"{game.Name} was not downloaded: {exception}");
        }

        finally
        {
            gamesBeingAskedAbout.Remove(game.Id);
        }
    }

    // RomM gives a file a new id when it is moved, replaced or added, and leaves the game's own
    // time of change as it was, so the check at start can miss it. The saved list is brought up
    // to date here. When the server can't be asked, the saved list is used as it is.
    private async System.Threading.Tasks.Task TakeCurrentFilesAsync(Game game)
    {
        Game current = await appInstance.rommApi.TryGetGameAsync(game.Id);

        if (current?.Files == null || current.Files.Count == 0 || (game.RomFullPath == current.RomFullPath && HaveSameFiles(game, current)))
        {
            return;
        }

        GD.Print($"The files of {game.Name} changed on the server; using the new list of {current.Files.Count}.");
        game.Files = current.Files;
        game.LocalFilename = current.LocalFilename;
        game.RomFullPath = current.RomFullPath;
        game.HasMultipleFiles = current.HasMultipleFiles;
        game.FileSizeBytes = current.FileSizeBytes;
        await appInstance.cacheManager.SaveCacheInBackground(appInstance.dataBus.systems, appInstance.dataBus.gameCache);
    }

    private static bool HaveSameFiles(Game saved, Game current)
    {
        return saved.Files != null && saved.Files
            .Select(file => (file.Id, file.FilePath, file.FileName))
            .ToHashSet()
            .SetEquals(current.Files.Select(file => (file.Id, file.FilePath, file.FileName)));
    }

    private void StartDownload(Game game)
    {
        if (game == null || game.Files == null || !game.Files.Any())
        {
            GD.PrintErr($"No files found for game: {game?.Name}");
            return;
        }

        string systemFolder = System.IO.Path.GetFullPath(ProjectSettings.GlobalizePath(appInstance.configManager.RomsPath.PathJoin(game.System.Slug)));
        string stagingFolder = System.IO.Path.Combine(systemFolder, StagingFolderPrefix(game) + System.Guid.NewGuid().ToString("N"));
        var parts = new System.Collections.Generic.List<DownloadManager.DownloadPart>();

        try
        {
            System.IO.Directory.CreateDirectory(systemFolder);
            RemoveAbandonedDownloads(systemFolder, game);

            foreach (RomFile file in game.Files)
            {
                string destinationPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(stagingFolder, PathInsideGame(game, file)));

                if (!destinationPath.StartsWith(stagingFolder + System.IO.Path.DirectorySeparatorChar, System.StringComparison.Ordinal))
                {
                    GD.PrintErr($"{game.Name} was not downloaded: {file.FileName} would be written outside its folder.");
                    return;
                }

                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destinationPath));
                parts.Add(new DownloadManager.DownloadPart { Url = appInstance.rommApi.GetRomFileContentUrl(game, file), DestinationPath = destinationPath });
            }
        }

        catch (System.Exception folderException)
        {
            GD.PrintErr($"{game.Name} was not downloaded: {folderException.Message}");
            return;
        }

        string entryName = game.Files[0].FileName + ".part";

        GD.Print($"Starting download for {game.Name}: {parts.Count} file(s) to {stagingFolder}");

        appInstance.downloadManager.DownloadFiles(
            entryName,
            parts,
            stagingFolder,
            appInstance.rommApi.GetAuthHeaders(),
            (_) => HandleRomDownloadCompletion(entryName, stagingFolder, systemFolder, game),
            game.Id.ToString(),
            game.FileSizeBytes);

        mainScene.GameListHandler.UpdateDetailsPanelButtons(game);
    }

    // The files arrive in a folder beside the system's games and are moved into place once all of
    // them are there. They stay on one drive, so the move takes no time and no extra space.
    private static string StagingFolderPrefix(Game game)
    {
        return $".downloading-{game.Id}-";
    }

    // What a closed or crashed RomBox left of an earlier download of this game.
    private static void RemoveAbandonedDownloads(string systemFolder, Game game)
    {
        foreach (string abandonedFolder in System.IO.Directory.GetDirectories(systemFolder, StagingFolderPrefix(game) + "*"))
        {
            try
            {
                System.IO.Directory.Delete(abandonedFolder, true);
            }

            catch (System.Exception deleteException)
            {
                GD.PrintErr($"Could not remove {abandonedFolder}: {deleteException.Message}");
            }
        }
    }

    // A game that is a folder of its own (a PS3 or PS4 folder copy, an extracted disc, a Switch
    // game with its update and add-on files, an Xbox 360 game with its title update) keeps its folders. Any other game's files sit side by side.
    private static string PathInsideGame(Game game, RomFile file)
    {
        if (!RomLocation.IsFolderGame(game) || string.IsNullOrEmpty(file.FilePath))
        {
            return file.FileName;
        }

        string gameFolder = RomLocation.Normalized(game.RomFullPath) + "/";
        string fileFolder = RomLocation.Normalized(file.FilePath) + "/";

        return fileFolder.StartsWith(gameFolder, System.StringComparison.Ordinal)
            ? System.IO.Path.Combine(fileFolder.Substring(gameFolder.Length), file.FileName)
            : file.FileName;
    }

    private void HandleRomDownloadCompletion(string entryName, string stagingFolder, string systemFolder, Game game)
    {
        bool isFolderGame = RomLocation.IsFolderGame(game);
        string gameFolder = isFolderGame ? RomLocation.FolderFor(appInstance.configManager, game) : null;

        System.Threading.Tasks.Task.Run(() =>
        {
            bool movedIntoPlace = MoveDownloadIntoPlace(stagingFolder, systemFolder, gameFolder);

            Callable.From(() => HandleGameInPlace(entryName, game, movedIntoPlace)).CallDeferred();
        });
    }

    private static bool MoveDownloadIntoPlace(string stagingFolder, string systemFolder, string gameFolder)
    {
        try
        {
            if (gameFolder != null)
            {
                if (System.IO.Directory.Exists(gameFolder))
                {
                    System.IO.Directory.Delete(gameFolder, true);
                }

                System.IO.Directory.Move(stagingFolder, gameFolder);
                GD.Print($"Downloaded the game folder {gameFolder}");
                return true;
            }

            foreach (string downloadedFile in System.IO.Directory.GetFiles(stagingFolder))
            {
                string finalPath = System.IO.Path.Combine(systemFolder, System.IO.Path.GetFileName(downloadedFile));
                System.IO.File.Move(downloadedFile, finalPath, true);
                GD.Print($"Downloaded {finalPath}");
            }

            System.IO.Directory.Delete(stagingFolder, true);
            return true;
        }

        catch (System.Exception moveException)
        {
            GD.PrintErr($"Could not move the download in {stagingFolder} into place: {moveException.Message}");
            return false;
        }
    }

    private string SevenZipPath => OS.HasFeature("windows")
        ? System.IO.Path.Combine(appInstance.configManager.ToolsPath, "7zip", "windows", "7za.exe")
        : System.IO.Path.Combine(appInstance.configManager.ToolsPath, "7zip", "linux", "7zz");

    private readonly System.Collections.Generic.HashSet<int> installingPcGameIds = new System.Collections.Generic.HashSet<int>();

    public bool IsInstallingPcGame(Game game)
    {
        return game != null && installingPcGameIds.Contains(game.Id);
    }

    // A PC game's download is the archive of its folder. It is unpacked into the game's own
    // folder and the archive is removed, so the game takes its space once.
    private void InstallDownloadedPcGame(string entryName, Game game)
    {
        string archivePath = RomLocation.For(appInstance.configManager, game);
        string installFolder = PcGames.InstallFolder(appInstance.configManager, game);
        string sevenZipPath = ProjectSettings.GlobalizePath(SevenZipPath);

        appInstance.downloadManager.ReportDownloadStage(entryName, "Installing...");
        installingPcGameIds.Add(game.Id);

        System.Threading.Tasks.Task.Run(() =>
        {
            bool installed = PcGames.Install(sevenZipPath, archivePath, installFolder, out string failure);

            if (!installed)
            {
                GD.PrintErr($"[PC] {game.Name} was not installed: {failure}");
            }

            try
            {
                System.IO.File.Delete(archivePath);
            }

            catch (System.Exception deleteFailure)
            {
                GD.PrintErr($"[PC] could not remove {archivePath}: {deleteFailure.Message}");
            }

            Callable.From(() =>
            {
                installingPcGameIds.Remove(game.Id);
                appInstance.downloadManager.CloseDeferredDownload(entryName, installed);
                mainScene.GameListHandler.UpdateDetailsPanelButtons(mainScene.GameListHandler.currentlySelectedGame ?? game);
                mainScene.GameListHandler.RefreshGameList();
            }).CallDeferred();
        });
    }

    // A local library keeps the archive where the user put it. Installing unpacks a copy into RomBox's folder.
    public void InstallLocalPcGame(Game game)
    {
        string archivePath = RomLocation.For(appInstance.configManager, game);
        string installFolder = PcGames.InstallFolder(appInstance.configManager, game);

        if (archivePath == null || installFolder == null || installingPcGameIds.Contains(game.Id))
        {
            return;
        }

        string sevenZipPath = ProjectSettings.GlobalizePath(SevenZipPath);
        var transfer = appInstance.downloadManager.BeginExternalTransfer(game.Name);
        appInstance.downloadManager.ReportExternalTransferStage(transfer, "Installing...");
        installingPcGameIds.Add(game.Id);
        mainScene.GameListHandler.UpdateDetailsPanelButtons(game);

        System.Threading.Tasks.Task.Run(() =>
        {
            bool installed = PcGames.Install(sevenZipPath, archivePath, installFolder, out string failure);

            if (!installed)
            {
                GD.PrintErr($"[PC] {game.Name} was not installed: {failure}");
            }

            appInstance.downloadManager.CompleteExternalTransfer(transfer, installed);

            Callable.From(() =>
            {
                installingPcGameIds.Remove(game.Id);
                mainScene.GameListHandler.UpdateDetailsPanelButtons(mainScene.GameListHandler.currentlySelectedGame ?? game);
                mainScene.GameListHandler.RefreshGameList();
            }).CallDeferred();
        });
    }

    private void HandleGameInPlace(string entryName, Game game, bool movedIntoPlace)
    {
        if (movedIntoPlace && PcGames.IsPcGame(game))
        {
            InstallDownloadedPcGame(entryName, game);
            return;
        }

        appInstance.downloadManager.CloseDeferredDownload(entryName, movedIntoPlace);

        mainScene.GameListHandler.UpdateDetailsPanelButtons(game);
        mainScene.GameListHandler.RefreshGameList();
        mainScene.NetplayHandler?.WarmRomHashForNetplay(game);
        mainScene.NetplayHandler?.OnLocalRomLibraryChanged();
    }

    public void OnDownloadFailed(string fileName)
    {
        mainScene.LibraryHandler?.ShowNote($"{DownloadProgressDisplay.DescribeEntryName(fileName)} didn't finish downloading. Try it again.");
    }

    public void OnDownloadCompleted(string fileName, bool success)
    {
        mainScene.GameListHandler.RefreshGameList();
        // The finished entry leaves the list a moment after this, and the tags follow it.
        mainScene.GetTree().CreateTimer(0.5).Timeout += mainScene.GameListHandler.RefreshRecompBadges;
    }

}
