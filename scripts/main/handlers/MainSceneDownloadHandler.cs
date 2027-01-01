using Godot;
using System;
using System.Collections.Generic;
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

    // startedText takes the place of "Download started" in the message feed.
    public void DownloadGame(Game game, string startedText = null)
    {
        _ = DownloadGameAsync(game, startedText);
    }

    // Starts the game's download. False when it can't be downloaded; a note then says why.
    public async System.Threading.Tasks.Task<bool> DownloadGameAsync(Game game, string startedText = null)
    {
        if (game == null || !gamesBeingAskedAbout.Add(game.Id))
        {
            return false;
        }

        try
        {
            await TakeCurrentFilesAsync(game);

            if (!GodotObject.IsInstanceValid(mainScene) || !mainScene.IsInsideTree())
            {
                return false;
            }

            if (WhyNotDownloadable(game) is string problem)
            {
                GD.PrintErr($"{game.Name} was not downloaded: {problem}");
                mainScene.LibraryHandler?.ShowNote(problem, true);
                return false;
            }

            return StartDownload(game, startedText);
        }

        catch (System.Exception exception)
        {
            GD.PrintErr($"{game.Name} was not downloaded: {exception}");
            return false;
        }

        finally
        {
            gamesBeingAskedAbout.Remove(game.Id);
        }
    }

    // The same checks before a longer install, so an emulator isn't fetched for a game that can't follow.
    public async System.Threading.Tasks.Task<string> WhyNotDownloadableAsync(Game game)
    {
        await TakeCurrentFilesAsync(game);
        return WhyNotDownloadable(game);
    }

    // Room left on the drive besides the game, so that a download doesn't fill it to the last byte.
    private const long SpareBytes = 512L * 1024 * 1024;

    private string WhyNotDownloadable(Game game)
    {
        if (game.MissingFromFs || game.Files == null || game.Files.Count == 0)
        {
            return $"{game.Name} is missing from the server.";
        }

        // A PC game's archive and its unpacked copy are on the drive together until it is installed.
        // The downloads already in line need their room too.
        long neededBytes = game.FileSizeBytes * (PcGames.IsPcGame(game) ? 2 : 1) + SpareBytes;
        long promisedBytes = appInstance.downloadManager.BytesStillToCome;
        long freeBytes = FreeBytesAt(appInstance.configManager.RomsPath);

        return game.FileSizeBytes > 0 && freeBytes > 0 && freeBytes - promisedBytes < neededBytes
            ? $"Not enough space for {game.Name}. It needs {DownloadProgressDisplay.FormatBytes(neededBytes)}, and {DownloadProgressDisplay.FormatBytes(System.Math.Max(0, freeBytes - promisedBytes))} is free{(promisedBytes > 0 ? " after the downloads in Installs" : "")}."
            : null;
    }

    // 0 when the free space can't be read.
    private static long FreeBytesAt(string path)
    {
        string folder = System.IO.Path.GetFullPath(ProjectSettings.GlobalizePath(path));

        while (folder != null && !System.IO.Directory.Exists(folder))
        {
            folder = System.IO.Path.GetDirectoryName(folder);
        }

        using DirAccess directory = folder == null ? null : DirAccess.Open(folder);
        return directory == null ? 0 : (long)directory.GetSpaceLeft();
    }

    // RomM gives a file a new id when it is moved, replaced or added, and leaves the game's own
    // time of change as it was, so the check at start can miss it. The saved list is brought up
    // to date here. When the server can't be asked, the saved list is used as it is.
    private async System.Threading.Tasks.Task TakeCurrentFilesAsync(Game game)
    {
        Game current = await appInstance.rommApi.TryGetGameAsync(game.Id);

        if (current != null)
        {
            game.MissingFromFs = current.MissingFromFs;
        }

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

    private bool StartDownload(Game game, string startedText)
    {
        if (game == null || game.Files == null || !game.Files.Any())
        {
            GD.PrintErr($"No files found for game: {game?.Name}");
            return false;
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
                    return false;
                }

                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destinationPath));
                parts.Add(new DownloadManager.DownloadPart { Url = appInstance.rommApi.GetRomFileContentUrl(game, file), DestinationPath = destinationPath });
            }
        }

        catch (System.Exception folderException)
        {
            GD.PrintErr($"{game.Name} was not downloaded: {folderException.Message}");
            return false;
        }

        string entryName = game.Files[0].FileName + ".part";

        GD.Print($"Starting download for {game.Name}: {parts.Count} file(s) to {stagingFolder}");

        SetStartedText(game, startedText);

        appInstance.downloadManager.DownloadFiles(
            entryName,
            parts,
            stagingFolder,
            appInstance.rommApi.GetAuthHeaders(),
            (_) => HandleRomDownloadCompletion(entryName, stagingFolder, systemFolder, game),
            game.Id.ToString(),
            game.FileSizeBytes);

        mainScene.GameListHandler.UpdateDetailsPanelButtons(mainScene.GameListHandler.currentlySelectedGame ?? game);
        return true;
    }

    // Files the server has for a downloaded game and this device lacks, such as an update or DLC that
    // came after the download. They are known for games that are a folder of their own.
    public System.Collections.Generic.List<RomFile> MissingFilesOf(Game game)
    {
        var none = new System.Collections.Generic.List<RomFile>();

        if (game?.Files == null || !appInstance.Library.Has(LibraryFeatures.Downloads) || PcGames.IsPcGame(game) || !string.IsNullOrEmpty(game.LocalPath)
            || !RomLocation.IsFolderGame(game) || !mainScene.GameListHandler.CheckIfGameIsDownloaded(game))
        {
            return none;
        }

        string gameFolder = RomLocation.FolderFor(appInstance.configManager, game);
        bool hasFolder = System.IO.Directory.Exists(gameFolder);
        string looseFolder = System.IO.Path.GetDirectoryName(gameFolder);

        var missing = game.Files.Where(file =>
        {
            string inside = PathInsideGame(game, file);
            return !System.IO.File.Exists(System.IO.Path.Combine(gameFolder, inside)) && (hasFolder || inside != file.FileName || !System.IO.File.Exists(System.IO.Path.Combine(looseFolder, inside)));
        }).ToList();

        // The server has the game itself under another name. Getting that would leave two copies side by side.
        if (hasFolder && missing.Any(file => PathInsideGame(game, file) == file.FileName))
        {
            var known = game.Files.Select(file => file.FileName).ToHashSet(System.StringComparer.OrdinalIgnoreCase);

            if (System.IO.Directory.GetFiles(gameFolder).Any(file => !known.Contains(System.IO.Path.GetFileName(file))))
            {
                missing.RemoveAll(file => PathInsideGame(game, file) == file.FileName);
            }
        }

        return missing;
    }

    // What those files are, as in "Download Update and DLC".
    public static string DescribeFiles(Game game, System.Collections.Generic.IEnumerable<RomFile> files)
    {
        var folders = files.Select(file => RomLocation.Normalized(PathInsideGame(game, file)).Split('/')).Select(path => path.Length > 1 ? path[0].ToLowerInvariant() : "").ToHashSet();
        bool hasUpdate = folders.Remove(LocalLibraryScanner.GameUpdateFolderName);
        bool hasAddOns = folders.Remove(LocalLibraryScanner.GameAddOnFolderName);
        return folders.Count > 0 || (!hasUpdate && !hasAddOns) ? "New Files" : hasUpdate && hasAddOns ? "Update and DLC" : hasUpdate ? "Update" : "DLC";
    }

    private readonly System.Collections.Generic.HashSet<int> gamesLookedUp = new System.Collections.Generic.HashSet<int>();

    // The library's own check can miss files added to a game, so a downloaded game is looked up once
    // while it is selected. True when its files changed.
    public async System.Threading.Tasks.Task<bool> LookUpFilesAsync(Game game)
    {
        if (game == null || !appInstance.Library.Has(LibraryFeatures.Downloads) || !string.IsNullOrEmpty(game.LocalPath)
            || PcGames.IsPcGame(game) || !mainScene.GameListHandler.CheckIfGameIsDownloaded(game) || !gamesLookedUp.Add(game.Id))
        {
            return false;
        }

        System.Collections.Generic.List<RomFile> before = game.Files;
        await TakeCurrentFilesAsync(game);
        return game.Files != before;
    }

    public System.Threading.Tasks.Task<bool> DownloadNewFilesAsync(Game game)
    {
        // What the installed ports were built with is noted before more comes along.
        foreach (InstalledRecomp port in game.InstalledRecomps ?? new System.Collections.Generic.List<InstalledRecomp>())
        {
            if (RecompInstaller.ReadRecord(appInstance.configManager, port.Id) is RecompInstallRecord record
                && RecompSetup.Plan(appInstance.configManager, record, RecompLibrary.FindCatalogEntry(port.Id), game, out _) is RecompLaunchPlan plan)
            {
                RecompSetup.NoteGameFile(appInstance.configManager, plan);
            }
        }

        return DownloadMissingFilesAsync(game, false, null, inPlace =>
        {
            if (!inPlace)
            {
                mainScene.feed?.Post(game.Name, "The download couldn't be saved. Try it again.", MessageKind.Problem, MessageKey(game));
            }
        });
    }

    // Gets the title update files the server has beside a downloaded game and this device lacks.
    // onFinished hears whether they are in place. False when there is nothing to get.
    public System.Threading.Tasks.Task<bool> DownloadTitleUpdateAsync(Game game, System.Action<bool> onFinished) =>
        DownloadMissingFilesAsync(game, true, "Downloading the title update the port needs", onFinished);

    private async System.Threading.Tasks.Task<bool> DownloadMissingFilesAsync(Game game, bool onlyUpdate, string startedText, System.Action<bool> onFinished)
    {
        if (game == null || !gamesBeingAskedAbout.Add(game.Id))
        {
            return false;
        }

        try
        {
            await TakeCurrentFilesAsync(game);

            if (!GodotObject.IsInstanceValid(mainScene) || !mainScene.IsInsideTree() || !RomLocation.IsFolderGame(game))
            {
                return false;
            }

            string gameFolder = RomLocation.FolderFor(appInstance.configManager, game);
            string systemFolder = System.IO.Path.GetDirectoryName(gameFolder);
            string updatePrefix = LocalLibraryScanner.GameUpdateFolderName + "/";
            string stagingFolder = System.IO.Path.Combine(systemFolder, StagingFolderPrefix(game) + System.Guid.NewGuid().ToString("N"));
            string stagedFolder = (onlyUpdate ? System.IO.Path.Combine(stagingFolder, LocalLibraryScanner.GameUpdateFolderName) : stagingFolder) + System.IO.Path.DirectorySeparatorChar;
            var parts = new System.Collections.Generic.List<DownloadManager.DownloadPart>();

            foreach (RomFile file in onlyUpdate ? game.Files : MissingFilesOf(game))
            {
                string pathInside = RomLocation.Normalized(PathInsideGame(game, file));
                string stagedPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(stagingFolder, pathInside));

                if ((!onlyUpdate || pathInside.StartsWith(updatePrefix, System.StringComparison.OrdinalIgnoreCase))
                    && stagedPath.StartsWith(stagedFolder, System.StringComparison.OrdinalIgnoreCase)
                    && !System.IO.File.Exists(System.IO.Path.Combine(gameFolder, pathInside)))
                {
                    parts.Add(new DownloadManager.DownloadPart { Url = appInstance.rommApi.GetRomFileContentUrl(game, file), DestinationPath = stagedPath });
                }
            }

            if (parts.Count == 0)
            {
                return false;
            }

            // Discs downloaded before the server kept the game in a folder of its own.
            System.Collections.Generic.List<string> looseFiles = System.IO.Directory.Exists(gameFolder)
                ? new System.Collections.Generic.List<string>()
                : game.Files
                    .Where(file => PathInsideGame(game, file) == file.FileName)
                    .Select(file => System.IO.Path.Combine(systemFolder, file.FileName))
                    .Where(System.IO.File.Exists)
                    .ToList();

            RemoveAbandonedDownloads(systemFolder, game);

            foreach (DownloadManager.DownloadPart part in parts)
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(part.DestinationPath));
            }

            string entryName = parts[0].DestinationPath.GetFile() + ".part";
            GD.Print($"Downloading the {(onlyUpdate ? "title update" : "new files")} of {game.Name}: {parts.Count} file(s)");

            SetStartedText(game, startedText);

            appInstance.downloadManager.DownloadFiles(entryName, parts, stagingFolder, appInstance.rommApi.GetAuthHeaders(), (_) =>
                System.Threading.Tasks.Task.Run(() =>
                {
                    bool inPlace = MoveTitleUpdateIntoPlace(stagingFolder, gameFolder, looseFiles);

                    Callable.From(() =>
                    {
                        HandleGameInPlace(entryName, game, inPlace);
                        onFinished(inPlace);
                    }).CallDeferred();
                }), game.Id.ToString(), 0);

            return true;
        }

        catch (System.Exception exception)
        {
            GD.PrintErr($"The {(onlyUpdate ? "title update" : "new files")} of {game.Name} were not downloaded: {exception.Message}");
            return false;
        }

        finally
        {
            gamesBeingAskedAbout.Remove(game.Id);
        }
    }

    // Puts the update in the game's folder. Loose discs go into that folder first, since a folder
    // that holds only an update would hide them. If any step fails they go back.
    private static bool MoveTitleUpdateIntoPlace(string stagingFolder, string gameFolder, System.Collections.Generic.List<string> looseFiles)
    {
        var moved = new System.Collections.Generic.List<(string From, string To)>();
        bool madeFolder = !System.IO.Directory.Exists(gameFolder);

        try
        {
            System.IO.Directory.CreateDirectory(gameFolder);

            foreach (string looseFile in looseFiles)
            {
                string target = System.IO.Path.Combine(gameFolder, System.IO.Path.GetFileName(looseFile));
                System.IO.File.Move(looseFile, target);
                moved.Add((looseFile, target));
            }

            foreach (string stagedFile in System.IO.Directory.GetFiles(stagingFolder, "*", System.IO.SearchOption.AllDirectories))
            {
                string target = System.IO.Path.Combine(gameFolder, System.IO.Path.GetRelativePath(stagingFolder, stagedFile));
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target));
                System.IO.File.Move(stagedFile, target);
                GD.Print($"Downloaded {target}");
            }

            System.IO.Directory.Delete(stagingFolder, true);
            return true;
        }

        catch (System.Exception moveException)
        {
            GD.PrintErr($"Could not put the title update into {gameFolder}: {moveException.Message}");

            try
            {
                foreach ((string from, string to) in moved)
                {
                    System.IO.File.Move(to, from);
                }

                // Only what this download put there is left in a folder it made.
                if (madeFolder && System.IO.Directory.Exists(gameFolder))
                {
                    System.IO.Directory.Delete(gameFolder, true);
                }
            }

            catch (System.Exception returnException)
            {
                GD.PrintErr($"Could not put the game back: {returnException.Message}");
            }

            return false;
        }
    }

    // The files arrive in a folder beside the system's games and are moved into place once all of
    // them are there. They stay on one drive, so the move takes no time and no extra space.
    private static string StagingFolderPrefix(Game game)
    {
        return $".downloading-{game.Id}-";
    }

    // What a closed or crashed GillCube left of an earlier download of this game.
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

            Callable.From(() =>
            {
                HandleGameInPlace(entryName, game, movedIntoPlace);

                if (!movedIntoPlace)
                {
                    mainScene.feed?.Post(game.Name, "The download couldn't be saved. Try it again.", MessageKind.Problem, MessageKey(game));
                }
            }).CallDeferred();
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

                if (!installed)
                {
                    mainScene.feed?.Post(game.Name, InstallFailedText, MessageKind.Problem, MessageKey(game));
                }

                mainScene.GameListHandler.UpdateDetailsPanelButtons(mainScene.GameListHandler.currentlySelectedGame ?? game);
                mainScene.GameListHandler.RefreshGameList();
            }).CallDeferred();
        });
    }

    // A local library keeps the archive where the user put it. Installing unpacks a copy into GillCube's folder.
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
        localInstallNames.Add(game.Name);
        mainScene.feed?.Post(game.Name, "Install started", key: MessageKey(game));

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
                mainScene.feed?.Post(game.Name, installed ? "Install finished" : InstallFailedText, installed ? MessageKind.Done : MessageKind.Problem, MessageKey(game));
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
        string gameId = gameIdsByDownload.GetValueOrDefault(fileName);
        mainScene.feed?.Post(DownloadTitle(fileName, gameId), "The download didn't finish. Try it again.", MessageKind.Problem, MessageKey(fileName, gameId));
    }

    // Which game each running download belongs to, for the message when it finishes.
    private readonly Dictionary<string, string> gameIdsByDownload = new();

    public void OnDownloadProgress(string fileName, long current, long total, string gameId)
    {
        if (!string.IsNullOrEmpty(gameId))
        {
            gameIdsByDownload[fileName] = gameId;
        }

        if (appInstance.downloadManager.IsWaiting(fileName))
        {
            // One that is first in line starts in a moment. A paused one has had its message.
            if (appInstance.downloadManager.QueuedNames.FirstOrDefault() != fileName && !startedDownloads.Contains(fileName) && waitingDownloads.Add(fileName))
            {
                mainScene.feed?.Post(DownloadTitle(fileName, gameId), "Waiting to download", key: MessageKey(fileName, gameId));
            }

            return;
        }

        waitingDownloads.Remove(fileName);

        // The first report of a download's progress is its start.
        if (startedDownloads.Add(fileName))
        {
            AnnounceStartedDownload(fileName, gameId);
        }
    }

    private readonly HashSet<string> startedDownloads = new();
    private readonly HashSet<string> waitingDownloads = new();

    // Unpacking a PC game from a local library runs in the Installs list too, and nothing is downloaded.
    private readonly HashSet<string> localInstallNames = new();

    private readonly Dictionary<string, string> startedTexts = new();

    private const string InstallFailedText = "The game didn't install. Try it again.";

    // One message per download: its result takes the place of its start when that is still up.
    private static string MessageKey(string fileName, string gameId) => "download " + (string.IsNullOrEmpty(gameId) ? fileName : gameId);

    public static string MessageKey(Game game) => MessageKey(null, game.Id.ToString());

    private void SetStartedText(Game game, string text)
    {
        if (text == null)
        {
            startedTexts.Remove(game.Id.ToString());
            return;
        }

        startedTexts[game.Id.ToString()] = text;
    }

    private void AnnounceStartedDownload(string fileName, string gameId)
    {
        if (AnnouncesItself(fileName))
        {
            return;
        }

        string text = "Download started";

        if (!string.IsNullOrEmpty(gameId) && startedTexts.Remove(gameId, out string startedText))
        {
            text = startedText;
        }

        mainScene.feed?.Post(DownloadTitle(fileName, gameId), text, key: MessageKey(fileName, gameId));
    }

    private string DownloadTitle(string fileName, string gameId)
    {
        Game game = gameId == null ? null : appInstance.dataBus.gameCache?.Values.SelectMany(games => games).FirstOrDefault(candidate => candidate.Id.ToString() == gameId);
        return game?.Name ?? DownloadProgressDisplay.DescribeEntryName(fileName);
    }

    // A port's setup has its own message, an app update restarts GillCube, and an emulator's firmware
    // and cores are parts of its install.
    private bool AnnouncesItself(string fileName) =>
        localInstallNames.Contains(fileName) || fileName == VirtualPadDriverInstaller.DriverDisplayName ||
        fileName.StartsWith("Setting up ") || fileName.StartsWith("Update ") || fileName.EndsWith(" firmware") || fileName.EndsWith(" core");

    private void AnnounceFinishedDownload(string fileName, string gameId)
    {
        // A game in several files is finished once the last one is.
        if (AnnouncesItself(fileName) || appInstance.downloadManager.IsDownloadingGame(gameId))
        {
            return;
        }

        mainScene.feed?.Post(DownloadTitle(fileName, gameId), "Download finished", MessageKind.Done, MessageKey(fileName, gameId));
    }

    public void OnDownloadCompleted(string fileName, bool success)
    {
        if (success)
        {
            AnnounceFinishedDownload(fileName, gameIdsByDownload.GetValueOrDefault(fileName));
            gameIdsByDownload.Remove(fileName);
        }

        startedDownloads.Remove(fileName);
        waitingDownloads.Remove(fileName);
        localInstallNames.Remove(fileName);

        mainScene.GameListHandler.RefreshGameList();
        // The finished entry leaves the list a moment after this, and the tags follow it.
        mainScene.GetTree().CreateTimer(0.5).Timeout += mainScene.GameListHandler.RefreshRecompBadges;
    }

}
