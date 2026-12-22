using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// The saves of a recomp that sync with RomM. A recipe with a sync entry turns this on for its recomp:
//
//   "sync": { "folder": "{install}/build/user", "include": ["content"], "exclude": ["**/cache"] }
//
// folder is optional for a built game, whose manifest names its saves folder. A pattern is a path
// inside that folder and covers everything below it; * and ? stay inside one name, ** crosses folders.
//
// The synced files are copied to a folder of their own, which SaveSyncManager handles like an
// emulator's saves folder, and what came down is copied back. Files the rule leaves out are never touched.
public class RecompSaves
{
    public const string TagPrefix = "recomp-";

    public string RecompId { get; private set; }
    public string SavesFolder { get; private set; }

    // Holds one folder, named after the recomp, which travels as one save.
    public string StagingFolder { get; private set; }

    private string StagedSave => Path.Combine(StagingFolder, RecompId);
    private string PreviousSave => Path.Combine(Path.GetDirectoryName(StagingFolder), "save-sync-previous");

    private readonly List<Regex> includes = new List<Regex>();
    private readonly List<Regex> excludes = new List<Regex>();

    public static string TagFor(string recompId) => TagPrefix + recompId;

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
        string text = Regex.Escape(pattern.Replace('\\', '/').Trim('/'))
            .Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return new Regex($"^{text}(?:/.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public bool Syncs(string relativePath)
    {
        string path = relativePath.Replace('\\', '/');
        return (includes.Count == 0 || includes.Any(pattern => pattern.IsMatch(path))) && !excludes.Any(pattern => pattern.IsMatch(path));
    }

    private Dictionary<string, string> SyncedFiles(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return new Dictionary<string, string>();
        }

        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => (Name: Path.GetRelativePath(folder, file), Path: file))
            .Where(file => Syncs(file.Name))
            .ToDictionary(file => file.Name, file => file.Path, StringComparer.OrdinalIgnoreCase);
    }

    // Makes the staged copy equal to the saves the game has now. With none, no staged save is left,
    // so RomM's copy counts as missing here and comes down.
    public void StageIn()
    {
        DeleteFolder(StagingFolder);
        Directory.CreateDirectory(StagingFolder);

        foreach (var (name, path) in SyncedFiles(SavesFolder))
        {
            CopyKeepingTime(path, Path.Combine(StagedSave, name));
        }
    }

    // Puts the staged copy in the game's saves folder when it differs. The files it replaces or
    // removes are kept beside the staged copy until the next time.
    public bool StageOut()
    {
        Dictionary<string, string> staged = SyncedFiles(StagedSave);

        if (staged.Count == 0)
        {
            return false;
        }

        Dictionary<string, string> present = SyncedFiles(SavesFolder);
        List<string> changed = staged.Keys.Where(name => !present.TryGetValue(name, out string path) || !SameFile(path, staged[name])).ToList();
        List<string> removed = present.Keys.Where(name => !staged.ContainsKey(name)).ToList();

        if (changed.Count == 0 && removed.Count == 0)
        {
            return false;
        }

        DeleteFolder(PreviousSave);

        foreach (var (name, path) in present)
        {
            CopyKeepingTime(path, Path.Combine(PreviousSave, name));
        }

        foreach (string name in changed)
        {
            CopyKeepingTime(staged[name], Path.Combine(SavesFolder, name));
        }

        foreach (string name in removed)
        {
            File.Delete(present[name]);
        }

        return true;
    }

    private static bool SameFile(string one, string other)
    {
        var first = new FileInfo(one);
        var second = new FileInfo(other);
        return first.Length == second.Length && first.LastWriteTimeUtc == second.LastWriteTimeUtc;
    }

    private static void CopyKeepingTime(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        string partial = target + ".rombox-part";

        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write))
        {
            input.CopyTo(output);
        }

        File.SetLastWriteTimeUtc(partial, File.GetLastWriteTimeUtc(source));
        File.Move(partial, target, true);
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }
}
