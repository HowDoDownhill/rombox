using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

// The saves of a recomp that sync with RomM. A recipe with a sync entry turns this on for its recomp:
//
//   "sync": { "folder": "{install}/build/user", "include": ["content"], "exclude": ["**/cache"] }
//
// folder is optional for a built game, whose manifest names its saves folder. A pattern is a path
// inside that folder and covers everything below it; * and ? stay inside one name, ** crosses folders.
//
// The synced files are copied to a folder of their own, which SaveSyncManager handles like an
// emulator's saves folder, and what came down is copied back. Files the rule leaves out are never touched.
public class RecompSavesInUseException : Exception
{
    // Whether the game's folder has all its earlier saves, so the game can start on them.
    public bool SavesIntact { get; }

    public RecompSavesInUseException(string message, bool savesIntact, Exception cause) : base(message, cause)
    {
        SavesIntact = savesIntact;
    }
}

public class RecompSaves
{
    public const string TagPrefix = "recomp-";

    public string RecompId { get; private set; }
    public string SavesFolder { get; private set; }

    // Holds one folder, named after the recomp without its system, which travels as one save.
    public string StagingFolder { get; private set; }

    private string StagedSave => Path.Combine(StagingFolder, SharedId(RecompId));
    private string PreviousSave => Path.Combine(Path.GetDirectoryName(StagingFolder), "save-sync-previous");

    // There while the game's folder is being changed. Lists the files that are new to it.
    private string UnfinishedPath => Path.Combine(Path.GetDirectoryName(StagingFolder), "save-sync-unfinished");
    private string StatePath => Path.Combine(Path.GetDirectoryName(StagingFolder), "save-sync-state.json");

    private const string PartSuffix = ".rombox-part";

    // Travels in the save and says which files its device syncs, so files another recipe version
    // leaves out don't count as deleted.
    private const string RuleFileName = "rombox-sync-rule.txt";

    private static readonly StringComparer NameComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly List<Regex> includes = new List<Regex>();
    private readonly List<Regex> excludes = new List<Regex>();

    private const string LinuxSuffix = "-linux";

    // The Windows and Linux builds of a recomp are listed apart, as "name" and "name-linux", and
    // share one save on RomM. Their sync rules have to name the same paths below their folders.
    public static string SharedId(string recompId) => recompId.EndsWith(LinuxSuffix, StringComparison.OrdinalIgnoreCase) ? recompId[..^LinuxSuffix.Length] : recompId;

    public static string TagFor(string recompId) => TagPrefix + SharedId(recompId);

    public static bool IsRecompTag(string emulatorName) => emulatorName != null && emulatorName.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsStagingFolder(string folder) => string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), StagingFolderName, StringComparison.OrdinalIgnoreCase);

    private const string StagingFolderName = "save-sync";

    // Null when the recomp's recipe doesn't turn sync on, or the game isn't built yet.
    public static RecompSaves For(ConfigManager configManager, string recompId)
    {
        CatalogRecomp entry = RecompCatalog.Entries.FirstOrDefault(candidate => string.Equals(candidate.Id, recompId, StringComparison.OrdinalIgnoreCase));

        if (RecompSetup.ReadSyncRule(configManager, recompId, entry, out string savesFolder, out List<string> alsoExcluded) is not JsonObject rule || savesFolder == null)
        {
            return null;
        }

        return Create(recompId, savesFolder, Path.Combine(Path.GetFullPath(RecompInstaller.DataFolder(configManager, recompId)), StagingFolderName),
            Texts(rule["include"]), Texts(rule["exclude"]).Concat(alsoExcluded));
    }

    public static RecompSaves Create(string recompId, string savesFolder, string stagingFolder, IEnumerable<string> include, IEnumerable<string> exclude)
    {
        var saves = new RecompSaves { RecompId = recompId, SavesFolder = savesFolder, StagingFolder = stagingFolder };
        saves.includes.AddRange(include.Select(ToRegex));
        saves.excludes.AddRange(exclude.Select(ToRegex));
        return saves;
    }

    private static IEnumerable<string> Texts(JsonNode node)
    {
        return (node as JsonArray ?? new JsonArray()).Select(item => item is JsonValue value && value.TryGetValue(out string text) ? text : null).Where(text => !string.IsNullOrWhiteSpace(text));
    }

    private static Regex ToRegex(string pattern)
    {
        string text = Regex.Escape(string.Join('/', pattern.Split('/', '\\').Where(part => part != "" && part != ".")))
            .Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return new Regex($"^{text}(?:/.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public bool Syncs(string relativePath)
    {
        string path = relativePath.Replace('\\', '/');

        if (path.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase) || string.Equals(path, RuleFileName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return (includes.Count == 0 || includes.Any(pattern => pattern.IsMatch(path))) && !excludes.Any(pattern => pattern.IsMatch(path));
    }

    private Dictionary<string, string> SyncedFiles(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return new Dictionary<string, string>(NameComparer);
        }

        return FilesIn(folder)
            .Select(file => (Name: Path.GetRelativePath(folder, file), Path: file))
            .Where(file => Syncs(file.Name))
            .ToDictionary(file => file.Name, file => file.Path, NameComparer);
    }

    private static IEnumerable<string> FilesIn(string folder) => FilesIn(folder, new List<string> { RealFolder(folder, Path.GetFullPath(folder)) });

    // Follows links to folders, except one that leads back to a folder it lies in.
    private static IEnumerable<string> FilesIn(string folder, List<string> realFolders)
    {
        foreach (string file in Directory.EnumerateFiles(folder))
        {
            yield return file;
        }

        foreach (string child in Directory.EnumerateDirectories(folder))
        {
            string real = RealFolder(child, Path.Combine(realFolders[^1], Path.GetFileName(child)));

            if (realFolders.Any(above => IsInside(above, real)))
            {
                continue;
            }

            foreach (string file in FilesIn(child, new List<string>(realFolders) { real }))
            {
                yield return file;
            }
        }
    }

    private static string RealFolder(string folder, string withoutLink) => new DirectoryInfo(folder).ResolveLinkTarget(true)?.FullName ?? withoutLink;

    private static bool IsInside(string folder, string parent) => (Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar)
        .StartsWith(Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    // Makes the staged copy equal to the saves the game has now. With none, no staged save is left,
    // so RomM's copy counts as missing here and comes down.
    public void StageIn()
    {
        Recover();
        CopyIn();
    }

    // The same while the game runs. It can be writing a save at that moment, so the copy only counts
    // when the game's files still match it a little later. Returns false when they never held still.
    // Nothing in the game's folder is changed.
    public bool StageInDuringPlay()
    {
        for (int attempt = 0; attempt < PlayCopyAttempts && !File.Exists(UnfinishedPath); attempt++)
        {
            try
            {
                CopyIn();
                Thread.Sleep(PlayCopySettleMilliseconds);

                if (MatchesStagedCopy())
                {
                    return true;
                }
            }

            // The game keeps a file to itself, or has just removed one.
            catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException)
            {
                Thread.Sleep(PlayCopySettleMilliseconds);
            }
        }

        return false;
    }

    private const int PlayCopyAttempts = 8;
    private const int PlayCopySettleMilliseconds = 1000;

    private bool MatchesStagedCopy()
    {
        Dictionary<string, string> present = SyncedFiles(SavesFolder);
        Dictionary<string, string> staged = SyncedFiles(StagedSave);
        return present.Count == staged.Count && present.All(file => staged.TryGetValue(file.Key, out string copy) && SameFile(file.Value, copy));
    }

    private void CopyIn()
    {
        DeleteFolder(StagingFolder);
        Directory.CreateDirectory(StagingFolder);
        Dictionary<string, string> present = SyncedFiles(SavesFolder);

        foreach (var (name, path) in present)
        {
            CopyKeepingTime(path, Path.Combine(StagedSave, name));
        }

        if (present.Count > 0)
        {
            string rulePath = Path.Combine(StagedSave, RuleFileName);
            File.WriteAllText(rulePath, RuleStamp());
            File.SetLastWriteTimeUtc(rulePath, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }
    }

    // Puts the staged copy in the game's saves folder when it differs, all of it or nothing. The
    // files it replaces or removes are kept beside the staged copy until the next time.
    public bool StageOut()
    {
        Dictionary<string, string> staged = SyncedFiles(StagedSave);

        if (staged.Count == 0)
        {
            return false;
        }

        try
        {
            Dictionary<string, string> present = SyncedFiles(SavesFolder);
            List<string> changed = staged.Keys.Where(name => !present.TryGetValue(name, out string path) || !SameFile(path, staged[name])).ToList();
            List<string> removed = StagedUnderThisRule() ? present.Keys.Where(name => !staged.ContainsKey(name)).ToList() : new List<string>();

            if (changed.Count == 0 && removed.Count == 0)
            {
                return false;
            }

            foreach (string name in changed.Where(name => !present.ContainsKey(name) && File.Exists(Path.Combine(SavesFolder, name))).ToList())
            {
                present[name] = Path.Combine(SavesFolder, name);
            }

            DeleteFolder(PreviousSave);
            Directory.CreateDirectory(PreviousSave);

            foreach (var (name, path) in present)
            {
                CopyKeepingTime(path, Path.Combine(PreviousSave, name));
            }

            File.WriteAllLines(UnfinishedPath, changed.Where(name => !present.ContainsKey(name)));

            foreach (string name in changed)
            {
                Retry(() => CopyKeepingTime(staged[name], Path.Combine(SavesFolder, name)));
            }

            foreach (string name in removed)
            {
                Retry(() => DeleteFile(present[name]));
            }

            File.Delete(UnfinishedPath);
            return true;
        }

        catch (Exception failure)
        {
            Recover();
            throw new RecompSavesInUseException($"RomM's save could not be put in {SavesFolder}, which has the saves it had before: {failure.Message}", true, failure);
        }
    }

    // Puts the saves back as they were when a change to the game's folder didn't finish.
    public void Recover()
    {
        if (!File.Exists(UnfinishedPath))
        {
            return;
        }

        try
        {
            KeepSavesWrittenSince(File.GetLastWriteTimeUtc(UnfinishedPath));

            foreach (string file in Directory.Exists(PreviousSave) ? FilesIn(PreviousSave).ToList() : new List<string>())
            {
                string target = Path.Combine(SavesFolder, Path.GetRelativePath(PreviousSave, file));

                if (!File.Exists(target) || !SameFile(file, target))
                {
                    Retry(() => CopyKeepingTime(file, target));
                }
            }

            foreach (string name in File.ReadAllLines(UnfinishedPath).Where(name => name != ""))
            {
                string added = Path.Combine(SavesFolder, name);

                if (File.Exists(added))
                {
                    Retry(() => DeleteFile(added));
                }
            }

            File.Delete(UnfinishedPath);
        }

        catch (Exception failure)
        {
            throw new RecompSavesInUseException($"the saves in {SavesFolder} are partly replaced and can't be put back yet: {failure.Message}", false, failure);
        }
    }

    // The game can have run outside GillCube on saves that were half replaced. What it wrote is kept
    // beside the staged copy. Copied files keep their old times, so a newer one is the game's.
    private void KeepSavesWrittenSince(DateTime changeStarted)
    {
        Dictionary<string, string> present = SyncedFiles(SavesFolder);

        if (!present.Values.Any(path => File.GetLastWriteTimeUtc(path) > changeStarted.AddSeconds(5)))
        {
            return;
        }

        string kept = Path.Combine(Path.GetDirectoryName(StagingFolder), $"save-sync-kept-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}");

        foreach (var (name, path) in present)
        {
            CopyKeepingTime(path, Path.Combine(kept, name));
        }
    }

    // The save RomM and this device had when they last agreed, each by its content hash. They differ
    // when this device's rule leaves out files that RomM's save holds.
    public class SyncedState
    {
        public string ServerHash { get; set; }
        public string LocalHash { get; set; }
    }

    public SyncedState ReadState()
    {
        try
        {
            return File.Exists(StatePath) ? JsonSerializer.Deserialize<SyncedState>(File.ReadAllText(StatePath)) : null;
        }

        catch (Exception failure) when (failure is IOException || failure is UnauthorizedAccessException || failure is JsonException)
        {
            return null;
        }
    }

    public void WriteState(string serverHash, string localHash)
    {
        string partial = StatePath + PartSuffix;
        File.WriteAllText(partial, JsonSerializer.Serialize(new SyncedState { ServerHash = serverHash, LocalHash = localHash }));
        File.Move(partial, StatePath, true);
    }

    // Swaps a downloaded save in for the staged one, which stays when anything goes wrong.
    public static void ReplaceStagedSave(string zipPath, string stagedSave)
    {
        string incoming = stagedSave + ".incoming";
        string replaced = stagedSave + ".replaced";
        DeleteFolder(incoming);
        DeleteFolder(replaced);
        ZipFile.ExtractToDirectory(zipPath, incoming, true);

        // A zip holds local times without their zone, so one from another zone can be in the future.
        foreach (string file in FilesIn(incoming).Where(file => File.GetLastWriteTimeUtc(file) > DateTime.UtcNow))
        {
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
        }

        bool hadSave = Directory.Exists(stagedSave);

        if (hadSave)
        {
            Directory.Move(stagedSave, replaced);
        }

        try
        {
            Directory.Move(incoming, stagedSave);
        }

        catch when (hadSave)
        {
            Directory.Move(replaced, stagedSave);
            throw;
        }

        DeleteFolder(replaced);
    }

    private string RuleStamp()
    {
        string rule = string.Join('\n', includes.Select(pattern => "+" + pattern).Concat(excludes.Select(pattern => "-" + pattern)).Distinct().OrderBy(line => line, StringComparer.Ordinal));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rule)));
    }

    private bool StagedUnderThisRule()
    {
        string rulePath = Path.Combine(StagedSave, RuleFileName);
        return File.Exists(rulePath) && File.ReadAllText(rulePath).Trim() == RuleStamp();
    }

    private static bool SameFile(string one, string other)
    {
        return new FileInfo(one).Length == new FileInfo(other).Length && HashOf(one).SequenceEqual(HashOf(other));
    }

    private static byte[] HashOf(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(file);
    }

    // A virus scanner holds a new file for a moment.
    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }

            catch (Exception failure) when (attempt < 6 && (failure is IOException || failure is UnauthorizedAccessException))
            {
                Thread.Sleep(250);
            }
        }
    }

    private static void DeleteFile(string path)
    {
        MakeWritable(path);
        File.Delete(path);
    }

    private static void MakeWritable(string path)
    {
        if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
        {
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        }
    }

    private static void CopyKeepingTime(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        string partial = target + PartSuffix;

        try
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write))
            {
                input.CopyTo(output);
                output.Flush(true);
            }

            File.SetLastWriteTimeUtc(partial, File.GetLastWriteTimeUtc(source));
            MakeWritable(target);
            File.Move(partial, target, true);
        }

        catch
        {
            File.Delete(partial);
            throw;
        }
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }
}
