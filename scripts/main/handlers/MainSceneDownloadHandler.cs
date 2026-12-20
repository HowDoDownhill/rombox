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

    public void DownloadGame(Game game)
    {
        if (game == null || game.Files == null || !game.Files.Any())
        {
            GD.PrintErr($"No files found for game: {game?.Name}");
            return;
        }

        string downloadUrl = appInstance.rommApi.GetRomDownloadUrl(game);

        if (string.IsNullOrEmpty(downloadUrl))
        {
            GD.PrintErr($"Could not get download URL for game: {game.Name}");
            return;
        }

        string tempZipName = game.Files[0].FileName + ".zip";
        string tempZipPath = appInstance.configManager.DownloadsPath.PathJoin(tempZipName);

        string baseDir = tempZipPath.GetBaseDir();

        if (!DirAccess.DirExistsAbsolute(baseDir))
        {
            DirAccess.MakeDirRecursiveAbsolute(baseDir);
        }

        GD.Print($"Starting download for {game.Name} from {downloadUrl} to temporary file {tempZipPath}");

        appInstance.downloadManager.DownloadFile(
            downloadUrl,
            tempZipPath,
            appInstance.rommApi.GetAuthHeaders(),
            (path) => HandleRomDownloadCompletion(path, game),
            game.Id.ToString(),
            game.FileSizeBytes,
            true);

        mainScene.GameListHandler.UpdateDetailsPanelButtons(game);
    }

    private void HandleRomDownloadCompletion(string tempZipPath, Game game)
    {
        appInstance.downloadManager.ReportDownloadStage(tempZipPath.GetFile(), "Extracting...");

        GD.Print($"Download complete. Starting extraction for: {tempZipPath}");

        string finalDir = appInstance.configManager.RomsPath.PathJoin(game.System.Slug);

        if (!DirAccess.DirExistsAbsolute(finalDir))
        {
            DirAccess.MakeDirRecursiveAbsolute(finalDir);
        }

        string toolsDir = appInstance.configManager.ToolsPath;
        string sevenZipPath = OS.HasFeature("windows")
            ? System.IO.Path.Combine(toolsDir, "7zip", "windows", "7za.exe")
            : System.IO.Path.Combine(toolsDir, "7zip", "linux", "7zz");

        string globalTempZip = ProjectSettings.GlobalizePath(tempZipPath);
        string globalFinalDir = ProjectSettings.GlobalizePath(finalDir);
        bool isLinux = OS.HasFeature("linux") || OS.GetName() == "Linux" || OS.GetName() == "X11" || OS.GetName() == "Wayland";

        bool isFolderGame = RomLocation.IsFolderGame(game);
        string gameFolderInZip = isFolderGame ? RomLocation.Normalized(game.RomFullPath) : null;
        string gameFolderName = game.LocalFilename;

        System.Threading.Tasks.Task.Run(() =>
        {
            bool extractionSucceeded = isFolderGame
                ? ExtractFolderGame(sevenZipPath, globalTempZip, globalFinalDir, gameFolderInZip, gameFolderName, isLinux)
                : ExtractDownloadedRom(sevenZipPath, globalTempZip, globalFinalDir, isLinux);

            Callable.From(() => HandleExtractionFinished(tempZipPath, game, extractionSucceeded)).CallDeferred();
        });
    }

    private const string ArchiveRomsFolder = "roms/";

    private static bool ExtractDownloadedRomWithoutTools(string globalTempZip, string globalFinalDir)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(globalTempZip);
        int extractedCount = 0;

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) || !entry.FullName.StartsWith(ArchiveRomsFolder, System.StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, System.IO.Path.Combine(globalFinalDir, entry.Name), true);
            extractedCount++;
        }

        GD.Print($"Extracted {extractedCount} files from {globalTempZip} to {globalFinalDir}");
        return extractedCount > 0;
    }

    private bool ExtractDownloadedRom(string sevenZipPath, string globalTempZip, string globalFinalDir, bool isLinux)
    {
        try
        {
            if (OS.HasFeature("android") || OS.HasFeature("macos"))
            {
                return ExtractDownloadedRomWithoutTools(globalTempZip, globalFinalDir);
            }

            if (isLinux)
            {
                RunProcessToCompletion("chmod", new string[] { "+x", sevenZipPath });
            }

            string[] arguments = { "e", globalTempZip, $"-o{globalFinalDir}", "roms/*", "-r", "-y" };

            int exitCode = RunProcessToCompletion(sevenZipPath, arguments);

            if (exitCode != 0)
            {
                GD.PrintErr($"Failed to extract zip file. 7zip exit code: {exitCode}");
                return false;
            }

            GD.Print($"Successfully extracted {globalTempZip} to {globalFinalDir}");

            if (isLinux)
            {
                RunProcessToCompletion("chmod", new string[] { "-R", "a+rwx", globalFinalDir });
            }

            return true;
        }
        catch (System.Exception extractionException)
        {
            GD.PrintErr($"Error extracting zip file: {extractionException.Message}");
            return false;
        }
    }

    // A game that is a folder of its own (a PS3 or PS4 folder copy, an extracted disc, a Switch
    // game with its update and add-on files, an Xbox 360 game with its title update) keeps its folders: it is unpacked whole beside the system's games, then its folder is moved into place
    // as <system folder>/<game folder>. The zip names each file by its path in the library.
    private bool ExtractFolderGame(string sevenZipPath, string globalTempZip, string globalFinalDir, string gameFolderInZip, string gameFolderName, bool isLinux)
    {
        string stagingFolder = System.IO.Path.Combine(globalFinalDir, ".unpacking-" + gameFolderName);
        string targetFolder = System.IO.Path.Combine(globalFinalDir, gameFolderName);

        try
        {
            if (System.IO.Directory.Exists(stagingFolder))
            {
                System.IO.Directory.Delete(stagingFolder, true);
            }

            System.IO.Directory.CreateDirectory(stagingFolder);

            if (OS.HasFeature("android") || OS.HasFeature("macos"))
            {
                System.IO.Compression.ZipFile.ExtractToDirectory(globalTempZip, stagingFolder, true);
            }

            else
            {
                if (isLinux)
                {
                    RunProcessToCompletion("chmod", new string[] { "+x", sevenZipPath });
                }

                int exitCode = RunProcessToCompletion(sevenZipPath, new[] { "x", globalTempZip, $"-o{stagingFolder}", "-y" });

                if (exitCode != 0)
                {
                    GD.PrintErr($"Failed to extract {globalTempZip}. 7zip exit code: {exitCode}");
                    return false;
                }
            }

            string unpackedGameFolder = System.IO.Path.Combine(stagingFolder, gameFolderInZip.Replace('/', System.IO.Path.DirectorySeparatorChar));

            if (!System.IO.Directory.Exists(unpackedGameFolder))
            {
                // A library laid out differently: the game's folder by its name, wherever it is.
                unpackedGameFolder = System.IO.Directory.GetDirectories(stagingFolder, gameFolderName, System.IO.SearchOption.AllDirectories).FirstOrDefault();
            }

            if (unpackedGameFolder == null)
            {
                GD.PrintErr($"{globalTempZip} holds no folder named {gameFolderName}.");
                return false;
            }

            if (System.IO.Directory.Exists(targetFolder))
            {
                System.IO.Directory.Delete(targetFolder, true);
            }

            System.IO.Directory.Move(unpackedGameFolder, targetFolder);
            GD.Print($"Unpacked the game folder {gameFolderName} to {targetFolder}");

            if (isLinux)
            {
                RunProcessToCompletion("chmod", new string[] { "-R", "a+rwx", targetFolder });
            }

            return true;
        }

        catch (System.Exception extractionException)
        {
            GD.PrintErr($"Error unpacking the game folder {gameFolderName}: {extractionException.Message}");
            return false;
        }

        finally
        {
            try
            {
                if (System.IO.Directory.Exists(stagingFolder))
                {
                    System.IO.Directory.Delete(stagingFolder, true);
                }
            }

            catch (System.Exception cleanupException)
            {
                GD.PrintErr($"Could not remove {stagingFolder}: {cleanupException.Message}");
            }
        }
    }

    private static int RunProcessToCompletion(string executablePath, string[] arguments)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(startInfo);

        process.WaitForExit();

        return process.ExitCode;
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
    private void InstallDownloadedPcGame(string tempZipPath, Game game)
    {
        string archivePath = RomLocation.For(appInstance.configManager, game);
        string installFolder = PcGames.InstallFolder(appInstance.configManager, game);
        string sevenZipPath = ProjectSettings.GlobalizePath(SevenZipPath);

        appInstance.downloadManager.ReportDownloadStage(tempZipPath.GetFile(), "Installing...");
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
                appInstance.downloadManager.CloseDeferredDownload(tempZipPath.GetFile(), installed);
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

    private void HandleExtractionFinished(string tempZipPath, Game game, bool extractionSucceeded)
    {
        if (Godot.FileAccess.FileExists(tempZipPath))
        {
            DirAccess.RemoveAbsolute(tempZipPath);
            GD.Print($"Deleted temporary file: {tempZipPath}");
        }

        if (extractionSucceeded && PcGames.IsPcGame(game))
        {
            InstallDownloadedPcGame(tempZipPath, game);
            return;
        }

        appInstance.downloadManager.CloseDeferredDownload(tempZipPath.GetFile(), extractionSucceeded);

        mainScene.GameListHandler.UpdateDetailsPanelButtons(game);
        mainScene.GameListHandler.RefreshGameList();
        mainScene.NetplayHandler?.WarmRomHashForNetplay(game);
        mainScene.NetplayHandler?.OnLocalRomLibraryChanged();
    }

    public void OnDownloadCompleted(string fileName, bool success)
    {
        mainScene.GameListHandler.RefreshGameList();
    }

}
