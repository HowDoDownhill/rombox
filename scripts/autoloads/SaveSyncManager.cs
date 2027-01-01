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

    // Written when a game starts and deleted once its saves are uploaded. If GillCube is closed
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

    // Starts uploading the saves of a game GillCube was closed during, if there was one.
    public void UploadUnfinishedSessionInBackground()
    {
        if (IsUploading)
        {
            return;
        }

        uploadInProgress = UploadEverythingLeftBehind();
    }

    private async Task UploadEverythingLeftBehind()
    {
        await UploadUnfinishedSessionAsync();

        try
        {
            await UploadRecompSessionsLeftBehind();
        }

        catch (Exception uploadFailure)
        {
            GD.PrintErr($"[Saves] {uploadFailure.Message}");
        }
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
            SystemSlug = game.System?.Slug ?? game.PlatformSlug,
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
        GD.Print($"[Saves] GillCube closed during {game.Name} last time. Uploading the saves it changed.");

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
            GD.PrintErr($"[Saves] could not upload the saves {game.Name} left last time. GillCube tries again at its next start: {uploadFailure.Message}");
        }
    }

    // When GillCube did not see the game end, the last save it wrote is the closest end time there is.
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

    // RomM 5.5 keeps each save in a slot. Every upload adds a version, and the slot's sync channel
    // keeps the history. GillCube names a slot after the save's file, so a game can have several (a
    // cartridge save and a memory pak). A slot another app named keeps its name.
    private class ServerSaveIndex
    {
        // The newest version in each slot.
        public readonly Dictionary<string, JsonElement> NewestInSlot = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        // The local file name each slot writes.
        public readonly Dictionary<string, string> SlotByName = new Dictionary<string, string>(StringComparer.Ordinal);
        // Saves uploaded without a slot, before RomM 5.5, by file name. RomM's sync never offers these.
        public readonly Dictionary<string, JsonElement> Unslotted = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        public bool HasAny;

        public string SlotFor(string localName)
        {
            return SlotByName.TryGetValue(localName, out string slot) ? slot : localName;
        }
    }

    // A save on this device: a file, or a folder that travels as <name>.folder.zip.
    private class LocalSave
    {
        public string Name;
        public string Path;
        public bool IsFolder;
        public DateTime UpdatedAt;
        public long SizeBytes;
        public string ContentHash;
    }

    private ServerSaveIndex IndexServerSaves(JsonElement serverSavesJson, string emulatorName, EmulatorMeta emulatorMetadata, Game game)
    {
        var index = new ServerSaveIndex();

        if (serverSavesJson.ValueKind != JsonValueKind.Array)
        {
            return index;
        }

        bool emulatorHasTaggedSave = serverSavesJson.EnumerateArray()
            .Any(serverSave => !IsUntaggedServerSave(serverSave) && ServerSaveBelongsToEmulator(serverSave, emulatorName));

        foreach (JsonElement serverSave in serverSavesJson.EnumerateArray())
        {
            if (!ServerSaveBelongsToEmulator(serverSave, emulatorName))
            {
                continue;
            }

            string fileName = StringProperty(serverSave, "file_name");

            if (fileName == null || !serverSave.TryGetProperty("id", out _))
            {
                continue;
            }

            // A recomp has one save, always under its own tag.
            if (game.SaveRecompId != null && (IsUntaggedServerSave(serverSave) || LocalNameOf(fileName) != RecompSaveName(game)))
            {
                continue;
            }

            if (emulatorHasTaggedSave && IsUntaggedServerSave(serverSave))
            {
                GD.Print($"Skipping untagged save {fileName} for {game.Name}: {emulatorName} already has its own save for this game.");
                continue;
            }

            string localName = LocalNameOf(fileName);

            if (!ShouldSyncSavedFile(emulatorMetadata, localName))
            {
                continue;
            }

            index.HasAny = true;
            string slot = StringProperty(serverSave, "slot");

            if (slot != null)
            {
                if (!index.NewestInSlot.TryGetValue(slot, out JsonElement newest) || UpdatedAtOf(serverSave) > UpdatedAtOf(newest))
                {
                    index.NewestInSlot[slot] = serverSave;
                }
            }

            else if (!index.Unslotted.TryGetValue(localName, out JsonElement newest) || UpdatedAtOf(serverSave) > UpdatedAtOf(newest))
            {
                index.Unslotted[localName] = serverSave;
            }
        }

        foreach (KeyValuePair<string, JsonElement> slotted in index.NewestInSlot)
        {
            string localName = LocalNameOf(StringProperty(slotted.Value, "file_name"));

            // Two slots writing one file: the slot named after the file wins, then the newest.
            if (!index.SlotByName.TryGetValue(localName, out string taken)
                || (taken != localName && (slotted.Key == localName || UpdatedAtOf(slotted.Value) > UpdatedAtOf(index.NewestInSlot[taken]))))
            {
                index.SlotByName[localName] = slotted.Key;
            }
        }

        return index;
    }

    private async Task NegotiateSavesBeforeLaunch(Game game, string[] savesDirs)
    {
        string emulatorName = GetMappedEmulatorForGame(game);
        var emulatorMetadata = GetEmulatorMetadataForGame(game);
        JsonElement serverSavesJson = await appInstance.rommApi.GetSavesAsync(game.Id);

        // Without the list, this device's saves can't be told to RomM. Its sync would then take them
        // for missing and offer its own copies in their place.
        if (serverSavesJson.ValueKind != JsonValueKind.Array)
        {
            GD.PrintErr($"[Saves] {game.Name}: RomM's saves can't be read, so the saves on this device stay as they are.");
            SavesNotFetched?.Invoke(game);
            return;
        }

        ServerSaveIndex index = IndexServerSaves(serverSavesJson, emulatorName, emulatorMetadata, game);

        await BringInUnslottedSaves(game, index, savesDirs);

        if (!index.HasAny && game.SaveRecompId == null)
        {
            await DownloadSaveConvertedFromAnotherEmulator(game, serverSavesJson, emulatorName, savesDirs);
        }

        string deviceId = await appInstance.rommApi.GetOrCreateDeviceAsync();

        if (string.IsNullOrEmpty(deviceId))
        {
            GD.PrintErr("[Saves] RomM did not register this device, so saves are only fetched where missing.");
            await DownloadMissingSlotSaves(index, savesDirs, null, null);
            ReportNewerServerSaves(game, index, savesDirs);
            return;
        }

        // Each save this device has that RomM knows of, by slot.
        var listed = new Dictionary<string, LocalSave>(StringComparer.Ordinal);

        foreach (string localName in index.SlotByName.Keys.Union(index.Unslotted.Keys))
        {
            LocalSave local = FindLocalSave(savesDirs, localName);

            if (local != null)
            {
                listed[index.SlotFor(localName)] = local;
            }
        }

        SyncNegotiateResponse response = await appInstance.rommApi.NegotiateSyncAsync(NegotiationFor(game, emulatorName, deviceId, listed, true));

        if (response?.Operations == null)
        {
            await DownloadMissingSlotSaves(index, savesDirs, deviceId, null);
            ReportNewerServerSaves(game, index, savesDirs);
            return;
        }

        var slotHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        int completed = 0;
        int failed = 0;
        bool downloadFailed = false;

        foreach (SyncOperationSchema operation in response.Operations.Where(operation => operation.RomId == game.Id))
        {
            string slot = operation.Slot ?? "";
            listed.TryGetValue(slot, out LocalSave local);
            GD.Print($"[Saves] {game.Name}: {slot}: {operation.Action} ({operation.Reason})");

            switch (operation.Action)
            {
                case "no_op":
                    slotHashes[slot] = operation.ServerContentHash ?? local?.ContentHash;
                    break;

                case "download":
                    if (await DownloadSlotSave(game, operation, local, listed, savesDirs, deviceId, response.SessionId))
                    {
                        slotHashes[slot] = operation.ServerContentHash;
                        completed++;
                    }

                    else
                    {
                        downloadFailed = true;
                        failed++;
                    }

                    break;

                case "upload":
                    if (local == null)
                    {
                        break;
                    }

                    GD.Print($"[Saves] {game.Name}: putting {local.Name} into RomM's slot {slot}.");
                    RomMAPI.SaveUploadResult uploaded = await UploadLocalSave(game, local, slot, emulatorName, deviceId, response.SessionId, false);

                    if (uploaded.Status == RomMAPI.SaveUploadStatus.Uploaded)
                    {
                        slotHashes[slot] = uploaded.ContentHash ?? local.ContentHash;
                        completed++;
                    }

                    else
                    {
                        failed++;
                    }

                    break;

                case "conflict":
                    if (local == null)
                    {
                        break;
                    }

                    if (await SettleConflictBeforeLaunch(game, operation, local, slot, emulatorName, savesDirs, deviceId, response.SessionId, slotHashes))
                    {
                        completed++;
                    }

                    else
                    {
                        failed++;
                    }

                    break;

                case "delete":
                    GD.Print($"[Saves] {game.Name}: RomM removed {operation.FileName}. The copy on this device stays.");
                    break;
            }
        }

        if (downloadFailed)
        {
            SavesNotFetched?.Invoke(game);
        }

        await appInstance.rommApi.CompleteSyncAsync(new SyncCompletePayload
        {
            OperationsCompleted = completed,
            OperationsFailed = failed,
            PlaySessions = new List<SyncPlaySessionEntry>()
        }, response.SessionId);

        await FoldUnslottedSaves(game, index, slotHashes);
    }

    // Saves without a slot come from before RomM 5.5, or from a device still on an older GillCube.
    // RomM's sync never offers them, so GillCube compares them itself. One this device lacks is
    // fetched. One newer than this device's copy, and newer than the slot's latest version, is
    // fetched too, after the local copy is backed up. The sync then files it as the slot's next
    // version. Without this, the first device to update would put its own copy in the slot, older
    // or not, and the others would take it.
    private async Task BringInUnslottedSaves(Game game, ServerSaveIndex index, string[] savesDirs)
    {
        foreach (KeyValuePair<string, JsonElement> unslotted in index.Unslotted)
        {
            string localName = unslotted.Key;
            LocalSave local = FindLocalSave(savesDirs, localName);
            bool hasSlot = index.SlotByName.TryGetValue(localName, out string slot);
            int saveId = unslotted.Value.GetProperty("id").GetInt32();

            if (local == null)
            {
                if (!hasSlot)
                {
                    GD.Print($"Downloading missing save for {game.Name}: {localName}");
                    await DownloadSaveIntoDirs(saveId, localName, savesDirs, "temp_");
                }

                continue;
            }

            DateTime unslottedTime = UpdatedAtOf(unslotted.Value);

            if (string.Equals(StringProperty(unslotted.Value, "content_hash"), local.ContentHash, StringComparison.OrdinalIgnoreCase)
                || unslottedTime <= local.UpdatedAt
                || (hasSlot && unslottedTime <= UpdatedAtOf(index.NewestInSlot[slot])))
            {
                continue;
            }

            GD.Print($"[Saves] {game.Name}: RomM has a newer {localName} uploaded without a slot, so it comes down first and goes into the slot after.");
            BackUpLocalSave(game, local);
            await DownloadSaveIntoDirs(saveId, localName, savesDirs, "temp_");
        }
    }

    private SyncNegotiatePayload NegotiationFor(Game game, string emulatorName, string deviceId, Dictionary<string, LocalSave> savesBySlot, bool restoreUnlisted)
    {
        return new SyncNegotiatePayload
        {
            DeviceId = deviceId,
            RomIds = new List<int> { game.Id },
            Emulators = string.IsNullOrEmpty(emulatorName) ? null : new List<string> { emulatorName },
            RestoreUnlisted = restoreUnlisted,
            Saves = savesBySlot.Select(entry => new ClientSaveState
            {
                RomId = game.Id,
                FileName = entry.Value.Name,
                Slot = entry.Key,
                Emulator = emulatorName,
                ContentHash = entry.Value.ContentHash,
                UpdatedAt = entry.Value.UpdatedAt,
                FileSizeBytes = entry.Value.SizeBytes
            }).ToList()
        };
    }

    private async Task<bool> DownloadSlotSave(Game game, SyncOperationSchema operation, LocalSave local, Dictionary<string, LocalSave> listed, string[] savesDirs, string deviceId, int sessionId)
    {
        if (!operation.SaveId.HasValue || string.IsNullOrEmpty(operation.FileName))
        {
            return true;
        }

        string localName = LocalNameOf(operation.FileName);

        if (!ShouldSyncSavedFile(GetEmulatorMetadataForGame(game), localName) || (game.SaveRecompId != null && localName != RecompSaveName(game)))
        {
            GD.Print($"Skipping {localName} for {game.Name}: it is not save data.");
            return true;
        }

        // Another slot already syncs this file here.
        if (local == null && listed.Values.Any(other => other.Name == localName))
        {
            GD.Print($"[Saves] {game.Name}: {localName} already syncs through another slot, so slot {operation.Slot} is left on RomM.");
            return true;
        }

        // RomM was not told of this copy, so it could not compare the two.
        if (local == null && FindLocalSave(savesDirs, localName) is LocalSave untold
            && !string.Equals(untold.ContentHash, operation.ServerContentHash, StringComparison.OrdinalIgnoreCase))
        {
            BackUpLocalSave(game, untold);
        }

        // With no sync history, RomM decides by time alone, so this device's copy is kept first.
        if (local != null && operation.Reason != null && operation.Reason.Contains("no sync history", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(local.ContentHash, operation.ServerContentHash, StringComparison.OrdinalIgnoreCase))
        {
            BackUpLocalSave(game, local);
        }

        GD.Print($"Downloading save for {game.Name}: {localName} ({operation.Reason})");
        return await DownloadSaveIntoDirs(operation.SaveId.Value, localName, savesDirs, "temp_op_", deviceId, sessionId);
    }

    // Both this device and another changed a save since they last synced. The newer one is kept.
    // RomM keeps the other in the slot's history; a local copy that loses is first copied to
    // the backups folder in GillCube's saves folder.
    private async Task<bool> SettleConflictBeforeLaunch(Game game, SyncOperationSchema operation, LocalSave local, string slot, string emulatorName, string[] savesDirs, string deviceId, int sessionId, Dictionary<string, string> slotHashes)
    {
        bool keptAsBranch = operation.Reason != null && operation.Reason.Contains("branch", StringComparison.OrdinalIgnoreCase);
        DateTime serverUpdatedAt = operation.ServerUpdatedAt?.ToUniversalTime() ?? DateTime.MinValue;

        if (!keptAsBranch && local.UpdatedAt > serverUpdatedAt)
        {
            GD.Print($"[Saves] {game.Name}: {local.Name} changed here and on another device. This device's copy is newer, so it goes up; RomM keeps the other in its history.");
            RomMAPI.SaveUploadResult uploaded = await UploadLocalSave(game, local, slot, emulatorName, deviceId, sessionId, true);

            if (uploaded.Status != RomMAPI.SaveUploadStatus.Uploaded)
            {
                return false;
            }

            slotHashes[slot] = uploaded.ContentHash ?? local.ContentHash;
            return true;
        }

        GD.Print($"[Saves] {game.Name}: {local.Name} changed here and on another device. RomM's copy is newer, so it comes down; this device's copy is kept in the saves folder under backups.");
        BackUpLocalSave(game, local);

        if (!await DownloadSlotSave(game, operation, local, new Dictionary<string, LocalSave>(), savesDirs, deviceId, sessionId))
        {
            return false;
        }

        slotHashes[slot] = operation.ServerContentHash;
        return true;
    }

    // Without RomM's sync, the newest version of each slot this device lacks is fetched.
    private async Task DownloadMissingSlotSaves(ServerSaveIndex index, string[] savesDirs, string deviceId, int? sessionId)
    {
        foreach (KeyValuePair<string, string> named in index.SlotByName)
        {
            if (FindLocalSave(savesDirs, named.Key) == null)
            {
                await DownloadSaveIntoDirs(index.NewestInSlot[named.Value].GetProperty("id").GetInt32(), named.Key, savesDirs, "temp_", deviceId, sessionId);
            }
        }
    }

    // The saves on the server could not be fetched before a game's start, so it may not have its newest one.
    public event Action<Game> SavesNotFetched;
    // A game ended and its saves did not reach the server. They stay on this device and go up later.
    public event Action<Game> SavesNotUploaded;

    // Without RomM's sync, a save this device already has is not replaced, even by a newer one.
    private void ReportNewerServerSaves(Game game, ServerSaveIndex index, string[] savesDirs)
    {
        foreach (KeyValuePair<string, string> named in index.SlotByName)
        {
            JsonElement serverSave = index.NewestInSlot[named.Value];
            LocalSave local = FindLocalSave(savesDirs, named.Key);

            if (local == null || (UpdatedAtOf(serverSave) > local.UpdatedAt
                && !string.Equals(StringProperty(serverSave, "content_hash"), local.ContentHash, StringComparison.OrdinalIgnoreCase)))
            {
                GD.PrintErr($"[Saves] {game.Name}: RomM's sync did not answer, so its newer {named.Key} is not on this device.");
                SavesNotFetched?.Invoke(game);
                return;
            }
        }
    }

    // A save uploaded before RomM 5.5 has no slot, so it sits beside the slot GillCube now uses.
    // Once the slot holds the same bytes, the old copy is removed and RomM shows one save with its
    // history. A save another app uploaded without naming an emulator is left alone.
    private async Task FoldUnslottedSaves(Game game, ServerSaveIndex index, Dictionary<string, string> slotHashes)
    {
        var folded = new List<int>();

        foreach (KeyValuePair<string, JsonElement> unslotted in index.Unslotted)
        {
            string oldHash = StringProperty(unslotted.Value, "content_hash");

            if (!IsUntaggedServerSave(unslotted.Value)
                && oldHash != null
                && slotHashes.TryGetValue(index.SlotFor(unslotted.Key), out string slotHash)
                && string.Equals(oldHash, slotHash, StringComparison.OrdinalIgnoreCase))
            {
                folded.Add(unslotted.Value.GetProperty("id").GetInt32());
            }
        }

        if (folded.Count > 0 && await appInstance.rommApi.DeleteSavesAsync(folded))
        {
            GD.Print($"[Saves] {game.Name}: {folded.Count} save(s) from before RomM 5.5 now live in their slots, so the old copies were removed from RomM.");
        }
    }

    private async Task<RomMAPI.SaveUploadResult> UploadLocalSave(Game game, LocalSave local, string slot, string emulatorName, string deviceId, int? sessionId, bool overwrite)
    {
        string uploadPath = local.Path;
        string temporaryZip = null;

        try
        {
            string contentHash = local.ContentHash;

            if (local.IsFolder)
            {
                string temporaryFolder = Path.Combine(Path.GetTempPath(), "rombox-saves");
                System.IO.Directory.CreateDirectory(temporaryFolder);
                temporaryZip = Path.Combine(temporaryFolder, Guid.NewGuid().ToString("N") + ".zip");
                ZipFile.CreateFromDirectory(local.Path, temporaryZip);
                uploadPath = temporaryZip;

                using (ZipArchive archive = ZipFile.OpenRead(temporaryZip))
                {
                    contentHash = SaveContentHash.OfZip(archive);
                }
            }

            return await appInstance.rommApi.UploadSaveToSlotAsync(game.Id, uploadPath, local.Name, slot, emulatorName, deviceId, contentHash, sessionId, overwrite);
        }

        finally
        {
            if (temporaryZip != null)
            {
                try { System.IO.File.Delete(temporaryZip); } catch { }
            }
        }
    }

    // Kept in the save store, so the one saves folder still holds everything.
    private void BackUpLocalSave(Game game, LocalSave local)
    {
        try
        {
            string backupFolder = Path.Combine(appInstance.configManager.SavesPath, "backups", game.Id.ToString());
            string target = Path.Combine(backupFolder, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss} {Path.GetFileName(local.Path)}");
            System.IO.Directory.CreateDirectory(backupFolder);

            if (local.IsFolder)
            {
                foreach (string file in System.IO.Directory.GetFiles(local.Path, "*", SearchOption.AllDirectories))
                {
                    string copy = Path.Combine(target, Path.GetRelativePath(local.Path, file));
                    System.IO.Directory.CreateDirectory(Path.GetDirectoryName(copy));
                    System.IO.File.Copy(file, copy, true);
                }
            }

            else
            {
                System.IO.File.Copy(local.Path, target, true);
            }

            GD.Print($"[Saves] {game.Name}: kept a copy of {local.Name} at {target}");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Saves] could not keep a copy of {local.Name} for {game.Name}: {exception.Message}");
        }
    }

    // RomM names each version in a slot with a time tag: "name [2026-12-13_10-32-00-123].ext".
    private static readonly System.Text.RegularExpressions.Regex VersionTag =
        new System.Text.RegularExpressions.Regex(@" \[\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}(?:-\d{3})?\]");

    private static string LocalNameOf(string serverFileName)
    {
        return serverFileName == null ? null : VersionTag.Replace(serverFileName, "");
    }

    private static string StringProperty(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static DateTime UpdatedAtOf(JsonElement serverSave)
    {
        return serverSave.TryGetProperty("updated_at", out JsonElement value) && value.TryGetDateTime(out DateTime parsed) ? parsed.ToUniversalTime() : DateTime.MinValue;
    }

    // Per platform: the layouts RomM can convert saves to, or null when it can't convert them.
    private readonly Dictionary<string, Dictionary<string, RomMAPI.SaveLayout>> saveLayoutsByPlatform = new Dictionary<string, Dictionary<string, RomMAPI.SaveLayout>>();

    // When RomM has saves for this game only from other emulators, RomM 5.5 can convert the newest
    // one into the files this emulator reads. A file already on this device is never replaced.
    private async Task DownloadSaveConvertedFromAnotherEmulator(Game game, JsonElement serverSavesJson, string saveOwnerName, string[] savesDirs)
    {
        JsonElement newestOtherSave = default;
        DateTime newestUpdate = DateTime.MinValue;

        foreach (JsonElement serverSave in serverSavesJson.EnumerateArray())
        {
            if (IsUntaggedServerSave(serverSave) || ServerSaveBelongsToEmulator(serverSave, saveOwnerName) || RecompSaves.IsRecompTag(StringProperty(serverSave, "emulator")))
            {
                continue;
            }

            DateTime updatedAt = serverSave.TryGetProperty("updated_at", out JsonElement updatedProperty) && updatedProperty.TryGetDateTime(out DateTime parsed) ? parsed : DateTime.MinValue;

            if (newestOtherSave.ValueKind == JsonValueKind.Undefined || updatedAt > newestUpdate)
            {
                newestOtherSave = serverSave;
                newestUpdate = updatedAt;
            }
        }

        if (newestOtherSave.ValueKind == JsonValueKind.Undefined || !newestOtherSave.TryGetProperty("id", out JsonElement saveIdProperty))
        {
            return;
        }

        string sourceEmulator = StringProperty(newestOtherSave, "emulator");

        if (game.System.Slug is "psp" or "psp-minis" && await DownloadPspFoldersFromAnotherEmulator(game, serverSavesJson, sourceEmulator, savesDirs))
        {
            return;
        }

        (string layoutId, Dictionary<string, string> options, string fileName) = await ChooseSaveLayout(game.System.Slug);

        if (layoutId == null)
        {
            return;
        }

        int saveId = saveIdProperty.GetInt32();
        RomMAPI.ConvertedSave converted = await appInstance.rommApi.DownloadConvertedSaveAsync(saveId, layoutId, options);

        if (converted == null || converted.Content == null)
        {
            return;
        }

        bool wrote = false;

        try
        {
            if (converted.IsZip)
            {
                wrote = WriteConvertedZip(converted.Content, savesDirs);
            }

            else if (!string.IsNullOrEmpty(converted.RelativePath))
            {
                string relativePath = string.IsNullOrEmpty(fileName) ? converted.RelativePath : fileName.Replace("{game_id}", game.Id.ToString());
                wrote = WriteConvertedFile(converted.Content, savesDirs, relativePath);
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Saves] could not write the converted save for {game.Name}: {exception.Message}");
            return;
        }

        GD.Print(wrote
            ? $"[Saves] {game.Name}: downloaded the {sourceEmulator} save, converted for {layoutId}."
            : $"[Saves] {game.Name}: kept the save on this device. Nothing of the {sourceEmulator} save was written.");
    }

    // RetroArch takes the layout of its selected core, or the plain libretro one. A standalone
    // emulator takes <name>_standalone. RomM uses the plain name for one without a RetroArch core
    // of that name, such as duckstation. Where it lists both, the plain name is the core's. A name
    // RomM doesn't list is never asked for, because RomM answers it with a RetroArch file.
    private async Task<(string LayoutId, Dictionary<string, string> Options, string FileName)> ChooseSaveLayout(string platformSlug)
    {
        var noOptions = new Dictionary<string, string>();

        if (!saveLayoutsByPlatform.TryGetValue(platformSlug, out Dictionary<string, RomMAPI.SaveLayout> layouts))
        {
            layouts = await appInstance.rommApi.GetSaveLayoutsAsync(platformSlug);
            saveLayoutsByPlatform[platformSlug] = layouts;
        }

        if (layouts == null || layouts.Count == 0)
        {
            return (null, noOptions, null);
        }

        string emulatorName = appInstance.emulatorManager.GetMappedEmulator(platformSlug);
        EmulatorMeta emulatorMetadata = string.IsNullOrEmpty(emulatorName) ? null : appInstance.emulatorManager.LoadEmulatorMetadataFromDisk(emulatorName);

        if (emulatorMetadata == null)
        {
            return (null, noOptions, null);
        }

        if (emulatorMetadata.ConvertedSaves != null && emulatorMetadata.ConvertedSaves.TryGetValue(platformSlug, out EmulatorMeta.ConvertedSaveRule rule))
        {
            return (layouts.ContainsKey(rule.Layout) ? rule.Layout : null, rule.Options ?? noOptions, rule.FileName);
        }

        string selectedCore = appInstance.emulatorManager.ResolveSelectedCore(emulatorMetadata, platformSlug);

        if (selectedCore != null)
        {
            return (new[] { selectedCore, LibretroLayout }.FirstOrDefault(id => layouts.TryGetValue(id, out RomMAPI.SaveLayout found) && found.IsSimple), noOptions, null);
        }

        string plainName = emulatorMetadata.SaveOwnerName(emulatorName).ToLowerInvariant();
        string layoutId = new[] { plainName + "_standalone", plainName }.FirstOrDefault(layouts.ContainsKey);

        if (layoutId == null || layouts[layoutId].NeedsMore)
        {
            return (null, noOptions, null);
        }

        // RomM names the files by the emulator's settings, so each one that matters has to be a
        // setting GillCube fixes itself.
        var options = new Dictionary<string, string>();

        foreach ((string key, string assumed) in layouts[layoutId].Options)
        {
            string value = emulatorMetadata.FixedSettingValue(key);

            if (!string.IsNullOrEmpty(value))
            {
                options[key] = value;
            }

            else if (assumed != "")
            {
                return (null, noOptions, null);
            }
        }

        return (layoutId, options, null);
    }

    private const string LibretroLayout = "libretro";

    private bool WriteConvertedFile(byte[] content, string[] savesDirs, string relativePath)
    {
        string[] targetPaths = savesDirs.Select(savesDir => ResolveInsideSavesDir(savesDir, relativePath)).Where(path => path != null).ToArray();

        if (targetPaths.Any(System.IO.File.Exists))
        {
            return false;
        }

        foreach (string targetPath in targetPaths)
        {
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
            System.IO.File.WriteAllBytes(targetPath, content);
        }

        return targetPaths.Length > 0;
    }

    // Writes the zip's files that aren't in any of the saves folders yet. pathOf turns an entry's
    // name into its path, or null to leave it out.
    private bool WriteConvertedZip(byte[] content, string[] savesDirs, Func<string, string> pathOf = null)
    {
        using var zipStream = new MemoryStream(content);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var targets = new List<(ZipArchiveEntry Entry, string Path)>();

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string entryName = entry.FullName.Replace('\\', '/');
            string relativePath = pathOf == null ? entryName : pathOf(entryName);

            if (entryName.EndsWith('/'))
            {
                continue;
            }

            var entryTargets = savesDirs.Select(savesDir => (SavesDir: savesDir, Path: ResolveInsideSavesDir(savesDir, relativePath))).Where(target => target.Path != null).ToArray();

            if (!entryTargets.Any(target => IsSaveOnDevice(target.SavesDir, target.Path)))
            {
                targets.AddRange(entryTargets.Select(target => (entry, target.Path)));
            }
        }

        foreach ((ZipArchiveEntry entry, string targetPath) in targets)
        {
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
            entry.ExtractToFile(targetPath);
        }

        return targets.Count > 0;
    }

    // The files of a folder save belong together, so one that already holds any file counts whole.
    // The save folder is the first one, <title>/data on the 3DS, whose title folder also holds
    // installed content, and PSP/SAVEDATA/<name> in RetroArch.
    private static bool IsSaveOnDevice(string savesDir, string targetPath)
    {
        string[] parts = Path.GetRelativePath(savesDir, targetPath).Split(Path.DirectorySeparatorChar);

        if (parts.Length == 1)
        {
            return System.IO.File.Exists(targetPath);
        }

        int depth = parts[0].Equals(PspFolder, StringComparison.OrdinalIgnoreCase) && parts.Length > 3 ? 3
            : parts[1].Equals("data", StringComparison.OrdinalIgnoreCase) && parts.Length > 2 ? 2
            : 1;
        string saveFolder = Path.Combine(savesDir, Path.Combine(parts[..depth]));
        return System.IO.Directory.Exists(saveFolder) && System.IO.Directory.EnumerateFiles(saveFolder, "*", SearchOption.AllDirectories).Any();
    }

    // A path from the server, kept inside the saves directory. For some emulators RomM starts it at
    // a folder above that, such as memcards/ for DuckStation and PSP/SAVEDATA/ for PPSSPP. Such a
    // path has to lead into the saves directory. 3DS extdata doesn't, and GillCube doesn't sync it.
    private string ResolveInsideSavesDir(string savesDir, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            return null;
        }

        string root = Path.GetFullPath(savesDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string[] path = relativePath.Split('/');

        // The saves directory's folders inside the emulator's own.
        string[] folders = Path.GetRelativePath(Path.GetFullPath(appInstance.configManager.EmulatorsPath), root)
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Skip(1).ToArray();
        int start = Array.FindLastIndex(folders, folder => folder.Equals(path[0], StringComparison.OrdinalIgnoreCase));

        if (start >= 0 && path.Length > 1)
        {
            string[] shared = folders.Skip(start).ToArray();

            if (path.Length <= shared.Length || !shared.SequenceEqual(path.Take(shared.Length), StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            relativePath = string.Join('/', path.Skip(shared.Length));
        }

        string targetPath = Path.GetFullPath(Path.Combine(root, relativePath));
        return targetPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? targetPath : null;
    }

    // PPSSPP and RetroArch's PPSSPP core keep the same files. GillCube uploads PPSSPP's one save folder
    // at a time and RetroArch's as the whole PSP folder. RomM can convert neither, because the zips
    // leave out the folder they were made from, so GillCube puts them in place itself.
    private const string PspFolder = "PSP";
    private const string PspSavesPath = "PSP/SAVEDATA/";
    private const int PspGameIdLength = 9;

    // The server has saves of several PSP games in one folder, and none could be matched to this game.
    public event Action<Game> SaveNotMatched;
    private readonly HashSet<int> reportedUnmatchedSaves = new HashSet<int>();

    // False when the other emulator's saves weren't uploaded this way.
    private async Task<bool> DownloadPspFoldersFromAnotherEmulator(Game game, JsonElement serverSavesJson, string sourceEmulator, string[] savesDirs)
    {
        var newestByName = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        foreach (JsonElement serverSave in serverSavesJson.EnumerateArray())
        {
            string localName = LocalNameOf(StringProperty(serverSave, "file_name"));

            if (localName == null || !localName.EndsWith(FolderSaveSuffix) || StringProperty(serverSave, "emulator") != sourceEmulator || !serverSave.TryGetProperty("id", out _))
            {
                continue;
            }

            if (!newestByName.TryGetValue(localName, out JsonElement newest) || UpdatedAtOf(serverSave) > UpdatedAtOf(newest))
            {
                newestByName[localName] = serverSave;
            }
        }

        bool found = false;
        bool wrote = false;

        foreach ((string localName, JsonElement serverSave) in newestByName)
        {
            string folderName = ResolveSaveItemName(localName);
            byte[] content = await appInstance.rommApi.DownloadSaveContentAsync(serverSave.GetProperty("id").GetInt32());

            if (content == null)
            {
                found = true;
                continue;
            }

            try
            {
                Func<string, string> pathOf = await PspPathsFor(game, folderName, content);

                if (pathOf == null)
                {
                    continue;
                }

                found = true;
                wrote |= WriteConvertedZip(content, savesDirs, pathOf);
            }

            catch (Exception exception)
            {
                GD.PrintErr($"[Saves] could not put {localName} in place for {game.Name}: {exception.Message}");
            }
        }

        if (wrote)
        {
            GD.Print($"[Saves] {game.Name}: put the {sourceEmulator} save in place for this emulator.");
        }

        return found;
    }

    // Where each file of an uploaded PSP folder goes, or null when the zip isn't one.
    private async Task<Func<string, string>> PspPathsFor(Game game, string folderName, byte[] content)
    {
        using var archive = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        string[] names = archive.Entries.Select(entry => entry.FullName.Replace('\\', '/')).ToArray();

        if (folderName != PspFolder)
        {
            return names.Contains(PspSaves.InfoFileName, StringComparer.OrdinalIgnoreCase) ? name => PspSavesPath + folderName + "/" + name : null;
        }

        // RetroArch's folder holds every PSP game's saves. A save folder starts with its game's id.
        string GameIdOf(string name)
        {
            string[] parts = (PspFolder + "/" + name).Split('/');
            return parts.Length > 3 && (PspFolder + "/" + name).StartsWith(PspSavesPath, StringComparison.OrdinalIgnoreCase)
                ? parts[2][..Math.Min(PspGameIdLength, parts[2].Length)].ToUpperInvariant()
                : null;
        }

        string[] gameIds = names.Select(GameIdOf).Where(id => id != null).Distinct().ToArray();
        string gameId = gameIds.Length == 1 ? gameIds[0] : (await appInstance.rommApi.GetTitleIdAsync(game.Id))?.Replace("-", "").ToUpperInvariant();

        // RomM can have the id of another release of the game. The save itself has the game's title.
        if (gameId == null || !gameIds.Contains(gameId))
        {
            string[] sameTitle = archive.Entries
                .Where(entry => entry.Name.Equals(PspSaves.InfoFileName, StringComparison.OrdinalIgnoreCase))
                .Select(entry => (Id: GameIdOf(entry.FullName.Replace('\\', '/')), Entry: entry))
                .Where(save => save.Id != null && PspSaves.IsSameTitle(PspSaves.ReadTitle(save.Entry), game.Name))
                .Select(save => save.Id).Distinct().ToArray();

            gameId = sameTitle.Length == 1 ? sameTitle[0] : null;

            if (gameId != null)
            {
                GD.Print($"[Saves] {game.Name}: matched the PSP save {gameId} by its title.");
            }

            else
            {
                GD.Print($"[Saves] {game.Name}: the uploaded PSP folder holds {gameIds.Length} games, and none could be matched to this one.");

                if (gameIds.Length > 0 && reportedUnmatchedSaves.Add(game.Id))
                {
                    SaveNotMatched?.Invoke(game);
                }
            }
        }

        return name => gameId != null && GameIdOf(name) == gameId ? PspFolder + "/" + name : null;
    }

    private const string FolderSaveSuffix = ".folder.zip";

    private static string RecompSaveName(Game game) => RecompSaves.SharedId(game.SaveRecompId) + FolderSaveSuffix;

    // The first copy of a save found in the saves folders, by the name RomM knows it by.
    private static LocalSave FindLocalSave(string[] savesDirs, string savedFileName)
    {
        bool isFolderSave = savedFileName.EndsWith(FolderSaveSuffix);
        string itemName = ResolveSaveItemName(savedFileName);

        foreach (string savesDir in savesDirs)
        {
            string itemPath = Path.Combine(savesDir, itemName);

            if (isFolderSave ? System.IO.Directory.Exists(itemPath) : System.IO.File.Exists(itemPath))
            {
                return DescribeLocalSave(itemPath);
            }
        }

        return null;
    }

    // A file, or a folder with its newest write time and total size. Null when it can't be read.
    private static LocalSave DescribeLocalSave(string itemPath)
    {
        try
        {
            if (System.IO.Directory.Exists(itemPath))
            {
                var local = new LocalSave { Name = Path.GetFileName(itemPath) + FolderSaveSuffix, Path = itemPath, IsFolder = true };

                foreach (FileInfo fileInfo in new DirectoryInfo(itemPath).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    local.SizeBytes += fileInfo.Length;

                    if (fileInfo.LastWriteTimeUtc > local.UpdatedAt)
                    {
                        local.UpdatedAt = fileInfo.LastWriteTimeUtc;
                    }
                }

                local.ContentHash = SaveContentHash.OfFolder(itemPath);
                return local;
            }

            if (System.IO.File.Exists(itemPath))
            {
                var fileInfo = new FileInfo(itemPath);

                return new LocalSave
                {
                    Name = fileInfo.Name,
                    Path = itemPath,
                    UpdatedAt = fileInfo.LastWriteTimeUtc,
                    SizeBytes = fileInfo.Length,
                    ContentHash = SaveContentHash.OfFile(itemPath)
                };
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Saves] could not read {itemPath}: {exception.Message}");
        }

        return null;
    }

    // A folder save is unpacked into a folder of its name in each saves directory. A file save is copied there.
    private async Task<bool> DownloadSaveIntoDirs(int serverSaveId, string savedFileName, string[] savesDirs, string tempPrefix, string deviceId = null, int? sessionId = null, Action onProgress = null)
    {
        string downloadUrl = appInstance.rommApi.GetSaveDownloadUrl(serverSaveId, deviceId, sessionId);
        string tempDownloadPath = Path.Combine(savesDirs[0], tempPrefix + savedFileName);

        if (!await appInstance.rommApi.DownloadAssetAsync(downloadUrl, tempDownloadPath, $"Save: {savedFileName}", onProgress == null ? null : (_, _) => onProgress()))
        {
            return false;
        }

        try
        {
            foreach (string savesDir in savesDirs)
            {
                string itemPath = Path.Combine(savesDir, ResolveSaveItemName(savedFileName));

                if (savedFileName.EndsWith(FolderSaveSuffix) && RecompSaves.IsStagingFolder(savesDir))
                {
                    RecompSaves.ReplaceStagedSave(tempDownloadPath, itemPath);
                }

                else if (savedFileName.EndsWith(FolderSaveSuffix))
                {
                    ZipFile.ExtractToDirectory(tempDownloadPath, itemPath, true);
                }

                else
                {
                    System.IO.File.Copy(tempDownloadPath, itemPath, true);
                }
            }

            return true;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Saves] could not put {savedFileName} in place: {exception.Message}");
            return false;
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
        uploadInProgress = UploadAfterExitAsync(game, sessionStart, sessionEnd, snapshot, uploadInProgress);
        return uploadInProgress;
    }

    public bool CanSyncSavesFor(Game game) => CanSyncSaves && game != null && GetSavesDirsForGame(game).Length > 0;

    public enum UploadDuringPlayOutcome
    {
        Uploaded,
        NothingNew,
        StillSaving,
        Failed,
        NotSynced
    }

    // Upload Saves Now in the in-game menu: the saves changed so far go up while the game keeps
    // running. The play session stays open and is recorded when the game ends.
    public Task<UploadDuringPlayOutcome> UploadDuringPlay(Game game, DateTime sessionStart)
    {
        Task<UploadDuringPlayOutcome> upload = UploadDuringPlayAsync(game, sessionStart, uploadInProgress);
        uploadInProgress = upload;
        return upload;
    }

    private async Task<UploadDuringPlayOutcome> UploadDuringPlayAsync(Game game, DateTime sessionStart, Task earlierUpload)
    {
        await earlierUpload;
        string[] savesDirs = game == null ? Array.Empty<string>() : GetSavesDirsForGame(game);

        if (!CanSyncSaves || savesDirs.Length == 0)
        {
            return UploadDuringPlayOutcome.NotSynced;
        }

        savesUploadedLastTime = 0;

        try
        {
            if (game.SaveRecompId != null)
            {
                return await UploadRecompDuringPlay(game, sessionStart);
            }

            // An end that equals the start records no play session yet.
            bool reached = await UploadSessionSaves(game, sessionStart, sessionStart, preLaunchSnapshot);

            if (!reached)
            {
                return UploadDuringPlayOutcome.Failed;
            }

            // What is on RomM now is the starting point for the upload when the game ends.
            preLaunchSnapshot = SnapshotSaveFiles(savesDirs);
            return savesUploadedLastTime > 0 ? UploadDuringPlayOutcome.Uploaded : UploadDuringPlayOutcome.NothingNew;
        }

        catch (Exception uploadFailure)
        {
            GD.PrintErr($"[Saves] could not upload the saves for {game.Name} during play: {uploadFailure.Message}");
            return UploadDuringPlayOutcome.Failed;
        }
    }

    private async Task UploadAfterExitAsync(Game game, DateTime sessionStart, DateTime sessionEnd, Dictionary<string, DateTime> snapshot, Task earlierUpload)
    {
        // An Upload Saves Now still running finishes first, so the same save isn't sent twice at once.
        await earlierUpload;

        if (!CanSyncSaves)
        {
            return;
        }

        bool uploaded = false;

        try
        {
            if (game.SaveRecompId != null)
            {
                uploaded = await UploadRecompSession(game, sessionStart, sessionEnd);

                if (uploaded)
                {
                    DiscardRecompSession(game.SaveRecompId);
                }
            }

            else
            {
                uploaded = await UploadSessionSaves(game, sessionStart, sessionEnd, snapshot);

                if (uploaded)
                {
                    DeleteUnfinishedSession();
                }
            }
        }

        catch (Exception uploadFailure)
        {
            GD.PrintErr($"[Saves] could not upload the saves for {game.Name}. GillCube tries again at its next start: {uploadFailure.Message}");
        }

        if (!uploaded && (game.SaveRecompId == null || RecompSaveIsWaiting(game)))
        {
            GD.PrintErr($"[Saves] {game.Name}: its saves are not on RomM yet.");
            SavesNotUploaded?.Invoke(game);
        }
    }

    // Uploads the saves the session changed, each as the next version in its slot, and records the
    // play session. Returns whether every changed save reached the server.
    private async Task<bool> UploadSessionSaves(Game game, DateTime sessionStart, DateTime sessionEnd, Dictionary<string, DateTime> snapshot)
    {
        string[] savesDirs = GetSavesDirsForGame(game);

        if (savesDirs.Length == 0)
        {
            return true;
        }

        string emulatorName = GetMappedEmulatorForGame(game);
        var emulatorMetadata = GetEmulatorMetadataForGame(game);
        var changed = new Dictionary<string, LocalSave>(StringComparer.Ordinal);

        foreach (string savesDir in savesDirs)
        {
            if (!System.IO.Directory.Exists(savesDir))
            {
                continue;
            }

            var changedItems = new HashSet<string>(StringComparer.Ordinal);

            foreach (string fullPath in System.IO.Directory.GetFiles(savesDir, "*", SearchOption.AllDirectories))
            {
                DateTime currentWriteTime = System.IO.File.GetLastWriteTimeUtc(fullPath);
                bool isModifiedOrNew = snapshot != null || currentWriteTime >= sessionStart;

                if (snapshot != null && snapshot.TryGetValue(fullPath, out DateTime previousWriteTime) && currentWriteTime <= previousWriteTime)
                {
                    isModifiedOrNew = false;
                }

                if (isModifiedOrNew)
                {
                    string[] parts = Path.GetRelativePath(savesDir, fullPath).Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });

                    if (parts.Length > 0)
                    {
                        changedItems.Add(parts[0]);
                    }
                }
            }

            foreach (string item in changedItems)
            {
                if (!ShouldSyncSavedFile(emulatorMetadata, item))
                {
                    continue;
                }

                LocalSave local = DescribeLocalSave(Path.Combine(savesDir, item));

                // The same save in two folders goes up once, from the newer copy.
                if (local != null && (!changed.TryGetValue(local.Name, out LocalSave other) || local.UpdatedAt > other.UpdatedAt))
                {
                    changed[local.Name] = local;
                }
            }
        }

        string deviceId = await appInstance.rommApi.GetOrCreateDeviceAsync();
        JsonElement serverSavesJson = await appInstance.rommApi.GetSavesAsync(game.Id);

        // The list says which slot each save belongs in. The session stays noted, so this is tried again.
        if (changed.Count > 0 && serverSavesJson.ValueKind != JsonValueKind.Array)
        {
            GD.PrintErr($"[Saves] {game.Name}: RomM's saves can't be read, so the changed saves go up later.");
            return false;
        }

        ServerSaveIndex index = IndexServerSaves(serverSavesJson, emulatorName, emulatorMetadata, game);
        var bySlot = new Dictionary<string, LocalSave>(StringComparer.Ordinal);

        foreach (LocalSave local in changed.Values)
        {
            bySlot.TryAdd(index.SlotFor(local.Name), local);
        }

        SyncNegotiateResponse response = string.IsNullOrEmpty(deviceId) ? null : await appInstance.rommApi.NegotiateSyncAsync(NegotiationFor(game, emulatorName, deviceId, bySlot, false));
        var slotHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        int completed = 0;
        int failed = 0;

        foreach (KeyValuePair<string, LocalSave> entry in bySlot)
        {
            string slot = entry.Key;
            LocalSave local = entry.Value;
            SyncOperationSchema operation = response?.Operations?.FirstOrDefault(candidate => candidate.RomId == game.Id && candidate.Slot == slot);

            if (operation?.Action == "no_op")
            {
                slotHashes[slot] = local.ContentHash;
                continue;
            }

            if (operation?.Action == "download" || operation?.Action == "delete")
            {
                GD.Print($"[Saves] {game.Name}: {local.Name} matches a version RomM already has, so it is not uploaded ({operation.Reason}).");
                continue;
            }

            // The session just ended here, so its save is the one to keep. When another device
            // uploaded meanwhile, RomM keeps that version in the slot's history.
            bool conflict = operation?.Action == "conflict";
            GD.Print($"Uploading modified save for {game.Name}: {local.Name} into slot {slot}");
            RomMAPI.SaveUploadResult uploaded = await UploadLocalSave(game, local, slot, emulatorName, deviceId, response?.SessionId, conflict);

            if (uploaded.Status == RomMAPI.SaveUploadStatus.NewerOnServer)
            {
                conflict = true;
                uploaded = await UploadLocalSave(game, local, slot, emulatorName, deviceId, response?.SessionId, true);
            }

            if (conflict && uploaded.Status == RomMAPI.SaveUploadStatus.Uploaded)
            {
                GD.Print($"[Saves] {game.Name}: another device also changed {local.Name}. This session's save is now current; RomM keeps the other in its history.");
            }

            if (uploaded.Status == RomMAPI.SaveUploadStatus.Uploaded)
            {
                slotHashes[slot] = uploaded.ContentHash ?? local.ContentHash;
                completed++;
            }

            else
            {
                failed++;
            }
        }

        if (response != null)
        {
            var playSessions = new List<SyncPlaySessionEntry>();

            // RomM refuses a session that ends when it starts, which is what a session GillCube did
            // not see end looks like when the game wrote nothing.
            if (sessionEnd > sessionStart)
            {
                playSessions.Add(new SyncPlaySessionEntry
                {
                    RomId = game.Id,
                    StartTime = sessionStart,
                    EndTime = sessionEnd,
                    DurationMs = (long)(sessionEnd - sessionStart).TotalMilliseconds
                });
            }

            await appInstance.rommApi.CompleteSyncAsync(new SyncCompletePayload
            {
                OperationsCompleted = completed,
                OperationsFailed = failed,
                PlaySessions = playSessions
            }, response.SessionId);
        }

        await FoldUnslottedSaves(game, index, slotHashes);
        savesUploadedLastTime = completed;
        return failed == 0;
    }

    private int savesUploadedLastTime;

    private EmulatorMeta GetEmulatorMetadataForGame(Game game)
    {
        if (game?.SaveRecompId != null)
        {
            return null;
        }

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
        if (game?.SaveRecompId != null)
        {
            return RecompSaves.TagFor(game.SaveRecompId);
        }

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

            // A folder named outright is the save folder even before the emulator first makes it, so a
            // save on RomM can be put there before the game's first launch on this device.
            if (resolvedPattern.IndexOfAny(new[] { '*', '?' }) < 0)
            {
                matchedSavesDirs.Add(Path.Combine(emulatorInstallDirectory, resolvedPattern.Replace('/', Path.DirectorySeparatorChar)));
                continue;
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
        if (game.SaveRecompId != null)
        {
            RecompSaves recompSaves = RecompSaves.For(appInstance.configManager, game.SaveRecompId);
            return recompSaves == null ? Array.Empty<string>() : new[] { recompSaves.StagingFolder };
        }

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

// RomM's content hash for a save (RomM 5.5 assets_handler): the md5 of a file, or for a zip the
// md5 of "name:md5" lines, one per file entry, sorted by name. A folder save travels as a zip of
// its files, so it hashes the same way from disk.
internal static class SaveContentHash
{
    public static string OfFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
        var signature = new byte[4];

        if (stream.Read(signature, 0, 4) == 4 && signature[0] == 'P' && signature[1] == 'K' && signature[2] == 3 && signature[3] == 4)
        {
            try
            {
                stream.Position = 0;
                using var archive = new ZipArchive(stream, ZipArchiveMode.Read, true);
                return OfZip(archive);
            }

            catch (InvalidDataException)
            {
            }
        }

        stream.Position = 0;
        return Md5Hex(stream);
    }

    public static string OfZip(ZipArchive archive)
    {
        return Combine(archive.Entries
            .Where(entry => !entry.FullName.EndsWith("/"))
            .OrderBy(entry => entry.FullName, StringComparer.Ordinal)
            .Select(entry =>
            {
                using Stream entryStream = entry.Open();
                return entry.FullName + ":" + Md5Hex(entryStream);
            }));
    }

    public static string OfFolder(string folder)
    {
        return Combine(System.IO.Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => (Name: Path.GetRelativePath(folder, file).Replace('\\', '/'), Path: file))
            .OrderBy(file => file.Name, StringComparer.Ordinal)
            .Select(file =>
            {
                using var fileStream = new FileStream(file.Path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
                return file.Name + ":" + Md5Hex(fileStream);
            }));
    }

    private static string Combine(IEnumerable<string> lines)
    {
        return Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", lines)))).ToLowerInvariant();
    }

    private static string Md5Hex(Stream stream)
    {
        return Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream)).ToLowerInvariant();
    }
}
