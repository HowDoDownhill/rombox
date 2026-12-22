using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// One way to start a built game, such as its Zombies or Campaign part.
public class RecompMode
{
    public string Id { get; set; }
    public string Name { get; set; }

    // Full paths, inside the recomp's own folder.
    public string Program { get; set; }
    public string WorkingDirectory { get; set; }
    public List<string> Arguments { get; } = new List<string>();
    public Dictionary<string, string> Environment { get; } = new Dictionary<string, string>();

    // The settings this mode alone has, such as one game of a recomp that holds several.
    public List<RecompSetting> Settings { get; set; } = new List<RecompSetting>();
}

// The result file a build kit writes once it has built the game on this PC (recomp.json, schema
// version 1). It says which programs start the game, which folder holds the saves, and whether
// the game closes and starts itself again when the player changes mode in its own menus.
public class RecompBuildManifest
{
    public const int SupportedSchemaVersion = 1;

    public List<RecompMode> Modes { get; } = new List<RecompMode>();
    public string DefaultModeId { get; set; }

    // The folder with the player's saves and settings, and the paths inside it that the build or
    // the game can make again.
    public string SavesFolder { get; set; }
    public List<string> SaveExcludes { get; } = new List<string>();

    // The game ends its process and starts a new one when the player changes mode.
    public bool Relaunches { get; set; }

    // The programs that are the game: it is running while any of them runs.
    public List<string> Programs { get; } = new List<string>();

    // What keeps the game's network on this PC: an argument its modes carry, or variables set for
    // it. Without either, the game has no online play to turn on.
    public string SoloArgument { get; set; }
    public Dictionary<string, string> SoloEnvironment { get; } = new Dictionary<string, string>();

    // Or a key in one of the game's settings files, which holds one value for each state.
    public string SoloIniFile { get; set; }
    public string SoloIniKey { get; set; }
    public string SoloIniValue { get; set; }
    public string OnlineIniValue { get; set; }
    public Dictionary<string, string> SoloIniSections { get; } = new Dictionary<string, string>();

    public bool HasOnlinePlay => SoloArgument != null || SoloEnvironment.Count > 0 || SoloIniFile != null;

    // The game's settings the player can change, and the folder their picks are kept in.
    public List<RecompSetting> Settings { get; private set; } = new List<RecompSetting>();
    public string Folder { get; private set; }

    // The settings for one mode: the shared list, with the mode's own entries after it. A mode's
    // entry takes the place of a shared one with the same id.
    public List<RecompSetting> SettingsFor(RecompMode mode)
    {
        List<RecompSetting> own = mode?.Settings ?? new List<RecompSetting>();
        return Settings.Where(shared => own.All(setting => setting.Id != shared.Id)).Concat(own).ToList();
    }

    // The mode with exactly this id, or null.
    public RecompMode ModeWithId(string modeId)
    {
        return Modes.FirstOrDefault(mode => string.Equals(mode.Id, modeId, StringComparison.OrdinalIgnoreCase));
    }

    // The mode with this id, or the default one, or the first.
    public RecompMode ModeFor(string modeId)
    {
        return ModeWithId(modeId)
            ?? ModeWithId(DefaultModeId)
            ?? Modes.FirstOrDefault();
    }

    // Reads the file. Every path in it is relative to its own folder and must stay inside the
    // recomp's folder. Null, with the reason for the log, when the file can't be used.
    public static RecompBuildManifest Read(string manifestPath, string installFolder, out string problem)
    {
        problem = null;

        try
        {
            if (JsonNode.Parse(File.ReadAllText(manifestPath)) is not JsonObject root)
            {
                problem = "it is not a JSON object";
                return null;
            }

            int schemaVersion = root["schema_version"] is JsonValue versionValue && versionValue.TryGetValue(out int number) ? number : 0;

            if (schemaVersion != SupportedSchemaVersion)
            {
                problem = $"it is schema version {schemaVersion}, and this RomBox reads version {SupportedSchemaVersion}";
                return null;
            }

            if (TextOf(root["status"]) != "ok")
            {
                problem = $"its status is {TextOf(root["status"]) ?? "missing"}";
                return null;
            }

            string baseFolder = Path.GetDirectoryName(Path.GetFullPath(manifestPath));
            var manifest = new RecompBuildManifest { DefaultModeId = TextOf(root["default_mode"]), Folder = baseFolder };
            manifest.Settings = RecompSettings.Read(root["settings"] as JsonArray, path => Inside(installFolder, baseFolder, path));

            foreach (JsonObject modeNode in (root["modes"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                string program = Inside(installFolder, baseFolder, TextOf(modeNode["program"]));

                if (program == null || !File.Exists(program))
                {
                    problem = $"mode {TextOf(modeNode["id"])} names a program that is missing or outside the recomp's folder";
                    return null;
                }

                var mode = new RecompMode
                {
                    Id = TextOf(modeNode["id"]),
                    Name = TextOf(modeNode["name"]) ?? TextOf(modeNode["id"]),
                    Program = program,
                    WorkingDirectory = Inside(installFolder, baseFolder, TextOf(modeNode["working_dir"])) ?? Path.GetDirectoryName(program)
                };

                mode.Settings = RecompSettings.Read(modeNode["settings"] as JsonArray, path => Inside(installFolder, baseFolder, path), mode.Id);
                mode.Arguments.AddRange((modeNode["args"] as JsonArray ?? new JsonArray()).Select(TextOf).Where(argument => argument != null));

                foreach (var variable in modeNode["env"] as JsonObject ?? new JsonObject())
                {
                    if (TextOf(variable.Value) is string value)
                    {
                        mode.Environment[variable.Key] = value;
                    }
                }

                if (!string.IsNullOrEmpty(mode.Id))
                {
                    manifest.Modes.Add(mode);
                }
            }

            if (manifest.Modes.Count == 0)
            {
                problem = "it lists no way to start the game";
                return null;
            }

            if (root["saves"] is JsonObject saves)
            {
                manifest.SavesFolder = Inside(installFolder, baseFolder, TextOf(saves["path"]));
                manifest.SaveExcludes.AddRange((saves["exclude"] as JsonArray ?? new JsonArray()).Select(TextOf).Where(path => path != null));
            }

            if (root["process"] is JsonObject process)
            {
                manifest.Relaunches = process["relaunches"] is JsonValue relaunches && relaunches.TryGetValue(out bool relaunchesValue) && relaunchesValue;
                manifest.Programs.AddRange((process["programs"] as JsonArray ?? new JsonArray())
                    .Select(node => Inside(installFolder, baseFolder, TextOf(node)))
                    .Where(path => path != null));
            }

            if (root["network"] is JsonObject network)
            {
                manifest.SoloArgument = TextOf(network["solo_arg"]);

                if (network["solo_ini"] is JsonObject soloIni
                    && Inside(installFolder, baseFolder, TextOf(soloIni["file"])) is string soloFile
                    && TextOf(soloIni["key"]) is string soloKey && TextOf(soloIni["solo"]) is string soloValue && TextOf(soloIni["online"]) is string onlineValue)
                {
                    manifest.SoloIniFile = soloFile;
                    manifest.SoloIniKey = soloKey;
                    manifest.SoloIniValue = soloValue;
                    manifest.OnlineIniValue = onlineValue;

                    foreach (var section in soloIni["section_by_mode"] as JsonObject ?? new JsonObject())
                    {
                        manifest.SoloIniSections[section.Key] = TextOf(section.Value);
                    }
                }

                foreach (var variable in network["solo_env"] as JsonObject ?? new JsonObject())
                {
                    if (TextOf(variable.Value) is string value)
                    {
                        manifest.SoloEnvironment[variable.Key] = value;
                    }
                }
            }

            foreach (RecompMode mode in manifest.Modes.Where(mode => !manifest.Programs.Contains(mode.Program, StringComparer.OrdinalIgnoreCase)))
            {
                manifest.Programs.Add(mode.Program);
            }

            return manifest;
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is JsonException)
        {
            problem = exception.Message;
            return null;
        }
    }

    // The full path of a path the file gives, when it is inside the recomp's folder.
    private static string Inside(string installFolder, string baseFolder, string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath) || Path.IsPathRooted(relativePath))
        {
            return null;
        }

        string fullPath = Path.GetFullPath(Path.Combine(baseFolder, relativePath));
        string folder = Path.GetFullPath(installFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return fullPath.StartsWith(folder, comparison) ? fullPath : null;
    }

    private static string TextOf(JsonNode node)
    {
        return node is JsonValue value && value.TryGetValue(out string text) ? text : null;
    }
}

// Reads the lines a build kit prints while it works and turns them into the text the player sees.
// A kit prints ">> stage 2/6 tools: ..." at the start of each stage and ">> progress 45 build
// shaders" each time the percentage of the whole run, the stage or the build step changes. A kit
// from before the progress lines prints "[3/11] ..." for each part of its build stage and lines
// such as "llvm: 40 % of 940 MB"; those are read until the first progress line arrives.
public class RecompBuildProgress
{
    private static readonly Regex StageLine = new Regex(@"^>> stage (\d+)/(\d+) ([A-Za-z0-9_-]+)\b", RegexOptions.Compiled);
    private static readonly Regex ProgressLine = new Regex(@"^>> progress (\d+) (\S+) (\S+)$", RegexOptions.Compiled);
    private static readonly Regex PartLine = new Regex(@"^\[(\d+)/(\d+)\] (.+)$", RegexOptions.Compiled);
    private static readonly Regex PercentLine = new Regex(@"^[^%]{0,40}\b\d{1,3} %[^%]{0,24}$", RegexOptions.Compiled);
    private const int LongestPartText = 70;

    private readonly Dictionary<string, string> stageLabels;
    private readonly Dictionary<string, string> stepLabels;
    private bool hasProgressLines;

    // How far the whole run is, from 0 to 100, or -1 while the kit hasn't said.
    public int Percent { get; private set; } = -1;

    private string stage;
    private string part;

    // How many parts the kit's build has, from its first part line. A "[n/m]" line with another
    // total comes from a tool inside a part, such as the compiler counting its files.
    private string partTotal;

    public RecompBuildProgress(Dictionary<string, string> stageLabels, Dictionary<string, string> stepLabels = null)
    {
        this.stageLabels = stageLabels;
        this.stepLabels = stepLabels ?? new Dictionary<string, string>();
    }

    // What the build is doing now, when this line changes it. Null for every other line.
    public string Read(string line)
    {
        Match stageMatch = StageLine.Match(line);

        if (stageMatch.Success)
        {
            string label = stageLabels.TryGetValue(stageMatch.Groups[3].Value, out string known) ? known.TrimEnd('.') : null;
            stage = $"Step {stageMatch.Groups[1].Value} of {stageMatch.Groups[2].Value}" + (label == null ? "." : $": {label}.");
            part = null;
            partTotal = null;
            return stage;
        }

        if (stage == null)
        {
            return null;
        }

        Match progressMatch = ProgressLine.Match(line);

        if (progressMatch.Success)
        {
            hasProgressLines = true;
            Percent = Math.Clamp(int.Parse(progressMatch.Groups[1].Value), Math.Max(Percent, 0), 100);
            part = stepLabels.TryGetValue(progressMatch.Groups[3].Value, out string step) ? step.TrimEnd('.') + "." : null;
            return stage + (part == null ? "" : " " + part);
        }

        if (hasProgressLines)
        {
            return null;
        }

        if (PercentLine.IsMatch(line))
        {
            return stage + (part == null ? " " : " " + part + " ") + line.TrimEnd('.') + ".";
        }

        Match partMatch = PartLine.Match(line);

        if (!partMatch.Success)
        {
            return null;
        }

        partTotal ??= partMatch.Groups[2].Value;

        if (partMatch.Groups[2].Value != partTotal)
        {
            return long.TryParse(partMatch.Groups[1].Value, out long done) && long.TryParse(partMatch.Groups[2].Value, out long total) && total > 0 && done <= total
                ? stage + (part == null ? " " : " " + part + " ") + $"{done * 100 / total} %."
                : null;
        }

        string text = partMatch.Groups[3].Value.Trim();

        // "done earlier" and the like follow a colon and say nothing about what happens now.
        int colon = text.IndexOf(": ", StringComparison.Ordinal);

        if (colon > 0)
        {
            text = text.Substring(0, colon);
        }

        if (text.Length > LongestPartText)
        {
            text = text.Substring(0, LongestPartText).TrimEnd() + "...";
        }

        part = $"Part {partMatch.Groups[1].Value} of {partMatch.Groups[2].Value}: {text}.";
        return stage + " " + part;
    }
}
