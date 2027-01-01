using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The saves of recomps. Each recomp has one save on RomM, a folder save under its own tag, so it
// stays apart from an emulator's saves of the same game. RecompSaves holds the copy that syncs and
// notes which save was last in place here and on RomM. What changed since then decides what happens.
public partial class SaveSyncManager
{
    // A start waits this long for RomM, and longer while a save is still arriving. Then it goes on without.
    private static readonly TimeSpan RecompSyncLimit = TimeSpan.FromMinutes(1);

    public class RecompStartSync
    {
        // The game to hand to SyncAfterExit. Null when this recomp's saves don't sync.
        public Game SaveGame;

        // The saves couldn't be put in place, so the game must not start.
        public bool Blocked;
        public bool CanStartOnSecondTry;
    }

    // Either the sync puts RomM's save in the game's folder or the start stops waiting for it.
    // Whichever comes first claims the attempt, so no save changes under a running game.
    private class RecompStartAttempt
    {
        private int claimed;
        private long lastProgress = System.Environment.TickCount64;

        public bool GivenUp { get; private set; }
        public TimeSpan Waited => TimeSpan.FromMilliseconds(System.Environment.TickCount64 - Interlocked.Read(ref lastProgress));

        public bool Claim() => Interlocked.Exchange(ref claimed, 1) == 0;
        public void Progress() => Interlocked.Exchange(ref lastProgress, System.Environment.TickCount64);
        public bool GiveUp() => GivenUp = Claim();
    }

    // Recomps whose newer save could not be put in place at their last start.
    private readonly HashSet<string> recompsRefusedOnce = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private class RecompSession
    {
        public int GameId { get; set; }
        public string GameName { get; set; }
        public string SystemSlug { get; set; }
        public DateTime SessionStart { get; set; }
    }

    public async Task<RecompStartSync> SyncRecompBeforeLaunch(Game game, string recompId)
    {
        var result = new RecompStartSync();

        try
        {
            await Task.Run(() => RecompCatalog.LoadFromDisk(appInstance.configManager));
            RecompSaves recompSaves = RecompSaves.For(appInstance.configManager, recompId);

            if (recompSaves == null)
            {
                return result;
            }

            string installFolder = Path.GetFullPath(RecompInstaller.InstallFolder(appInstance.configManager, recompId));

            if (await Task.Run(() => IsProgramRunningIn(installFolder)))
            {
                GD.Print($"[Saves] {game.Name} is still running, so its saves are left alone.");
                return result;
            }

            // Also without a connection: the game must not start on saves that are half replaced.
            await Task.Run(recompSaves.Recover);

            if (!CanSyncSaves)
            {
                return result;
            }

            result.SaveGame = new Game { Id = game.Id, Name = game.Name, PlatformSlug = game.PlatformSlug, System = game.System, SaveRecompId = recompId };
            var attempt = new RecompStartAttempt();
            Task sync = SyncRecompBeforeLaunchAsync(result.SaveGame, recompSaves, uploadInProgress, attempt);

            while (!sync.IsCompleted && attempt.Waited < RecompSyncLimit)
            {
                await Task.WhenAny(sync, Task.Delay(RecompSyncLimit - attempt.Waited + TimeSpan.FromMilliseconds(50)));
            }

            if (!sync.IsCompleted && attempt.GiveUp())
            {
                GD.PrintErr($"[Saves] {game.Name}: RomM took too long, so the game starts with the saves on this device.");
                uploadInProgress = LogFailure(sync, game);
            }

            else
            {
                await sync;
            }

            recompsRefusedOnce.Remove(recompId);
        }

        // The first time, the player is told. A second try starts the game on the saves it has.
        catch (RecompSavesInUseException inUse) when (!inUse.SavesIntact || recompsRefusedOnce.Add(recompId))
        {
            GD.PrintErr($"[Saves] {game.Name}: {inUse.Message}");
            result.Blocked = true;
            result.CanStartOnSecondTry = inUse.SavesIntact;
            return result;
        }

        catch (Exception syncFailure)
        {
            GD.PrintErr($"[Saves] could not sync the saves of {game.Name} ({recompId}) before its start: {syncFailure.Message}");
        }

        if (result.SaveGame != null)
        {
            RecordRecompSession(result.SaveGame);
        }

        return result;
    }

    private static bool IsProgramRunningIn(string folder)
    {
        string prefix = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;

        foreach (System.Diagnostics.Process process in System.Diagnostics.Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        return true;
                    }
                }

                // Windows and Linux don't show other users' programs.
                catch (Exception) { }
            }
        }

        return false;
    }

    private static async Task LogFailure(Task sync, Game game)
    {
        try
        {
            await sync;
        }

        catch (Exception syncFailure)
        {
            GD.PrintErr($"[Saves] {game.Name}: {syncFailure.Message}");
        }
    }

    private async Task SyncRecompBeforeLaunchAsync(Game game, RecompSaves recompSaves, Task earlierUpload, RecompStartAttempt attempt)
    {
        await earlierUpload;
        await UploadRecompSessionLeftBehind(game.SaveRecompId);
        await Task.Run(recompSaves.StageIn);
        JsonElement serverSaves = await appInstance.rommApi.GetSavesAsync(game.Id);

        if (serverSaves.ValueKind != JsonValueKind.Array)
        {
            GD.PrintErr($"[Saves] {game.Name}: RomM's saves can't be read, so the saves on this device stay as they are.");
            SavesNotFetched?.Invoke(game);
            return;
        }

        JsonElement? serverSave = RecompSaveOn(serverSaves, game);
        LocalSave local = StagedSaveOf(recompSaves, game);
        RecompSaves.SyncedState synced = recompSaves.ReadState();
        string deviceId = await appInstance.rommApi.GetOrCreateDeviceAsync();

        // The game is running by now, and its end uploads what it saved.
        if (attempt.GivenUp)
        {
            return;
        }

        if (serverSave == null)
        {
            if (local != null && local.ContentHash != synced?.LocalHash)
            {
                await UploadRecompSave(game, recompSaves, local, deviceId, null);
            }

            return;
        }

        string serverHash = HashOf(serverSave.Value);

        if (local != null && string.Equals(serverHash, local.ContentHash, StringComparison.OrdinalIgnoreCase))
        {
            recompSaves.WriteState(serverHash, local.ContentHash);
            return;
        }

        bool changedHere = local != null && local.ContentHash != synced?.LocalHash;
        bool changedOnServer = serverHash != synced?.ServerHash;

        if (local != null && !changedHere && !changedOnServer)
        {
            return;
        }

        if (changedHere && (!changedOnServer || local.UpdatedAt > UpdatedAtOf(serverSave.Value)))
        {
            GD.Print(changedOnServer
                ? $"[Saves] {game.Name}: the save changed here and on another device. This device's is newer, so it goes up; RomM keeps the other in its history."
                : $"[Saves] {game.Name}: the save on this device changed, so it goes up.");
            await UploadRecompSave(game, recompSaves, local, deviceId, null);
            return;
        }

        if (changedHere)
        {
            GD.Print($"[Saves] {game.Name}: the save changed here and on another device. RomM's is newer, so it comes down; this device's is kept in the saves folder under backups.");
            BackUpLocalSave(game, local);
        }

        int saveId = serverSave.Value.GetProperty("id").GetInt32();

        if (!await DownloadSaveIntoDirs(saveId, RecompSaveName(game), new[] { recompSaves.StagingFolder }, "temp_op_", deviceId, null, attempt.Progress))
        {
            SavesNotFetched?.Invoke(game);
            return;
        }

        if (!attempt.Claim())
        {
            return;
        }

        await Task.Run(() =>
        {
            if (recompSaves.StageOut())
            {
                GD.Print($"[Saves] {game.Name}: put RomM's save in {recompSaves.SavesFolder}.");
            }

            // What the game's folder holds now can differ from RomM's save, when the rule here leaves files out.
            recompSaves.StageIn();
            recompSaves.WriteState(serverHash, StagedSaveOf(recompSaves, game)?.ContentHash);
        });
    }

    private JsonElement? RecompSaveOn(JsonElement serverSaves, Game game)
    {
        ServerSaveIndex index = IndexServerSaves(serverSaves, GetMappedEmulatorForGame(game), null, game);
        return index.SlotByName.TryGetValue(RecompSaveName(game), out string slot) ? index.NewestInSlot[slot] : null;
    }

    // Null when the game has no saves. A staged save that can't be read must not count as none.
    private static LocalSave StagedSaveOf(RecompSaves recompSaves, Game game)
    {
        LocalSave staged = FindLocalSave(new[] { recompSaves.StagingFolder }, RecompSaveName(game));

        if (staged == null && System.IO.Directory.Exists(Path.Combine(recompSaves.StagingFolder, RecompSaves.SharedId(game.SaveRecompId))))
        {
            throw new IOException("the staged copy of the saves can't be read");
        }

        return staged;
    }

    // A save another app put in the slot can lack a hash. Its id changes with each version too.
    private static string HashOf(JsonElement serverSave) => StringProperty(serverSave, "content_hash") ?? "id " + serverSave.GetProperty("id").GetInt32();

    private async Task<bool> UploadRecompSave(Game game, RecompSaves recompSaves, LocalSave local, string deviceId, int? sessionId)
    {
        RomMAPI.SaveUploadResult uploaded = await UploadLocalSave(game, local, RecompSaveName(game), GetMappedEmulatorForGame(game), deviceId, sessionId, true);

        if (uploaded.Status != RomMAPI.SaveUploadStatus.Uploaded)
        {
            return false;
        }

        recompSaves.WriteState(uploaded.ContentHash ?? local.ContentHash, local.ContentHash);
        return true;
    }

    // Uploads the recomp's save when it changed since it last synced, and records the play session.
    // A session left behind has no end time: its last written save is the closest there is. Returns
    // whether the session is dealt with. isStaged: the saves to send are already in the staged copy.
    private async Task<bool> UploadRecompSession(Game game, DateTime sessionStart, DateTime? sessionEnd, bool isStaged = false)
    {
        RecompSaves recompSaves = RecompSaves.For(appInstance.configManager, game.SaveRecompId);

        if (recompSaves == null)
        {
            return false;
        }

        if (!isStaged)
        {
            await Task.Run(recompSaves.StageIn);
        }

        JsonElement serverSaves = await appInstance.rommApi.GetSavesAsync(game.Id);

        if (serverSaves.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        JsonElement? serverSave = RecompSaveOn(serverSaves, game);
        string serverHash = serverSave == null ? null : HashOf(serverSave.Value);
        LocalSave local = StagedSaveOf(recompSaves, game);
        RecompSaves.SyncedState synced = recompSaves.ReadState();
        bool changed = local != null && local.ContentHash != synced?.LocalHash && !string.Equals(local.ContentHash, serverHash, StringComparison.OrdinalIgnoreCase);
        bool changedOnServer = serverHash != null && serverHash != synced?.ServerHash;

        // An old save the session didn't touch, or one from a session left behind. The next start
        // settles which of the two stays.
        if (changed && changedOnServer && (sessionEnd == null || local.UpdatedAt < sessionStart) && UpdatedAtOf(serverSave.Value) > local.UpdatedAt)
        {
            GD.Print($"[Saves] {game.Name}: RomM has a newer save from another device, so the older one here is not uploaded.");
            changed = false;
        }

        DateTime end = sessionEnd ?? (local != null && local.UpdatedAt > sessionStart ? local.UpdatedAt : sessionStart);
        string deviceId = await appInstance.rommApi.GetOrCreateDeviceAsync();
        var listed = new Dictionary<string, LocalSave>(StringComparer.Ordinal);

        if (local != null)
        {
            listed[RecompSaveName(game)] = local;
        }

        SyncNegotiateResponse response = string.IsNullOrEmpty(deviceId) ? null
            : await appInstance.rommApi.NegotiateSyncAsync(NegotiationFor(game, GetMappedEmulatorForGame(game), deviceId, listed, false));
        bool reached = true;

        if (changed)
        {
            GD.Print($"[Saves] {game.Name}: uploading the changed save.{(changedOnServer ? " Another device changed it too; RomM keeps that one in its history." : "")}");
            reached = await UploadRecompSave(game, recompSaves, local, deviceId, response?.SessionId);
        }

        if (response != null)
        {
            var playSessions = new List<SyncPlaySessionEntry>();

            if (reached && end > sessionStart)
            {
                playSessions.Add(new SyncPlaySessionEntry { RomId = game.Id, StartTime = sessionStart, EndTime = end, DurationMs = (long)(end - sessionStart).TotalMilliseconds });
            }

            await appInstance.rommApi.CompleteSyncAsync(new SyncCompletePayload
            {
                OperationsCompleted = changed && reached ? 1 : 0,
                OperationsFailed = reached ? 0 : 1,
                PlaySessions = playSessions
            }, response.SessionId);
        }

        savesUploadedLastTime = changed && reached ? 1 : 0;
        return reached;
    }

    // A session that couldn't be recorded can also be one that saved nothing new.
    private bool RecompSaveIsWaiting(Game game)
    {
        try
        {
            RecompSaves recompSaves = RecompSaves.For(appInstance.configManager, game.SaveRecompId);
            return recompSaves != null && StagedSaveOf(recompSaves, game) is LocalSave local && local.ContentHash != recompSaves.ReadState()?.LocalHash;
        }

        // The saves can't be read, so they can't have gone up either.
        catch (Exception)
        {
            return true;
        }
    }

    // Upload Saves Now. The session's note stays, so the saves still go up if GillCube closes before the game.
    private async Task<UploadDuringPlayOutcome> UploadRecompDuringPlay(Game game, DateTime sessionStart)
    {
        RecompSaves recompSaves = RecompSaves.For(appInstance.configManager, game.SaveRecompId);

        if (recompSaves == null)
        {
            return UploadDuringPlayOutcome.NotSynced;
        }

        if (!await Task.Run(recompSaves.StageInDuringPlay))
        {
            GD.Print($"[Saves] {game.Name} kept writing its saves, so none were uploaded during play.");
            return UploadDuringPlayOutcome.StillSaving;
        }

        // An end that equals the start records no play session yet.
        if (!await UploadRecompSession(game, sessionStart, sessionStart, true))
        {
            return UploadDuringPlayOutcome.Failed;
        }

        return savesUploadedLastTime > 0 ? UploadDuringPlayOutcome.Uploaded : UploadDuringPlayOutcome.NothingNew;
    }

    // Each recomp's running session is noted in its own data folder, so copies of GillCube and other
    // games never touch it. It is deleted once the saves are on RomM.
    private string RecompSessionPath(string recompId) => Path.Combine(RecompInstaller.DataFolder(appInstance.configManager, recompId), "save-sync-session.json");

    private void RecordRecompSession(Game game)
    {
        try
        {
            string sessionPath = RecompSessionPath(game.SaveRecompId);
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(sessionPath));
            System.IO.File.WriteAllText(sessionPath, JsonSerializer.Serialize(new RecompSession
            {
                GameId = game.Id,
                GameName = game.Name,
                SystemSlug = game.System?.Slug ?? game.PlatformSlug,
                SessionStart = DateTime.UtcNow
            }));
        }

        catch (Exception writeFailure)
        {
            GD.PrintErr($"[Saves] could not note that {game.Name} is running: {writeFailure.Message}");
        }
    }

    public void DiscardRecompSession(string recompId)
    {
        try
        {
            string sessionPath = RecompSessionPath(recompId);

            if (System.IO.File.Exists(sessionPath))
            {
                System.IO.File.Delete(sessionPath);
            }
        }

        catch (Exception deleteFailure)
        {
            GD.PrintErr($"[Saves] could not clear the unfinished session of {recompId}: {deleteFailure.Message}");
        }
    }

    // The saves of recomps GillCube was closed during. Their rules come from the recomp catalog. On a
    // server that offers no recomps they wait until the player is back on one that does.
    private async Task UploadRecompSessionsLeftBehind()
    {
        string installs = RecompCatalog.RecompInstallDirectory(appInstance.configManager);

        if (!CanSyncSaves || !ServerRecomps.AreOffered(appInstance.configManager) || !System.IO.Directory.Exists(installs))
        {
            return;
        }

        List<string> recompIds = System.IO.Directory.GetDirectories(installs).Select(Path.GetFileName).Where(recompId => System.IO.File.Exists(RecompSessionPath(recompId))).ToList();

        if (recompIds.Count == 0)
        {
            return;
        }

        await Task.Run(() => RecompCatalog.LoadFromDisk(appInstance.configManager));

        foreach (string recompId in recompIds)
        {
            try
            {
                await UploadRecompSessionLeftBehind(recompId);
            }

            catch (RecompSavesInUseException inUse)
            {
                GD.PrintErr($"[Saves] {recompId}: {inUse.Message}");
            }
        }
    }

    private async Task UploadRecompSessionLeftBehind(string recompId)
    {
        try
        {
            string sessionPath = RecompSessionPath(recompId);
            string noted = System.IO.File.Exists(sessionPath) ? System.IO.File.ReadAllText(sessionPath) : null;
            RecompSession session = noted == null ? null : JsonSerializer.Deserialize<RecompSession>(noted);

            if (session == null || string.IsNullOrEmpty(session.SystemSlug) || !CanSyncSaves)
            {
                return;
            }

            GD.Print($"[Saves] GillCube closed during {session.GameName} last time. Checking the saves it left.");
            var game = new Game { Id = session.GameId, Name = session.GameName, SaveRecompId = recompId, System = new GameSystem { Slug = session.SystemSlug } };

            // A start that stopped waiting for this upload has noted its own session by now.
            if (await UploadRecompSession(game, session.SessionStart, null) && System.IO.File.Exists(sessionPath) && System.IO.File.ReadAllText(sessionPath) == noted)
            {
                DiscardRecompSession(recompId);
            }
        }

        catch (RecompSavesInUseException)
        {
            throw;
        }

        catch (Exception uploadFailure)
        {
            GD.PrintErr($"[Saves] could not upload the saves {recompId} left last time. GillCube tries again later: {uploadFailure.Message}");
        }
    }
}
