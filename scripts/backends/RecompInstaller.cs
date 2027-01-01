using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Godot;

// What GillCube installed for one recomp: which release, and which files came from it.
public class RecompInstallRecord
{
    [JsonPropertyName("id")] public string Id { get; set; }
    [JsonPropertyName("project_name")] public string ProjectName { get; set; }
    [JsonPropertyName("game_name")] public string GameName { get; set; }
    [JsonPropertyName("origin")] public string Origin { get; set; }
    [JsonPropertyName("tag")] public string ReleaseTag { get; set; }
    [JsonPropertyName("version")] public string Version { get; set; }
    [JsonPropertyName("file")] public string FileName { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; }

    // The release was built for Windows and runs through Proton on this Linux computer.
    [JsonPropertyName("through_proton")] public bool ThroughProton { get; set; }
    [JsonPropertyName("installed_at")] public DateTime InstalledAt { get; set; }

    // Paths inside the install folder, with / between folders, of every file the release put there.
    // An update removes the ones its new release no longer has.
    [JsonPropertyName("files")] public List<string> Files { get; set; } = new List<string>();

    // The program that starts the game, inside the install folder, when the recomp's manifest does
    // not name one.
    [JsonPropertyName("program")] public string Program { get; set; }

    // The player picked the program, because the release had several and nothing said which.
    [JsonPropertyName("program_chosen")] public bool ProgramChosen { get; set; }

    // Set once the recomp's one-time setup step has finished, to the version of the step that ran.
    [JsonPropertyName("prepared")] public string PreparedStamp { get; set; }

    // The game file the setup step used: what GameVersions makes of its content, and its name. Null
    // for a port set up before GillCube kept it.
    [JsonPropertyName("built_from")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string BuiltFrom { get; set; }

    [JsonPropertyName("built_from_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string BuiltFromName { get; set; }

    // The game's update and add-ons the setup step used, by input. Empty for one that wasn't there.
    [JsonPropertyName("built_with")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string> BuiltWith { get; set; }

    // The parts of the game the setup step built, such as zm for Zombies, when the player picked
    // some of them. Empty when it built the whole game.
    [JsonPropertyName("parts")] public List<string> Parts { get; set; }

    // The way into the game the player picked last, such as zm for Zombies, for a built game
    // whose result file lists several.
    [JsonPropertyName("mode")] public string Mode { get; set; }

    // The player's choice of online play, or null when they haven't made one. Records written by
    // 1.6.6 and 1.6.7 always hold true or false, and keep it. A missing value is left out of the
    // file, so an older GillCube still reads the record.
    [JsonPropertyName("online")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OnlineChoice { get; set; }

    // Online play is on unless the player turned it off. Off, the game's network stays on this PC,
    // and Windows Firewall asks nothing.
    [JsonIgnore] public bool OnlinePlay => OnlineChoice ?? true;
}

public enum RecompInstallResult
{
    Installed,
    Failed,

    // The file isn't on the server, and reading the lists again named no other.
    DownloadMissing,

    // The player took it out of the queue.
    Cancelled
}

// Installs, updates, removes and starts recomps from their GitHub releases, without RecompLauncher.
// Each recomp lives in recomps/<id>/, laid out the way RecompLauncher's format expects: the release
// is unpacked straight into that folder ({install}), and what the game writes goes in its
// recompdata folder ({data}), which updates and removal leave alone.
public static class RecompInstaller
{
    public const string DataFolderName = "recompdata";

    // Release files that are never the game: symbols, sources and checksums.
    private static readonly Regex ExtraFileName = new Regex(@"debug|symbols|\.pdb|source|\.sha256$|\.sig$|\.asc$", RegexOptions.IgnoreCase);

    // A single .exe named like this is an installer: GillCube runs it and the player clicks through it.
    private static readonly Regex InstallerProgramName = new Regex(@"setup|install", RegexOptions.IgnoreCase);

    // Programs in a release that are tools beside the game.
    private static readonly Regex HelperProgramName = new Regex(@"unins|setup|install|crash|redist|dxsetup|update|server|shader|tool|config|launcher-helper", RegexOptions.IgnoreCase);

    private static readonly JsonSerializerOptions RecordJsonOptions = new JsonSerializerOptions { WriteIndented = true };

    public static string InstallFolder(ConfigManager configManager, string recompId)
    {
        return Path.Combine(RecompCatalog.RecompInstallDirectory(configManager), recompId);
    }

    public static string DataFolder(ConfigManager configManager, string recompId)
    {
        return Path.Combine(InstallFolder(configManager, recompId), DataFolderName);
    }

    private static string RecordsFolder(ConfigManager configManager) => Path.Combine(RecompCatalog.RecompInstallDirectory(configManager), "_installed");

    private static string DownloadsFolder(ConfigManager configManager) => Path.Combine(RecompCatalog.RecompInstallDirectory(configManager), "_downloads");

    private static string StagingFolder(ConfigManager configManager) => Path.Combine(RecompCatalog.RecompInstallDirectory(configManager), "_staging");

    public static string ProtonPrefixFolder(ConfigManager configManager, string recompId) => Path.Combine(RecompCatalog.RecompInstallDirectory(configManager), "_proton", recompId);

    private static string RecordPath(ConfigManager configManager, string recompId) => Path.Combine(RecordsFolder(configManager), recompId + ".json");

    public static List<RecompInstallRecord> ReadInstalled(ConfigManager configManager)
    {
        var records = new List<RecompInstallRecord>();
        string recordsFolder = RecordsFolder(configManager);

        if (!Directory.Exists(recordsFolder))
        {
            return records;
        }

        foreach (string recordPath in Directory.EnumerateFiles(recordsFolder, "*.json"))
        {
            try
            {
                RecompInstallRecord record = JsonSerializer.Deserialize<RecompInstallRecord>(File.ReadAllText(recordPath));

                if (record != null && !string.IsNullOrEmpty(record.Id) && Directory.Exists(InstallFolder(configManager, record.Id)))
                {
                    records.Add(record);
                }
            }

            catch (Exception exception)
            {
                GD.PrintErr($"[Recomps] could not read {recordPath}: {exception.Message}");
            }
        }

        return records;
    }

    public static RecompInstallRecord ReadRecord(ConfigManager configManager, string recompId)
    {
        return ReadInstalled(configManager).FirstOrDefault(record => string.Equals(record.Id, recompId, StringComparison.OrdinalIgnoreCase));
    }

    // The release file this computer installs: its own system's build, or on Linux the Windows build
    // through Proton when there is no Linux one.
    private static RecompReleaseFile ChooseReleaseFile(CatalogRecomp recomp, out bool throughProton)
    {
        throughProton = false;
        string currentOperatingSystem = RecompCatalog.CurrentOperatingSystem;

        if (recomp.ReleaseFiles.TryGetValue(currentOperatingSystem, out RecompReleaseFile ownFile))
        {
            return ownFile;
        }

        if (currentOperatingSystem == "linux" && recomp.ReleaseFiles.TryGetValue("windows", out RecompReleaseFile windowsFile) && !RecompSetup.NeedsWindows(recomp) && ProtonRunner.FindProton() != null)
        {
            throughProton = true;
            return windowsFile;
        }

        return null;
    }

    // Why GillCube can't install this recomp, in words for the player, or null when it can.
    public static string WhyNotInstallable(CatalogRecomp recomp)
    {
        if (recomp == null || string.IsNullOrEmpty(recomp.Repository) || string.IsNullOrEmpty(recomp.ReleaseTag))
        {
            return "It has no release to download.";
        }

        string hiddenReason = RecompRecipes.HiddenReason(recomp.Id);

        if (hiddenReason != null)
        {
            return hiddenReason;
        }

        RecompReleaseFile releaseFile = ChooseReleaseFile(recomp, out _);

        if (releaseFile == null)
        {
            return OperatingSystem.IsLinux() && recomp.ReleaseFiles.ContainsKey("windows")
                ? "It only has a Windows version, and Proton was not found."
                : "It has no version for this computer.";
        }

        if (!releaseFile.PassedScan)
        {
            // pending: not looked up yet; unknown: the virus check service hasn't seen the file yet.
            return releaseFile.Scan == "pending" || releaseFile.Scan == "unknown"
                ? "Its newest release hasn't been checked for viruses yet."
                : "Its newest release didn't pass the virus check.";
        }

        if (string.IsNullOrEmpty(releaseFile.Sha256))
        {
            return "Its download can't be checked.";
        }

        if (KindOf(releaseFile.FileName) == ReleaseKind.Unsupported)
        {
            return "GillCube can't open its download.";
        }

        return null;
    }

    public static bool CanInstall(CatalogRecomp recomp) => WhyNotInstallable(recomp) == null;

    private enum ReleaseKind
    {
        SevenZip,
        Tar,
        Rar,
        AppImage,
        Program,
        Installer,
        Unsupported
    }

    // True when the recomp's download for this computer is an installer, which the player clicks
    // through with a mouse and keyboard.
    public static bool DownloadIsInstaller(CatalogRecomp recomp)
    {
        // The kits on the player's own server set themselves up, whatever their files are named.
        RecompReleaseFile releaseFile = recomp == null || recomp.FromServer ? null : ChooseReleaseFile(recomp, out _);
        return releaseFile != null && LooksLikeInstaller(releaseFile.FileName);
    }

    // An installer, or an archive named like one, which usually holds only the installer.
    private static bool LooksLikeInstaller(string fileName)
    {
        ReleaseKind kind = KindOf(fileName);
        return kind == ReleaseKind.Installer
            || (OperatingSystem.IsWindows() && kind is ReleaseKind.SevenZip or ReleaseKind.Rar && InstallerProgramName.IsMatch(Path.GetFileNameWithoutExtension(fileName)));
    }

    private static ReleaseKind KindOf(string fileName)
    {
        string lowerName = (fileName ?? "").ToLowerInvariant();

        if (lowerName.EndsWith(".zip") || lowerName.EndsWith(".7z")) return ReleaseKind.SevenZip;
        if (Regex.IsMatch(lowerName, @"\.(tar(\.(gz|xz|zst|bz2))?|tgz)$")) return ReleaseKind.Tar;
        if (lowerName.EndsWith(".rar")) return ReleaseKind.Rar;
        if (lowerName.EndsWith(".appimage")) return OperatingSystem.IsLinux() ? ReleaseKind.AppImage : ReleaseKind.Unsupported;
        if (lowerName.EndsWith(".exe") && !InstallerProgramName.IsMatch(Path.GetFileNameWithoutExtension(lowerName))) return ReleaseKind.Program;
        if (lowerName.EndsWith(".exe") || lowerName.EndsWith(".msi")) return OperatingSystem.IsWindows() ? ReleaseKind.Installer : ReleaseKind.Unsupported;

        return ReleaseKind.Unsupported;
    }

    // Downloads the recomp's newest release, checks it against the catalog's checksum and puts it in
    // place. Over an installed copy this is the update: files the old release had and the new one
    // doesn't are removed, and everything the game wrote stays. The old files come back if anything
    // fails partway.
    // A download that is gone was usually replaced by a newer one after GillCube read the lists, so the
    // lists are read again once and the release they name now is installed.
    // localFile, for testing, stands in for the download; it is checked like one.
    // The download waits in the queue. playerIsWaiting puts it first.
    public static async Task<RecompInstallResult> InstallAsync(AppInstance appInstance, CatalogRecomp recomp, string localFile = null, bool playerIsWaiting = false)
    {
        ConfigManager configManager = appInstance.configManager;
        string why = WhyNotInstallable(recomp);

        if (why != null)
        {
            GD.PrintErr($"[Recomps] {recomp?.Id} can't be installed: {why}");
            return RecompInstallResult.Failed;
        }

        RecompReleaseFile releaseFile = ChooseReleaseFile(recomp, out bool throughProton);
        Task<bool> turn = null;
        DownloadManager.ExternalTransfer transfer = appInstance.downloadManager?.BeginQueuedTransfer(recomp.ProjectName, playerIsWaiting, out turn);
        string downloadPath = Path.Combine(DownloadsFolder(configManager), recomp.Id + "-" + releaseFile.FileName + ".part");
        string stagingPath = Path.Combine(StagingFolder(configManager), recomp.Id);
        bool succeeded = false;

        try
        {
            if (turn != null && !await turn)
            {
                return RecompInstallResult.Cancelled;
            }

            Directory.CreateDirectory(DownloadsFolder(configManager));
            DeleteFolder(stagingPath);
            Directory.CreateDirectory(stagingPath);

            if (localFile != null)
            {
                GD.Print($"[Recomps] using {localFile} as the download.");
                File.Copy(localFile, downloadPath, true);
            }

            else
            {
                RecompInstallResult downloaded = await DownloadReleaseAsync(appInstance, recomp, releaseFile, downloadPath, transfer);

                if (downloaded == RecompInstallResult.DownloadMissing)
                {
                    CatalogRecomp newer = await ReadListsAgainAsync(appInstance, recomp, releaseFile);

                    if (newer == null)
                    {
                        return RecompInstallResult.DownloadMissing;
                    }

                    recomp = newer;
                    releaseFile = ChooseReleaseFile(recomp, out throughProton);
                    downloaded = await DownloadReleaseAsync(appInstance, recomp, releaseFile, downloadPath, transfer);
                }

                if (downloaded != RecompInstallResult.Installed)
                {
                    return downloaded;
                }
            }

            // The next one downloads while this one is put in place.
            appInstance.downloadManager?.LeaveQueue(transfer);
            appInstance.downloadManager?.ReportExternalTransferStage(transfer, "Checking");
            string actualSha256 = await Task.Run(() => Sha256Of(downloadPath));

            if (!string.Equals(actualSha256, releaseFile.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                GD.PrintErr($"[Recomps] {releaseFile.FileName} does not match the catalog's checksum ({actualSha256} instead of {releaseFile.Sha256}). Nothing was installed.");
                return RecompInstallResult.Failed;
            }

            appInstance.downloadManager?.ReportExternalTransferStage(transfer, DownloadIsInstaller(recomp) ? "Finish the installer" : "Unpacking");
            string unpackedRoot = await UnpackAsync(appInstance, recomp, downloadPath, releaseFile.FileName, stagingPath);

            if (unpackedRoot == null)
            {
                return RecompInstallResult.Failed;
            }

            appInstance.downloadManager?.ReportExternalTransferStage(transfer, "Installing");
            var releaseFiles = Directory.EnumerateFiles(unpackedRoot, "*", SearchOption.AllDirectories)
                .Select(filePath => Path.GetRelativePath(unpackedRoot, filePath).Replace('\\', '/'))
                .Where(relativePath => !relativePath.StartsWith(DataFolderName + "/", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (releaseFiles.Count == 0)
            {
                GD.PrintErr($"[Recomps] {releaseFile.FileName} holds no files.");
                return RecompInstallResult.Failed;
            }

            string installFolder = InstallFolder(configManager, recomp.Id);
            RecompInstallRecord previous = ReadRecord(configManager, recomp.Id);
            // Folders the release ships empty are part of it: a build kit's source tree marks each
            // bundled library with an empty folder its build looks for.
            var emptyFolders = Directory.EnumerateDirectories(unpackedRoot, "*", SearchOption.AllDirectories)
                .Where(folder => !Directory.EnumerateFileSystemEntries(folder).Any())
                .Select(folder => Path.GetRelativePath(unpackedRoot, folder))
                .ToList();

            await Task.Run(() => ReplaceReleaseFiles(unpackedRoot, installFolder, releaseFiles, previous?.Files ?? new List<string>(), Path.Combine(StagingFolder(configManager), recomp.Id + ".previous")));

            foreach (string emptyFolder in emptyFolders)
            {
                Directory.CreateDirectory(Path.Combine(installFolder, emptyFolder));
            }
            Directory.CreateDirectory(DataFolder(configManager, recomp.Id));

            var record = new RecompInstallRecord
            {
                Id = recomp.Id,
                ProjectName = recomp.ProjectName,
                GameName = recomp.GameName,
                Origin = recomp.Origin,
                ReleaseTag = recomp.ReleaseTag,
                Version = recomp.Version,
                FileName = releaseFile.FileName,
                Sha256 = releaseFile.Sha256,
                ThroughProton = throughProton,
                InstalledAt = DateTime.UtcNow,
                Files = releaseFiles,
                Program = FindProgram(installFolder, releaseFiles, recomp, throughProton)
            };

            // An update keeps the player's pick of program and the setup step's mark, when they
            // still apply: the program is still in the release, and the step's version decides.
            if (previous != null && previous.ProgramChosen && releaseFiles.Contains(previous.Program))
            {
                record.Program = previous.Program;
                record.ProgramChosen = true;
            }

            record.PreparedStamp = previous?.PreparedStamp;
            record.BuiltFrom = previous?.BuiltFrom;
            record.BuiltFromName = previous?.BuiltFromName;
            record.BuiltWith = previous?.BuiltWith;
            record.Parts = previous?.Parts;
            record.OnlineChoice = previous?.OnlineChoice;
            record.Mode = previous?.Mode;
            WriteRecord(configManager, record);
            GD.Print($"[Recomps] installed {recomp.Id} {recomp.ReleaseTag}: {releaseFiles.Count} file(s), starts {record.Program ?? "from its manifest"}{(throughProton ? " through Proton" : "")}.");
            succeeded = true;
            return RecompInstallResult.Installed;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Recomps] installing {recomp.Id} failed: {exception.Message}");
            return RecompInstallResult.Failed;
        }

        finally
        {
            TryDelete(downloadPath);
            DeleteFolder(stagingPath);
            appInstance.downloadManager?.LeaveQueue(transfer);
            appInstance.downloadManager?.CompleteExternalTransfer(transfer, succeeded);
        }
    }

    // Installed here means the file arrived.
    private static async Task<RecompInstallResult> DownloadReleaseAsync(AppInstance appInstance, CatalogRecomp recomp, RecompReleaseFile releaseFile, string downloadPath, DownloadManager.ExternalTransfer transfer)
    {
        // The checksum check after the download is what makes a file from any address safe to unpack.
        string downloadUrl = releaseFile.Url != null && releaseFile.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? releaseFile.Url
            : $"https://github.com/{recomp.Repository}/releases/download/{Uri.EscapeDataString(recomp.ReleaseTag)}/{Uri.EscapeDataString(releaseFile.FileName)}";
        string authorization = null;

        if (recomp.FromServer)
        {
            downloadUrl = ServerRecomps.FileUrl(appInstance.rommApi, releaseFile.Url);
            authorization = ServerRecomps.Authorization(appInstance.rommApi);

            if (downloadUrl == null || authorization == null)
            {
                GD.PrintErr($"[Recomps] {recomp.Id} is on the server, and GillCube isn't signed in to it.");
                return RecompInstallResult.Failed;
            }
        }

        GD.Print($"[Recomps] downloading {recomp.Id} {recomp.ReleaseTag}: {downloadUrl}");
        bool isMissing = false;
        bool arrived = await UniversalInstaller.DownloadIntoTransferAsync(appInstance, downloadUrl, downloadPath, transfer, authorization,
            answer => isMissing = answer is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone);

        return arrived ? RecompInstallResult.Installed : isMissing ? RecompInstallResult.DownloadMissing : RecompInstallResult.Failed;
    }

    // The recomp as the lists name it now, or null when they still name the missing file, dropped the
    // recomp or name a release this computer can't install.
    private static async Task<CatalogRecomp> ReadListsAgainAsync(AppInstance appInstance, CatalogRecomp recomp, RecompReleaseFile missingFile)
    {
        GD.Print($"[Recomps] {missingFile.FileName} is gone. Reading the lists again.");
        await RecompCatalog.RefreshAsync(appInstance.configManager, appInstance.rommApi, true);
        CatalogRecomp current = RecompCatalog.Entries.FirstOrDefault(entry => string.Equals(entry.Id, recomp.Id, StringComparison.OrdinalIgnoreCase));
        string why = WhyNotInstallable(current);

        if (why != null)
        {
            GD.PrintErr($"[Recomps] {recomp.Id} can't be installed any more: {why}");
            return null;
        }

        RecompReleaseFile currentFile = ChooseReleaseFile(current, out _);

        if (current.ReleaseTag == recomp.ReleaseTag && currentFile.FileName == missingFile.FileName && currentFile.Url == missingFile.Url)
        {
            GD.PrintErr($"[Recomps] the lists still name {missingFile.FileName}.");
            return null;
        }

        return current;
    }

    public static void WriteRecord(ConfigManager configManager, RecompInstallRecord record)
    {
        Directory.CreateDirectory(RecordsFolder(configManager));
        File.WriteAllText(RecordPath(configManager, record.Id), JsonSerializer.Serialize(record, RecordJsonOptions));
    }

    // Unpacks a release into the staging folder and returns the folder that holds its files. One
    // folder on top of everything is unwrapped, so the program lands in the recomp's own folder.
    private static async Task<string> UnpackAsync(AppInstance appInstance, CatalogRecomp recomp, string downloadPath, string releaseFileName, string stagingPath)
    {
        ReleaseKind kind = KindOf(releaseFileName);
        bool unpacked;

        switch (kind)
        {
            case ReleaseKind.SevenZip:
                unpacked = await UniversalInstaller.ExtractArchiveAsync(appInstance, downloadPath, stagingPath);
                break;

            case ReleaseKind.Tar:
            case ReleaseKind.Rar:
                // tar reads every compressed tarball, and on Windows its libarchive also reads RAR,
                // which the bundled 7-Zip can't. Linux's full 7-Zip reads RAR.
                unpacked = kind == ReleaseKind.Rar && !OperatingSystem.IsWindows()
                    ? await UniversalInstaller.ExtractArchiveAsync(appInstance, downloadPath, stagingPath)
                    : await Task.Run(() => RunToCompletion("tar", stagingPath, "-xf", downloadPath, "-C", stagingPath) == 0);
                break;

            case ReleaseKind.AppImage:
                string appImagePath = Path.Combine(stagingPath, releaseFileName);
                File.Copy(downloadPath, appImagePath, true);
                File.SetUnixFileMode(appImagePath, File.GetUnixFileMode(appImagePath) | UnixFileMode.UserExecute);
                unpacked = await Task.Run(() => RunToCompletion(appImagePath, stagingPath, "--appimage-extract") == 0);
                File.Delete(appImagePath);

                if (unpacked)
                {
                    return Path.Combine(stagingPath, "squashfs-root");
                }

                break;

            case ReleaseKind.Program:
                File.Copy(downloadPath, Path.Combine(stagingPath, releaseFileName), true);
                return stagingPath;

            case ReleaseKind.Installer:
                // The installer puts the recomp in the staging folder, and from there it is placed
                // like any other release.
                if (!await RunInstallerAsync(downloadPath, releaseFileName, stagingPath))
                {
                    return null;
                }

                unpacked = true;
                break;

            default:
                unpacked = false;
                break;
        }

        if (!unpacked)
        {
            GD.PrintErr($"[Recomps] {releaseFileName} could not be unpacked.");
            return null;
        }

        string root = UnwrapTopFolder(stagingPath);

        // Some releases are an archive that holds only an installer. It is run like an installer
        // that was downloaded on its own. A program the recomp's setup runs as its own step, such as
        // CogBoxSetup.exe, stays where it is and runs at the first Play.
        if (kind != ReleaseKind.Installer && OperatingSystem.IsWindows() && InstallerInside(root) is string innerInstaller
            && !RecompSetup.IsSetupStepProgram(recomp, Path.GetFileName(innerInstaller)))
        {
            string innerName = Path.GetFileName(innerInstaller);
            string innerCopy = Path.Combine(Path.GetDirectoryName(stagingPath), Path.GetFileName(stagingPath) + "-inner" + Path.GetExtension(innerName));
            File.Copy(innerInstaller, innerCopy, true);
            Directory.Delete(stagingPath, true);
            Directory.CreateDirectory(stagingPath);

            try
            {
                if (!await RunInstallerAsync(innerCopy, innerName, stagingPath))
                {
                    return null;
                }
            }

            finally
            {
                TryDelete(innerCopy);
            }

            root = UnwrapTopFolder(stagingPath);
        }

        return root;
    }

    // One folder on top of everything is unwrapped, so the program lands in the recomp's own folder.
    private static string UnwrapTopFolder(string root)
    {
        while (true)
        {
            var folders = Directory.GetDirectories(root).Where(folder => Path.GetFileName(folder) != "__MACOSX").ToList();

            if (folders.Count != 1 || Directory.GetFiles(root).Length > 0)
            {
                return root;
            }

            root = folders[0];
        }
    }

    // The installer in an unpacked release that holds no other program, or null.
    private static string InstallerInside(string root)
    {
        var programs = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(filePath => filePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || filePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (programs.Count != 1 || !string.Equals(Path.GetFullPath(Path.GetDirectoryName(programs[0])).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string name = Path.GetFileName(programs[0]);
        return name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || InstallerProgramName.IsMatch(Path.GetFileNameWithoutExtension(name)) ? programs[0] : null;
    }

    // Runs a recomp's installer with the staging folder filled in as the place to install, brings its
    // window in front of GillCube and waits for the player to finish. Inno Setup takes /DIR, NSIS /D and
    // Windows Installer packages INSTALLDIR and TARGETDIR. Another installer offers its own folder,
    // nothing arrives in GillCube's, and the install fails with that in the log.
    private static async Task<bool> RunInstallerAsync(string downloadPath, string releaseFileName, string stagingPath)
    {
        bool isMsi = releaseFileName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        string installerPath = Path.Combine(Path.GetDirectoryName(stagingPath), Path.GetFileName(stagingPath) + "-installer" + (isMsi ? ".msi" : ".exe"));
        File.Copy(downloadPath, installerPath, true);

        try
        {
            var startInfo = new ProcessStartInfo { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(installerPath) };

            if (isMsi)
            {
                startInfo.FileName = "msiexec";
                startInfo.Arguments = $"/i \"{installerPath}\" INSTALLDIR=\"{stagingPath}\" TARGETDIR=\"{stagingPath}\"";
            }
            else
            {
                string kind = InstallerKind(installerPath);
                startInfo.FileName = installerPath;
                // NSIS wants /D last and unquoted.
                startInfo.Arguments = kind == "inno" ? $"/DIR=\"{stagingPath}\" /NOICONS" : kind == "nsis" ? $"/D={stagingPath}" : "";
                GD.Print($"[Recomps] running the installer ({kind ?? "unknown kind"}); install into {stagingPath}");
            }

            using Process installer = Process.Start(startInfo);

            if (installer == null)
            {
                return false;
            }

            // The installer opens behind GillCube's fullscreen window unless it is brought forward.
            for (int tries = 0; tries < 40 && !installer.HasExited; tries++)
            {
                await Task.Delay(250);

                if (OperatingSystem.IsWindows() && GameWindowBounds.Find(installer) is GameWindow window)
                {
                    GameWindowBounds.GiveFocusTo(window.Handle);
                    break;
                }
            }

            await installer.WaitForExitAsync();
            bool installedSomething = Directory.EnumerateFiles(stagingPath, "*", SearchOption.AllDirectories).Any();
            GD.Print($"[Recomps] the installer closed (exit code {installer.ExitCode}); {(installedSomething ? "it installed into GillCube's folder" : "nothing arrived in GillCube's folder")}.");
            return installedSomething;
        }

        finally
        {
            TryDelete(installerPath);
        }
    }

    // inno, nsis or null, from the marks each installer builder leaves in its program.
    private static string InstallerKind(string installerPath)
    {
        try
        {
            using FileStream stream = File.OpenRead(installerPath);
            byte[] buffer = new byte[Math.Min(stream.Length, 4 * 1024 * 1024)];
            int read = stream.Read(buffer, 0, buffer.Length);
            string text = System.Text.Encoding.Latin1.GetString(buffer, 0, read);

            if (text.Contains("Inno Setup")) return "inno";
            if (text.Contains("Nullsoft") || text.Contains("NSIS")) return "nsis";
        }

        catch (IOException)
        {
        }

        return null;
    }

    // Swaps the old release's files for the new one's. The old files are moved aside first and moved
    // back if anything fails, so the recomp is left all old or all new.
    private static void ReplaceReleaseFiles(string unpackedRoot, string installFolder, List<string> newFiles, List<string> oldFiles, string previousFolder)
    {
        DeleteFolder(previousFolder);
        Directory.CreateDirectory(installFolder);
        var movedAside = new List<string>();
        var placed = new List<string>();

        try
        {
            foreach (string relativePath in oldFiles.Concat(newFiles).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string installedPath = Path.Combine(installFolder, relativePath);

                if (File.Exists(installedPath))
                {
                    string asidePath = Path.Combine(previousFolder, relativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(asidePath));
                    File.Move(installedPath, asidePath);
                    movedAside.Add(relativePath);
                }
            }

            foreach (string relativePath in newFiles)
            {
                string installedPath = Path.Combine(installFolder, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(installedPath));
                File.Move(Path.Combine(unpackedRoot, relativePath), installedPath);
                placed.Add(relativePath);
                EnsureExecutableIfProgram(installedPath);
            }
        }

        catch
        {
            foreach (string relativePath in placed)
            {
                TryDelete(Path.Combine(installFolder, relativePath));
            }

            foreach (string relativePath in movedAside)
            {
                try { File.Move(Path.Combine(previousFolder, relativePath), Path.Combine(installFolder, relativePath)); } catch { }
            }

            throw;
        }

        DeleteFolder(previousFolder);

        // Folders the old release's files left empty go. Folders the game or its build made are
        // not looked at: some are empty on purpose.
        var newFolders = new HashSet<string>(newFiles.SelectMany(FoldersAbove), StringComparer.OrdinalIgnoreCase);

        foreach (string folder in movedAside.SelectMany(FoldersAbove).Distinct(StringComparer.OrdinalIgnoreCase).Where(folder => !newFolders.Contains(folder)).OrderByDescending(folder => folder.Length))
        {
            string folderPath = Path.Combine(installFolder, folder);

            if (Directory.Exists(folderPath) && !Directory.EnumerateFileSystemEntries(folderPath).Any())
            {
                Directory.Delete(folderPath);
            }
        }
    }

    // Every folder a release file sits in, from its own up to the top: "a/b/c.txt" gives a/b and a.
    private static IEnumerable<string> FoldersAbove(string relativePath)
    {
        for (int slash = relativePath.LastIndexOf('/'); slash > 0; slash = relativePath.LastIndexOf('/', slash - 1))
        {
            yield return relativePath.Substring(0, slash);
        }
    }

    // Removes the recomp's program files. Its recompdata folder, with the game's saves and
    // settings, stays, and so does every save folder its setup lists inside its own folder, so
    // installing it again picks up where the player left off.
    public static bool Uninstall(ConfigManager configManager, string recompId, out string failure)
    {
        failure = null;
        string installFolder = Path.GetFullPath(InstallFolder(configManager, recompId));
        CatalogRecomp entry = RecompCatalog.Entries.FirstOrDefault(candidate => string.Equals(candidate.Id, recompId, StringComparison.OrdinalIgnoreCase));
        var kept = new List<string> { Path.Combine(installFolder, DataFolderName) };
        kept.AddRange(RecompSetup.SaveFoldersInside(configManager, recompId, entry));
        kept = kept.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToList();

        try
        {
            if (Directory.Exists(installFolder))
            {
                DeleteAllBut(installFolder, kept);
            }

            TryDelete(RecordPath(configManager, recompId));
            DeleteFolder(ProtonPrefixFolder(configManager, recompId));
            RemoveSharedToolsIfUnused(configManager);
            GD.Print($"[Recomps] removed {recompId}; kept {string.Join(", ", kept.Where(path => File.Exists(path) || Directory.Exists(path)).Select(path => Path.GetRelativePath(installFolder, path)))}.");
            return true;
        }

        catch (Exception exception)
        {
            failure = OperatingSystem.IsWindows() && exception is IOException or UnauthorizedAccessException
                ? "Close the port and try again."
                : exception.Message;
            GD.PrintErr($"[Recomps] removing {recompId} failed: {exception.Message}");
            return false;
        }
    }

    // The build tools every build kit shares are removed with the last recomp that uses them.
    private static void RemoveSharedToolsIfUnused(ConfigManager configManager)
    {
        string toolsFolder = RecompSetup.SharedToolsFolder(configManager);

        if (!Directory.Exists(toolsFolder))
        {
            return;
        }

        bool stillUsed = ReadInstalled(configManager).Any(record =>
            RecompSetup.UsesSharedTools(RecompCatalog.Entries.FirstOrDefault(candidate => string.Equals(candidate.Id, record.Id, StringComparison.OrdinalIgnoreCase))));

        if (!stillUsed)
        {
            DeleteFolder(toolsFolder);
            GD.Print("[Recomps] removed the shared build tools: no installed recomp uses them.");
        }
    }

    // Deletes everything in the folder except the kept paths and the folders that lead to them.
    private static void DeleteAllBut(string folder, List<string> kept)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        foreach (string entryPath in Directory.EnumerateFileSystemEntries(folder).ToList())
        {
            if (kept.Any(keptPath => string.Equals(keptPath.TrimEnd(Path.DirectorySeparatorChar), entryPath, comparison)))
            {
                continue;
            }

            bool holdsKeptPath = Directory.Exists(entryPath) && kept.Any(keptPath => keptPath.StartsWith(entryPath + Path.DirectorySeparatorChar, comparison));

            if (holdsKeptPath)
            {
                DeleteAllBut(entryPath, kept);
            }

            else if (Directory.Exists(entryPath))
            {
                DeleteWithReadOnlyFiles(entryPath);
            }

            else
            {
                File.SetAttributes(entryPath, FileAttributes.Normal);
                File.Delete(entryPath);
            }
        }
    }

    // Windows refuses to delete a read-only file, and Git marks some of the files it fetches so. A
    // build that downloads its source leaves them behind. What a link points at stays as it is.
    private static void DeleteWithReadOnlyFiles(string folder)
    {
        if (OperatingSystem.IsWindows() && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
        {
            var everythingButLinks = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };

            foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*", everythingButLinks))
            {
                if (file.IsReadOnly)
                {
                    file.IsReadOnly = false;
                }
            }
        }

        Directory.Delete(folder, true);
    }

    // Picks the program that starts the game when the recomp's setup doesn't say. A Windows build
    // gets one only when it stands out from the release's other programs; otherwise the player
    // picks once, at the first Play. On Linux an AppImage's AppRun, or the shallowest program named
    // like the recomp.
    private static string FindProgram(string installFolder, List<string> releaseFiles, CatalogRecomp recomp, bool throughProton)
    {
        bool wantsWindowsProgram = OperatingSystem.IsWindows() || throughProton;

        if (wantsWindowsProgram)
        {
            PcGames.FindProgramsIn(installFolder, recomp.ProjectName, out string clearChoice);
            return clearChoice?.Replace('\\', '/');
        }

        if (releaseFiles.Contains("AppRun"))
        {
            return "AppRun";
        }

        var candidates = releaseFiles
            .Where(relativePath => !ExtraFileName.IsMatch(relativePath))
            .Where(relativePath => wantsWindowsProgram
                ? Path.GetExtension(relativePath).Equals(".exe", StringComparison.OrdinalIgnoreCase)
                : IsLinuxProgram(Path.Combine(installFolder, relativePath)))
            .Where(relativePath => !HelperProgramName.IsMatch(Path.GetFileNameWithoutExtension(relativePath)))
            .ToList();

        if (candidates.Count == 0)
        {
            return null;
        }

        string recompName = RecompLibrary.BuildMatchName(recomp.ProjectName ?? "") + RecompLibrary.BuildMatchName(recomp.Id ?? "");

        return candidates
            .OrderBy(relativePath => relativePath.Count(character => character == '/'))
            .ThenByDescending(relativePath => NameOverlap(RecompLibrary.BuildMatchName(Path.GetFileNameWithoutExtension(relativePath)), recompName))
            .First();
    }

    private static int NameOverlap(string programName, string recompName)
    {
        return string.IsNullOrEmpty(programName) ? 0 : recompName.Contains(programName) ? programName.Length : 0;
    }

    public static bool IsLinuxProgram(string path)
    {
        if (OperatingSystem.IsWindows() || !File.Exists(path))
        {
            return false;
        }

        string extension = Path.GetExtension(path).ToLowerInvariant();

        if (extension != "" && extension != ".sh" && extension != ".x86_64" && extension != ".appimage")
        {
            return false;
        }

        return (File.GetUnixFileMode(path) & UnixFileMode.UserExecute) != 0;
    }

    private static void EnsureExecutableIfProgram(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string extension = Path.GetExtension(path).ToLowerInvariant();

        if (extension == ".sh" || extension == ".x86_64" || extension == ".appimage" || Path.GetFileName(path) == "AppRun")
        {
            try { File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute); } catch { }
        }
    }

    private static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static int RunToCompletion(string program, string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workingDirectory };

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo);
        process.WaitForExit();
        return process.ExitCode;
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) DeleteWithReadOnlyFiles(folder);
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Recomps] could not delete {folder}: {exception.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
