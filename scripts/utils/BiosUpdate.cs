using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

// What one run of "Update BIOS Files" did for a system.
public class BiosUpdateResult
{
    // False when the server's list of files could not be read.
    public bool ReachedServer;

    public int ServerFileCount;

    // Files that are new or whose content changed.
    public List<string> ChangedFiles = new List<string>();

    // Files that could not be downloaded or put in place. Their old copies are kept.
    public int FailedCount;
}

// An update an emulator has not taken in yet. The next launch replaces the emulator's own copies.
public class BiosUpdatePending
{
    public string BiosFolder;
    public string EmulatorName;
    public long Id;

    // Files that changed since this emulator last took an update in.
    public HashSet<string> ChangedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    // Set when a file could not be replaced, so the next launch tries again.
    public bool HasFailure;
}

// "Update BIOS Files": downloads one system's firmware from the library server again, over the
// copies in bios/<slug>/, and leaves a note there for the system's emulators. Each emulator's next
// launch reads the note and replaces the BIOS files in its own folder.
public static class BiosUpdate
{
    // Holds downloads in progress and the notes. It is a folder, so the BIOS picker and the copy
    // into an emulator, which read files only, pass it over.
    public const string WorkFolderName = ".update";

    private const string RequestFileName = "request.txt";

    // A file this small is downloaded every time. A larger one is kept when its size and MD5
    // match the server's record, which saves downloading a firmware of hundreds of megabytes.
    // The server's record is only as fresh as its last scan, and the small files are the ones
    // edited by hand, such as a list of keys.
    private const long AlwaysDownloadBelowBytes = 1024 * 1024;

    public static string SystemFolder(ConfigManager configManager, string systemSlug)
    {
        return Path.Combine(configManager.BiosPath, systemSlug);
    }

    // onProgress receives a line for the player and how far along the update is, from 0 to 100.
    public static async Task<BiosUpdateResult> RunAsync(AppInstance appInstance, GameSystem system, Action<string, float> onProgress)
    {
        var result = new BiosUpdateResult();
        onProgress?.Invoke($"Checking RomM for {system.Name} BIOS files...", 0);

        List<Firmware> serverFirmware = await appInstance.rommApi.TryGetFirmwareAsync(system.Id);

        if (serverFirmware == null)
        {
            return result;
        }

        result.ReachedServer = true;
        serverFirmware = serverFirmware.Where(firmware => !firmware.MissingFromFs && !string.IsNullOrEmpty(Path.GetFileName(firmware.FileName))).ToList();
        result.ServerFileCount = serverFirmware.Count;

        if (serverFirmware.Count == 0)
        {
            return result;
        }

        string biosFolder = SystemFolder(appInstance.configManager, system.Slug);
        string workFolder = Path.Combine(biosFolder, WorkFolderName);
        Directory.CreateDirectory(workFolder);

        for (int index = 0; index < serverFirmware.Count; index++)
        {
            Firmware firmware = serverFirmware[index];
            string fileName = Path.GetFileName(firmware.FileName);
            string localPath = Path.Combine(biosFolder, fileName);
            string downloadedPath = Path.Combine(workFolder, fileName);
            float percentBefore = index * 100f / serverFirmware.Count;

            try
            {
                onProgress?.Invoke($"Checking {fileName} ({index + 1} of {serverFirmware.Count})...", percentBefore);

                if (firmware.FileSizeBytes >= AlwaysDownloadBelowBytes && await Task.Run(() => MatchesServerRecord(localPath, firmware)))
                {
                    continue;
                }

                string downloadingLine = $"Downloading {fileName} ({index + 1} of {serverFirmware.Count})...";
                onProgress?.Invoke(downloadingLine, percentBefore);

                int lastFilePercent = 0;

                bool downloaded = await appInstance.rommApi.DownloadAssetAsync(
                    appInstance.rommApi.GetFirmwareDownloadUrl(firmware),
                    downloadedPath,
                    onProgress: (bytesReceived, totalBytes) =>
                    {
                        int filePercent = totalBytes > 0 ? (int)Math.Min(100, bytesReceived * 100 / totalBytes) : 0;

                        if (filePercent != lastFilePercent)
                        {
                            lastFilePercent = filePercent;
                            onProgress?.Invoke(downloadingLine, percentBefore + filePercent / (float)serverFirmware.Count);
                        }
                    });

                if (!downloaded)
                {
                    result.FailedCount++;
                    continue;
                }

                if (File.Exists(localPath) && await Task.Run(() => BiosFileCopy.HaveSameContent(downloadedPath, localPath)))
                {
                    File.Delete(downloadedPath);
                }

                else
                {
                    File.Move(downloadedPath, localPath, true);
                    result.ChangedFiles.Add(fileName);
                }

                await WriteConfigFileAsync(biosFolder, fileName);
            }

            catch (Exception exception)
            {
                // The file is open in another program, or the disk is full. The old copy stays.
                Godot.GD.PrintErr($"[Firmware] could not update {fileName} for {system.Slug}: {exception.Message}");
                result.FailedCount++;

                try { File.Delete(downloadedPath); } catch { }
            }
        }

        // With every download failed there is nothing new for an emulator to take in.
        if (result.FailedCount < result.ServerFileCount)
        {
            WriteRequest(biosFolder, result.ChangedFiles);
        }

        ShowAvailable(system, serverFirmware, biosFolder);
        return result;
    }

    // The small file GillCube keeps beside each downloaded firmware file.
    public static async Task WriteConfigFileAsync(string biosFolder, string fileName)
    {
        string configPath = Path.Combine(biosFolder, $"{Path.GetFileNameWithoutExtension(fileName)}.config.json");

        if (!File.Exists(configPath))
        {
            await File.WriteAllTextAsync(configPath, "{ \"loaded\": true, \"path\": \"./" + fileName + "\" }");
        }
    }

    // Lists the server's firmware files that are in the system's BIOS folder, and chooses the
    // first when the system has no usable choice yet.
    public static void ShowAvailable(GameSystem system, List<Firmware> serverFirmware, string biosFolder)
    {
        if (!Directory.Exists(biosFolder))
        {
            return;
        }

        var available = new List<Firmware>();

        foreach (Firmware firmware in serverFirmware ?? new List<Firmware>())
        {
            string localPath = Path.Combine(biosFolder, firmware.FileName ?? "");

            if (!string.IsNullOrEmpty(firmware.FileName) && File.Exists(localPath))
            {
                firmware.FullPath = localPath.Replace('\\', '/');
                available.Add(firmware);
            }
        }

        system.AvailableFirmwares = available;

        if (!EmulatorManager.IsUsableFirmwarePath(system.PrefferedFirmware) && available.Count > 0)
        {
            system.PrefferedFirmware = available[0].FullPath;
        }
    }

    private static bool MatchesServerRecord(string localPath, Firmware firmware)
    {
        if (string.IsNullOrEmpty(firmware.Md5Hash) || !File.Exists(localPath) || new FileInfo(localPath).Length != firmware.FileSizeBytes)
        {
            return false;
        }

        using FileStream stream = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        string localHash = Convert.ToHexString(MD5.HashData(stream));
        return string.Equals(localHash, firmware.Md5Hash.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    // The note: the update's number on the first line, then one line per file the button has ever
    // changed, as "<number of the update that changed it> <file name>".
    private static void WriteRequest(string biosFolder, List<string> changedFiles)
    {
        string requestPath = Path.Combine(biosFolder, WorkFolderName, RequestFileName);
        long updateId = DateTime.UtcNow.Ticks;

        try
        {
            Dictionary<string, long> changedAt = ReadRequest(requestPath, out _);

            foreach (string fileName in changedFiles)
            {
                changedAt[fileName] = updateId;
            }

            var lines = new List<string> { updateId.ToString() };
            lines.AddRange(changedAt.Select(entry => $"{entry.Value} {entry.Key}"));
            File.WriteAllLines(requestPath, lines);
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Firmware] could not note the BIOS update in {biosFolder}: {exception.Message}");
        }
    }

    private static Dictionary<string, long> ReadRequest(string requestPath, out long updateId)
    {
        var changedAt = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        updateId = 0;

        if (!File.Exists(requestPath))
        {
            return changedAt;
        }

        string[] lines = File.ReadAllLines(requestPath);

        if (lines.Length == 0 || !long.TryParse(lines[0].Trim(), out updateId))
        {
            updateId = 0;
            return changedAt;
        }

        foreach (string line in lines.Skip(1))
        {
            int separator = line.IndexOf(' ');

            if (separator > 0 && long.TryParse(line.Substring(0, separator), out long changedId))
            {
                changedAt[line.Substring(separator + 1)] = changedId;
            }
        }

        return changedAt;
    }

    private static string AppliedPath(string biosFolder, string emulatorName)
    {
        return Path.Combine(biosFolder, WorkFolderName, $"applied-{emulatorName}.txt");
    }

    // The update this emulator has not taken in yet, or null. firmwarePath is the system's chosen
    // firmware file, whose folder is the system's BIOS folder.
    public static BiosUpdatePending PendingFor(string firmwarePath, string emulatorName)
    {
        if (string.IsNullOrEmpty(firmwarePath) || string.IsNullOrEmpty(emulatorName))
        {
            return null;
        }

        try
        {
            string biosFolder = Path.GetDirectoryName(firmwarePath);
            Dictionary<string, long> changedAt = ReadRequest(Path.Combine(biosFolder, WorkFolderName, RequestFileName), out long updateId);

            if (updateId == 0)
            {
                return null;
            }

            string appliedPath = AppliedPath(biosFolder, emulatorName);
            long appliedId = File.Exists(appliedPath) && long.TryParse(File.ReadAllText(appliedPath).Trim(), out long storedId) ? storedId : 0;

            if (appliedId == updateId)
            {
                return null;
            }

            var pending = new BiosUpdatePending { BiosFolder = biosFolder, EmulatorName = emulatorName, Id = updateId };

            foreach (var entry in changedAt.Where(entry => entry.Value > appliedId))
            {
                pending.ChangedFiles.Add(entry.Key);
            }

            return pending;
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Firmware] could not read the BIOS update note beside {firmwarePath}: {exception.Message}");
            return null;
        }
    }

    // Records that the emulator's folder now holds the update's files.
    public static void MarkApplied(BiosUpdatePending pending)
    {
        if (pending == null || pending.HasFailure)
        {
            return;
        }

        try
        {
            File.WriteAllText(AppliedPath(pending.BiosFolder, pending.EmulatorName), pending.Id.ToString());
            Godot.GD.Print($"[Firmware] {pending.EmulatorName} now has the updated BIOS files from {pending.BiosFolder}.");
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Firmware] could not record the BIOS update for {pending.EmulatorName}: {exception.Message}");
        }
    }
}
