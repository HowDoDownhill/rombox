using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DirAccess = Godot.DirAccess;

public partial class SaveSyncManager : Node
{
    private AppInstance appInstance;
    private Dictionary<string, DateTime> preLaunchSnapshot;
    private Task uploadInProgress = Task.CompletedTask;

    // Written when a game starts and deleted once its saves are uploaded. If RomBox is closed
    // during a game (Steam ends it when another game starts, for one), the file is still there at
    // the next start and the saves the game wrote get uploaded then.
    private const string UnfinishedSessionPath = "user://unfinished_game_session.json";

    private class UnfinishedSession
    {
        public int GameId { get; set; }
        public string GameName { get; set; }
        public string SystemSlug { get; set; }
        public DateTime SessionStart { get; set; }
        public Dictionary<string, DateTime> Snapshot { get; set; }
    }

    public bool IsUploading => !uploadInProgress.IsCompleted;

    private bool CanSyncSaves => appInstance.rommApi != null && appInstance.Library.Has(LibraryFeatures.SaveSync);

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        appInstance.saveSyncManager = this;
    }

    public async Task SyncBeforeLaunch(Game game)
    {
        if (!CanSyncSaves)
        {
            return;
        }

        // Saves from an earlier session go up first, so the server has them before it compares.
        await uploadInProgress;
        await UploadUnfinishedSessionAsync();

        string[] savesDirs = GetSavesDirsForGame(game);

        if (savesDirs.Length == 0)
        {
            return;
        }

        foreach (var savesDir in savesDirs)
        {
            if (!DirAccess.DirExistsAbsolute(savesDir))
            {
                DirAccess.MakeDirRecursiveAbsolute(savesDir);
            }
        }

        try
        {
            await NegotiateSavesBeforeLaunch(game, savesDirs);
        }

        finally
        {
            preLaunchSnapshot = SnapshotSaveFiles(savesDirs);
            RecordUnfinishedSession(game, preLaunchSnapshot);
        }
    }

    // Starts uploading the saves of a game RomBox was closed during, if there was one.
    public void UploadUnfinishedSessionInBackground()
    {
        if (IsUploading)
        {
            return;
        }

        uploadInProgress = UploadUnfinishedSessionAsync();
    }

    // The session's progress is not this player's to upload, such as a netplay game on someone else's machine.
    public void DiscardSession()
    {
        preLaunchSnapshot = null;
        DeleteUnfinishedSession();
    }

    private static void RecordUnfinishedSession(Game game, Dictionary<string, DateTime> snapshot)
    {
        var session = new UnfinishedSession
        {
            GameId = game.Id,
            GameName = game.Name,
            SystemSlug = game.System?.Slug,
            SessionStart = DateTime.UtcNow,
            Snapshot = snapshot
        };

        try
        {
            System.IO.File.WriteAllText(ProjectSettings.GlobalizePath(UnfinishedSessionPath), JsonSerializer.Serialize(session));
        }

        catch (Exception writeFailure)
        {
            GD.PrintErr($"[Saves] could not note that {game.Name} is running: {writeFailure.Message}");
        }
    }

    private static UnfinishedSession ReadUnfinishedSession()
    {
        string sessionPath = ProjectSettings.GlobalizePath(UnfinishedSessionPath);

        if (!System.IO.File.Exists(sessionPath))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<UnfinishedSession>(System.IO.File.ReadAllText(sessionPath));
        }

        catch (Exception readFailure)
        {
            GD.PrintErr($"[Saves] could not read the unfinished game session, so it is dropped: {readFailure.Message}");
            DeleteUnfinishedSession();
            return null;
        }
    }

    private static void DeleteUnfinishedSession()
    {
        try
        {
            System.IO.File.Delete(ProjectSettings.GlobalizePath(UnfinishedSessionPath));
        }

        catch (Exception deleteFailure)
        {
            GD.PrintErr($"[Saves] could not clear the unfinished game session: {deleteFailure.Message}");
        }
    }

    private async Task UploadUnfinishedSessionAsync()
    {
        UnfinishedSession session = ReadUnfinishedSession();

        if (session == null || string.IsNullOrEmpty(session.SystemSlug) || !CanSyncSaves)
        {
            return;
        }

        var game = new Game { Id = session.GameId, Name = session.GameName, System = new GameSystem { Slug = session.SystemSlug } };
        GD.Print($"[Saves] RomBox closed during {game.Name} last time. Uploading the saves it changed.");

        try
        {
            DateTime sessionEnd = NewestSaveWriteTime(game, session.SessionStart);

            if (await UploadSessionSaves(game, session.SessionStart, sessionEnd, session.Snapshot))
            {
                DeleteUnfinishedSession();
            }
        }

        catch (Exception uploadFailure)
        {
            GD.PrintErr($"[Saves] could not upload the saves {game.Name} left last time. RomBox tries again at its next start: {uploadFailure.Message}");
        }
    }

    // When RomBox did not see the game end, the last save it wrote is the closest end time there is.
    private DateTime NewestSaveWriteTime(Game game, DateTime sessionStart)
    {
        DateTime newest = sessionStart;

        foreach (string savesDir in GetSavesDirsForGame(game))
        {
            if (!System.IO.Directory.Exists(savesDir))
            {
                continue;
            }

            foreach (string fullPath in System.IO.Directory.GetFiles(savesDir, "*", System.IO.SearchOption.AllDirectories))
            {
                DateTime writeTime = System.IO.File.GetLastWriteTimeUtc(fullPath);

                if (writeTime > newest)
                {
                    newest = writeTime;
                }
            }
        }

        return newest;
    }

    private async Task NegotiateSavesBeforeLaunch(Game game, string[] savesDirs)
    {
        var clientSaves = new List<ClientSaveState>();
        var emulatorScopedServerSaveIds = new HashSet<int>();
        var serverSavesJson = await appInstance.rommApi.GetSavesAsync(game.Id);
        string mappedEmulatorName = GetMappedEmulatorForGame(game);
        var emulatorMetadata = GetEmulatorMetadataForGame(game);

        if (serverSavesJson.ValueKind == JsonValueKind.Array)
        {
            bool emulatorHasTaggedSave = serverSavesJson.EnumerateArray()
                .Any(serverSave => !IsUntaggedServerSave(serverSave) && ServerSaveBelongsToEmulator(serverSave, mappedEmulatorName));

            foreach (var serverSave in serverSavesJson.EnumerateArray())
            {
                if (!ServerSaveBelongsToEmulator(serverSave, mappedEmulatorName))
                {
                    continue;
                }

                if (emulatorHasTaggedSave && IsUntaggedServerSave(serverSave))
                {
                    string untaggedFileName = serverSave.TryGetProperty("file_name", out var untaggedNameProp) ? untaggedNameProp.GetString() : "?";
                    GD.Print($"Skipping untagged save {untaggedFileName} for {game.Name}: {mappedEmulatorName} already has its own save for this game.");
                    continue;
                }

                if (serverSave.TryGetProperty("file_name", out var syncFilterNameProp)
                    && !ShouldSyncSavedFile(emulatorMetadata, syncFilterNameProp.GetString()))
                {
                    continue;
                }

                if (serverSave.TryGetProperty("file_name", out var fileNameProp) &&
                    serverSave.TryGetProperty("id", out var serverSaveIdProp))
                {
                    string fileName = fileNameProp.GetString();
                    int serverSaveId = serverSaveIdProp.GetInt32();
                    emulatorScopedServerSaveIds.Add(serverSaveId);


                    if (!TryDescribeLocalSave(savesDirs, fileName, out DateTime updatedAt, out long fileSizeBytes))
                    {
                        GD.Print($"Downloading missing save for {game.Name}: {fileName}");
                        await DownloadSaveIntoDirs(serverSaveId, fileName, savesDirs, "temp_");
                        TryDescribeLocalSave(savesDirs, fileName, out updatedAt, out fileSizeBytes);
                    }

                    clientSaves.Add(new ClientSaveState
                    {
                        RomId = game.Id,
                        FileName = fileName,
                        UpdatedAt = updatedAt,
                        FileSizeBytes = fileSizeBytes
                    });
                }
            }
        }

        string deviceId = await appInstance.rommApi.GetOrCreateDeviceAsync();

        if (string.IsNullOrEmpty(deviceId))
        {
            GD.PrintErr("Failed to get or create device ID. Aborting sync.");
            return;
        }

        var payload = new SyncNegotiatePayload
        {
            DeviceId = deviceId,
            Saves = clientSaves
        };

        var response = await appInstance.rommApi.NegotiateSyncAsync(payload);

        if (response != null && response.Operations != null)
        {
            var gameOps = response.Operations.Where(o => o.RomId == game.Id).ToList();
            
            foreach (var op in gameOps)
            {
                if (op.Action == "download" && op.ServerSaveId.HasValue)
                {
                    if (!emulatorScopedServerSaveIds.Contains(op.ServerSaveId.Value))
                    {
                        GD.Print($"Skipping save {op.FileName} for {game.Name}: it belongs to another emulator.");
                        continue;
                    }

                    if (!ShouldSyncSavedFile(emulatorMetadata, op.FileName))
                    {
                        GD.Print($"Skipping {op.FileName} for {game.Name}: it is not save data.");
                        continue;
                    }

                    GD.Print($"Downloading save for {game.Name}: {op.FileName}");
                    await DownloadSaveIntoDirs(op.ServerSaveId.Value, op.FileName, savesDirs, "temp_op_");
                }
            }

            var preLaunchCompletePayload = new SyncCompletePayload
            {
                OperationsCompleted = gameOps.Count,
                OperationsFailed = 0,
                PlaySessions = new List<SyncPlaySessionEntry>()
            };
            await appInstance.rommApi.CompleteSyncAsync(preLaunchCompletePayload, response.SessionId);
        }
    }

    private const string FolderSaveSuffix = ".folder.zip";

    // A save is a file, or a folder that travels as <name>.folder.zip. Describes the first copy
    // found: its newest write time and its size.
    private static bool TryDescribeLocalSave(string[] savesDirs, string savedFileName, out DateTime updatedAt, out long sizeBytes)
    {
        updatedAt = DateTime.MinValue;
        sizeBytes = 0;
        bool isFolderSave = savedFileName.EndsWith(FolderSaveSuffix);
        string itemName = ResolveSaveItemName(savedFileName);

        foreach (string savesDir in savesDirs)
        {
            string itemPath = Path.Combine(savesDir, itemName);

            if (!isFolderSave && System.IO.File.Exists(itemPath))
            {
                var fileInfo = new FileInfo(itemPath);
                updatedAt = fileInfo.LastWriteTimeUtc;
                sizeBytes = fileInfo.Length;
                return true;
            }

            if (isFolderSave && System.IO.Directory.Exists(itemPath))
            {
                foreach (FileInfo fileInfo in new DirectoryInfo(itemPath).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    sizeBytes += fileInfo.Length;

                    if (fileInfo.LastWriteTimeUtc > updatedAt)
                    {
                        updatedAt = fileInfo.LastWriteTimeUtc;
                    }
                }

                return true;
            }
        }

        return false;
    }

    // A folder save is unpacked into a folder of its name in each saves directory. A file save is copied there.
    private async Task DownloadSaveIntoDirs(int serverSaveId, string savedFileName, string[] savesDirs, string tempPrefix)
    {
        string downloadUrl = appInstance.rommApi.GetSaveDownloadUrl(serverSaveId, savedFileName);
        string tempDownloadPath = Path.Combine(savesDirs[0], tempPrefix + savedFileName);
        await appInstance.rommApi.DownloadAssetAsync(downloadUrl, tempDownloadPath, $"Save: {savedFileName}");

        try
        {
            foreach (string savesDir in savesDirs)
            {
                string itemPath = Path.Combine(savesDir, ResolveSaveItemName(savedFileName));

                if (savedFileName.EndsWith(FolderSaveSuffix))
                {
                    ZipFile.ExtractToDirectory(tempDownloadPath, itemPath, true);
                }

                else
                {
                    System.IO.File.Copy(tempDownloadPath, itemPath, true);
                }
            }
        }

        finally
        {
            System.IO.File.Delete(tempDownloadPath);
        }
    }

    private static Dictionary<string, DateTime> SnapshotSaveFiles(string[] savesDirs)
    {
        var snapshot = new Dictionary<string, DateTime>();

        foreach (var savesDir in savesDirs)
        {
            if (!System.IO.Directory.Exists(savesDir))
            {
                continue;
            }

            foreach (string fullPath in System.IO.Directory.GetFiles(savesDir, "*", System.IO.SearchOption.AllDirectories))
            {
                snapshot[fullPath] = System.IO.File.GetLastWriteTimeUtc(fullPath);
            }
        }

        return snapshot;
    }

    public Task SyncAfterExit(Game game, DateTime sessionStart, DateTime sessionEnd)
    {
        Dictionary<string, DateTime> snapshot = preLaunchSnapshot;
        preLaunchSnapshot = null;
        uploadInProgress = UploadAfterExitAsync(game, sessionStart, sessionEnd, snapshot);
        return uploadInProgress;
    }

    private async Task UploadAfterExitAsync(Game game, DateTime sessionStart, DateTime sessionEnd, Dictionary<string, DateTime> snapshot)
    {
        if (!CanSyncSaves)
        {
            return;
        }

        try
        {
            if (await UploadSessionSaves(game, sessionStart, sessionEnd, snapshot))
            {
                DeleteUnfinishedSession();
            }
        }

        catch (Exception uploadFailure)
        {
            GD.PrintErr($"[Saves] could not upload the saves for {game.Name}. RomBox tries again at its next start: {uploadFailure.Message}");
        }
    }

    // Uploads the saves the session changed and records the play session. Returns whether every
    // changed save reached the server.
    private async Task<bool> UploadSessionSaves(Game game, DateTime sessionStart, DateTime sessionEnd, Dictionary<string, DateTime> snapshot)
    {
        string[] savesDirs = GetSavesDirsForGame(game);

        if (savesDirs.Length == 0)
        {
            return true;
        }

        int opsCompleted = 0;
        int opsFailed = 0;
        string mappedEmulatorName = GetMappedEmulatorForGame(game);
        var emulatorMetadata = GetEmulatorMetadataForGame(game);

        var modifiedTopLevelItemsPerDir = new Dictionary<string, HashSet<string>>();

        foreach (var savesDir in savesDirs)
        {
            if (!DirAccess.DirExistsAbsolute(savesDir))
            {
                continue;
            }

            modifiedTopLevelItemsPerDir[savesDir] = new HashSet<string>();

            string[] files = System.IO.Directory.GetFiles(savesDir, "*", System.IO.SearchOption.AllDirectories);

            if (files != null)
            {
                foreach (string fullPath in files)
                {
                    DateTime currentWriteTime = System.IO.File.GetLastWriteTimeUtc(fullPath);

                    bool isModifiedOrNew = snapshot != null || currentWriteTime >= sessionStart;

                    if (snapshot != null && snapshot.TryGetValue(fullPath, out DateTime previousWriteTime))
                    {
                        if (currentWriteTime <= previousWriteTime)
                        {
                            isModifiedOrNew = false;
                        }
                    }

                    if (isModifiedOrNew)
                    {
                        string relativePath = Path.GetRelativePath(savesDir, fullPath);
                        string[] parts = relativePath.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });

                        if (parts.Length > 0)
                        {
                            modifiedTopLevelItemsPerDir[savesDir].Add(parts[0]);
                        }
                    }
                }
            }
        }

        foreach (var kvp in modifiedTopLevelItemsPerDir)
        {
            string savesDir = kvp.Key;

            foreach (string topLevelItem in kvp.Value)
            {
                if (!ShouldSyncSavedFile(emulatorMetadata, topLevelItem))
                {
                    continue;
                }

                string itemFullPath = Path.Combine(savesDir, topLevelItem);

                if (System.IO.Directory.Exists(itemFullPath))
                {
                    string zipFileName = topLevelItem + ".folder.zip";
                    string tempZipPath = Path.Combine(savesDir, zipFileName);

                    if (System.IO.File.Exists(tempZipPath))
                    {
                        System.IO.File.Delete(tempZipPath);
                    }

                    ZipFile.CreateFromDirectory(itemFullPath, tempZipPath);
                    
                    GD.Print($"Uploading zipped folder save for {game.Name}: {zipFileName}");
                    bool success = await appInstance.rommApi.UploadSaveAsync(game.Id, tempZipPath, mappedEmulatorName);

                    if (success)
                    {
                        opsCompleted++;
                    }

                    else
                    {
                        opsFailed++;
                    }

                    System.IO.File.Delete(tempZipPath);
                }

                else if (System.IO.File.Exists(itemFullPath))
                {
                    GD.Print($"Uploading modified save for {game.Name}: {topLevelItem}");
                    bool success = await appInstance.rommApi.UploadSaveAsync(game.Id, itemFullPath, mappedEmulatorName);

                    if (success)
                    {
                        opsCompleted++;
                    }

                    else
                    {
                        opsFailed++;
                    }
                }
            }
        }

        string deviceId = await appInstance.rommApi.GetOrCreateDeviceAsync();
        var postExitPayload = new SyncNegotiatePayload
        {
            DeviceId = deviceId,
            Saves = new List<ClientSaveState>()
        };
        var response = await appInstance.rommApi.NegotiateSyncAsync(postExitPayload);

        if (response != null)
        {
            var playSession = new SyncPlaySessionEntry
            {
                RomId = game.Id,
                StartTime = sessionStart,
                EndTime = sessionEnd,
                DurationMs = (long)(sessionEnd - sessionStart).TotalMilliseconds
            };

            var completePayload = new SyncCompletePayload
            {
                OperationsCompleted = opsCompleted,
                OperationsFailed = opsFailed,
                PlaySessions = new List<SyncPlaySessionEntry> { playSession }
            };

            await appInstance.rommApi.CompleteSyncAsync(completePayload, response.SessionId);
        }

        return opsFailed == 0;
    }

    private EmulatorMeta GetEmulatorMetadataForGame(Game game)
    {
        string mappedEmulatorName = game?.System == null ? null : appInstance.emulatorManager.GetMappedEmulator(game.System.Slug);
        return string.IsNullOrEmpty(mappedEmulatorName) ? null : appInstance.emulatorManager.LoadEmulatorMetadataFromDisk(mappedEmulatorName);
    }

    private static string ResolveSaveItemName(string savedFileName)
    {
        return savedFileName != null && savedFileName.EndsWith(".folder.zip")
            ? savedFileName.Substring(0, savedFileName.Length - ".folder.zip".Length)
            : savedFileName;
    }

    private static bool ShouldSyncSavedFile(EmulatorMeta emulatorMetadata, string savedFileName)
    {
        return emulatorMetadata == null || emulatorMetadata.ShouldSyncSaveItem(ResolveSaveItemName(savedFileName));
    }

    // The emulator name the game's saves are tagged with on RomM. A build that shares another
    // emulator's saves uses that emulator's name.
    private string GetMappedEmulatorForGame(Game game)
    {
        string mappedEmulatorName = game?.System == null ? null : appInstance.emulatorManager.GetMappedEmulator(game.System.Slug);

        if (string.IsNullOrEmpty(mappedEmulatorName))
        {
            return mappedEmulatorName;
        }

        return appInstance.emulatorManager.LoadEmulatorMetadataFromDisk(mappedEmulatorName)?.SaveOwnerName(mappedEmulatorName) ?? mappedEmulatorName;
    }

    private static bool IsUntaggedServerSave(JsonElement serverSave)
    {
        return !serverSave.TryGetProperty("emulator", out var emulatorProperty)
            || emulatorProperty.ValueKind != JsonValueKind.String
            || string.IsNullOrEmpty(emulatorProperty.GetString());
    }

    private static bool ServerSaveBelongsToEmulator(JsonElement serverSave, string emulatorSlug)
    {
        if (!serverSave.TryGetProperty("emulator", out var emulatorProperty) || emulatorProperty.ValueKind != JsonValueKind.String)
        {
            return true;
        }

        return string.Equals(emulatorProperty.GetString(), emulatorSlug, StringComparison.OrdinalIgnoreCase);
    }

    private string[] ResolveSyncScopedSavesDirs(EmulatorMeta emulatorMetadata, string platformSlug)
    {
        var syncSavePatterns = emulatorMetadata?.GetSyncSavePatterns(platformSlug);

        if (syncSavePatterns == null || syncSavePatterns.Count == 0)
        {
            return null;
        }

        string currentOperatingSystem = OS.GetName().ToLower();

        if (emulatorMetadata.EmulatorDirName == null || !emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
        {
            return null;
        }

        string emulatorInstallDirectory = Path.Combine(appInstance.configManager.EmulatorsPath, emulatorMetadata.EmulatorDirName[currentOperatingSystem]);
        var matchedSavesDirs = new List<string>();

        foreach (string syncSavePattern in syncSavePatterns)
        {
            string resolvedPattern = syncSavePattern.Replace("{system_slug}", platformSlug);

            if (resolvedPattern.Contains(XeniaProfile.SignedInProfileMacro))
            {
                string signedInXuid = XeniaProfile.SignedInXuid(emulatorInstallDirectory);

                if (signedInXuid == null)
                {
                    continue;
                }

                resolvedPattern = resolvedPattern.Replace(XeniaProfile.SignedInProfileMacro, signedInXuid);
            }

            matchedSavesDirs.AddRange(ExpandDirectoryPattern(emulatorInstallDirectory, resolvedPattern));
        }

        return matchedSavesDirs.ToArray();
    }

    private static List<string> ExpandDirectoryPattern(string rootDirectory, string relativePattern)
    {
        var matchedDirectories = new List<string> { rootDirectory };

        foreach (string patternSegment in relativePattern.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var nextMatchedDirectories = new List<string>();

            foreach (string currentDirectory in matchedDirectories)
            {
                if (!System.IO.Directory.Exists(currentDirectory))
                {
                    continue;
                }

                if (patternSegment.Contains('*') || patternSegment.Contains('?'))
                {
                    nextMatchedDirectories.AddRange(System.IO.Directory.GetDirectories(currentDirectory, patternSegment));
                }

                else
                {
                    string childDirectory = Path.Combine(currentDirectory, patternSegment);

                    if (System.IO.Directory.Exists(childDirectory))
                    {
                        nextMatchedDirectories.Add(childDirectory);
                    }
                }
            }

            matchedDirectories = nextMatchedDirectories;
        }

        return matchedDirectories;
    }

    private string[] GetSavesDirsForGame(Game game)
    {
        string platformSlug = game.System.Slug;
        var savesDirs = new List<string>();

        string mappedEmulatorName = appInstance.emulatorManager.GetMappedEmulator(platformSlug);

        if (!string.IsNullOrEmpty(mappedEmulatorName))
        {
            var emulatorMetadata = appInstance.emulatorManager.LoadEmulatorMetadataFromDisk(mappedEmulatorName);

            string[] syncScopedSavesDirs = ResolveSyncScopedSavesDirs(emulatorMetadata, platformSlug);

            if (syncScopedSavesDirs != null)
            {
                return syncScopedSavesDirs;
            }

            if (emulatorMetadata != null && emulatorMetadata.RelativeSavePath != null)
            {
                string currentOperatingSystem = OS.GetName().ToLower();

                if (emulatorMetadata.EmulatorDirName != null && emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
                {
                    string emulatorInstallDirectory = Path.Combine(appInstance.configManager.EmulatorsPath, emulatorMetadata.EmulatorDirName[currentOperatingSystem]);

                    foreach (string relativeSavePath in emulatorMetadata.GetSaveRelativePathsForSystem(platformSlug))
                    {
                        savesDirs.Add(Path.Combine(emulatorInstallDirectory, relativeSavePath.Replace("{system_slug}", platformSlug)));
                    }
                }
            }
        }
        
        return savesDirs.ToArray();
    }
}
