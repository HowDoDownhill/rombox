using System;
using Godot;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using FileAccess = Godot.FileAccess;
using DirAccess = Godot.DirAccess;

public interface IConfigurationUpdater
{
    bool CanHandle(string filePath);

    void UpdateValue(string filePath, string section, string key, string stringValue, object rawValue);
}

public class IniConfigurationUpdater : IConfigurationUpdater
{
    public bool CanHandle(string filePath)
    {
        return !filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
               !filePath.EndsWith(".bml", StringComparison.OrdinalIgnoreCase);
    }

    public string ReadValue(string configurationFilePath, string targetSection, string targetKey)
    {
        if (!System.IO.File.Exists(configurationFilePath))
        {
            return null;
        }

        bool isInsideTargetSection = false;

        foreach (string currentLine in System.IO.File.ReadAllLines(configurationFilePath))
        {
            string trimmedCurrentLine = currentLine.Trim();

            if (trimmedCurrentLine.StartsWith("[") && trimmedCurrentLine.EndsWith("]"))
            {
                string currentSection = trimmedCurrentLine.Substring(1, trimmedCurrentLine.Length - 2);
                isInsideTargetSection = (currentSection == targetSection);
                continue;
            }

            if (!isInsideTargetSection)
            {
                continue;
            }

            int separatorIndex = trimmedCurrentLine.IndexOf('=');

            if (separatorIndex > 0 && trimmedCurrentLine.Substring(0, separatorIndex).Trim() == targetKey)
            {
                return trimmedCurrentLine.Substring(separatorIndex + 1).Trim();
            }
        }

        return null;
    }

    public void UpdateValue(string configurationFilePath, string targetSection, string targetKey, string stringValue, object rawValue)
    {
        if (!System.IO.File.Exists(configurationFilePath))
        {
            // An emulator can keep some settings in a file it only writes on first exit, such as
            // Dolphin's GFX.ini. The file is started here when its folder is already in place.
            string configurationDirectory = Path.GetDirectoryName(configurationFilePath);

            if (string.IsNullOrEmpty(configurationDirectory) || !Directory.Exists(configurationDirectory))
            {
                return;
            }

            System.IO.File.WriteAllLines(configurationFilePath, new[] { $"[{targetSection}]", $"{targetKey} = {stringValue}" });
            return;
        }

        string[] configurationLines = System.IO.File.ReadAllLines(configurationFilePath);
        System.Collections.Generic.List<string> updatedConfigurationLines = new System.Collections.Generic.List<string>();
        bool isInsideTargetSection = false;
        bool hasUpdatedTargetKey = false;

        foreach (string currentLine in configurationLines)
        {
            string trimmedCurrentLine = currentLine.Trim();

            if (trimmedCurrentLine.StartsWith("[") && trimmedCurrentLine.EndsWith("]"))
            {
                if (isInsideTargetSection && !hasUpdatedTargetKey)
                {
                    updatedConfigurationLines.Add($"{targetKey} = {stringValue}");
                    hasUpdatedTargetKey = true;
                }

                string currentSection = trimmedCurrentLine.Substring(1, trimmedCurrentLine.Length - 2);
                isInsideTargetSection = (currentSection == targetSection);
                updatedConfigurationLines.Add(currentLine);
            }

            else if (isInsideTargetSection && !hasUpdatedTargetKey)
            {
                int equalsIndex = currentLine.IndexOf('=');

                if (equalsIndex != -1)
                {
                    string keyName = currentLine.Substring(0, equalsIndex).Trim();

                    if (keyName == targetKey)
                    {
                        updatedConfigurationLines.Add($"{keyName} = {stringValue}");
                        hasUpdatedTargetKey = true;
                    }

                    else
                    {
                        updatedConfigurationLines.Add(currentLine);
                    }
                }

                else
                {
                    updatedConfigurationLines.Add(currentLine);
                }
            }

            else
            {
                updatedConfigurationLines.Add(currentLine);
            }
        }

        if (isInsideTargetSection && !hasUpdatedTargetKey)
        {
            updatedConfigurationLines.Add($"{targetKey} = {stringValue}");
            hasUpdatedTargetKey = true;
        }

        else if (!hasUpdatedTargetKey)
        {
            updatedConfigurationLines.Add("");
            updatedConfigurationLines.Add($"[{targetSection}]");
            updatedConfigurationLines.Add($"{targetKey} = {stringValue}");
        }

        System.IO.File.WriteAllLines(configurationFilePath, updatedConfigurationLines);
    }
}

public class QtConfigurationUpdater : IConfigurationUpdater
{
    private readonly IniConfigurationUpdater iniUpdater = new IniConfigurationUpdater();

    public bool CanHandle(string filePath)
    {
        return Path.GetFileName(filePath).Equals("qt-config.ini", StringComparison.OrdinalIgnoreCase);
    }

    public void UpdateValue(string configurationFilePath, string targetSection, string targetKey, string stringValue, object rawValue)
    {
        iniUpdater.UpdateValue(configurationFilePath, targetSection, targetKey, stringValue, rawValue);
        iniUpdater.UpdateValue(configurationFilePath, targetSection, targetKey + "\\default", "false", "false");
    }
}

public class JsonConfigurationUpdater : IConfigurationUpdater
{
    public bool CanHandle(string filePath)
    {
        return filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    public void UpdateValue(string configurationFilePath, string targetSection, string targetKey, string stringValue, object rawValue)
    {
        string directory = Path.GetDirectoryName(configurationFilePath);

        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        JsonNode jsonNode = null;

        if (System.IO.File.Exists(configurationFilePath))
        {
            try
            {
                string json = System.IO.File.ReadAllText(configurationFilePath);
                jsonNode = JsonNode.Parse(json);
            }

            catch { }
        }

        if (jsonNode == null)
        {
            jsonNode = new JsonObject();
        }

        var jsonObject = jsonNode.AsObject();

        if (!jsonObject.ContainsKey(targetSection))
        {
            jsonObject[targetSection] = new JsonObject();
        }

        var sectionObject = jsonObject[targetSection].AsObject();

        if (rawValue is bool boolVal)
        {
            sectionObject[targetKey] = boolVal;
        }

        else if (rawValue is string strVal)
        {
            if (int.TryParse(strVal, out int intVal))
            {
                sectionObject[targetKey] = intVal;
            }

            else
            {
                sectionObject[targetKey] = strVal;
            }
        }

        else if (rawValue is JsonElement elem)
        {
            if (elem.ValueKind == JsonValueKind.True)
            {
                sectionObject[targetKey] = true;
            }

            else if (elem.ValueKind == JsonValueKind.False)
            {
                sectionObject[targetKey] = false;
            }

            else if (elem.ValueKind == JsonValueKind.String)
            {
                sectionObject[targetKey] = elem.GetString();
            }

            else if (elem.ValueKind == JsonValueKind.Number)
            {
                sectionObject[targetKey] = elem.GetDouble();
            }
        }

        else if (rawValue is JsonArray jsonArray)
        {
            sectionObject[targetKey] = jsonArray;
        }

        System.IO.File.WriteAllText(configurationFilePath, jsonObject.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}

public class BmlConfigurationUpdater : IConfigurationUpdater
{
    class BmlLine
    {
        public string Text;
        public int Indent;
        public string Key;
        public bool IsParsed;
    }

    public bool CanHandle(string filePath)
    {
        return filePath.EndsWith(".bml", StringComparison.OrdinalIgnoreCase);
    }

    public void UpdateValue(string configurationFilePath, string targetSection, string targetKey, string stringValue, object rawValue)
    {
        string[] lines = System.IO.File.Exists(configurationFilePath) ? System.IO.File.ReadAllLines(configurationFilePath) : new string[0];

        var parsedLines = new System.Collections.Generic.List<BmlLine>();

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                parsedLines.Add(new BmlLine { Text = line, IsParsed = false });
                continue;
            }

            int indent = 0;

            while (indent < line.Length && line[indent] == ' ')
            {
                indent++;
            }

            string content = line.Substring(indent);

            if (content.StartsWith("//"))
            {
                parsedLines.Add(new BmlLine { Text = line, IsParsed = false });
                continue;
            }

            int colonIndex = content.IndexOf(':');
            string key = colonIndex >= 0 ? content.Substring(0, colonIndex).TrimEnd() : content.TrimEnd();

            parsedLines.Add(new BmlLine { Text = line, Indent = indent, Key = key, IsParsed = true });
        }

        string[] sectionPath = string.IsNullOrEmpty(targetSection) ? new string[0] : targetSection.Split('/');

        int currentLineIndex = 0;
        int currentIndent = 0;
        int parentIndent = -1;

        for (int i = 0; i < sectionPath.Length; i++)
        {
            string expectedSection = sectionPath[i];
            bool found = false;

            for (int j = currentLineIndex; j < parsedLines.Count; j++)
            {
                var pl = parsedLines[j];

                if (!pl.IsParsed)
                {
                    continue;
                }

                if (pl.Indent <= parentIndent)
                {
                    break;
                }

                if (pl.Indent == currentIndent && pl.Key == expectedSection)
                {
                    found = true;
                    currentLineIndex = j + 1;
                    parentIndent = currentIndent;

                    int childIndent = currentIndent + 2;

                    for (int next = currentLineIndex; next < parsedLines.Count; next++)
                    {
                        if (parsedLines[next].IsParsed)
                        {
                            if (parsedLines[next].Indent > currentIndent)
                            {
                                childIndent = parsedLines[next].Indent;
                            }

                            break;
                        }
                    }

                    currentIndent = childIndent;
                    break;
                }
            }

            if (!found)
            {
                for (int k = i; k < sectionPath.Length; k++)
                {
                    int insertAt = FindInsertPosition(parsedLines, currentLineIndex, parentIndent);
                    parsedLines.Insert(insertAt, new BmlLine
                    {
                        Text = new string(' ', currentIndent) + sectionPath[k],
                        Indent = currentIndent,
                        Key = sectionPath[k],
                        IsParsed = true
                    });
                    currentLineIndex = insertAt + 1;
                    parentIndent = currentIndent;
                    currentIndent += 2;
                }

                break;
            }
        }

        bool keyFound = false;

        for (int j = currentLineIndex; j < parsedLines.Count; j++)
        {
            var pl = parsedLines[j];

            if (!pl.IsParsed)
            {
                continue;
            }

            if (pl.Indent <= parentIndent)
            {
                break;
            }

            if (pl.Indent == currentIndent && pl.Key == targetKey)
            {
                pl.Text = new string(' ', currentIndent) + targetKey + ": " + stringValue;
                keyFound = true;
                break;
            }
        }

        if (!keyFound)
        {
            int insertAt = FindInsertPosition(parsedLines, currentLineIndex, parentIndent);
            parsedLines.Insert(insertAt, new BmlLine
            {
                Text = new string(' ', currentIndent) + targetKey + ": " + stringValue,
                Indent = currentIndent,
                Key = targetKey,
                IsParsed = true
            });
        }

        var outputLines = new System.Collections.Generic.List<string>();

        foreach(var pl in parsedLines)
        {
            outputLines.Add(pl.Text);
        }

        string directory = Path.GetDirectoryName(configurationFilePath);

        if (!string.IsNullOrEmpty(directory) && !System.IO.Directory.Exists(directory))
        {
            System.IO.Directory.CreateDirectory(directory);
        }

        System.IO.File.WriteAllLines(configurationFilePath, outputLines);
    }

    private int FindInsertPosition(System.Collections.Generic.List<BmlLine> parsedLines, int startIndex, int parentIndent)
    {
        int insertAt = startIndex;

        for (int j = startIndex; j < parsedLines.Count; j++)
        {
            if (parsedLines[j].IsParsed && parsedLines[j].Indent <= parentIndent)
            {
                break;
            }

            insertAt = j + 1;
        }

        return insertAt;
    }
}

public class AndroidLaunchSpec
{
    [JsonPropertyName("activity")]
    public string Activity { get; set; }

    [JsonPropertyName("action")]
    public string Action { get; set; }

    [JsonPropertyName("game")]
    public string Game { get; set; }

    [JsonPropertyName("extras")]
    public Dictionary<string, string> Extras { get; set; }

    [JsonPropertyName("restart_task")]
    public bool RestartTask { get; set; }

    public const string DocumentGame = "document";
    public const string ExtraGamePrefix = "extra:";
    public const string DocumentExtraGamePrefix = "document_extra:";

    public bool PassesGameAsDocument => Game == DocumentGame || (Game?.StartsWith(DocumentExtraGamePrefix) ?? false);
}

public class EmulatorMeta
{
    private string desktopName;

    [JsonPropertyName("name")]
    public string Name
    {
        get => AndroidApps.IsAvailable && !string.IsNullOrEmpty(AndroidName) ? AndroidName : desktopName;
        set => desktopName = value;
    }

    [JsonPropertyName("android_name")]
    public string AndroidName { get; set; }

    [JsonPropertyName("executable_name")]
    public Dictionary<string, string> ExecutableName { get; set; }

    [JsonPropertyName("executable_regex")]
    public Dictionary<string, string> ExecutableRegex { get; set; }

    [JsonPropertyName("android_package")]
    public string AndroidPackage { get; set; }

    [JsonPropertyName("android_play_store")]
    public bool AndroidPlayStore { get; set; }

    [JsonPropertyName("android_alternate_packages")]
    public List<string> AndroidAlternatePackages { get; set; }


    [JsonPropertyName("android_exit_hint")]
    public string AndroidExitHint { get; set; }

    [JsonPropertyName("android_needs_direct_build")]
    public bool AndroidNeedsDirectBuild { get; set; }

    [JsonPropertyName("core_display_names")]
    public Dictionary<string, string> CoreDisplayNames { get; set; }

    [JsonPropertyName("android_launch")]
    public AndroidLaunchSpec AndroidLaunch { get; set; }

    [JsonPropertyName("android_core_aliases")]
    public Dictionary<string, string> AndroidCoreAliases { get; set; }

    [JsonPropertyName("emulator_dir_name")]
    public Dictionary<string, string> EmulatorDirName { get; set; }

    [JsonPropertyName("emulator_bios_path")]
    public Dictionary<string, string> EmulatorBiosPath { get; set; }

    [JsonPropertyName("emulator_bios_include")]
    public List<string> EmulatorBiosInclude { get; set; }

    // File name patterns, such as keys.txt. A matching file is copied into the emulator again
    // whenever the copy in the system's BIOS folder differs from the one the emulator has. Use it
    // for a file the emulator writes a placeholder for, or one that gains content over time.
    [JsonPropertyName("emulator_bios_refresh")]
    public List<string> EmulatorBiosRefresh { get; set; }

    // A folder inside emulator_bios_path per system slug, for an emulator that looks for one system's
    // BIOS files in a folder of their own, such as RetroArch's NeoCD core in system/neocd.
    [JsonPropertyName("emulator_bios_subfolder")]
    public Dictionary<string, string> EmulatorBiosSubfolder { get; set; }

    public string ResolveBiosSubfolder(string systemSlug)
    {
        return EmulatorBiosSubfolder != null && !string.IsNullOrEmpty(systemSlug) && EmulatorBiosSubfolder.TryGetValue(systemSlug, out string subfolder)
            ? subfolder
            : null;
    }

    // A file name, such as xboxdash.xbe, or a pattern, such as *.nca. A zip in the system's
    // firmware folder that holds a matching file is unpacked into emulator_bios_path, folders
    // included.
    [JsonPropertyName("emulator_bios_archive")]
    public string EmulatorBiosArchive { get; set; }

    // More zips of the same kind, each with a folder of its own to unpack into, as Eden keeps
    // firmware apart from its keys.
    [JsonPropertyName("emulator_bios_archives")]
    public List<BiosArchiveSpec> EmulatorBiosArchives { get; set; }

    // True for an emulator whose default_config files are a starting point the player changes
    // inside the emulator. A file already in the install is kept when the emulator is updated.
    [JsonPropertyName("default_config_keeps_existing")]
    public bool DefaultConfigKeepsExisting { get; set; }

    [JsonPropertyName("game_folder_config")]
    public GameFolderConfigSpec GameFolderConfig { get; set; }

    public static bool MatchesFilePattern(string fileName, string filePattern)
    {
        string expression = "^" + System.Text.RegularExpressions.Regex.Escape(filePattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(fileName ?? "", expression, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    [JsonPropertyName("relative_save_path")]
    public Dictionary<string, JsonElement> RelativeSavePath { get; set; }

    [JsonPropertyName("preserve_on_reinstall")]
    public List<string> PreserveOnReinstall { get; set; }

    [JsonPropertyName("sync_include")]
    public List<string> SyncInclude { get; set; }

    [JsonPropertyName("sync_save_path")]
    public Dictionary<string, JsonElement> SyncSavePath { get; set; }

    public List<string> GetSyncSavePatterns(string systemSlug)
    {
        return ReadPathsForSystem(SyncSavePath, systemSlug);
    }

    public List<string> GetSaveRelativePathsForSystem(string systemSlug)
    {
        return ReadPathsForSystem(RelativeSavePath, systemSlug);
    }

    private static List<string> ReadPathsForSystem(Dictionary<string, JsonElement> pathsBySystem, string systemSlug)
    {
        if (pathsBySystem == null
            || (!pathsBySystem.TryGetValue(systemSlug ?? "", out JsonElement pathElement) && !pathsBySystem.TryGetValue("default", out pathElement)))
        {
            return new List<string>();
        }

        return ReadPathList(pathElement);
    }

    private static List<string> ReadPathList(JsonElement pathElement)
    {
        var paths = new List<string>();
        pathElement = ScopeToCurrentOperatingSystem(pathElement);

        if (pathElement.ValueKind == JsonValueKind.String)
        {
            paths.Add(pathElement.GetString());
        }

        else if (pathElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var pathArrayElement in pathElement.EnumerateArray())
            {
                if (pathArrayElement.ValueKind == JsonValueKind.String)
                {
                    paths.Add(pathArrayElement.GetString());
                }
            }
        }

        return paths;
    }

    private static JsonElement ScopeToCurrentOperatingSystem(JsonElement pathElement)
    {
        if (pathElement.ValueKind == JsonValueKind.Object
            && (pathElement.TryGetProperty(HostPlatform.OperatingSystemKey, out JsonElement operatingSystemValue)
                || pathElement.TryGetProperty("default", out operatingSystemValue)))
        {
            return operatingSystemValue;
        }

        return pathElement;
    }


    [JsonPropertyName("launch_args_with_game")]
    public string LaunchArgsWithGame { get; set; }

    [JsonPropertyName("launch_args_without_game")]
    public string LaunchArgsWithoutGame { get; set; }

    [JsonPropertyName("lan")]
    public EmulatorLan Lan { get; set; }

    [JsonPropertyName("launch_env")]
    public Dictionary<string, Dictionary<string, string>> LaunchEnv { get; set; }

    // A Windows build that Linux starts through the Proton Steam installed. Its prefix lives in
    // the emulator's folder, and paths in its launch arguments are given as Windows paths.
    [JsonPropertyName("run_through_proton")]
    public bool RunThroughProton { get; set; }

    public bool RunsThroughProtonHere => RunThroughProton && OperatingSystem.IsLinux();

    public const string ProtonPrefixFolderName = "proton_prefix";

    // Another emulator whose saves this one uses, such as a second build of the same emulator.
    // Both keep their saves in that emulator's folder of the save store and tag them with its name on RomM.
    [JsonPropertyName("shares_saves_with")]
    public string SharesSavesWith { get; set; }

    public string SaveOwnerName(string emulatorName)
    {
        return string.IsNullOrEmpty(SharesSavesWith) ? emulatorName : SharesSavesWith;
    }

    // How RomM's save converter reaches this emulator, per system, where the emulator's name alone
    // doesn't say it.
    [JsonPropertyName("converted_saves")]
    public Dictionary<string, ConvertedSaveRule> ConvertedSaves { get; set; }

    public class ConvertedSaveRule
    {
        // RomM's layout id, and the options to ask for with it.
        [JsonPropertyName("layout")]
        public string Layout { get; set; }

        [JsonPropertyName("options")]
        public Dictionary<string, string> Options { get; set; }

        // The name this emulator opens the one file by, with {game_id}. RomM's own name without it.
        [JsonPropertyName("file_name")]
        public string FileName { get; set; }
    }

    // The value GillCube writes for one of the emulator's settings at every start. Null for a setting
    // the player chooses, or one GillCube leaves alone.
    public string FixedSettingValue(string configKey)
    {
        string operatingSystem = OS.GetName().ToLower();
        return SettingsFields?.Find(field => field.Type == "hidden" && field.AppliesTo(operatingSystem) && field.ResolveConfigKey(operatingSystem) == configKey)?.DefaultValueString;
    }

    // Xenia: before each launch, make sure a profile exists and is signed in, so the game starts
    // without asking for one and its saves have a known folder.
    [JsonPropertyName("xenia_profile")]
    public bool XeniaProfile { get; set; }

    [JsonPropertyName("firmware_install")]
    public FirmwareInstallSpec FirmwareInstall { get; set; }

    [JsonPropertyName("firmware_file_config")]
    public FirmwareFileConfigSpec FirmwareFileConfig { get; set; }

    [JsonPropertyName("system_flags")]
    public Dictionary<string, JsonElement> SystemFlags { get; set; }

    [JsonPropertyName("system_cores")]
    public Dictionary<string, List<string>> SystemCores { get; set; }

    [JsonPropertyName("core_launch_arg")]
    public string CoreLaunchArg { get; set; }

    [JsonPropertyName("core_directory")]
    public JsonElement CoreDirectory { get; set; }

    [JsonPropertyName("core_file_name")]
    public JsonElement CoreFileName { get; set; }

    [JsonPropertyName("core_download_url")]
    public JsonElement CoreDownloadUrl { get; set; }

    public string ResolveSaveDirectoryForSystem(string systemSlug)
    {
        return GetSaveRelativePathsForSystem(systemSlug).FirstOrDefault();
    }

    [JsonPropertyName("android_system_cores")]
    public Dictionary<string, List<string>> AndroidSystemCores { get; set; }

    public List<string> GetSelectableCores(string systemSlug)
    {
        if (AndroidApps.IsAvailable && AndroidSystemCores != null && !string.IsNullOrEmpty(systemSlug) && AndroidSystemCores.TryGetValue(systemSlug, out var androidCores))
        {
            return androidCores;
        }

        if (SystemCores != null && !string.IsNullOrEmpty(systemSlug) && SystemCores.TryGetValue(systemSlug, out var selectableCores))
        {
            return selectableCores;
        }

        return new List<string>();
    }

    public string ResolveCoreRelativePath(string coreName, string operatingSystem)
    {
        string coreFileNameTemplate = EmulatorSettingField.ResolveOsScopedValue(CoreFileName, operatingSystem);

        if (string.IsNullOrEmpty(coreFileNameTemplate) || string.IsNullOrEmpty(coreName))
        {
            return null;
        }

        string coreFileName = coreFileNameTemplate.Replace("{core}", coreName);
        string coreDirectory = EmulatorSettingField.ResolveOsScopedValue(CoreDirectory, operatingSystem);

        return string.IsNullOrEmpty(coreDirectory) ? coreFileName : coreDirectory + "/" + coreFileName;
    }

    public string ResolveCoreDownloadUrl(string coreName, string operatingSystem)
    {
        string coreDownloadUrlTemplate = EmulatorSettingField.ResolveOsScopedValue(CoreDownloadUrl, operatingSystem);

        if (string.IsNullOrEmpty(coreDownloadUrlTemplate) || string.IsNullOrEmpty(coreName))
        {
            return null;
        }

        return HostPlatform.ApplyArchitecture(coreDownloadUrlTemplate.Replace("{core}", coreName));
    }

    public string ResolveCoreLaunchArgument(string coreName, string operatingSystem)
    {
        string coreRelativePath = ResolveCoreRelativePath(coreName, operatingSystem);

        return string.IsNullOrEmpty(CoreLaunchArg) || coreRelativePath == null
            ? null
            : CoreLaunchArg.Replace("{core_path}", coreRelativePath);
    }

    [JsonPropertyName("install_recipe")]
    public Dictionary<string, InstallRecipe> InstallRecipe { get; set; }

    [JsonPropertyName("settings_fields")]
    public List<EmulatorSettingField> SettingsFields { get; set; }

    [JsonPropertyName("controller_config")]
    public ControllerConfig ControllerConfig { get; set; }

    [JsonPropertyName("controller_commands")]
    public ControllerCommands ControllerCommands { get; set; }

    [JsonPropertyName("netplay")]
    public NetplayConfig Netplay { get; set; }

    public bool SupportsNetplayForSystem(string systemSlug)
    {
        return Netplay != null && Netplay.SupportsSystem(systemSlug);
    }

    public List<string> GetSaveRelativePaths()
    {
        var savePaths = new List<string>();

        if (RelativeSavePath == null)
        {
            return savePaths;
        }

        foreach (var savePathEntry in RelativeSavePath.Values)
        {
            savePaths.AddRange(ReadPathList(savePathEntry));
        }

        return savePaths;
    }

    public static bool IsEmulatorInternalSaveItem(string saveItemName)
    {
        return !string.IsNullOrEmpty(saveItemName) && saveItemName.StartsWith(".");
    }

    public bool ShouldSyncSaveItem(string saveItemName)
    {
        if (IsEmulatorInternalSaveItem(saveItemName))
        {
            return false;
        }

        if (SyncInclude == null)
        {
            return true;
        }

        foreach (string includePattern in SyncInclude)
        {
            string escapedPattern = "^" + System.Text.RegularExpressions.Regex.Escape(includePattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";

            if (System.Text.RegularExpressions.Regex.IsMatch(saveItemName ?? "", escapedPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public List<string> GetPreservePaths()
    {
        var preservePaths = GetSaveRelativePaths();

        if (PreserveOnReinstall != null)
        {
            foreach (var preservePath in PreserveOnReinstall)
            {
                if (!string.IsNullOrEmpty(preservePath))
                {
                    preservePaths.Add(preservePath);
                }
            }
        }

        return preservePaths;
    }
}

public class EmulatorSettingField
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("label")]
    public string Label { get; set; }

    [JsonPropertyName("category")]
    public string Category { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; }

    [JsonPropertyName("launch_arg_true")]
    public string LaunchArgTrue { get; set; }

    [JsonPropertyName("launch_arg_false")]
    public string LaunchArgFalse { get; set; }

    [JsonPropertyName("launch_arg_format")]
    public string LaunchArgFormat { get; set; }

    [JsonPropertyName("config_file_relative_path")]
    public JsonElement ConfigFileRelativePath { get; set; }

    [JsonPropertyName("config_section")]
    public JsonElement ConfigSection { get; set; }

    [JsonPropertyName("config_key")]
    public JsonElement ConfigKey { get; set; }

    [JsonPropertyName("options")]
    public Dictionary<string, string> Options { get; set; }

    [JsonPropertyName("default_value_bool")]
    public bool DefaultValueBool { get; set; }

    [JsonPropertyName("default_value_string")]
    public string DefaultValueString { get; set; }

    [JsonPropertyName("apply_on_launch")]
    public bool ApplyOnLaunch { get; set; }

    // Start the config file, and its folder, when it is missing, such as a RetroArch core's options
    // file before that core has ever run.
    [JsonPropertyName("create_missing_file")]
    public bool CreateMissingFile { get; set; }

    [JsonPropertyName("operating_systems")]
    public List<string> OperatingSystems { get; set; }

    public bool AppliesTo(string operatingSystem) => OperatingSystems == null || OperatingSystems.Count == 0
        ? operatingSystem != "android"
        : OperatingSystems.Contains(operatingSystem);

    private const string HomeMacro = "{home}";

    // {home} is the user's home folder, for an emulator that keeps a file there whatever its install folder.
    public string ResolveConfigFileRelativePath(string operatingSystem)
    {
        string configFileRelativePath = ResolveOsScopedValue(ConfigFileRelativePath, operatingSystem);

        return configFileRelativePath != null && configFileRelativePath.Contains(HomeMacro)
            ? configFileRelativePath.Replace(HomeMacro, System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile))
            : configFileRelativePath;
    }

    public string ResolveConfigSection(string operatingSystem) => ResolveOsScopedValue(ConfigSection, operatingSystem);

    public string ResolveConfigKey(string operatingSystem) => ResolveOsScopedValue(ConfigKey, operatingSystem);

    public static string ResolveOsScopedValue(JsonElement fieldValue, string operatingSystem)
    {
        if (fieldValue.ValueKind == JsonValueKind.String)
        {
            return fieldValue.GetString();
        }

        if (fieldValue.ValueKind == JsonValueKind.Object
            && (fieldValue.TryGetProperty(operatingSystem, out JsonElement osScopedValue) || fieldValue.TryGetProperty("default", out osScopedValue))
            && osScopedValue.ValueKind == JsonValueKind.String)
        {
            return osScopedValue.GetString();
        }

        return null;
    }
}

// An emulator that unpacks firmware into its own folder with a command of its own, as RPCS3 does
// with PS3UPDAT.PUP. The command runs once, before a launch, while the marker file is missing.
// An emulator that carries its console's network itself, so games with a LAN mode, such as system
// link, can be played over a LanTunnel.
public class EmulatorLan
{
    // Added to the launch arguments for a LAN game only. {lan:port} is the emulator's own UDP port,
    // {lan:peers} the other players as address:port, and {lan:nobody} an address no player has,
    // for what would go to the real network. {lan:kai} is where XLink Kai answers, and {lan:console}
    // a console network address of this player's own. {lan:server} is where the host's server is reached
    // from here, {lan:hosts} is True for the host, {lan:name} the player's name in letters and digits,
    // and {lan:config} the file with the lines below.
    [JsonPropertyName("args")]
    public string Args { get; set; }

    // The emulator plays through the XLink Kai program. GillCube stands in for it.
    [JsonPropertyName("uses_kai")]
    public bool UsesKai { get; set; }

    // TCP ports of a server that runs with the host's game. The guests' games reach it at {lan:server}.
    [JsonPropertyName("server_ports")]
    public List<int> ServerPorts { get; set; }

    // Settings for this game only, written to a file of their own next to the emulator.
    [JsonPropertyName("config")]
    public List<string> Config { get; set; }

    // The first version of the emulator that can do this.
    [JsonPropertyName("min_version")]
    public string MinVersion { get; set; }

    // The games that have a LAN mode, by the start of their name. Without it every game is offered.
    [JsonPropertyName("games")]
    public List<string> Games { get; set; }

    public bool Has(Game game) => Games == null || (game?.Name != null && Games.Any(name => game.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)));

    // The UDP port the other players are reached at. An emulator with server ports needs none.
    [JsonPropertyName("port")]
    public int Port { get; set; }

    [JsonPropertyName("max_players")]
    public int MaxPlayers { get; set; } = LanTunnel.MaxPlayers;

    // The same on every PC whose emulator can play with the others.
    [JsonPropertyName("match")]
    public string Match { get; set; }

    // What the console's games call their LAN mode.
    [JsonPropertyName("menu")]
    public string Menu { get; set; }

    // Emulators that find their port taken use the next ones, so copies on one PC stay this far apart.
    private const int PortsPerCopy = 16;

    private const string ConfigFileName = "rombox-lan.ini";
    private const int MaxNameLength = 16;

    public string FillArguments(LanTunnel tunnel, string emulatorDirectory, string playerName)
    {
        string configPath = Path.Combine(emulatorDirectory, ConfigFileName);

        if (Config != null)
        {
            File.WriteAllLines(configPath, Config.Select(line => Fill(line, tunnel, playerName)));
        }

        return Fill(Args, tunnel, playerName).Replace("{lan:config}", configPath);
    }

    private static string NameFor(string playerName, int number)
    {
        string name = new((playerName ?? "").Where(char.IsAsciiLetterOrDigit).Take(MaxNameLength).ToArray());
        return name.Length < 3 ? $"Player{number}" : name;
    }

    private string Fill(string text, LanTunnel tunnel, string playerName)
    {
        return text
            .Replace("{lan:port}", (Port + (PortsPerCopy * (tunnel.Subnet + 1))).ToString())
            .Replace("{lan:peers}", string.Join(",", tunnel.OtherAddresses.Select(address => $"{address}:{Port}")))
            .Replace("{lan:nobody}", tunnel.UnusedAddress)
            .Replace("{lan:kai}", tunnel.UnusedAddress)
            .Replace("{lan:server}", tunnel.IsHost ? "127.0.0.1" : tunnel.HostAddress)
            .Replace("{lan:hosts}", tunnel.IsHost ? "True" : "False")
            .Replace("{lan:name}", NameFor(playerName, tunnel.LocalNumber))
            .Replace("{lan:console}", $"00:09:bf:4d:{tunnel.Subnet:x2}:{tunnel.LocalNumber:x2}");
    }
}

public class FirmwareInstallSpec
{
    [JsonPropertyName("args")]
    public string Args { get; set; }

    [JsonPropertyName("installed_marker")]
    public JsonElement InstalledMarker { get; set; }

    [JsonPropertyName("file_pattern")]
    public string FilePattern { get; set; }
}

// For an emulator whose config names its firmware files by full path. Before each launch every
// entry writes one path: `value` with {emulator_dir} filled in, or the first file in the
// emulator's BIOS folder that matches `file_pattern` and, when given, one of `size_bytes`.
public class FirmwareFileConfigSpec
{
    [JsonPropertyName("config_file_relative_path")]
    public string ConfigFileRelativePath { get; set; }

    [JsonPropertyName("entries")]
    public List<FirmwareFileConfigEntry> Entries { get; set; }
}

public class FirmwareFileConfigEntry
{
    [JsonPropertyName("config_section")]
    public string ConfigSection { get; set; }

    [JsonPropertyName("config_key")]
    public string ConfigKey { get; set; }

    [JsonPropertyName("value")]
    public string Value { get; set; }

    [JsonPropertyName("file_pattern")]
    public string FilePattern { get; set; }

    [JsonPropertyName("size_bytes")]
    public List<long> SizeBytes { get; set; }
}

// A zip in the system's firmware folder that holds a file matching file, a name or a pattern such
// as *.nca. It is unpacked into path, a folder inside the install per operating system.
public class BiosArchiveSpec
{
    [JsonPropertyName("file")]
    public string File { get; set; }

    [JsonPropertyName("path")]
    public Dictionary<string, string> Path { get; set; }
}

// Settings an emulator needs to find the files beside a game, written before each game starts.
// A game with a folder of its own gets with_folder, where {game_folder} is that folder. Any other
// game gets without_folder. Each is a set of keys and values for config_section.
public class GameFolderConfigSpec
{
    [JsonPropertyName("config_file_relative_path")]
    public JsonElement ConfigFileRelativePath { get; set; }

    [JsonPropertyName("config_section")]
    public string ConfigSection { get; set; }

    [JsonPropertyName("with_folder")]
    public Dictionary<string, string> WithFolder { get; set; }

    [JsonPropertyName("without_folder")]
    public Dictionary<string, string> WithoutFolder { get; set; }
}

public class InstallRecipe
{
    [JsonPropertyName("type")]
    public string Type { get; set; }

    // The server a forgejo_release recipe reads, such as git.example.org.
    [JsonPropertyName("host")]
    public string Host { get; set; }

    [JsonPropertyName("url")]
    public string Url { get; set; }

    [JsonPropertyName("repo")]
    public string Repo { get; set; }

    [JsonPropertyName("asset_regex")]
    public string AssetRegex { get; set; }

    [JsonPropertyName("extract")]
    public bool Extract { get; set; } = true;

    [JsonPropertyName("extract_folder_regex")]
    public string ExtractFolderRegex { get; set; }

    [JsonPropertyName("latest_release_only")]
    public bool LatestReleaseOnly { get; set; }

    [JsonPropertyName("list_url")]
    public string ListUrl { get; set; }

    [JsonPropertyName("link_regex")]
    public string LinkRegex { get; set; }

    [JsonPropertyName("version_regex")]
    public string VersionRegex { get; set; }

    [JsonPropertyName("url_template")]
    public string UrlTemplate { get; set; }

    [JsonPropertyName("tag_regex")]
    public string TagRegex { get; set; }

    [JsonPropertyName("extra_downloads")]
    public List<ExtraDownload> ExtraDownloads { get; set; }
}

public class NetplayConfig
{
    [JsonPropertyName("transport")]
    public string Transport { get; set; } = "launch_args";

    [JsonPropertyName("host_args")]
    public string HostArgs { get; set; }

    [JsonPropertyName("join_args")]
    public string JoinArgs { get; set; }

    [JsonPropertyName("max_players")]
    public int MaxPlayers { get; set; } = 2;

    [JsonPropertyName("default_port")]
    public int DefaultPort { get; set; }

    [JsonPropertyName("requires_identical_rom")]
    public bool RequiresIdenticalRom { get; set; } = true;

    [JsonPropertyName("unsupported_systems")]
    public List<string> UnsupportedSystems { get; set; }

    public bool SupportsSystem(string systemSlug)
    {
        if (string.IsNullOrEmpty(HostArgs) || string.IsNullOrEmpty(JoinArgs))
        {
            return false;
        }

        if (UnsupportedSystems == null || string.IsNullOrEmpty(systemSlug))
        {
            return true;
        }

        return !UnsupportedSystems.Any(unsupportedSlug => string.Equals(unsupportedSlug, systemSlug, StringComparison.OrdinalIgnoreCase));
    }
}

public class ExtraDownload
{
    [JsonPropertyName("url")]
    public string Url { get; set; }

    [JsonPropertyName("destination")]
    public string Destination { get; set; }

    [JsonPropertyName("extract")]
    public bool Extract { get; set; } = true;

    [JsonPropertyName("extract_folder_regex")]
    public string ExtractFolderRegex { get; set; }

    // The file is fetched once. A copy already in place is left alone, such as a disk image that holds saves.
    [JsonPropertyName("keep_existing")]
    public bool KeepExisting { get; set; }
}

public class ReleaseOption
{
    public string VersionLabel { get; set; }

    public string AssetName { get; set; }

    public string DownloadUrl { get; set; }

    public string PublishedDate { get; set; }
}

public class ControllerConfig
{
    [JsonPropertyName("max_controllers")]
    public int MaxControllers { get; set; }

    [JsonPropertyName("config_file_relative_path")]
    public JsonElement ConfigFileRelativePath { get; set; }

    public string ResolveConfigFileRelativePath(string operatingSystem) => EmulatorSettingField.ResolveOsScopedValue(ConfigFileRelativePath, operatingSystem);

    public List<ControllerSection> SectionsFor(string operatingSystem) => (ControllerSections ?? new List<ControllerSection>()).Where(section => section.AppliesTo(operatingSystem)).ToList();

    [JsonPropertyName("format")]
    public string Format { get; set; }

    [JsonPropertyName("platform_layout")]
    public Dictionary<string, string> PlatformLayout { get; set; }

    [JsonPropertyName("sdl_string_map")]
    public Dictionary<string, string> SdlStringMap { get; set; }

    [JsonPropertyName("controller_sections")]
    public List<ControllerSection> ControllerSections { get; set; }

    [JsonPropertyName("sdl_enumeration")]
    public string SdlEnumeration { get; set; }

    [JsonPropertyName("remove_section_patterns")]
    public List<string> RemoveSectionPatterns { get; set; }

    [JsonPropertyName("assignment_key_path")]
    public string AssignmentKeyPath { get; set; }

    [JsonPropertyName("assignment_template")]
    public string AssignmentTemplate { get; set; }

    [JsonPropertyName("enabled_key_path")]
    public string EnabledKeyPath { get; set; }

    [JsonPropertyName("port_layouts")]
    public PortLayouts PortLayouts { get; set; }

    [JsonIgnore]
    public PortLayout ActivePortLayout { get; set; }

    public int RemappablePlayerCount => Math.Min(InputLayer.MaximumPlayers, Math.Max(Math.Max(MaxControllers, 1), PortLayouts?.Layouts?.Values.Max(layout => layout.Ports?.Count ?? 0) ?? 0));

    public int PortCount => ActivePortLayout?.Ports != null && ActivePortLayout.Ports.Count > 0 ? ActivePortLayout.Ports.Count : MaxControllers;

    public int ResolvePortNumber(ControllerSection controllerSection, int playerIndex)
    {
        return ActivePortLayout?.Ports != null && playerIndex < ActivePortLayout.Ports.Count
            ? ActivePortLayout.Ports[playerIndex]
            : controllerSection.PortStart + playerIndex;
    }
}

public class PortLayouts
{
    [JsonPropertyName("setting_id")]
    public string SettingId { get; set; }

    [JsonPropertyName("layouts")]
    public Dictionary<string, PortLayout> Layouts { get; set; }
}

public class PortLayout
{
    [JsonPropertyName("ports")]
    public List<int> Ports { get; set; }

    [JsonPropertyName("config_values")]
    public Dictionary<string, string> ConfigValues { get; set; }
}

public class ControllerSection
{
    [JsonPropertyName("section_template")]
    public string SectionTemplate { get; set; }

    [JsonPropertyName("port_start")]
    public int PortStart { get; set; }

    [JsonPropertyName("device_key")]
    public string DeviceKey { get; set; }

    [JsonPropertyName("device_template")]
    public string DeviceTemplate { get; set; }

    [JsonPropertyName("device_disconnected")]
    public string DeviceDisconnected { get; set; }

    [JsonPropertyName("device_binding_pattern")]
    public string DeviceBindingPattern { get; set; }

    [JsonPropertyName("device_binding_template")]
    public string DeviceBindingTemplate { get; set; }

    [JsonPropertyName("binding_key_prefix_template")]
    public string BindingKeyPrefixTemplate { get; set; }

    [JsonPropertyName("type_key")]
    public string TypeKey { get; set; }

    [JsonPropertyName("type_connected")]
    public string TypeConnected { get; set; }

    [JsonPropertyName("type_disconnected")]
    public string TypeDisconnected { get; set; }

    [JsonPropertyName("mappings")]
    public Dictionary<string, string> Mappings { get; set; }

    [JsonPropertyName("static_values")]
    public Dictionary<string, string> StaticValues { get; set; }

    [JsonPropertyName("other_devices")]
    public bool OtherDevices { get; set; }

    [JsonPropertyName("config_file_relative_path")]
    public string ConfigFileRelativePath { get; set; }

    [JsonPropertyName("bindings_from_section")]
    public string BindingsFromSection { get; set; }

    [JsonPropertyName("binding_value_replacements")]
    public Dictionary<string, string> BindingValueReplacements { get; set; }

    [JsonPropertyName("platforms")]
    public List<string> Platforms { get; set; }

    public bool AppliesTo(string operatingSystem) => Platforms == null ? operatingSystem == "windows" : Platforms.Contains(operatingSystem);
}

public partial class EmulatorManager : Node
{
    [Signal]
    public delegate void EmulatorInstallationCompletedEventHandler(string emulatorName, bool wasSuccessful);

    [Signal]
    public delegate void EmulatorLaunchStateChangedEventHandler();

    private string emulatorMapFilePath;
    private string executableMapFilePath;

    private Dictionary<string, List<string>> systemToEmulatorMap = new Dictionary<string, List<string>>();
    private readonly HashSet<string> installingEmulators = new HashSet<string>();
    private Process activeEmulatorProcess = null;
    private Game activeGame = null;

    // The running port's or PC game's game. activeGame stays null for those, so the emulator save sync leaves them alone.
    private Game activePortOrPcGame = null;

    // The running recomp's game, for the upload when it ends. Null when its saves don't sync.
    private Game activeRecompSaveGame = null;

    private void DiscardRecompSaveSession(Game saveGame)
    {
        if (saveGame != null)
        {
            appInstance.saveSyncManager.DiscardRecompSession(saveGame.SaveRecompId);
        }
    }
    private bool activeSessionIsRecomp;
    private bool activeSessionIsPcGame;
    private bool activeSessionRunsThroughProton;
    private DateTime activeSessionStart;

    private AppInstance appInstance;
    private ControllerManager controllerManager;

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        appInstance.emulatorManager = this;
        controllerManager = GetNode<ControllerManager>("/root/ControllerManager");

        InitializeFilePaths();
        LoadOrGenerateEmulatorMap();
        LinkInstalledEmulatorSaveDirectoriesIntoStore();
    }

    private void LinkInstalledEmulatorSaveDirectoriesIntoStore()
    {
        if (!Directory.Exists(appInstance.configManager.InstallScriptsPath))
        {
            return;
        }

        string currentOperatingSystem = OS.GetName().ToLower();

        foreach (string recipeDirectoryPath in Directory.GetDirectories(appInstance.configManager.InstallScriptsPath))
        {
            string emulatorName = new DirectoryInfo(recipeDirectoryPath).Name;

            if (!IsEmulatorInstalled(emulatorName))
            {
                continue;
            }

            SaveStore.LinkEmulatorSaveDirectories(appInstance, emulatorName, LoadEmulatorMetadataFromDisk(emulatorName), currentOperatingSystem, null);
        }
    }

    private const double EmulatorLivenessCheckSeconds = 1.0;
    private const double EmulatorLivenessGraceSeconds = 15.0;
    private const int LinuxProcessNameLength = 15;

    private double secondsSinceEmulatorLaunch;
    private double secondsSinceEmulatorLivenessCheck;

    public override void _Process(double delta)
    {
        ServeBuildQueue();

        if (activeEmulatorProcess == null || !HasActiveEmulatorExited(delta) || IsRecompRelaunching(delta) || IsLauncherSessionGoingOn())
        {
            return;
        }

        DateTime sessionEnd = DateTime.UtcNow;
        GD.Print(activeGame != null
            ? $"[Emulator] session ended for {activeGame.Name} after {(sessionEnd - activeSessionStart).TotalSeconds:0}s."
            : activeSessionIsRecomp ? "[Recomps] the port closed." : activeSessionIsPcGame ? "[PC] the game closed." : "[Emulator] session ended (launched without a game).");

        bool joinedSomeoneElsesSession = appInstance.netplayManager?.Role == NetplayRole.Join;

        if (joinedSomeoneElsesSession)
        {
            GD.Print($"[Netplay] not uploading a save for {activeGame?.Name}: this machine joined another player's session, so the progress is the host's.");
            appInstance.saveSyncManager?.DiscardSession();
        }

        else if (appInstance.saveSyncManager != null && activeGame != null)
        {
            _ = appInstance.saveSyncManager.SyncAfterExit(activeGame, activeSessionStart, sessionEnd);
        }

        else if (appInstance.saveSyncManager != null && activeRecompSaveGame != null)
        {
            _ = appInstance.saveSyncManager.SyncAfterExit(activeRecompSaveGame, activeSessionStart, sessionEnd);
        }

        // A recomp that closed with an error it explains says so on the screen.
        if (activeSessionIsRecomp && activeRecompExitMessages != null && activeEmulatorProcess.HasExited)
        {
            try
            {
                int exitCode = activeEmulatorProcess.ExitCode;

                if (exitCode != 0 && activeRecompExitMessages.TryGetValue(exitCode, out string exitMessage))
                {
                    GD.PrintErr($"[Recomps] the recomp closed with code {exitCode}: {exitMessage}");
                    LastRecompStartFailure = exitMessage;
                }
            }

            catch (InvalidOperationException) { }
        }

        activeRecompExitMessages = null;
        activeRecompRelaunchPrograms = null;
        activeLauncherFolder = null;
        launcherSearch = null;
        ActiveRecompId = null;
        CloseLingeringLauncherProcess(activeEmulatorProcess);

        activeEmulatorProcess = null;
        activeGame = null;
        activePortOrPcGame = null;
        activeRecompSaveGame = null;
        activeSessionIsRecomp = false;
        activeSessionIsPcGame = false;
        activeSessionRunsThroughProton = false;
        SetFrontendBackgrounded(false);
        appInstance.inputLayer?.EndSession();
        appInstance.netplayManager?.EndSession();

        bool lobbyStillOpen = appInstance.netplayLobby != null && appInstance.netplayLobby.IsInLobby;

        if (!lobbyStillOpen)
        {
            appInstance.netplayPortMapper?.ReleasePorts();
        }

        EmitSignal(SignalName.EmulatorLaunchStateChanged);
    }

    private const int BackgroundedFramesPerSecond = 30;
    private bool isFrontendBackgrounded;
    private int maxFpsBeforeBackgrounding;

    private void SetFrontendBackgrounded(bool backgrounded)
    {
        if (backgrounded == isFrontendBackgrounded)
        {
            return;
        }

        isFrontendBackgrounded = backgrounded;

        if (backgrounded)
        {
            maxFpsBeforeBackgrounding = Engine.MaxFps;
            Engine.MaxFps = BackgroundedFramesPerSecond;
            ApplyRenderLoop();
            return;
        }

        ApplyRenderLoop();
        Engine.MaxFps = maxFpsBeforeBackgrounding;
    }

    private bool isOverlayShowing;

    // The in-game overlay is a GillCube window, so GillCube draws again while it shows, even with a game running.
    public void SetOverlayShowing(bool showing)
    {
        isOverlayShowing = showing;
        ApplyRenderLoop();
    }

    private void ApplyRenderLoop()
    {
        RenderingServer.RenderLoopEnabled = !isFrontendBackgrounded || isOverlayShowing;
    }

    private void BeginEmulatorLivenessGrace()
    {
        secondsSinceEmulatorLaunch = 0.0;
        secondsSinceEmulatorLivenessCheck = 0.0;
    }

    private bool HasActiveEmulatorExited(double delta)
    {
        if (activeEmulatorProcess.HasExited)
        {
            return true;
        }

        if (OperatingSystem.IsWindows() || activeSessionIsRecomp || activeSessionIsPcGame || activeSessionRunsThroughProton)
        {
            return false;
        }

        secondsSinceEmulatorLaunch += delta;

        if (secondsSinceEmulatorLaunch < EmulatorLivenessGraceSeconds)
        {
            return false;
        }

        secondsSinceEmulatorLivenessCheck += delta;

        if (secondsSinceEmulatorLivenessCheck < EmulatorLivenessCheckSeconds)
        {
            return false;
        }

        secondsSinceEmulatorLivenessCheck = 0.0;

        bool isRunning = IsEmulatorExecutableRunning(activeEmulatorProcess);

        if (!isRunning)
        {
            GD.Print("[Emulator] the emulator process is gone; ending the session.");
        }

        return !isRunning;
    }


    private static bool IsEmulatorExecutableRunning(Process emulatorProcess)
    {
        string executablePath = emulatorProcess.StartInfo?.FileName;

        if (string.IsNullOrEmpty(executablePath))
        {
            return true;
        }

        string expectedProcessName = ResolveLinuxProcessName(executablePath);

        foreach (string processDirectory in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(processDirectory), out _))
            {
                continue;
            }

            if (!ReadProcessEntry(processDirectory, "cmdline").Replace('\0', ' ').Contains(executablePath))
            {
                continue;
            }

            string processName = ReadProcessEntry(processDirectory, "comm").Trim();

            if (processName == expectedProcessName || !LauncherProcessNames.Contains(processName))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly HashSet<string> LauncherProcessNames = new HashSet<string>
    {
        "AppRun",
        "AppRun.wrapped",
        "dwarfs",
        "memfd:dwarfs",
        "squashfuse",
        "squashfuse_ll",
        "fusermount",
        "fusermount3"
    };

    private static string ResolveLinuxProcessName(string executablePath)
    {
        string executableName = Path.GetFileName(executablePath);

        return executableName.Length > LinuxProcessNameLength
            ? executableName[..LinuxProcessNameLength]
            : executableName;
    }

    private static string ReadProcessEntry(string processDirectory, string entryName)
    {
        try
        {
            return File.ReadAllText(Path.Combine(processDirectory, entryName));
        }

        catch (Exception)
        {
            return "";
        }
    }

    private static void CloseLingeringLauncherProcess(Process emulatorProcess)
    {
        if (OperatingSystem.IsWindows() || emulatorProcess.HasExited)
        {
            return;
        }

        SignalEmulatorExecutable(emulatorProcess, "-KILL");
    }

    public bool IsEmulatorLaunching { get; private set; }

    private void SetEmulatorLaunching(bool isLaunching)
    {
        IsEmulatorLaunching = isLaunching;
        EmitSignal(SignalName.EmulatorLaunchStateChanged);
    }

    private void InitializeFilePaths()
    {
        emulatorMapFilePath = Path.Combine(appInstance.configManager.EmulatorsPath, "EmulatorMap.json");
        executableMapFilePath = Path.Combine(appInstance.configManager.EmulatorsPath, "ExecutableMap.json");
    }

    private void LoadOrGenerateEmulatorMap()
    {
        if (!FileAccess.FileExists(emulatorMapFilePath) || !FileAccess.FileExists(executableMapFilePath))
        {
            GenerateDefaultMaps();
        }

        try
        {
            string mapJsonContent = FileAccess.GetFileAsString(emulatorMapFilePath);
            systemToEmulatorMap = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(mapJsonContent, RommJsonContext.Default.Options);
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Failed to load emulator map (likely old format): {exception.Message}. Regenerating...");
            GenerateDefaultMaps();

            try
            {
                string mapJsonContent = FileAccess.GetFileAsString(emulatorMapFilePath);
                systemToEmulatorMap = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(mapJsonContent, RommJsonContext.Default.Options);
            }
            catch (Exception ex)
            {
                GD.PrintErr($"Failed to load emulator map after regeneration: {ex.Message}");
            }
        }

        MergeMissingDefaultMappings();
    }

    private void MergeMissingDefaultMappings()
    {
        if (systemToEmulatorMap == null)
        {
            systemToEmulatorMap = new Dictionary<string, List<string>>();
        }

        var addedSystemSlugs = new List<string>();

        foreach (var defaultMapping in BuildDefaultEmulatorMap())
        {
            if (!systemToEmulatorMap.ContainsKey(defaultMapping.Key))
            {
                systemToEmulatorMap[defaultMapping.Key] = defaultMapping.Value;
                addedSystemSlugs.Add(defaultMapping.Key);
                continue;
            }

            var mappedEmulators = systemToEmulatorMap[defaultMapping.Key];

            foreach (string defaultEmulatorName in defaultMapping.Value)
            {
                if (!mappedEmulators.Contains(defaultEmulatorName))
                {
                    mappedEmulators.Add(defaultEmulatorName);
                    addedSystemSlugs.Add($"{defaultMapping.Key}:{defaultEmulatorName}");
                }
            }
        }

        if (addedSystemSlugs.Count == 0)
        {
            return;
        }

        try
        {
            string serializedMapJson = JsonSerializer.Serialize(systemToEmulatorMap, RommJsonContext.Default.Options);
            using var emulatorMapFile = FileAccess.Open(emulatorMapFilePath, FileAccess.ModeFlags.Write);
            emulatorMapFile.StoreString(serializedMapJson);
            GD.Print($"Added missing default emulator mappings: {string.Join(", ", addedSystemSlugs)}");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Failed to persist merged emulator map: {exception.Message}");
        }
    }

    public string GetMappedEmulator(string systemSlug)
    {
        if (string.IsNullOrEmpty(systemSlug))
        {
            return null;
        }

        if (appInstance.configManager.PreferredEmulators.ContainsKey(systemSlug))
        {
            string preferred = appInstance.configManager.PreferredEmulators[systemSlug];
            if (systemToEmulatorMap.ContainsKey(systemSlug) && systemToEmulatorMap[systemSlug].Contains(preferred)
                && (AndroidApps.IsAvailable ? HasAndroidBuild(preferred) : HasDesktopBuild(preferred)))
            {
                return preferred;
            }
        }

        if (systemToEmulatorMap.ContainsKey(systemSlug) && systemToEmulatorMap[systemSlug].Count > 0)
        {
            if (AndroidApps.IsAvailable)
            {
                return OrderForAndroid(systemToEmulatorMap[systemSlug], systemSlug).FirstOrDefault() ?? systemToEmulatorMap[systemSlug][0];
            }

            return systemToEmulatorMap[systemSlug].FirstOrDefault(HasDesktopBuild) ?? systemToEmulatorMap[systemSlug][0];
        }

        return null;
    }

    // Whether GillCube can run this console's games itself: PC games directly, every other console
    // in an emulator it knows how to install. A console with no emulator shows only through the
    // recomps of its games. The library, the game's details and the Play button all ask here.
    public bool HasEmulatorFor(string systemSlug)
    {
        if (string.Equals(systemSlug, PcGames.SystemSlug, StringComparison.OrdinalIgnoreCase))
        {
            return OperatingSystem.IsWindows() || OperatingSystem.IsLinux();
        }

        string mappedEmulator = GetMappedEmulator(systemSlug);
        return !string.IsNullOrEmpty(mappedEmulator) && LoadEmulatorMetadataFromDisk(mappedEmulator) != null;
    }

    public bool HasEmulatorFor(Game game)
    {
        return HasEmulatorFor(game?.System?.Slug ?? game?.PlatformSlug);
    }

    private bool HasAndroidBuild(string emulatorName)
    {
        return !string.IsNullOrEmpty(LoadEmulatorMetadataFromDisk(emulatorName)?.AndroidPackage);
    }

    private const int AndroidTierApk = 0;
    private const int AndroidTierRetroArchCore = 1;
    private const int AndroidTierPlayStoreOnly = 2;
    private const int AndroidTierUnavailable = -1;

    private int RankForAndroid(string emulatorName, string systemSlug)
    {
        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);

        if (string.IsNullOrEmpty(emulatorMetadata?.AndroidPackage))
        {
            return AndroidTierUnavailable;
        }

        if (emulatorMetadata.SystemCores != null)
        {
            return emulatorMetadata.GetSelectableCores(systemSlug).Count > 0 ? AndroidTierRetroArchCore : AndroidTierUnavailable;
        }

        return HostPlatform.ResolveInstallRecipe(emulatorMetadata, "android") != null ? AndroidTierApk : AndroidTierPlayStoreOnly;
    }

    private List<string> OrderForAndroid(List<string> mappedEmulators, string systemSlug)
    {
        return mappedEmulators
            .Select((emulatorName, mapIndex) => (emulatorName, mapIndex, tier: RankForAndroid(emulatorName, systemSlug)))
            .Where(candidate => candidate.tier != AndroidTierUnavailable)
            .OrderBy(candidate => candidate.tier)
            .ThenBy(candidate => candidate.mapIndex)
            .Select(candidate => candidate.emulatorName)
            .ToList();
    }

    private bool ShouldInstallFromPlayStore(EmulatorMeta emulatorMetadata)
    {
        if (HostPlatform.ResolveInstallRecipe(emulatorMetadata, "android") == null)
        {
            return true;
        }

        string installedPackage = ResolveInstalledAndroidPackage(emulatorMetadata);
        return installedPackage != null && AndroidApps.IsFromPlayStore(installedPackage);
    }

    public bool HasDesktopBuild(string emulatorName)
    {
        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);
        string currentOperatingSystem = HostPlatform.OperatingSystemKey;

        if (emulatorMetadata?.EmulatorDirName == null || !emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
        {
            return false;
        }

        if (emulatorMetadata.RunsThroughProtonHere && ProtonRunner.FindProton() == null)
        {
            return false;
        }

        return HostPlatform.ResolveInstallRecipe(emulatorMetadata, currentOperatingSystem) != null || IsEmulatorInstalled(emulatorName);
    }

    public List<string> GetSupportedEmulators(string systemSlug)
    {
        if (string.IsNullOrEmpty(systemSlug))
        {
            return new List<string>();
        }

        if (systemToEmulatorMap.ContainsKey(systemSlug))
        {
            return AndroidApps.IsAvailable
                ? OrderForAndroid(systemToEmulatorMap[systemSlug], systemSlug)
                : systemToEmulatorMap[systemSlug].Where(HasDesktopBuild).ToList();
        }

        return new List<string>();
    }

    // Consoles GillCube can play here: mapped to an emulator that installs on this system, with a
    // core for that console when the emulator is RetroArch.
    public HashSet<string> GetPlayableSystems()
    {
        var playable = new HashSet<string>();
        var metadataByName = new Dictionary<string, EmulatorMeta>();

        foreach (string systemSlug in systemToEmulatorMap.Keys)
        {
            foreach (string emulatorName in GetSupportedEmulators(systemSlug))
            {
                if (!metadataByName.TryGetValue(emulatorName, out EmulatorMeta emulatorMetadata))
                {
                    emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);
                    metadataByName[emulatorName] = emulatorMetadata;
                }

                if (emulatorMetadata != null && (emulatorMetadata.SystemCores == null || emulatorMetadata.GetSelectableCores(systemSlug).Count > 0))
                {
                    playable.Add(systemSlug);
                    break;
                }
            }
        }

        return playable;
    }

    public Dictionary<string, EmulatorMeta> GetAllAvailableEmulators()
    {
        Dictionary<string, EmulatorMeta> availableEmulators = new Dictionary<string, EmulatorMeta>();
        string installScriptsDirectoryPath = appInstance.configManager.InstallScriptsPath;

        if (!DirAccess.DirExistsAbsolute(installScriptsDirectoryPath))
        {
            return availableEmulators;
        }

        using var installScriptsDirectory = DirAccess.Open(installScriptsDirectoryPath);

        if (installScriptsDirectory != null)
        {
            installScriptsDirectory.ListDirBegin();
            string directoryEntryName = installScriptsDirectory.GetNext();

            while (directoryEntryName != "")
            {
                if (installScriptsDirectory.CurrentIsDir() && directoryEntryName != "." && directoryEntryName != "..")
                {
                    string metadataFilePath = installScriptsDirectoryPath.PathJoin(directoryEntryName).PathJoin("meta.json");

                    if (FileAccess.FileExists(metadataFilePath))
                    {
                        try
                        {
                            var metadataJsonContent = FileAccess.GetFileAsString(metadataFilePath);
                            var emulatorMetadata = JsonSerializer.Deserialize<EmulatorMeta>(metadataJsonContent, RommJsonContext.Default.Options);

                            if (emulatorMetadata != null)
                            {
                                availableEmulators[directoryEntryName] = emulatorMetadata;
                            }
                        }

                        catch (Exception exception)
                        {
                            GD.PrintErr($"Failed to parse meta.json for {directoryEntryName}: {exception.Message}");
                        }
                    }
                }

                directoryEntryName = installScriptsDirectory.GetNext();
            }
        }

        return availableEmulators;
    }

    public void SaveEmulatorSetting(string emulatorSlug, string settingId, object settingValue)
    {
        string emulatorDirectoryPath = Path.Combine(appInstance.configManager.EmulatorsPath, emulatorSlug);

        if (!System.IO.Directory.Exists(emulatorDirectoryPath))
        {
            System.IO.Directory.CreateDirectory(emulatorDirectoryPath);
        }

        string userSettingsFilePath = Path.Combine(emulatorDirectoryPath, "user_settings.json");

        Dictionary<string, object> userSettings = new Dictionary<string, object>();

        if (System.IO.File.Exists(userSettingsFilePath))
        {
            try
            {
                string existingSettingsJson = System.IO.File.ReadAllText(userSettingsFilePath);
                userSettings = JsonSerializer.Deserialize<Dictionary<string, object>>(existingSettingsJson) ?? new Dictionary<string, object>();
            }

            catch {}
        }

        userSettings[settingId] = settingValue;
        System.IO.File.WriteAllText(userSettingsFilePath, JsonSerializer.Serialize(userSettings, new JsonSerializerOptions { WriteIndented = true }));

        EmulatorMeta emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorSlug);

        if (emulatorMetadata != null && emulatorMetadata.SettingsFields != null)
        {
            EmulatorSettingField targetSettingField = emulatorMetadata.SettingsFields.Find(field => field.Id == settingId);
            string currentOperatingSystem = OS.GetName().ToLower();
            string configFileRelativePath = targetSettingField?.ResolveConfigFileRelativePath(currentOperatingSystem);
            string configSection = targetSettingField?.ResolveConfigSection(currentOperatingSystem);
            string configKey = targetSettingField?.ResolveConfigKey(currentOperatingSystem);

            if (targetSettingField != null && !string.IsNullOrEmpty(configFileRelativePath) && !string.IsNullOrEmpty(configKey))
            {
                if (emulatorMetadata.EmulatorDirName != null && emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
                {
                    string targetEmulatorInstallDirectory = Path.Combine(appInstance.configManager.EmulatorsPath, emulatorMetadata.EmulatorDirName[currentOperatingSystem]);
                    string configurationFilePath = Path.Combine(targetEmulatorInstallDirectory, configFileRelativePath);

                    string stringValue = "";

                    if (settingValue is bool booleanValue)
                    {
                        stringValue = booleanValue ? "true" : "false";
                    }

                    else if (settingValue is string rawStringValue)
                    {
                        stringValue = rawStringValue;
                    }

                    else if (settingValue is JsonElement jsonElement)
                    {
                        if (jsonElement.ValueKind == JsonValueKind.True)
                        {
                            stringValue = "true";
                        }

                        else if (jsonElement.ValueKind == JsonValueKind.False)
                        {
                            stringValue = "false";
                        }

                        else if (jsonElement.ValueKind == JsonValueKind.String)
                        {
                            stringValue = jsonElement.GetString();
                        }
                    }

                    WriteSettingToConfigFile(configurationFilePath, configSection, configKey, stringValue, settingValue);
                }
            }
        }
    }

    private static void WriteSettingToConfigFile(string configurationFilePath, string configSection, string configKey, string stringValue, object rawValue)
    {
        if (string.IsNullOrEmpty(configSection))
        {
            new FlatConfigurationUpdater().UpdateValue(configurationFilePath, configKey, stringValue);
            return;
        }

        var updaters = new IConfigurationUpdater[]
        {
            new JsonConfigurationUpdater(),

            new BmlConfigurationUpdater(),

            new YamlConfigurationUpdater(),

            new QtConfigurationUpdater(),

            new IniConfigurationUpdater()
        };

        foreach (var updater in updaters)
        {
            if (updater.CanHandle(configurationFilePath))
            {
                updater.UpdateValue(configurationFilePath, configSection, configKey, stringValue, rawValue);
                break;
            }
        }
    }

    private void ApplyFirmwareFileConfig(EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, string operatingSystem)
    {
        FirmwareFileConfigSpec spec = emulatorMetadata.FirmwareFileConfig;

        if (spec?.Entries == null || string.IsNullOrEmpty(spec.ConfigFileRelativePath))
        {
            return;
        }

        try
        {
            string installDirectory = Path.GetFullPath(emulatorInstallDirectory);
            string configFilePath = Path.Combine(installDirectory, spec.ConfigFileRelativePath);
            string biosDirectory = emulatorMetadata.EmulatorBiosPath != null && emulatorMetadata.EmulatorBiosPath.TryGetValue(operatingSystem, out string biosRelativePath)
                ? Path.Combine(installDirectory, biosRelativePath)
                : null;

            foreach (FirmwareFileConfigEntry entry in spec.Entries)
            {
                string filePath = !string.IsNullOrEmpty(entry.Value)
                    ? Path.GetFullPath(entry.Value.Replace("{emulator_dir}", installDirectory))
                    : FindFirmwareFile(biosDirectory, entry);

                if (filePath == null)
                {
                    GD.Print($"[Firmware] no file for {entry.ConfigSection}.{entry.ConfigKey} was found in {biosDirectory}.");
                    continue;
                }

                // A TOML literal string takes a Windows path as it is.
                string quotedPath = filePath.Contains("'") ? "\"" + filePath.Replace("\\", "\\\\") + "\"" : "'" + filePath + "'";
                WriteSettingToConfigFile(configFilePath, entry.ConfigSection, entry.ConfigKey, quotedPath, quotedPath);
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Firmware] could not write firmware paths: {exception.Message}");
        }
    }

    private static string FindFirmwareFile(string biosDirectory, FirmwareFileConfigEntry entry)
    {
        if (string.IsNullOrEmpty(biosDirectory) || !Directory.Exists(biosDirectory) || string.IsNullOrEmpty(entry.FilePattern))
        {
            return null;
        }

        return Directory.GetFiles(biosDirectory)
            .Where(file => EmulatorMeta.MatchesFilePattern(Path.GetFileName(file), entry.FilePattern))
            .Where(file => entry.SizeBytes == null || entry.SizeBytes.Count == 0 || entry.SizeBytes.Contains(new FileInfo(file).Length))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    // Tells the emulator where the files beside the game are, such as a Switch game's update and
    // add-on content, so it loads them with the game.
    private void ApplyGameFolderConfig(EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, string operatingSystem, Game game)
    {
        GameFolderConfigSpec spec = emulatorMetadata.GameFolderConfig;
        string configFileRelativePath = spec == null ? null : EmulatorSettingField.ResolveOsScopedValue(spec.ConfigFileRelativePath, operatingSystem);

        if (string.IsNullOrEmpty(configFileRelativePath) || string.IsNullOrEmpty(spec.ConfigSection))
        {
            return;
        }

        try
        {
            string configFilePath = Path.Combine(Path.GetFullPath(emulatorInstallDirectory), configFileRelativePath);
            string gameFolder = RomLocation.GameFolder(appInstance.configManager, game);
            Dictionary<string, string> entries = gameFolder != null ? spec.WithFolder : spec.WithoutFolder;

            if (entries == null)
            {
                return;
            }

            var iniUpdater = new IniConfigurationUpdater();

            foreach (var entry in entries)
            {
                string value = entry.Value.Replace("{game_folder}", gameFolder?.Replace('\\', '/') ?? "");
                iniUpdater.UpdateValue(configFilePath, spec.ConfigSection, entry.Key, value, value);
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Launch] could not write the game's folder into {emulatorMetadata.Name}'s settings: {exception.Message}");
        }
    }

    private void SignInXeniaProfile(EmulatorMeta emulatorMetadata, string emulatorInstallDirectory)
    {
        if (emulatorMetadata.XeniaProfile)
        {
            XeniaProfile.EnsureSignedIn(Path.GetFullPath(emulatorInstallDirectory), appInstance.configManager.RomMUsername);
        }
    }

    private void ApplyLaunchTimeSettings(string emulatorName, EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, string operatingSystem)
    {
        ApplyFirmwareFileConfig(emulatorMetadata, emulatorInstallDirectory, operatingSystem);

        if (emulatorMetadata.SettingsFields == null)
        {
            return;
        }

        var savedUserSettings = LoadEmulatorSettings(emulatorName);

        foreach (var settingField in emulatorMetadata.SettingsFields)
        {
            if (!settingField.ApplyOnLaunch || string.IsNullOrEmpty(settingField.Id) || !settingField.AppliesTo(operatingSystem))
            {
                continue;
            }

            string configFileRelativePath = settingField.ResolveConfigFileRelativePath(operatingSystem);
            string configKey = settingField.ResolveConfigKey(operatingSystem);

            if (string.IsNullOrEmpty(configFileRelativePath) || string.IsNullOrEmpty(configKey))
            {
                continue;
            }

            bool hasUserOverride = savedUserSettings.TryGetValue(settingField.Id, out JsonElement savedValue);
            string stringValue;

            if (settingField.Type == "boolean")
            {
                bool booleanValue = hasUserOverride && (savedValue.ValueKind == JsonValueKind.True || savedValue.ValueKind == JsonValueKind.False)
                    ? savedValue.ValueKind == JsonValueKind.True
                    : settingField.DefaultValueBool;
                stringValue = booleanValue ? "true" : "false";
            }

            else
            {
                stringValue = hasUserOverride && savedValue.ValueKind == JsonValueKind.String
                    ? savedValue.GetString()
                    : settingField.DefaultValueString;
            }

            if (string.IsNullOrEmpty(stringValue))
            {
                continue;
            }

            string configurationFilePath = Path.Combine(emulatorInstallDirectory, configFileRelativePath);

            if (settingField.CreateMissingFile && !System.IO.File.Exists(configurationFilePath))
            {
                try
                {
                    System.IO.Directory.CreateDirectory(Path.GetDirectoryName(configurationFilePath));
                    System.IO.File.WriteAllText(configurationFilePath, "");
                }

                catch (Exception exception)
                {
                    GD.PrintErr($"Could not start {configFileRelativePath} for {emulatorName}: {exception.Message}");
                    continue;
                }
            }

            WriteSettingToConfigFile(configurationFilePath, settingField.ResolveConfigSection(operatingSystem), configKey, stringValue, stringValue);
            GD.Print($"Applied {emulatorName} setting {settingField.Id} = {stringValue} to {configFileRelativePath}.");
        }
    }

    private void ApplyPortLayout(string emulatorName, EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, string operatingSystem)
    {
        ControllerConfig controllerConfig = emulatorMetadata.ControllerConfig;
        PortLayouts portLayouts = controllerConfig?.PortLayouts;

        if (portLayouts?.Layouts == null || string.IsNullOrEmpty(portLayouts.SettingId))
        {
            return;
        }

        string selectedLayoutName = LoadEmulatorSettings(emulatorName).TryGetValue(portLayouts.SettingId, out JsonElement savedValue) && savedValue.ValueKind == JsonValueKind.String
            ? savedValue.GetString()
            : emulatorMetadata.SettingsFields?.Find(field => field.Id == portLayouts.SettingId)?.DefaultValueString;

        if (string.IsNullOrEmpty(selectedLayoutName) || !portLayouts.Layouts.TryGetValue(selectedLayoutName, out PortLayout portLayout))
        {
            return;
        }

        controllerConfig.ActivePortLayout = portLayout;

        string configFileRelativePath = controllerConfig.ResolveConfigFileRelativePath(operatingSystem);

        if (portLayout.ConfigValues == null || string.IsNullOrEmpty(configFileRelativePath))
        {
            return;
        }

        string configurationFilePath = Path.Combine(emulatorInstallDirectory, configFileRelativePath);

        if (!File.Exists(configurationFilePath))
        {
            return;
        }

        foreach (var configValue in portLayout.ConfigValues)
        {
            int separatorIndex = configValue.Key.IndexOf('/');

            if (separatorIndex <= 0)
            {
                continue;
            }

            WriteSettingToConfigFile(configurationFilePath, configValue.Key.Substring(0, separatorIndex), configValue.Key.Substring(separatorIndex + 1), configValue.Value, configValue.Value);
        }

        GD.Print($"Applied {emulatorName} port layout {selectedLayoutName}: players use ports [{string.Join(", ", portLayout.Ports ?? new List<int>())}].");
    }

    public Dictionary<string, JsonElement> LoadEmulatorSettings(string emulatorSlug)
    {
        string userSettingsFilePath = Path.Combine(appInstance.configManager.EmulatorsPath, emulatorSlug, "user_settings.json");

        if (System.IO.File.Exists(userSettingsFilePath))
        {
            try
            {
                string settingsJsonContent = System.IO.File.ReadAllText(userSettingsFilePath);
                return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(settingsJsonContent, RommJsonContext.Default.Options) ?? new Dictionary<string, JsonElement>();
            }

            catch {}
        }

        return new Dictionary<string, JsonElement>();
    }

    public EmulatorMeta LoadEmulatorMetadataFromDisk(string emulatorName)
    {
        string metadataFilePath = appInstance.configManager.InstallScriptsPath.PathJoin(emulatorName).PathJoin("meta.json");

        if (!FileAccess.FileExists(metadataFilePath))
        {
            return null;
        }

        try
        {
            var metadataJsonContent = FileAccess.GetFileAsString(metadataFilePath);
            return JsonSerializer.Deserialize<EmulatorMeta>(metadataJsonContent, RommJsonContext.Default.Options);
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Failed to load emulator metadata for {emulatorName}: {exception.Message}");
            return null;
        }
    }

    public string ResolveExecutablePath(EmulatorMeta emulatorMetadata, string currentOperatingSystem, string emulatorInstallDirectory)
    {
        string literalExecutableName = emulatorMetadata.ExecutableName != null && emulatorMetadata.ExecutableName.ContainsKey(currentOperatingSystem)
            ? emulatorMetadata.ExecutableName[currentOperatingSystem]
            : null;

        if (!string.IsNullOrEmpty(literalExecutableName))
        {
            string literalExecutablePath = Path.GetFullPath(Path.Combine(emulatorInstallDirectory, literalExecutableName));

            if (System.IO.File.Exists(literalExecutablePath))
            {
                return literalExecutablePath;
            }
        }

        if (emulatorMetadata.ExecutableRegex != null && emulatorMetadata.ExecutableRegex.TryGetValue(currentOperatingSystem, out string executableRegex))
        {
            string matchingFilePath = HostPlatform.FindExecutableMatching(emulatorInstallDirectory, executableRegex);

            if (matchingFilePath != null)
            {
                return matchingFilePath;
            }
        }

        return string.IsNullOrEmpty(literalExecutableName) ? null : Path.GetFullPath(Path.Combine(emulatorInstallDirectory, literalExecutableName));
    }

    public string GetInstalledVersion(string emulatorName)
    {
        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);
        string currentOperatingSystem = OS.GetName().ToLower();

        if (emulatorMetadata?.EmulatorDirName == null || !emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
        {
            return null;
        }

        string versionFilePath = Path.Combine(
            appInstance.configManager.EmulatorsPath,
            emulatorMetadata.EmulatorDirName[currentOperatingSystem],
            UniversalInstaller.InstalledVersionFileName);

        if (!System.IO.File.Exists(versionFilePath))
        {
            return null;
        }

        try
        {
            return System.IO.File.ReadAllText(versionFilePath).Trim();
        }

        catch (Exception)
        {
            return null;
        }
    }

    public bool IsEmulatorInstalled(string emulatorName)
    {
        if (string.IsNullOrEmpty(emulatorName))
        {
            return false;
        }

        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);

        if (emulatorMetadata == null)
        {
            return false;
        }

        if (AndroidApps.IsAvailable)
        {
            return ResolveInstalledAndroidPackage(emulatorMetadata) != null && !IsUnusableAndroidBuildInstalled(emulatorName);
        }

        string currentOperatingSystem = OS.GetName().ToLower();

        bool hasExecutableEntry = (emulatorMetadata.ExecutableName != null && emulatorMetadata.ExecutableName.ContainsKey(currentOperatingSystem)) ||
                                  (emulatorMetadata.ExecutableRegex != null && emulatorMetadata.ExecutableRegex.ContainsKey(currentOperatingSystem));

        if (emulatorMetadata.EmulatorDirName == null || !emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem) || !hasExecutableEntry)
        {
            return false;
        }

        string emulatorInstallDirectory = appInstance.configManager.EmulatorsPath.PathJoin(emulatorName);
        string fullExecutablePath = ResolveExecutablePath(emulatorMetadata, currentOperatingSystem, emulatorInstallDirectory);

        return fullExecutablePath != null && System.IO.File.Exists(fullExecutablePath);
    }

    public List<string> GetEmulatorsHoldingSavesForSystem(string systemSlug, string excludedEmulatorName)
    {
        var emulatorsHoldingSaves = new List<string>();

        foreach (string candidateEmulatorName in GetSupportedEmulators(systemSlug))
        {
            if (candidateEmulatorName == excludedEmulatorName)
            {
                continue;
            }

            string relativeSaveDirectory = LoadEmulatorMetadataFromDisk(candidateEmulatorName)?.ResolveSaveDirectoryForSystem(systemSlug);

            if (string.IsNullOrEmpty(relativeSaveDirectory))
            {
                continue;
            }

            string candidateSaveOwner = LoadEmulatorMetadataFromDisk(candidateEmulatorName).SaveOwnerName(candidateEmulatorName);

            if (candidateSaveOwner == (LoadEmulatorMetadataFromDisk(excludedEmulatorName)?.SaveOwnerName(excludedEmulatorName) ?? excludedEmulatorName))
            {
                continue;
            }

            string saveDirectory = Path.Combine(appInstance.configManager.SavesPath, candidateSaveOwner, relativeSaveDirectory.Replace('/', Path.DirectorySeparatorChar));

            if (Directory.Exists(saveDirectory) && Directory.EnumerateFiles(saveDirectory, "*", SearchOption.AllDirectories).Any())
            {
                emulatorsHoldingSaves.Add(GetEmulatorDisplayName(candidateEmulatorName));
            }
        }

        return emulatorsHoldingSaves;
    }

    public string GetEmulatorDisplayName(string emulatorName)
    {
        return LoadEmulatorMetadataFromDisk(emulatorName)?.Name ?? emulatorName;
    }

    public bool IsSelectedCoreInstalled(string emulatorName, string systemSlug)
    {
        if (AndroidApps.IsAvailable)
        {
            return true;
        }

        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);
        string selectedCore = ResolveSelectedCore(emulatorMetadata, systemSlug);

        if (selectedCore == null)
        {
            return true;
        }

        string currentOperatingSystem = OS.GetName().ToLower();
        string coreRelativePath = emulatorMetadata.ResolveCoreRelativePath(selectedCore, currentOperatingSystem);

        if (coreRelativePath == null || emulatorMetadata.EmulatorDirName == null || !emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
        {
            return true;
        }

        string emulatorInstallDirectory = Path.Combine(appInstance.configManager.EmulatorsPath, emulatorMetadata.EmulatorDirName[currentOperatingSystem]);

        return System.IO.File.Exists(Path.Combine(emulatorInstallDirectory, coreRelativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    public async Task<List<ReleaseOption>> GetAvailableReleases(string emulatorName)
    {
        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);
        string currentOperatingSystem = OS.GetName().ToLower();

        InstallRecipe installRecipe = HostPlatform.ResolveInstallRecipe(emulatorMetadata, currentOperatingSystem);

        if (installRecipe == null)
        {
            GD.PrintErr($"No install recipe found for {emulatorName} on {currentOperatingSystem} ({HostPlatform.ArchitectureKey}).");
            return new List<ReleaseOption>();
        }

        return await UniversalInstaller.ListReleases(installRecipe);
    }

    public bool IsEmulatorInstalling(string emulatorName)
    {
        return !string.IsNullOrEmpty(emulatorName) && installingEmulators.Contains(emulatorName);
    }

    public bool UninstallEmulator(string emulatorName)
    {
        if (string.IsNullOrEmpty(emulatorName))
        {
            return false;
        }

        if (IsEmulatorInstalling(emulatorName))
        {
            GD.PrintErr($"Cannot uninstall {emulatorName} while it is being installed.");
            return false;
        }

        if (IsEmulatorRunning)
        {
            GD.PrintErr($"Cannot uninstall {emulatorName} while an emulator is running.");
            return false;
        }

        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);

        if (emulatorMetadata == null)
        {
            GD.PrintErr($"Emulator recipe not found for: {emulatorName}");
            return false;
        }

        string emulatorInstallDirectory = appInstance.configManager.EmulatorsPath.PathJoin(emulatorName);

        if (!System.IO.Directory.Exists(emulatorInstallDirectory))
        {
            GD.Print($"{emulatorName} is not installed.");
            return false;
        }

        try
        {
            UniversalInstaller.ClearDirectoryPreservingPaths(emulatorInstallDirectory, emulatorMetadata.GetPreservePaths());
            GD.Print($"Uninstalled {emulatorName} (save data preserved).");
            return true;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Failed to uninstall {emulatorName}: {exception.Message}");
            return false;
        }
    }

    // True once the emulator is installed, or handed to Android's own installer.
    public async Task<bool> InstallEmulator(string emulatorName, ReleaseOption selectedRelease = null)
    {
        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);

        if (emulatorMetadata == null)
        {
            GD.PrintErr($"Emulator recipe not found for: {emulatorName}");
            EmitSignal(SignalName.EmulatorInstallationCompleted, emulatorName, false);
            return false;
        }

        if (IsEmulatorRunning)
        {
            GD.PrintErr($"Cannot install {emulatorName} while an emulator is running. Close it and try again.");
            EmitSignal(SignalName.EmulatorInstallationCompleted, emulatorName, false);
            return false;
        }

        if (!installingEmulators.Add(emulatorName))
        {
            GD.Print($"{emulatorName} is already being installed.");
            return false;
        }

        string currentOperatingSystem = OS.GetName().ToLower();

        if (IsUnusableAndroidBuildInstalled(emulatorName))
        {
            GD.Print($"[Android] {emulatorMetadata.Name} came from Google Play, which cannot read the games folder; asking to uninstall it first.");
            AndroidApps.OpenUninstaller(emulatorMetadata.AndroidPackage);

            if (emulatorMetadata.CoreDisplayNames != null)
            {
                appInstance.configManager.ClearAndroidCoresSetUp();
            }

            installingEmulators.Remove(emulatorName);
            EmitSignal(SignalName.EmulatorInstallationCompleted, emulatorName, false);
            return false;
        }

        if (AndroidApps.IsAvailable && emulatorMetadata.AndroidPlayStore && ShouldInstallFromPlayStore(emulatorMetadata)
            && AndroidApps.OpenStoreListing(emulatorMetadata.AndroidPackage))
        {
            GD.Print($"[Android] opened the Play Store listing for {emulatorMetadata.Name}.");
            installingEmulators.Remove(emulatorName);
            EmitSignal(SignalName.EmulatorInstallationCompleted, emulatorName, true);
            return true;
        }

        try
        {
            bool installationSucceeded = await UniversalInstaller.Install(appInstance, emulatorName, emulatorMetadata, currentOperatingSystem, selectedRelease);

            if (installationSucceeded)
            {
                GD.Print($"Successfully installed {emulatorName}.");
            }

            else
            {
                GD.PrintErr($"Failed to install {emulatorName}.");
            }

            installingEmulators.Remove(emulatorName);
            EmitSignal(SignalName.EmulatorInstallationCompleted, emulatorName, installationSucceeded);
            return installationSucceeded;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Exception during install: {exception.Message}");
            installingEmulators.Remove(emulatorName);
            EmitSignal(SignalName.EmulatorInstallationCompleted, emulatorName, false);
            return false;
        }
    }

    public static bool IsUsableFirmwarePath(string firmwarePath)
    {
        return !string.IsNullOrEmpty(firmwarePath)
            && Path.IsPathRooted(firmwarePath)
            && System.IO.File.Exists(firmwarePath);
    }

    private string ResolveFirmwarePath(GameSystem gameSystem)
    {
        if (gameSystem == null)
        {
            return null;
        }

        if (IsUsableFirmwarePath(gameSystem.PrefferedFirmware))
        {
            return Path.GetFullPath(gameSystem.PrefferedFirmware);
        }

        string biosDirectoryPath = appInstance.configManager.BiosPath.PathJoin(gameSystem.Slug);

        if (DirAccess.DirExistsAbsolute(biosDirectoryPath))
        {
            var biosFiles = DirAccess.GetFilesAt(biosDirectoryPath);

            if (biosFiles.Length > 0)
            {
                return Path.GetFullPath(biosDirectoryPath.PathJoin(biosFiles[0]));
            }
        }

        return null;
    }

    // With a BIOS update pending, every file that differs from the BIOS folder's copy is replaced.
    private void CopyBiosFilesToEmulatorDirectory(string biosSourceDirectoryPath, string emulatorBiosDirectoryPath, List<string> includedFilePatterns, List<string> refreshedFilePatterns, BiosUpdatePending biosUpdate)
    {
        if (!DirAccess.DirExistsAbsolute(biosSourceDirectoryPath))
        {
            return;
        }

        if (!DirAccess.DirExistsAbsolute(emulatorBiosDirectoryPath))
        {
            DirAccess.MakeDirRecursiveAbsolute(emulatorBiosDirectoryPath);
        }

        var biosFileNames = DirAccess.GetFilesAt(biosSourceDirectoryPath);

        foreach (var biosFileName in biosFileNames)
        {
            if (includedFilePatterns != null && !includedFilePatterns.Any(filePattern => EmulatorMeta.MatchesFilePattern(biosFileName, filePattern)))
            {
                continue;
            }

            string sourceFilePath = Path.Combine(biosSourceDirectoryPath, biosFileName);
            string destinationFilePath = Path.Combine(emulatorBiosDirectoryPath, biosFileName);

            bool refreshWhenDifferent = biosUpdate != null
                || (refreshedFilePatterns != null && refreshedFilePatterns.Any(filePattern => EmulatorMeta.MatchesFilePattern(biosFileName, filePattern)));

            try
            {
                bool emulatorHadTheFile = System.IO.File.Exists(destinationFilePath);

                if (BiosFileCopy.ShouldCopy(sourceFilePath, destinationFilePath, refreshWhenDifferent))
                {
                    System.IO.File.Copy(sourceFilePath, destinationFilePath, true);

                    if (emulatorHadTheFile)
                    {
                        GD.Print($"[Firmware] {biosFileName} in {emulatorBiosDirectoryPath} differed from the BIOS folder's copy and is replaced.");
                    }
                }
            }
            catch (Exception exception) when (refreshWhenDifferent)
            {
                // The emulator may still hold the file open. The game starts with the file it has.
                GD.PrintErr($"[Firmware] could not refresh {biosFileName} in {emulatorBiosDirectoryPath}: {exception.Message}");

                if (biosUpdate != null)
                {
                    biosUpdate.HasFailure = true;
                }
            }
        }
    }

    // With a BIOS update pending, the zips are unpacked over the files already in place.
    private static async Task UnpackBiosArchive(EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, string firmwarePath, string currentOperatingSystem, BiosUpdatePending biosUpdate)
    {
        if (string.IsNullOrEmpty(firmwarePath))
        {
            return;
        }

        var archives = new List<(string File, string RelativePath)>();

        if (!string.IsNullOrEmpty(emulatorMetadata.EmulatorBiosArchive)
            && emulatorMetadata.EmulatorBiosPath != null
            && emulatorMetadata.EmulatorBiosPath.TryGetValue(currentOperatingSystem, out string biosRelativePath))
        {
            archives.Add((emulatorMetadata.EmulatorBiosArchive, biosRelativePath));
        }

        foreach (BiosArchiveSpec archive in emulatorMetadata.EmulatorBiosArchives ?? new List<BiosArchiveSpec>())
        {
            if (!string.IsNullOrEmpty(archive.File) && archive.Path != null && archive.Path.TryGetValue(currentOperatingSystem, out string archiveRelativePath))
            {
                archives.Add((archive.File, archiveRelativePath));
            }
        }

        string biosSourceDirectoryPath = Path.GetDirectoryName(firmwarePath);

        foreach ((string file, string relativePath) in archives)
        {
            string destinationDirectoryPath = Path.GetFullPath(Path.Combine(emulatorInstallDirectory, relativePath));

            try
            {
                string unpackedFrom = await Task.Run(() => BiosArchive.Unpack(biosSourceDirectoryPath, destinationDirectoryPath, file, biosUpdate != null));

                if (unpackedFrom != null)
                {
                    GD.Print($"[Firmware] {Path.GetFileName(unpackedFrom)} is unpacked in {destinationDirectoryPath}.");
                }
            }
            catch (Exception exception)
            {
                GD.PrintErr($"[Firmware] could not unpack the firmware zip for {emulatorMetadata.Name}: {exception.Message}");

                if (biosUpdate != null)
                {
                    biosUpdate.HasFailure = true;
                }
            }
        }
    }

    // Puts a system's BIOS files into its emulator's folder as a launch does, and starts nothing.
    // For the --bios-update test run. Firmware an emulator installs itself is left to a real
    // launch, so an update that waits on one stays pending.
    public async Task ApplyBiosFilesWithoutLaunch(GameSystem system)
    {
        string emulatorName = GetMappedEmulator(system.Slug);
        EmulatorMeta emulatorMetadata = string.IsNullOrEmpty(emulatorName) ? null : LoadEmulatorMetadataFromDisk(emulatorName);
        string currentOperatingSystem = OS.GetName().ToLower();

        if (emulatorMetadata?.EmulatorDirName == null || !emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
        {
            GD.PrintErr($"[Firmware] no emulator recipe for {system.Slug} on {currentOperatingSystem}.");
            return;
        }

        string emulatorInstallDirectory = appInstance.configManager.EmulatorsPath + emulatorMetadata.EmulatorDirName[currentOperatingSystem];
        string firmwarePath = ResolveFirmwarePath(system);
        BiosUpdatePending biosUpdate = BiosUpdate.PendingFor(firmwarePath, emulatorName);
        GD.Print($"[Firmware] {emulatorName} for {system.Slug}: a BIOS update is {(biosUpdate == null ? "not pending" : "pending")}.");

        if (biosUpdate != null && emulatorMetadata.FirmwareInstall != null)
        {
            biosUpdate.HasFailure = true;
        }

        await UnpackBiosArchive(emulatorMetadata, emulatorInstallDirectory, firmwarePath, currentOperatingSystem, biosUpdate);
        ApplyBiosArgumentsAndCopyFiles("", firmwarePath, emulatorInstallDirectory, emulatorMetadata, currentOperatingSystem, system.Slug, biosUpdate);
        BiosUpdate.MarkApplied(biosUpdate);
    }

    private string StripBiosPathPlaceholderFromArguments(string launchArguments)
    {
        launchArguments = System.Text.RegularExpressions.Regex.Replace(launchArguments, @"\s*-+[-a-zA-Z0-9_]+\s+""?\{bios_path\}""?", "");
        launchArguments = launchArguments.Replace("\"{bios_path}\"", "").Replace("{bios_path}", "");
        return launchArguments;
    }

    private string ApplyNetplayArguments(string launchArguments, EmulatorMeta emulatorMetadata, string systemSlug)
    {
        string netplayArguments = appInstance.netplayManager == null
            ? ""
            : appInstance.netplayManager.BuildLaunchFragment(emulatorMetadata, systemSlug);

        if (launchArguments != null && launchArguments.Contains("{netplay}"))
        {
            if (string.IsNullOrEmpty(netplayArguments))
            {
                return launchArguments.Replace("{netplay} ", "").Replace(" {netplay}", "").Replace("{netplay}", "");
            }

            return launchArguments.Replace("{netplay}", netplayArguments);
        }

        if (string.IsNullOrEmpty(netplayArguments))
        {
            return launchArguments;
        }

        return launchArguments + " " + netplayArguments;
    }

    private string AppendDynamicSettingsToArguments(string launchArguments, string emulatorName, EmulatorMeta emulatorMetadata)
    {
        string settingsArguments = BuildDynamicSettingsArguments(emulatorName, emulatorMetadata);

        if (launchArguments != null && launchArguments.Contains("{settings}"))
        {
            if (string.IsNullOrEmpty(settingsArguments))
            {
                return launchArguments.Replace("{settings} ", "").Replace(" {settings}", "").Replace("{settings}", "");
            }

            return launchArguments.Replace("{settings}", settingsArguments);
        }

        if (string.IsNullOrEmpty(settingsArguments))
        {
            return launchArguments;
        }

        return launchArguments + " " + settingsArguments;
    }

    public string ResolveSelectedCore(EmulatorMeta emulatorMetadata, string systemSlug)
    {
        var selectableCores = emulatorMetadata?.GetSelectableCores(systemSlug);

        if (selectableCores == null || selectableCores.Count == 0)
        {
            return null;
        }

        if (appInstance.configManager.PreferredCores.TryGetValue(systemSlug, out string preferredCore) && selectableCores.Contains(preferredCore))
        {
            return preferredCore;
        }

        return selectableCores[0];
    }

    private string ResolveSystemPlaceholder(string launchArguments, EmulatorMeta emulatorMetadata, string systemSlug)
    {
        if (launchArguments == null || !launchArguments.Contains("{system}"))
        {
            return launchArguments;
        }

        string currentOperatingSystem = OS.GetName().ToLower();
        string systemFragment = emulatorMetadata.ResolveCoreLaunchArgument(ResolveSelectedCore(emulatorMetadata, systemSlug), currentOperatingSystem) ?? "";

        if (string.IsNullOrEmpty(systemFragment) && emulatorMetadata.SystemFlags != null && !string.IsNullOrEmpty(systemSlug)
            && emulatorMetadata.SystemFlags.TryGetValue(systemSlug, out JsonElement mappedFragment))
        {
            systemFragment = EmulatorSettingField.ResolveOsScopedValue(mappedFragment, currentOperatingSystem) ?? "";
        }

        if (string.IsNullOrEmpty(systemFragment))
        {
            return launchArguments.Replace("{system} ", "").Replace(" {system}", "").Replace("{system}", "");
        }

        return launchArguments.Replace("{system}", systemFragment);
    }

    private string BuildDynamicSettingsArguments(string emulatorName, EmulatorMeta emulatorMetadata)
    {
        if (emulatorMetadata.SettingsFields == null)
        {
            return "";
        }

        var savedUserSettings = LoadEmulatorSettings(emulatorName);
        var settingsArgumentParts = new List<string>();
        string currentOperatingSystem = OS.GetName().ToLower();

        foreach (var settingField in emulatorMetadata.SettingsFields)
        {
            if (string.IsNullOrEmpty(settingField.Id) || !settingField.AppliesTo(currentOperatingSystem))
            {
                continue;
            }

            bool hasUserOverride = savedUserSettings.TryGetValue(settingField.Id, out JsonElement settingElement);

            if (settingField.Type == "boolean")
            {
                bool booleanSettingValue = settingField.DefaultValueBool;

                if (hasUserOverride && settingElement.ValueKind == JsonValueKind.True)
                {
                    booleanSettingValue = true;
                }

                if (hasUserOverride && settingElement.ValueKind == JsonValueKind.False)
                {
                    booleanSettingValue = false;
                }

                if (booleanSettingValue && !string.IsNullOrEmpty(settingField.LaunchArgTrue))
                {
                    settingsArgumentParts.Add(settingField.LaunchArgTrue);
                }

                else if (!booleanSettingValue && !string.IsNullOrEmpty(settingField.LaunchArgFalse))
                {
                    settingsArgumentParts.Add(settingField.LaunchArgFalse);
                }
            }

            else if (settingField.Type == "usb_bluetooth_adapter")
            {
                string adapterIdentifier = hasUserOverride && settingElement.ValueKind == JsonValueKind.String ? settingElement.GetString() : "";
                UsbBluetoothAdapters.TryParseIdentifier(adapterIdentifier, out int vendorId, out int productId);

                if (!string.IsNullOrEmpty(settingField.LaunchArgFormat))
                {
                    settingsArgumentParts.Add(settingField.LaunchArgFormat.Replace("{vid}", vendorId.ToString()).Replace("{pid}", productId.ToString()));
                }
            }

            else if (settingField.Type == "dropdown" || settingField.Type == "string")
            {
                string stringSettingValue = settingField.DefaultValueString;

                if (hasUserOverride && settingElement.ValueKind == JsonValueKind.String)
                {
                    stringSettingValue = settingElement.GetString();
                }

                if (!string.IsNullOrEmpty(stringSettingValue) && !string.IsNullOrEmpty(settingField.LaunchArgFormat))
                {
                    settingsArgumentParts.Add(settingField.LaunchArgFormat.Replace("{value}", stringSettingValue));
                }
            }
        }

        return string.Join(" ", settingsArgumentParts);
    }

    private string ApplyBiosArgumentsAndCopyFiles(string launchArguments, string firmwarePath, string emulatorInstallDirectory, EmulatorMeta emulatorMetadata, string currentOperatingSystem, string systemSlug, BiosUpdatePending biosUpdate)
    {
        if (!string.IsNullOrEmpty(firmwarePath))
        {
            if (launchArguments.Contains("{bios_path}"))
            {
                launchArguments = launchArguments.Replace("{bios_path}", firmwarePath);
            }

            if (emulatorMetadata.EmulatorBiosPath != null && emulatorMetadata.EmulatorBiosPath.ContainsKey(currentOperatingSystem))
            {
                string biosSourceDirectoryPath = Path.GetDirectoryName(firmwarePath);
                string emulatorBiosDirectoryPath = Path.GetFullPath(Path.Combine(emulatorInstallDirectory, emulatorMetadata.EmulatorBiosPath[currentOperatingSystem]));
                string biosSubfolder = emulatorMetadata.ResolveBiosSubfolder(systemSlug);

                if (!string.IsNullOrEmpty(biosSubfolder))
                {
                    emulatorBiosDirectoryPath = Path.GetFullPath(Path.Combine(emulatorBiosDirectoryPath, biosSubfolder));
                }

                CopyBiosFilesToEmulatorDirectory(biosSourceDirectoryPath, emulatorBiosDirectoryPath, emulatorMetadata.EmulatorBiosInclude, emulatorMetadata.EmulatorBiosRefresh, biosUpdate);
            }
        }

        else
        {
            launchArguments = StripBiosPathPlaceholderFromArguments(launchArguments);
        }

        return launchArguments;
    }

    private const int FirmwareInstallTimeoutMinutes = 15;

    // The system's firmware folder can hold other files beside the firmware, such as disc keys.
    // file_pattern names the one the emulator installs.
    private static string ResolveInstallableFirmwarePath(FirmwareInstallSpec firmwareInstall, string firmwarePath)
    {
        if (string.IsNullOrEmpty(firmwarePath) || string.IsNullOrEmpty(firmwareInstall.FilePattern))
        {
            return firmwarePath;
        }

        if (EmulatorMeta.MatchesFilePattern(Path.GetFileName(firmwarePath), firmwareInstall.FilePattern))
        {
            return firmwarePath;
        }

        string firmwareDirectory = Path.GetDirectoryName(firmwarePath);

        return Directory.Exists(firmwareDirectory)
            ? Directory.GetFiles(firmwareDirectory).FirstOrDefault(filePath => EmulatorMeta.MatchesFilePattern(Path.GetFileName(filePath), firmwareInstall.FilePattern))
            : null;
    }

    // Firmware the emulator has already installed is installed again when a BIOS update changed
    // the firmware file.
    private async Task EnsureFirmwareInstalled(EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, string executablePath, string firmwarePath, string currentOperatingSystem, BiosUpdatePending biosUpdate)
    {
        FirmwareInstallSpec firmwareInstall = emulatorMetadata.FirmwareInstall;

        if (firmwareInstall == null || string.IsNullOrEmpty(firmwareInstall.Args))
        {
            return;
        }

        string markerRelativePath = EmulatorSettingField.ResolveOsScopedValue(firmwareInstall.InstalledMarker, currentOperatingSystem);
        string markerPath = string.IsNullOrEmpty(markerRelativePath)
            ? null
            : Path.GetFullPath(Path.Combine(emulatorInstallDirectory, markerRelativePath));

        firmwarePath = ResolveInstallableFirmwarePath(firmwareInstall, firmwarePath);
        bool firmwareWasUpdated = biosUpdate != null && !string.IsNullOrEmpty(firmwarePath) && biosUpdate.ChangedFiles.Contains(Path.GetFileName(firmwarePath));

        if (markerPath != null && System.IO.File.Exists(markerPath) && !firmwareWasUpdated)
        {
            return;
        }

        if (string.IsNullOrEmpty(firmwarePath))
        {
            GD.PrintErr($"{emulatorMetadata.Name} has no firmware installed and no firmware file was found for this system.");
            return;
        }

        GD.Print($"Installing firmware into {emulatorMetadata.Name} from {firmwarePath}");

        var firmwareTransfer = appInstance.downloadManager?.BeginExternalTransfer($"{emulatorMetadata.Name} firmware");
        appInstance.downloadManager?.ReportExternalTransferStage(firmwareTransfer, "Installing firmware...");

        bool installationSucceeded = false;

        try
        {
            string installArguments = firmwareInstall.Args
                .Replace("{bios_path}", firmwarePath)
                .Replace("{emulator_dir}", Path.GetFullPath(emulatorInstallDirectory));

            using Process installProcess = Process.Start(BuildEmulatorStartInfo(executablePath, installArguments, emulatorInstallDirectory, emulatorMetadata));

            if (installProcess != null)
            {
                using var installTimeout = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(FirmwareInstallTimeoutMinutes));

                try
                {
                    await installProcess.WaitForExitAsync(installTimeout.Token);
                    installationSucceeded = markerPath != null ? System.IO.File.Exists(markerPath) : installProcess.ExitCode == 0;
                }

                catch (OperationCanceledException)
                {
                    GD.PrintErr($"{emulatorMetadata.Name} did not finish installing firmware within {FirmwareInstallTimeoutMinutes} minutes. Closing it.");
                    installProcess.Kill(true);
                }
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Installing firmware into {emulatorMetadata.Name} failed: {exception.Message}");
        }

        if (!installationSucceeded)
        {
            GD.PrintErr($"{emulatorMetadata.Name} did not install the firmware at {firmwarePath}.");

            if (biosUpdate != null)
            {
                biosUpdate.HasFailure = true;
            }
        }

        appInstance.downloadManager?.CompleteExternalTransfer(firmwareTransfer, installationSucceeded);
    }

    private Process BuildAndStartEmulatorProcess(string executablePath, string launchArguments, string workingDirectory, EmulatorMeta emulatorMetadata = null)
    {
        DiscreteGpuPreference.RegisterWindowsGpuPreference(executablePath, appInstance?.configManager?.PreferDiscreteGpu ?? true);
        ProcessStartInfo startInfo = BuildEmulatorStartInfo(executablePath, launchArguments, workingDirectory, emulatorMetadata);

        if (startInfo == null)
        {
            GD.PrintErr($"[Proton] cannot start {emulatorMetadata?.Name}: Steam has no Proton installed. Install Proton Experimental from the Steam library (Tools).");
            return null;
        }

        return Process.Start(startInfo);
    }

    // The emulator's Windows build, started through Proton. It may read games, saves and other
    // emulators' files kept outside the home folder, so those folders are shared with it.
    private ProcessStartInfo BuildProtonStartInfo(string executablePath, string launchArguments, string workingDirectory)
    {
        ConfigManager configManager = appInstance?.configManager;
        var sharedFolders = new List<string> { configManager?.RomsPath, configManager?.SavesPath, configManager?.EmulatorsPath };
        string prefixFolder = Path.Combine(Path.GetFullPath(workingDirectory), EmulatorMeta.ProtonPrefixFolderName);

        ProcessStartInfo startInfo = ProtonRunner.BuildStartInfo(executablePath, prefixFolder, launchArguments, sharedFolders);

        if (startInfo != null)
        {
            startInfo.WorkingDirectory = workingDirectory;
            startInfo.CreateNoWindow = true;
        }

        return startInfo;
    }

    private static string PathForEmulator(EmulatorMeta emulatorMetadata, string path)
    {
        return emulatorMetadata?.RunsThroughProtonHere == true ? ProtonRunner.ToWindowsPath(path) : path;
    }

    private ProcessStartInfo BuildEmulatorStartInfo(string executablePath, string launchArguments, string workingDirectory, EmulatorMeta emulatorMetadata)
    {
        ProcessStartInfo processStartInfo = emulatorMetadata?.RunsThroughProtonHere == true
            ? BuildProtonStartInfo(executablePath, launchArguments, workingDirectory)
            : new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = launchArguments,
                WorkingDirectory = workingDirectory,
                CreateNoWindow = true,
                UseShellExecute = false
            };

        if (processStartInfo == null)
        {
            return null;
        }

        DiscreteGpuPreference.ApplyToProcess(processStartInfo, appInstance?.configManager?.PreferDiscreteGpu ?? true);
        ApplyLaunchEnvironment(processStartInfo, emulatorMetadata, workingDirectory);
        ApplyStreamHostEnvironment(processStartInfo);
        ApplySteamWindowEnvironment(processStartInfo);
        return processStartInfo;
    }

    // Linux: a game hosted for guests is captured as an X11 window, so on a Wayland desktop the
    // emulator is told to open its window through XWayland.
    private void ApplyStreamHostEnvironment(ProcessStartInfo processStartInfo)
    {
        if (!OperatingSystem.IsLinux() || appInstance?.inputLayer == null || !appInstance.inputLayer.IsStreamSessionRequested)
        {
            return;
        }

        ApplyXWaylandEnvironment(processStartInfo);
    }

    // Linux under Steam: Steam feeds its virtual pads only to the window it counts as the game's,
    // and it finds that window through X11 and its overlay. An emulator on a native Wayland window
    // (xbased and gopher64 through SDL3) or without the overlay (sharun AppImages such as Dolphin
    // drop LD_PRELOAD) got no input at all. So the emulator opens on XWayland, as the app itself
    // does (SteamDisplayDriver), and sharun is told to keep the overlay preload.
    private static void ApplySteamWindowEnvironment(ProcessStartInfo processStartInfo)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("SteamAppId")))
        {
            return;
        }

        string preload = System.Environment.GetEnvironmentVariable("LD_PRELOAD") ?? "";

        if (preload.Contains("gameoverlayrenderer", StringComparison.Ordinal))
        {
            processStartInfo.Environment["SHARUN_ALLOW_LD_PRELOAD"] = "1";
        }

        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            ApplyXWaylandEnvironment(processStartInfo);
        }
    }

    // Taking WAYLAND_DISPLAY away moves most programs to X11; the other settings name X11 for Qt,
    // SDL 2 and 3 (SDL_VIDEODRIVER, SDL_VIDEO_DRIVER) and GTK outright.
    private static void ApplyXWaylandEnvironment(ProcessStartInfo processStartInfo)
    {
        if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("DISPLAY")))
        {
            return;
        }

        processStartInfo.Environment.Remove("WAYLAND_DISPLAY");
        processStartInfo.Environment["QT_QPA_PLATFORM"] = "xcb";
        processStartInfo.Environment["SDL_VIDEODRIVER"] = "x11";
        processStartInfo.Environment["SDL_VIDEO_DRIVER"] = "x11";
        processStartInfo.Environment["GDK_BACKEND"] = "x11";
    }

    private void ApplyLaunchEnvironment(ProcessStartInfo processStartInfo, EmulatorMeta emulatorMetadata, string emulatorInstallDirectory)
    {
        if (emulatorMetadata?.LaunchEnv == null)
        {
            return;
        }

        string currentOperatingSystem = OS.GetName().ToLower();

        if (!emulatorMetadata.LaunchEnv.TryGetValue(currentOperatingSystem, out var environmentVariables) || environmentVariables == null)
        {
            return;
        }

        foreach (var environmentVariable in environmentVariables)
        {
            string resolvedValue = environmentVariable.Value.Replace("{emulator_dir}", emulatorInstallDirectory);
            processStartInfo.Environment[environmentVariable.Key] = resolvedValue;

            if (environmentVariable.Key == "HOME" && HostPlatform.IsMacOS)
            {
                Directory.CreateDirectory(Path.Combine(resolvedValue, "Library", "Application Support"));
            }
        }
    }

    // With a recomp id, the game's installed recomp starts instead of its emulator.
    // openLauncher opens that recomp's own launcher.
    public async void LaunchEmulatorWithGame(Game game, string recompId = null, bool openLauncher = false)
    {
        if (game == null)
        {
            GD.PrintErr("Game object is null.");
            return;
        }

        if (game.System == null)
        {
            GD.PrintErr("Game.System is null.");
            return;
        }

        if (IsEmulatorLaunching || IsEmulatorRunning)
        {
            GD.Print("An emulator is already starting or running; ignoring the launch request.");
            return;
        }

        SetEmulatorLaunching(true);

        try
        {
            if (!string.IsNullOrEmpty(recompId))
            {
                await LaunchRecomp(game, recompId, openLauncher);
            }

            else if (PcGames.IsPcGame(game))
            {
                LaunchPcGame(game);
            }

            else
            {
                await LaunchEmulatorWithGameInternal(game);
            }
        }

        finally
        {
            // A launch that ended while another game was starting leaves that game's state alone.
            if (!launchStateBelongsToAnotherGame)
            {
                SetEmulatorLaunching(false);
            }

            launchStateBelongsToAnotherGame = false;
        }
    }

    private bool launchStateBelongsToAnotherGame;

    private enum SetupEnd
    {
        Done,
        Failed,
        Stopped,
        WantsPackages
    }

    // Runs a port's setup step as an item in the downloads list. The rest of GillCube stays usable.
    // transfer is its item when it waited there for its turn.
    private async Task<(SetupEnd End, string Failure)> RunRecompSetup(Game game, RecompInstallRecord record, RecompLaunchPlan plan, DownloadManager.ExternalTransfer transfer)
    {
        string setupTitle = string.IsNullOrEmpty(plan.PrepareLabel)
            ? $"Setting up {record.ProjectName}."
            : $"Setting up {record.ProjectName}: {plan.PrepareLabel.TrimEnd('.')}.";
        RecompSetupName = record.ProjectName;
        RecompSetupId = record.Id;
        startingBuildRecompId = null;
        RecompSetupGameId = game.Id;
        RecompSetupEntryName = SetupEntryName(record.ProjectName);
        recompSetupStopped = false;

        DownloadManager.ExternalTransfer setupTransfer = transfer ?? appInstance.downloadManager?.BeginExternalTransfer(RecompSetupEntryName);

        // From now on the game's details panel shows the progress too.
        if (setupTransfer != null)
        {
            setupTransfer.gameId = game.Id.ToString();
        }

        appInstance.downloadManager?.ReportExternalTransferStage(setupTransfer, "");
        appInstance.downloadManager?.ReportExternalTransferProgress(setupTransfer, 0, 100);
        SetRecompSetupStatus($"{setupTitle} This only happens once.");
        SetEmulatorLaunching(false);
        string failure = null;

        try
        {
            // A build kit says which stage it is at. Its lines arrive on another thread.
            RecompSetupOutput.Clear();
            LastRecompSetupFailed = false;
            failure = await RecompSetup.RunPrepareAsync(appInstance.configManager, plan,
                (doing, percent) =>
                {
                    appInstance.downloadManager?.ReportExternalTransferStage(setupTransfer, doing);
                    appInstance.downloadManager?.ReportExternalTransferProgress(setupTransfer, Math.Clamp(percent, 0, 100), 100);
                    Callable.From(() => ShowRecompSetupProgress($"{setupTitle} {doing}", percent)).CallDeferred();
                },
                RecompSetupOutput);

            if (failure != null && recompSetupStopped)
            {
                LastRecompStartFailure = $"The setup of {record.ProjectName} was stopped. Press Play to start it again.";
                return (SetupEnd.Stopped, failure);
            }

            if (failure != null && plan.PackagesWanted.Count > 0)
            {
                RecompPackageRequest = new PackageRequest(game, record.Id, record.ProjectName, plan.PackagesWanted.ToList());
                return (SetupEnd.WantsPackages, failure);
            }

            if (failure != null)
            {
                LastRecompSetupFailed = true;
                failure += plan.PrepareLogPath == null ? "" : $" Everything it printed is in {plan.PrepareLogPath}.";
            }

            return (failure == null ? SetupEnd.Done : SetupEnd.Failed, failure);
        }

        finally
        {
            appInstance.downloadManager?.CompleteExternalTransfer(setupTransfer, failure == null);
            RecompSetupGameId = -1;
            RecompSetupId = null;
            RecompSetupEntryName = null;
            isRecompSetupRunning = false;
            SetRecompSetupStatus(null);
        }
    }

    private static string SetupEntryName(string projectName) => $"Setting up {projectName}";

    // A port the player agreed to build. Builds run one at a time, in this order. One whose game
    // is still downloading lets the next one go first.
    private class WaitingBuild
    {
        public Game Game;
        public string RecompId;
        public string EntryName;
        public DownloadManager.ExternalTransfer Transfer;

        // GillCube already tried to download what the build reads, so it isn't tried again.
        public bool TriedDownload;
    }

    private readonly List<WaitingBuild> waitingBuilds = new List<WaitingBuild>();
    private bool isStartingQueuedBuild;

    // The build that was just taken out of the line and has not begun yet.
    private string startingBuildRecompId;

    // The names of the builds in line, first one first. The one that runs isn't among them.
    public List<string> WaitingBuildNames => waitingBuilds.Select(build => build.EntryName).ToList();

    public event Action BuildQueueChanged;

    public bool IsRecompSetupBusy => isRecompSetupRunning || isStartingQueuedBuild || waitingBuilds.Count > 0;

    public bool IsRecompBuildInLine(string recompId)
    {
        return string.Equals(RecompSetupId, recompId, StringComparison.OrdinalIgnoreCase)
            || (startingBuildRecompId != null && string.Equals(startingBuildRecompId, recompId, StringComparison.OrdinalIgnoreCase))
            || waitingBuilds.Any(build => string.Equals(build.RecompId, recompId, StringComparison.OrdinalIgnoreCase));
    }

    public void QueueRecompBuild(Game game, string recompId, string projectName, bool triedDownload = false)
    {
        if (IsRecompBuildInLine(recompId))
        {
            return;
        }

        var build = new WaitingBuild { Game = game, RecompId = recompId, EntryName = SetupEntryName(projectName), TriedDownload = triedDownload };
        build.Transfer = appInstance.downloadManager?.BeginExternalTransfer(build.EntryName);
        appInstance.downloadManager?.ReportExternalTransferProgress(build.Transfer, 0, 100);
        appInstance.downloadManager?.ReportExternalTransferStage(build.Transfer, DownloadProgressDisplay.WaitingStage);
        waitingBuilds.Add(build);
        GD.Print($"[Recomps] {recompId} is in line to be built, number {waitingBuilds.Count}.");
        BuildQueueChanged?.Invoke();
    }

    // Takes a build that hasn't started out of the line, by its name in the downloads list or its port.
    public bool CancelWaitingBuild(string nameOrRecompId)
    {
        WaitingBuild build = waitingBuilds.FirstOrDefault(waiting => waiting.EntryName == nameOrRecompId || string.Equals(waiting.RecompId, nameOrRecompId, StringComparison.OrdinalIgnoreCase));

        if (build == null)
        {
            return false;
        }

        waitingBuilds.Remove(build);
        RecompSetup.ForgetPickedParts(build.RecompId);
        appInstance.downloadManager?.CompleteExternalTransfer(build.Transfer, false);
        BuildQueueChanged?.Invoke();
        return true;
    }

    public bool CanMoveBuild(string entryName, int direction)
    {
        int index = waitingBuilds.FindIndex(build => build.EntryName == entryName);
        return index >= 0 && index + direction >= 0 && index + direction < waitingBuilds.Count;
    }

    // direction is -1 for one place sooner and 1 for one place later. The build that runs keeps running.
    public void MoveBuild(string entryName, int direction)
    {
        if (CanMoveBuild(entryName, direction))
        {
            int index = waitingBuilds.FindIndex(build => build.EntryName == entryName);
            (waitingBuilds[index], waitingBuilds[index + direction]) = (waitingBuilds[index + direction], waitingBuilds[index]);
            BuildQueueChanged?.Invoke();
        }
    }

    // A build uses the whole processor, so none starts while a game is open.
    private void ServeBuildQueue()
    {
        if (waitingBuilds.Count == 0 || isRecompSetupRunning || isStartingQueuedBuild || IsEmulatorLaunching || IsEmulatorRunning)
        {
            return;
        }

        WaitingBuild next = waitingBuilds.FirstOrDefault(build => appInstance.downloadManager?.IsDownloadingGame(build.Game.Id.ToString()) != true);

        if (next != null)
        {
            waitingBuilds.Remove(next);
            isStartingQueuedBuild = true;
            startingBuildRecompId = next.RecompId;
            RunQueuedBuild(next);
            BuildQueueChanged?.Invoke();
        }
    }

    private async void RunQueuedBuild(WaitingBuild build)
    {
        bool hasRun = false;

        try
        {
            LastRecompSetupFailed = false;
            RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, build.RecompId);

            if (record == null)
            {
                return;
            }

            CatalogRecomp catalogEntry = RecompLibrary.FindCatalogEntry(build.RecompId);
            RecompLaunchPlan plan = RecompSetup.Plan(appInstance.configManager, record, catalogEntry, build.Game, out string failure);
            failure ??= await Task.Run(() => RecompSetup.WriteFiles(plan));

            if (failure == null && plan.Prepare != null)
            {
                hasRun = true;
                (SetupEnd end, failure) = await RunRecompSetup(build.Game, record, plan, build.Transfer);

                if (end is SetupEnd.Stopped or SetupEnd.WantsPackages)
                {
                    return;
                }
            }

            if (failure == null)
            {
                recompReadyName = record.ProjectName;
                GD.Print($"[Recomps] {record.Id} is built; it starts at the next Play.");
                return;
            }

            GD.PrintErr($"[Recomps] cannot build {record.Id} for {build.Game.Name}: {failure}");
            LastRecompStartFailure = failure;
            FailedQueuedBuild = (build.Game, build.RecompId, build.TriedDownload);
        }

        catch (Exception exception)
        {
            LastRecompStartFailure = "The port's setup didn't start.";
            GD.PrintErr($"[Recomps] an exception occurred while building {build.RecompId}: {exception.Message}");
        }

        finally
        {
            if (!hasRun)
            {
                appInstance.downloadManager?.CompleteExternalTransfer(build.Transfer, false);
            }

            isStartingQueuedBuild = false;
            startingBuildRecompId = null;
            EmitSignal(SignalName.EmulatorLaunchStateChanged);
            BuildQueueChanged?.Invoke();
        }
    }

    // The build in line that LastRecompStartFailure is about, or null when Play was pressed.
    private (Game Game, string RecompId, bool TriedDownload)? FailedQueuedBuild;

    public (Game Game, string RecompId, bool TriedDownload)? TakeFailedQueuedBuild()
    {
        var failed = FailedQueuedBuild;
        FailedQueuedBuild = null;
        return failed;
    }

    // The connection to the other players of a lobby, while the game that starts or runs uses it.
    public LanTunnel LanSession { get; set; }

    private async Task LaunchGillCubeRecomp(Game game, RecompInstallRecord record, bool openLauncher)
    {
        try
        {
            CatalogRecomp catalogEntry = RecompCatalog.Entries.FirstOrDefault(entry => string.Equals(entry.Id, record.Id, StringComparison.OrdinalIgnoreCase));
            RecompLaunchPlan plan = RecompSetup.Plan(appInstance.configManager, record, catalogEntry, game, out string failure);

            if (openLauncher && failure == null && plan?.Launcher == null)
            {
                failure = $"GillCube couldn't find {record.ProjectName}'s launcher.";
            }

            failure ??= plan == null ? null : await Task.Run(() => RecompSetup.WriteFiles(plan));

            if (failure == null && plan.Prepare != null && isRecompSetupRunning)
            {
                LastRecompStartFailure = $"{RecompSetupName} is still being set up. Its progress is in Installs.";
                return;
            }

            if (failure == null && plan.Prepare != null)
            {
                (SetupEnd end, failure) = await RunRecompSetup(game, record, plan, null);

                if (end is SetupEnd.Stopped or SetupEnd.WantsPackages)
                {
                    launchStateBelongsToAnotherGame = IsEmulatorLaunching || IsEmulatorRunning;
                    return;
                }

                // The player may have started another game while this one was set up.
                if (IsEmulatorLaunching || IsEmulatorRunning)
                {
                    launchStateBelongsToAnotherGame = true;

                    if (failure == null)
                    {
                        recompReadyName = record.ProjectName;
                        GD.Print($"[Recomps] {record.Id} is set up while another game is open; it starts at the next Play.");
                        return;
                    }
                }

                else
                {
                    SetEmulatorLaunching(true);
                }

                // After a long build the player may be away, so the game waits for Play.
                if (failure == null && !plan.StartAfterPrepare)
                {
                    recompReadyName = record.ProjectName;
                    GD.Print($"[Recomps] {record.Id} is built; it starts at the next Play.");
                    return;
                }

                // The setup step can make the program that starts the game, so the start is
                // worked out again now that it has run.
                if (failure == null && plan.Start == null)
                {
                    plan = RecompSetup.Plan(appInstance.configManager, record, catalogEntry, game, out failure);
                    failure ??= plan?.Start == null ? $"GillCube couldn't tell which program starts {record.ProjectName}." : null;

                    // Its settings files belong to the finished build, so they are written now.
                    failure ??= RecompSetup.WriteFiles(plan);
                }
            }

            if (failure != null)
            {
                LastRecompStartFailure = failure;
                GD.PrintErr($"[Recomps] cannot start {record.Id} for {game.Name}: {failure}");
                return;
            }

            RecompRun run = openLauncher ? plan.Launcher : plan.Start;

            if (LanSession != null && !openLauncher)
            {
                RecompSetup.UseLan(run, RecompSetup.LanOf(catalogEntry), LanSession, plan.InstallFolder);
            }

            ProcessStartInfo startInfo = RecompSetup.ToStartInfo(appInstance.configManager, record, run, false);

            if (startInfo == null)
            {
                LastRecompStartFailure = "Proton was not found.";
                return;
            }

            SaveSyncManager.RecompStartSync saveSync = appInstance.saveSyncManager == null ? null : await appInstance.saveSyncManager.SyncRecompBeforeLaunch(game, record.Id);

            if (saveSync?.Blocked == true)
            {
                LastRecompStartFailure = $"GillCube couldn't put the newer save of {game.Name} in place. Close anything that uses its saves and try again."
                    + (saveSync.CanStartOnSecondTry ? " If that doesn't help, the game starts with the saves on this PC." : "");
                return;
            }

            Game saveGame = saveSync?.SaveGame;

            GD.Print(appInstance.configManager.WithoutChosenPortFiles($"[Recomps] starting {(openLauncher ? "the launcher of " : "")}{record.Id} {record.ReleaseTag} for {game.Name}: {startInfo.FileName} {string.Join(" ", startInfo.ArgumentList)}{startInfo.Arguments}"));
            DiscreteGpuPreference.ApplyToGame(startInfo, appInstance.configManager.PreferDiscreteGpu);
            ControllerMappings.ApplyToGame(startInfo);
            RecompSetup.NoteGameFile(appInstance.configManager, plan);
            Process recompProcess = Process.Start(startInfo);

            if (recompProcess == null)
            {
                DiscardRecompSaveSession(saveGame);
                LastRecompStartFailure = $"{record.ProjectName} didn't start.";
                GD.PrintErr($"[Recomps] {record.Id} did not start. Process.Start returned null.");
                return;
            }

            if (run.Follow != null)
            {
                Process followed = await Task.Run(() => RecompSetup.FindFollowedProcess(recompProcess, plan.Start.Follow, plan.InstallFolder, TimeSpan.FromSeconds(90)));

                if (followed != null)
                {
                    GD.Print($"[Recomps] following {plan.Start.Follow} (process {followed.Id}), which the launcher started.");
                    recompProcess = followed;
                }

                else
                {
                    GD.PrintErr($"[Recomps] {plan.Start.Follow} didn't appear within 90 seconds; GillCube tracks the launcher instead.");
                }
            }

            activeEmulatorProcess = recompProcess;
            activeGame = null;
            activePortOrPcGame = game;
            activeRecompSaveGame = saveGame;
            activeSessionIsRecomp = true;
            ActiveRecompId = record.Id;
            activeLauncherFolder = openLauncher ? plan.InstallFolder : null;
            activeRecompExitMessages = openLauncher ? null : plan.ExitMessages;
            activeRecompRelaunchPrograms = run.RelaunchPrograms.Count > 0 ? run.RelaunchPrograms : null;
            activeRecompCloseRequested = false;
            secondsWaitingForRelaunch = 0.0;
            activeSessionStart = DateTime.UtcNow;
            BeginEmulatorLivenessGrace();
            SetFrontendBackgrounded(true);
        }

        catch (Exception exception)
        {
            LastRecompStartFailure = $"{record.ProjectName} didn't start.";
            GD.PrintErr($"[Recomps] an exception occurred while starting {record.Id}: {exception.Message}");
        }
    }

    // What the recomp being set up is doing, for the screen, while its one-time setup step runs.
    public string RecompSetupStatus { get; private set; }

    // A port whose setup finished and that waits for Play, until the message about it is shown.
    private string recompReadyName;

    public string TakeRecompReadyName()
    {
        string name = recompReadyName;
        recompReadyName = null;
        return name;
    }

    // The recomp whose setup step runs, by its project's name. The id is null when none runs.
    public string RecompSetupName { get; private set; }
    public string RecompSetupId { get; private set; }

    // The game whose recomp is being set up, or -1, and the setup's name in the downloads list.
    public int RecompSetupGameId { get; private set; } = -1;
    public string RecompSetupEntryName { get; private set; }

    private bool recompSetupStopped;

    // Stops the setup step that runs now. The player asked for it, so no failure is reported.
    public void StopRecompSetup()
    {
        if (isRecompSetupRunning)
        {
            recompSetupStopped = true;
            RecompSetup.StopRunningPrepare();
        }
    }

    private bool isRecompSetupRunning;

    // What the setup step printed, for the readout the player can open while it runs and after it
    // failed. True below when the last failure came from a setup step, so there is output to show.
    public SetupOutputBuffer RecompSetupOutput { get; } = new SetupOutputBuffer();
    public bool LastRecompSetupFailed { get; private set; }

    // A setup that stopped because the system lacks packages. The player is asked before any is installed.
    public record PackageRequest(Game Game, string RecompId, string ProjectName, List<string> Packages);

    public PackageRequest RecompPackageRequest { get; private set; }

    public PackageRequest TakeRecompPackageRequest()
    {
        PackageRequest request = RecompPackageRequest;
        RecompPackageRequest = null;
        return request;
    }

    public override void _ExitTree()
    {
        RecompSetup.StopRunningPrepare();
    }

    // How far the setup step is, from 0 to 100, when it says. 0 for a step that doesn't.
    public int RecompSetupPercent { get; private set; }

    private void SetRecompSetupStatus(string status, int percent = 0)
    {
        isRecompSetupRunning = status != null;
        RecompSetupStatus = status;
        RecompSetupPercent = Math.Clamp(percent, 0, 100);
        EmitSignal(SignalName.EmulatorLaunchStateChanged);
    }

    // A progress line that arrives after the setup step has ended is dropped.
    private void ShowRecompSetupProgress(string status, int percent)
    {
        if (isRecompSetupRunning && (status != RecompSetupStatus || Math.Max(percent, 0) != RecompSetupPercent))
        {
            GD.Print($"[Recomps] on screen: {status}{(percent >= 0 ? $" ({percent} %)" : "")}");
            SetRecompSetupStatus(status, percent);
        }
    }

    // The programs that are the running recomp, when it closes and starts itself again as a new
    // process (a game that changes mode from its own menus). Null for every other recomp.
    private List<string> activeRecompRelaunchPrograms;
    private bool activeRecompCloseRequested;
    private double secondsWaitingForRelaunch;
    private double secondsSinceRelaunchCheck;

    // How long GillCube looks for the game's next process after one ends, before the session is over.
    private const double RecompRelaunchWaitSeconds = 6.0;

    // True while a recomp that starts itself again is between two processes, or has just moved to
    // its next one. The play session carries on.
    private bool IsRecompRelaunching(double delta)
    {
        if (!activeSessionIsRecomp || activeRecompRelaunchPrograms == null || activeRecompCloseRequested || !activeEmulatorProcess.HasExited)
        {
            return false;
        }

        if (secondsWaitingForRelaunch > 0.0)
        {
            secondsWaitingForRelaunch += delta;
            secondsSinceRelaunchCheck += delta;

            if (secondsSinceRelaunchCheck < 0.5)
            {
                return true;
            }
        }

        else
        {
            secondsWaitingForRelaunch = delta > 0.0 ? delta : 0.001;
        }

        secondsSinceRelaunchCheck = 0.0;
        Process next = RecompSetup.FindRunningProgram(activeRecompRelaunchPrograms);

        if (next != null)
        {
            GD.Print($"[Recomps] the game started itself again as {Path.GetFileName(next.MainModule?.FileName ?? "a new process")} (process {next.Id}); the session carries on.");
            activeEmulatorProcess = next;
            secondsWaitingForRelaunch = 0.0;
            return true;
        }

        return secondsWaitingForRelaunch < RecompRelaunchWaitSeconds;
    }

    // The port GillCube started that runs now, or null.
    public string ActiveRecompId { get; private set; }

    // The port's folder while its own launcher is open. The session lasts as long as any program
    // from that folder runs, because a launcher may close once it has started the game.
    private string activeLauncherFolder;
    private Task<Process> launcherSearch;

    private const int LauncherSearches = 4;
    private const int LauncherSearchPauseMilliseconds = 500;

    private bool IsLauncherSessionGoingOn()
    {
        if (activeLauncherFolder == null || activeRecompCloseRequested || !activeEmulatorProcess.HasExited)
        {
            return false;
        }

        string folder = activeLauncherFolder;
        launcherSearch ??= Task.Run(() => FindNextProgramOfLauncher(folder));

        if (!launcherSearch.IsCompleted)
        {
            return true;
        }

        Process next = launcherSearch.IsCompletedSuccessfully ? launcherSearch.Result : null;
        launcherSearch = null;

        if (next == null)
        {
            return false;
        }

        GD.Print($"[Recomps] the launcher's session carries on with process {next.Id}.");
        activeEmulatorProcess = next;
        return true;
    }

    private static Process FindNextProgramOfLauncher(string folder)
    {
        for (int search = 0; search < LauncherSearches; search++)
        {
            if (RecompSetup.FindProgramsIn(folder).FirstOrDefault() is Process next)
            {
                return next;
            }

            System.Threading.Thread.Sleep(LauncherSearchPauseMilliseconds);
        }

        return null;
    }

    // Ends the launcher and the game it may have started on its own.
    private static void CloseProgramsOfLauncher(string folder)
    {
        foreach (Process program in RecompSetup.FindProgramsIn(folder))
        {
            try
            {
                program.Kill(true);
            }

            catch (Exception killFailure)
            {
                GD.PrintErr($"Could not close a program of the port: {killFailure.Message}");
            }
        }
    }

    // What the running recomp's exit codes mean, from its setup.
    private Dictionary<int, string> activeRecompExitMessages;

    // A PC game is its own program. On Linux it runs through Proton, and that process stays open
    // until the game closes.
    private void LaunchPcGame(Game game)
    {
        try
        {
            ProcessStartInfo startInfo = PcGames.BuildStartInfo(appInstance.configManager, game);

            if (startInfo == null)
            {
                GD.PrintErr($"[PC] cannot start {game.Name}: no program has been chosen for it, or Proton was not found.");
                return;
            }

            GD.Print($"[PC] starting {game.Name}: {startInfo.FileName} {string.Join(" ", startInfo.ArgumentList)}");
            DiscreteGpuPreference.ApplyToGame(startInfo, appInstance.configManager.PreferDiscreteGpu);
            ControllerMappings.ApplyToGame(startInfo);
            Process gameProcess = Process.Start(startInfo);

            if (gameProcess == null)
            {
                GD.PrintErr($"[PC] {game.Name} did not start. Process.Start returned null.");
                return;
            }

            activeEmulatorProcess = gameProcess;
            activeGame = null;
            activePortOrPcGame = game;
            activeSessionIsPcGame = true;
            activeSessionStart = DateTime.UtcNow;
            BeginEmulatorLivenessGrace();
            SetFrontendBackgrounded(true);
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[PC] an exception occurred while starting {game.Name}: {exception.Message}");
        }
    }

    // Why the last recomp GillCube tried to start didn't start, in words for the player.
    public string LastRecompStartFailure { get; private set; }

    public string TakeRecompStartFailure()
    {
        string failure = LastRecompStartFailure;
        LastRecompStartFailure = null;
        return failure;
    }

    // A recomp is its own program. One GillCube installed starts directly, so the session lasts as
    // long as the game's own process. One installed in RecompLauncher starts through its --play
    // process, which stays open until the game closes.
    private async Task LaunchRecomp(Game game, string recompId, bool openLauncher)
    {
        LastRecompStartFailure = null;
        FailedQueuedBuild = null;
        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, recompId);

        if (record != null)
        {
            await LaunchGillCubeRecomp(game, record, openLauncher);
            return;
        }

        try
        {
            RecompLauncher.AddRomFolders(appInstance.configManager, new[] { appInstance.configManager.RomsPath, appInstance.configManager.LocalLibraryPath });
            ProcessStartInfo startInfo = RecompLauncher.BuildPlayStartInfo(appInstance.configManager, recompId);

            if (startInfo == null)
            {
                GD.PrintErr($"Cannot start {game.Name}: RecompLauncher was not found.");
                return;
            }

            GD.Print($"Starting recomp {recompId} of {game.Name} through RecompLauncher: {startInfo.FileName}");
            DiscreteGpuPreference.ApplyToGame(startInfo, appInstance.configManager.PreferDiscreteGpu);
            ControllerMappings.ApplyToGame(startInfo);
            Process recompProcess = Process.Start(startInfo);

            if (recompProcess == null)
            {
                GD.PrintErr("Failed to start RecompLauncher. Process.Start returned null.");
                return;
            }

            activeEmulatorProcess = recompProcess;
            activeGame = null;
            activePortOrPcGame = game;
            activeSessionIsRecomp = true;
            activeSessionStart = DateTime.UtcNow;
            BeginEmulatorLivenessGrace();
            SetFrontendBackgrounded(true);
        }

        catch (Exception exception)
        {
            GD.PrintErr($"An exception occurred while starting the recomp: {exception.Message}");
        }
    }

    // Opens RecompLauncher's full-screen view, where recomps are found, installed and set up.
    // GillCube's game folders are added to its scan list first, so it can offer the player's own copies.
    public bool OpenRecompLauncher(string recompId = null)
    {
        if (IsEmulatorLaunching || IsEmulatorRunning)
        {
            return false;
        }

        RecompLauncher.AddRomFolders(appInstance.configManager, new[] { appInstance.configManager.RomsPath, appInstance.configManager.LocalLibraryPath });
        ProcessStartInfo startInfo = RecompLauncher.BuildBigPictureStartInfo(appInstance.configManager, recompId);

        if (startInfo == null)
        {
            return false;
        }

        try
        {
            DiscreteGpuPreference.ApplyToGame(startInfo, appInstance.configManager.PreferDiscreteGpu);
            ControllerMappings.ApplyToGame(startInfo);
            using Process launcherProcess = Process.Start(startInfo);
            return launcherProcess != null;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Could not open RecompLauncher: {exception.Message}");
            return false;
        }
    }

    public bool IsUnusableAndroidBuildInstalled(string emulatorName)
    {
        if (!AndroidApps.IsAvailable)
        {
            return false;
        }

        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);
        return emulatorMetadata != null && emulatorMetadata.AndroidNeedsDirectBuild && AndroidApps.IsFromPlayStore(emulatorMetadata.AndroidPackage);
    }

    public bool CanLaunchGamesOnThisPlatform(string emulatorName)
    {
        if (!AndroidApps.IsAvailable)
        {
            return true;
        }

        return !string.IsNullOrEmpty(LoadEmulatorMetadataFromDisk(emulatorName)?.AndroidLaunch?.Activity);
    }

    public bool LaunchNeedsFolderAccess(Game game)
    {
        string mappedEmulatorName = GetMappedEmulator(game?.System?.Slug);
        return AndroidApps.IsAvailable && LoadEmulatorMetadataFromDisk(mappedEmulatorName)?.AndroidLaunch?.PassesGameAsDocument == true;
    }

    public string ResolveGamePath(Game game)
    {
        if (game?.System == null || game.Files == null || game.Files.Count == 0)
        {
            return null;
        }

        return RomLocation.For(appInstance.configManager, game);
    }

    public static string ResolveInstalledAndroidPackage(EmulatorMeta emulatorMetadata)
    {
        if (emulatorMetadata == null)
        {
            return null;
        }

        if (AndroidApps.IsInstalled(emulatorMetadata.AndroidPackage))
        {
            return emulatorMetadata.AndroidPackage;
        }

        return emulatorMetadata.AndroidAlternatePackages?.FirstOrDefault(AndroidApps.IsInstalled);
    }

    public string FindAndroidCoreNeedingSetup(Game game, out string coreDisplayName)
    {
        coreDisplayName = null;

        if (!AndroidApps.IsAvailable || game?.System == null)
        {
            return null;
        }

        var emulatorMetadata = LoadEmulatorMetadataFromDisk(GetMappedEmulator(game.System.Slug));

        if (emulatorMetadata?.CoreDisplayNames == null)
        {
            return null;
        }

        string selectedCore = ResolveSelectedCore(emulatorMetadata, game.System.Slug);

        if (selectedCore == null || appInstance.configManager.IsAndroidCoreSetUp(selectedCore))
        {
            return null;
        }

        coreDisplayName = emulatorMetadata.CoreDisplayNames.TryGetValue(selectedCore, out string displayName) ? displayName : selectedCore;
        return selectedCore;
    }

    public string FindAndroidExitHintToShow(Game game, out string emulatorName, out string emulatorDisplayName)
    {
        emulatorName = null;
        emulatorDisplayName = null;

        if (!AndroidApps.IsAvailable || game?.System == null)
        {
            return null;
        }

        string mappedEmulator = GetMappedEmulator(game.System.Slug);
        var emulatorMetadata = LoadEmulatorMetadataFromDisk(mappedEmulator);

        if (emulatorMetadata == null || appInstance.configManager.HasShownAndroidExitHint(mappedEmulator))
        {
            return null;
        }

        emulatorName = mappedEmulator;
        emulatorDisplayName = emulatorMetadata.Name ?? mappedEmulator;
        return string.IsNullOrEmpty(emulatorMetadata.AndroidExitHint) ? DefaultAndroidExitHint : emulatorMetadata.AndroidExitHint;
    }

    private const string DefaultAndroidExitHint = "Use the emulator's own menu to leave the game, then switch back to GillCube from Recents.";

    public bool OpenEmulatorAppForSystem(string systemSlug)
    {
        string installedPackage = ResolveInstalledAndroidPackage(LoadEmulatorMetadataFromDisk(GetMappedEmulator(systemSlug)));
        return installedPackage != null && AndroidApps.LaunchApp(installedPackage);
    }

    private void LaunchOnAndroid(Game game, EmulatorMeta emulatorMetadata)
    {
        string installedPackage = ResolveInstalledAndroidPackage(emulatorMetadata) ?? emulatorMetadata.AndroidPackage;
        string gamePath = ResolveGamePath(game);
        var resolvedExtras = new Dictionary<string, string>();

        if (emulatorMetadata.AndroidLaunch.Extras != null)
        {
            string coreFileName = ResolveAndroidCoreFileName(emulatorMetadata, game.System.Slug);

            foreach (var extra in emulatorMetadata.AndroidLaunch.Extras)
            {
                resolvedExtras[extra.Key] = extra.Value
                    .Replace("{core_file}", coreFileName ?? "")
                    .Replace("{package}", installedPackage);
            }
        }

        bool opened = AndroidApps.OpenGameInApp(installedPackage, emulatorMetadata.AndroidLaunch, gamePath, resolvedExtras);
        GD.Print($"[Android] launch {game.Name} in {emulatorMetadata.Name}: {(opened ? "opened" : "failed")}");
    }

    private string ResolveAndroidCoreFileName(EmulatorMeta emulatorMetadata, string systemSlug)
    {
        string selectedCore = ResolveSelectedCore(emulatorMetadata, systemSlug);

        if (selectedCore == null)
        {
            return null;
        }

        if (emulatorMetadata.AndroidCoreAliases != null && emulatorMetadata.AndroidCoreAliases.TryGetValue(selectedCore, out string androidCore))
        {
            selectedCore = androidCore;
        }

        return emulatorMetadata.ResolveCoreRelativePath(selectedCore, "android");
    }

    private async Task LaunchEmulatorWithGameInternal(Game game)
    {

        string mappedEmulatorName = GetMappedEmulator(game.System.Slug);

        if (string.IsNullOrEmpty(mappedEmulatorName))
        {
            GD.PrintErr($"No emulator mapped for system: {game.System.Name} ({game.System.Slug})");
            return;
        }

        var emulatorMetadata = LoadEmulatorMetadataFromDisk(mappedEmulatorName);

        if (emulatorMetadata == null)
        {
            GD.PrintErr($"Meta file not found for emulator: {mappedEmulatorName}");
            return;
        }

        if (AndroidApps.IsAvailable)
        {
            LaunchOnAndroid(game, emulatorMetadata);
            return;
        }

        try
        {
            string currentOperatingSystem = OS.GetName().ToLower();

            if (emulatorMetadata.EmulatorDirName == null || !emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
            {
                GD.PrintErr("EmulatorDirName is missing or does not contain key for the current OS.");
                return;
            }

            string emulatorInstallDirectory = Path.Combine(appInstance.configManager.EmulatorsPath, emulatorMetadata.EmulatorDirName[currentOperatingSystem]);
            string fullExecutablePath = ResolveExecutablePath(emulatorMetadata, currentOperatingSystem, emulatorInstallDirectory);

            if (string.IsNullOrEmpty(fullExecutablePath))
            {
                GD.PrintErr("No executable_name or executable_regex entry for the current OS.");
                return;
            }

            SaveStore.LinkEmulatorSaveDirectories(appInstance, mappedEmulatorName, emulatorMetadata, currentOperatingSystem, game.System.Slug);

            string selectedCore = ResolveSelectedCore(emulatorMetadata, game.System.Slug);

            if (selectedCore != null && !await UniversalInstaller.EnsureCoreInstalled(appInstance, mappedEmulatorName, emulatorMetadata, selectedCore, currentOperatingSystem))
            {
                GD.PrintErr($"Cannot launch {game.Name}: the {selectedCore} core is not installed and could not be downloaded.");
                return;
            }

            if (game.Files == null || game.Files.Count == 0)
            {
                GD.PrintErr("Game has no files.");
                return;
            }

            string fullRomPath = RomLocation.For(appInstance.configManager, game);

            string launchArguments = emulatorMetadata.LaunchArgsWithGame;

            if (string.IsNullOrEmpty(launchArguments))
            {
                GD.PrintErr("LaunchArgsWithGame is not defined in meta.json.");
                return;
            }

            launchArguments = launchArguments
                .Replace("{rom_path}", PathForEmulator(emulatorMetadata, fullRomPath))
                .Replace("{emulator_dir}", PathForEmulator(emulatorMetadata, Path.GetFullPath(emulatorInstallDirectory)));
            launchArguments = ResolveSystemPlaceholder(launchArguments, emulatorMetadata, game.System.Slug);

            ApplyGameFolderConfig(emulatorMetadata, emulatorInstallDirectory, currentOperatingSystem, game);

            string firmwarePath = ResolveFirmwarePath(game.System);
            BiosUpdatePending biosUpdate = BiosUpdate.PendingFor(firmwarePath, mappedEmulatorName);
            await EnsureFirmwareInstalled(emulatorMetadata, emulatorInstallDirectory, fullExecutablePath, firmwarePath, currentOperatingSystem, biosUpdate);
            await UnpackBiosArchive(emulatorMetadata, emulatorInstallDirectory, firmwarePath, currentOperatingSystem, biosUpdate);
            launchArguments = ApplyBiosArgumentsAndCopyFiles(launchArguments, firmwarePath, emulatorInstallDirectory, emulatorMetadata, currentOperatingSystem, game.System.Slug, biosUpdate);
            BiosUpdate.MarkApplied(biosUpdate);
            launchArguments = AppendDynamicSettingsToArguments(launchArguments, mappedEmulatorName, emulatorMetadata);
            launchArguments = ApplyNetplayArguments(launchArguments, emulatorMetadata, game.System.Slug);

            if (LanSession != null && emulatorMetadata.Lan != null)
            {
                launchArguments += " " + emulatorMetadata.Lan.FillArguments(LanSession, emulatorInstallDirectory, appInstance.netplayManager?.ResolvePlayerName());
            }

            if (emulatorMetadata.SettingsFields != null)
            {
                foreach (var settingField in emulatorMetadata.SettingsFields)
                {
                    string hiddenConfigRelativePath = settingField.ResolveConfigFileRelativePath(currentOperatingSystem);
                    string hiddenConfigSection = settingField.ResolveConfigSection(currentOperatingSystem);
                    string hiddenConfigKey = settingField.ResolveConfigKey(currentOperatingSystem);

                    if (settingField.Type == "hidden" && !string.IsNullOrEmpty(hiddenConfigRelativePath) && !string.IsNullOrEmpty(hiddenConfigSection) && !string.IsNullOrEmpty(hiddenConfigKey))
                    {
                        string stringValue = settingField.DefaultValueString;

                        if (stringValue != null && stringValue.Contains("{game_id}"))
                        {
                            stringValue = stringValue.Replace("{game_id}", game.Id.ToString());
                        }

                        string configFilePath = Path.Combine(emulatorInstallDirectory, hiddenConfigRelativePath);
                        var updaters = new IConfigurationUpdater[] { new JsonConfigurationUpdater(), new BmlConfigurationUpdater(), new YamlConfigurationUpdater(), new QtConfigurationUpdater(), new IniConfigurationUpdater() };

                        foreach (var updater in updaters)
                        {
                            if (updater.CanHandle(configFilePath))
                            {
                                updater.UpdateValue(configFilePath, hiddenConfigSection, hiddenConfigKey, stringValue, stringValue);
                                break;
                            }
                        }
                    }
                }
            }

            GameSystem currentGameSystem = appInstance.dataBus.systems.FirstOrDefault(s => s.Id == game.PlatformId);
            ApplyLaunchTimeSettings(mappedEmulatorName, emulatorMetadata, emulatorInstallDirectory, currentOperatingSystem);
            SignInXeniaProfile(emulatorMetadata, emulatorInstallDirectory);
            ApplyPortLayout(mappedEmulatorName, emulatorMetadata, emulatorInstallDirectory, currentOperatingSystem);
            ApplyControllerMappings(emulatorMetadata, emulatorInstallDirectory, currentGameSystem);
            appInstance.inputLayer?.BeginSession(game.System?.Slug, emulatorMetadata);

            await WriteInputLayerDeviceBindings(emulatorMetadata, emulatorInstallDirectory, fullExecutablePath);
            await AssignControllersThroughEmulatorCommands(emulatorMetadata, emulatorInstallDirectory, fullExecutablePath);

            DateTime sessionStart = DateTime.UtcNow;

            GD.Print($"Launching {mappedEmulatorName} for {game.System.Slug}:\n  exe:  {fullExecutablePath}\n  args: {launchArguments}");

            if (appInstance.saveSyncManager != null)
            {
                await appInstance.saveSyncManager.SyncBeforeLaunch(game);
            }

            if (emulatorMetadata.XeniaProfile)
            {
                try
                {
                    XeniaProfile.ClaimSaveHeaders(Path.GetFullPath(emulatorInstallDirectory));
                }

                catch (Exception exception)
                {
                    GD.PrintErr($"[Xenia] could not update downloaded save headers: {exception.Message}");
                }
            }

            Process emulatorProcess = BuildAndStartEmulatorProcess(fullExecutablePath, launchArguments, emulatorInstallDirectory, emulatorMetadata);

            if (emulatorProcess != null)
            {
                activeEmulatorProcess = emulatorProcess;
                activeGame = game;
                activeSessionStart = sessionStart;
                activeSessionRunsThroughProton = emulatorMetadata.RunsThroughProtonHere;
                BeginEmulatorLivenessGrace();
                SetFrontendBackgrounded(true);
            }

            else
            {
                appInstance.inputLayer?.EndSession();
                appInstance.saveSyncManager?.DiscardSession();
                GD.PrintErr("Failed to start emulator process. Process.Start returned null.");
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"An exception occurred while launching the emulator: {exception.Message}");
            GD.PrintErr($"Stack Trace: {exception.StackTrace}");
        }
    }

    public string GetEmulatorLaunchArgs(string emulatorName)
    {
        var availableEmulators = GetAllAvailableEmulators();

        if (availableEmulators.TryGetValue(emulatorName, out EmulatorMeta emulatorMetadata))
        {
            return emulatorMetadata.LaunchArgsWithoutGame;
        }

        return "";
    }

    // The running emulator, for capturing its window and sound. Null when none is running.
    public Process ActiveEmulatorProcess => IsEmulatorRunning ? activeEmulatorProcess : null;

    // The game being played, in an emulator, as a port or as a PC game. Null when none is running.
    public Game ActiveGame => IsEmulatorRunning ? activePortOrPcGame ?? activeGame : null;

    // The game to hand to save sync while it runs. Null for PC games and for ports whose saves don't sync.
    public Game ActiveSaveGame => IsEmulatorRunning ? activeGame ?? activeRecompSaveGame : null;

    public DateTime ActiveSessionStart => activeSessionStart;

    // True from launch until GillCube has noticed the game end and started its save upload.
    public bool HasActiveSession => activeEmulatorProcess != null;

    public bool IsEmulatorRunning
    {
        get
        {
            if (activeEmulatorProcess != null && (!activeEmulatorProcess.HasExited || launcherSearch != null))
            {
                return true;
            }

            return false;
        }
    }

    private const int EmulatorShutdownGraceMilliseconds = 5000;

    public void CloseEmulator()
    {
        Process closingProcess = activeEmulatorProcess;

        if (closingProcess == null || closingProcess.HasExited)
        {
            return;
        }

        if (activeSessionIsRecomp)
        {
            activeRecompCloseRequested = true;

            // RecompLauncher owns the game. Ending this process tree leaves any other copy of the launcher alone.
            try
            {
                closingProcess.Kill(true);

                if (activeLauncherFolder is string launcherFolder)
                {
                    _ = Task.Run(() => CloseProgramsOfLauncher(launcherFolder));
                }
            }

            catch (Exception killFailure)
            {
                GD.PrintErr($"Could not close the recomp: {killFailure.Message}");
            }

            return;
        }

        if ((activeSessionIsPcGame || activeSessionRunsThroughProton) && !OperatingSystem.IsWindows())
        {
            // The process is Proton. Ending its tree ends the game it runs.
            try
            {
                closingProcess.Kill(true);
            }

            catch (Exception killFailure)
            {
                GD.PrintErr($"Could not close the game: {killFailure.Message}");
            }

            return;
        }

        RequestEmulatorShutdown(closingProcess);
        ForceCloseEmulatorAfterGrace(closingProcess);
    }

    private static void RequestEmulatorShutdown(Process emulatorProcess)
    {
        if (OperatingSystem.IsWindows())
        {
            emulatorProcess.CloseMainWindow();
            return;
        }

        SignalProcessTermination("kill", "-TERM", emulatorProcess.Id.ToString());
        SignalEmulatorExecutable(emulatorProcess, "-TERM");
    }

    private static void SignalEmulatorExecutable(Process emulatorProcess, string signalOption)
    {
        string executablePath = emulatorProcess.StartInfo?.FileName;

        if (string.IsNullOrEmpty(executablePath))
        {
            return;
        }

        SignalProcessTermination("pkill", signalOption, "-f", executablePath);
    }

    private static void SignalProcessTermination(string signalCommand, params string[] arguments)
    {
        try
        {
            var signalStartInfo = new ProcessStartInfo(signalCommand)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (string argument in arguments)
            {
                signalStartInfo.ArgumentList.Add(argument);
            }

            Process.Start(signalStartInfo)?.WaitForExit(1000);
        }

        catch (Exception signalFailure)
        {
            GD.PrintErr($"Could not signal the emulator with {signalCommand}: {signalFailure.Message}");
        }
    }

    private static async void ForceCloseEmulatorAfterGrace(Process emulatorProcess)
    {
        bool closedOnRequest = await Task.Run(() => emulatorProcess.WaitForExit(EmulatorShutdownGraceMilliseconds));

        if (closedOnRequest)
        {
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            SignalEmulatorExecutable(emulatorProcess, "-KILL");
        }

        try
        {
            emulatorProcess.Kill(true);
        }

        catch (Exception killFailure)
        {
            GD.PrintErr($"Could not force the emulator to close: {killFailure.Message}");
        }
    }

    public async void LaunchEmulatorWithoutGame(string emulatorName, GameSystem currentGameSystem)
    {
        if (string.IsNullOrEmpty(emulatorName))
        {
            GD.PrintErr("No emulator name provided.");
            return;
        }

        if (IsEmulatorLaunching || IsEmulatorRunning)
        {
            GD.Print("An emulator is already starting or running; ignoring the launch request.");
            return;
        }

        var emulatorMetadata = LoadEmulatorMetadataFromDisk(emulatorName);

        if (emulatorMetadata == null)
        {
            GD.PrintErr($"Meta file not found for emulator: {emulatorName}");
            return;
        }

        if (AndroidApps.IsAvailable)
        {
            GD.Print($"[Android] open {emulatorMetadata.Name}: {AndroidApps.LaunchApp(ResolveInstalledAndroidPackage(emulatorMetadata) ?? emulatorMetadata.AndroidPackage)}");
            return;
        }

        try
        {
            string currentOperatingSystem = OS.GetName().ToLower();

            if (emulatorMetadata.EmulatorDirName == null || !emulatorMetadata.EmulatorDirName.ContainsKey(currentOperatingSystem))
            {
                GD.PrintErr($"Incomplete meta.json for {emulatorName} on OS: {currentOperatingSystem}");
                return;
            }

            string emulatorInstallDirectory = appInstance.configManager.EmulatorsPath + emulatorMetadata.EmulatorDirName[currentOperatingSystem];
            string fullExecutablePath = ResolveExecutablePath(emulatorMetadata, currentOperatingSystem, emulatorInstallDirectory);

            if (string.IsNullOrEmpty(fullExecutablePath))
            {
                GD.PrintErr($"Incomplete meta.json for {emulatorName} on OS: {currentOperatingSystem}");
                return;
            }

            SaveStore.LinkEmulatorSaveDirectories(appInstance, emulatorName, emulatorMetadata, currentOperatingSystem, currentGameSystem?.Slug);

            string launchArguments = (emulatorMetadata.LaunchArgsWithoutGame ?? "").Replace("{emulator_dir}", PathForEmulator(emulatorMetadata, Path.GetFullPath(emulatorInstallDirectory)));
            launchArguments = ResolveSystemPlaceholder(launchArguments, emulatorMetadata, currentGameSystem?.Slug);

            if (currentGameSystem != null)
            {
                string firmwarePath = ResolveFirmwarePath(currentGameSystem);
                BiosUpdatePending biosUpdate = BiosUpdate.PendingFor(firmwarePath, emulatorName);
                await EnsureFirmwareInstalled(emulatorMetadata, emulatorInstallDirectory, fullExecutablePath, firmwarePath, currentOperatingSystem, biosUpdate);
                await UnpackBiosArchive(emulatorMetadata, emulatorInstallDirectory, firmwarePath, currentOperatingSystem, biosUpdate);
                launchArguments = ApplyBiosArgumentsAndCopyFiles(launchArguments, firmwarePath, emulatorInstallDirectory, emulatorMetadata, currentOperatingSystem, currentGameSystem.Slug, biosUpdate);
                BiosUpdate.MarkApplied(biosUpdate);
            }

            launchArguments = AppendDynamicSettingsToArguments(launchArguments, emulatorName, emulatorMetadata);
            ApplyLaunchTimeSettings(emulatorName, emulatorMetadata, emulatorInstallDirectory, currentOperatingSystem);
            SignInXeniaProfile(emulatorMetadata, emulatorInstallDirectory);
            ApplyPortLayout(emulatorName, emulatorMetadata, emulatorInstallDirectory, currentOperatingSystem);
            appInstance.inputLayer?.BeginSession(currentGameSystem?.Slug, emulatorMetadata);

            await WriteInputLayerDeviceBindings(emulatorMetadata, emulatorInstallDirectory, fullExecutablePath);
            await AssignControllersThroughEmulatorCommands(emulatorMetadata, emulatorInstallDirectory, fullExecutablePath);

            Process emulatorProcess = BuildAndStartEmulatorProcess(fullExecutablePath, launchArguments, emulatorInstallDirectory, emulatorMetadata);

            if (emulatorProcess != null)
            {
                activeEmulatorProcess = emulatorProcess;
                activeSessionRunsThroughProton = emulatorMetadata.RunsThroughProtonHere;
                BeginEmulatorLivenessGrace();
                SetFrontendBackgrounded(true);

                emulatorProcess.EnableRaisingEvents = true;
                emulatorProcess.Exited += (sender, exitEventArgs) =>
                {
                    GD.Print("Emulator was closed.");
                };
            }

            else
            {
                appInstance.inputLayer?.EndSession();
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Failed to launch emulator: {exception.Message}");
        }
    }

    private static Dictionary<string, List<string>> BuildDefaultEmulatorMap()
    {
        return new Dictionary<string, List<string>>
        {
            {"ngc", new List<string>{"dolphin"}},
            {"wii", new List<string>{"dolphin"}},
            {"wiiu", new List<string>{"cemu"}},
            {"switch", new List<string>{"eden"}},
            {"snes", new List<string>{"retroarch", "snes9x"}},
            {"sfam", new List<string>{"retroarch", "snes9x"}},
            {"n64", new List<string>{"gopher64", "retroarch"}},
            {"nes", new List<string>{"retroarch", "ares"}},
            {"famicom", new List<string>{"retroarch", "ares"}},
            {"gb", new List<string>{"retroarch", "mGBA"}},
            {"gbc", new List<string>{"retroarch", "mGBA"}},
            {"gba", new List<string>{"retroarch", "mGBA"}},
            {"nds", new List<string>{"retroarch", "melonDS"}},
            {"new-nintendo-3ds", new List<string>{"azahar"}},
            {"3ds", new List<string>{"azahar"}},
            {"psx", new List<string>{"retroarch", "duckstation"}},
            {"ps2", new List<string>{"pcsx2"}},
            {"ps3", new List<string>{"rpcs3"}},
            {"ps4", new List<string>{"shadPS4"}},
            {"xbox", new List<string>{"xbased", "xemu"}},
            {"xbox360", new List<string>{"xenia", "xenia_proton"}},
            {"psp", new List<string>{"ppsspp", "retroarch"}},
            {"sega32", new List<string>{"retroarch", "ares"}},
            {"segacd", new List<string>{"retroarch", "ares"}},
            {"sms", new List<string>{"retroarch", "ares"}},
            {"genesis", new List<string>{"retroarch", "ares"}},
            {"dc", new List<string>{"flycast", "retroarch"}},
            {"saturn", new List<string>{"retroarch"}},
            {"game-gear", new List<string>{"retroarch"}},
            {"gamegear", new List<string>{"retroarch"}},
            {"sg-1000", new List<string>{"retroarch"}},
            {"sg1000", new List<string>{"retroarch"}},
            {"pce", new List<string>{"retroarch"}},
            {"tg16", new List<string>{"retroarch"}},
            {"pcfx", new List<string>{"retroarch"}},
            {"pc-fx", new List<string>{"retroarch"}},
            {"neogeoaes", new List<string>{"retroarch"}},
            {"neogeomvs", new List<string>{"retroarch"}},
            {"arcade", new List<string>{"retroarch"}},
            {"mame", new List<string>{"retroarch"}},
            {"mame-advmame", new List<string>{"retroarch"}},
            {"fbneo", new List<string>{"retroarch"}},
            {"fba", new List<string>{"retroarch"}},
            {"naomi", new List<string>{"flycast", "retroarch"}},
            {"atomiswave", new List<string>{"flycast", "retroarch"}},
            {"neo-geo-pocket", new List<string>{"retroarch"}},
            {"neo-geo-pocket-color", new List<string>{"retroarch"}},
            {"atari2600", new List<string>{"retroarch"}},
            {"atari5200", new List<string>{"retroarch"}},
            {"atari7800", new List<string>{"retroarch"}},
            {"lynx", new List<string>{"retroarch"}},
            {"jaguar", new List<string>{"retroarch"}},
            {"wonderswan", new List<string>{"retroarch"}},
            {"wonderswan-color", new List<string>{"retroarch"}},
            {"virtual-boy", new List<string>{"retroarch"}},
            {"virtualboy", new List<string>{"retroarch"}},
            {"3do", new List<string>{"retroarch"}},
            {"colecovision", new List<string>{"retroarch"}},
            {"intellivision", new List<string>{"retroarch"}},
            {"msx", new List<string>{"retroarch"}},
            {"msx2", new List<string>{"retroarch"}},
            {"c64", new List<string>{"retroarch"}},
            {"amiga", new List<string>{"retroarch"}},
            {"vectrex", new List<string>{"retroarch"}},
            {"nintendo-dsi", new List<string>{"retroarch"}},
            {"fds", new List<string>{"retroarch"}},
            {"turbografx-cd", new List<string>{"retroarch"}},
            {"supergrafx", new List<string>{"retroarch"}},
            {"neo-geo-cd", new List<string>{"retroarch"}},
            {"philips-cd-i", new List<string>{"retroarch"}},
            {"amiga-cd32", new List<string>{"retroarch"}},
            {"odyssey-2", new List<string>{"retroarch"}},
            {"videopac-g7400", new List<string>{"retroarch"}},
            {"dos", new List<string>{"retroarch"}},
            {"atari-st", new List<string>{"retroarch"}},
            {"atari8bit", new List<string>{"retroarch"}},
            {"atari800", new List<string>{"retroarch"}},
            {"zxs", new List<string>{"retroarch"}},
            {"zx81", new List<string>{"retroarch"}},
            {"acpc", new List<string>{"retroarch"}},
            {"c128", new List<string>{"retroarch"}},
            {"vic-20", new List<string>{"retroarch"}},
            {"cpet", new List<string>{"retroarch"}},
            {"sharp-x68000", new List<string>{"retroarch"}},
            {"pc-8800-series", new List<string>{"retroarch"}},
            {"pc-9800-series", new List<string>{"retroarch"}},
            {"psp-minis", new List<string>{"ppsspp", "retroarch"}},
            {"naomi2", new List<string>{"flycast", "retroarch"}},
            {"naomigd", new List<string>{"flycast", "retroarch"}},
            {"stv", new List<string>{"retroarch"}},
            {"swancrystal", new List<string>{"retroarch"}},
            {"pocket-challenge-v2", new List<string>{"retroarch"}},
            {"atari-xegs", new List<string>{"retroarch"}},
            {"amstrad-gx4000", new List<string>{"retroarch"}},
            {"c16", new List<string>{"retroarch"}},
            {"c-plus-4", new List<string>{"retroarch"}},
            {"commodore-cdtv", new List<string>{"retroarch"}},
            {"pc-8000", new List<string>{"retroarch"}},
            {"timex-sinclair-2068", new List<string>{"retroarch"}},
            {"segacd32", new List<string>{"retroarch"}},
            {"sega-pico", new List<string>{"retroarch"}},
            {"satellaview", new List<string>{"retroarch"}},
            {"pc-booter", new List<string>{"retroarch"}},
            {"pc-jr", new List<string>{"retroarch"}},
            {"pokemon-mini", new List<string>{"retroarch"}},
            {"g-and-w", new List<string>{"retroarch"}},
            {"supervision", new List<string>{"retroarch"}},
            {"mega-duck-slash-cougar-boy", new List<string>{"retroarch"}},
            {"fairchild-channel-f", new List<string>{"retroarch"}},
            {"vmu", new List<string>{"retroarch"}},
            {"visual-memory-unit-slash-visual-memory-system", new List<string>{"retroarch"}},
            {"creativision", new List<string>{"retroarch"}},
            {"thomson-mo5", new List<string>{"retroarch"}},
            {"thomson-to", new List<string>{"retroarch"}},
            {"x1", new List<string>{"retroarch"}},
            {"enterprise", new List<string>{"retroarch"}},
            {"tvc", new List<string>{"retroarch"}},
            {"uzebox", new List<string>{"retroarch"}},
            {"tic-80", new List<string>{"retroarch"}},
            {"wasm-4", new List<string>{"retroarch"}},
            {"arduboy", new List<string>{"retroarch"}},
            {"lowresnx", new List<string>{"retroarch"}},
            {"vircon32", new List<string>{"retroarch"}}
        };
    }

    private void GenerateDefaultMaps()
    {
        var defaultPlatformToEmulatorMap = BuildDefaultEmulatorMap();

        try
        {
            string serializedMapJson = JsonSerializer.Serialize(defaultPlatformToEmulatorMap, RommJsonContext.Default.Options);
            using var emulatorMapFile = FileAccess.Open(emulatorMapFilePath, FileAccess.ModeFlags.Write);
            emulatorMapFile.StoreString(serializedMapJson);
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Failed to generate default emulator map: {exception.Message}");
        }

        try
        {
            string serializedExecutableJson = JsonSerializer.Serialize(executableMapFilePath, RommJsonContext.Default.Options);
            using var executableMapFile = FileAccess.Open(executableMapFilePath, FileAccess.ModeFlags.Write);
            executableMapFile.StoreString(serializedExecutableJson);
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Failed to generate default executable map: {exception.Message}");
        }
    }

    private static readonly bool SuspendControllerMapping = true;

    private class EmulatorDeviceView
    {
        public SdlProbeResult Probe;
        public List<SdlProbeDevice> Devices = new List<SdlProbeDevice>();
        public List<SdlProbeDevice> PlayerDevices = new List<SdlProbeDevice>();
    }

    private const int DeviceProbeSettleMilliseconds = 800;

    private static readonly string[] ProbeDependentMacros = { "{sdl_list_index}", "{sdl_index}", "{sdl_name_index}", "{controller_name}", "{controller_guid}" };

    private async Task WriteInputLayerDeviceBindings(EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, string executablePath)
    {
        InputLayer inputLayer = appInstance?.inputLayer;

        if (inputLayer == null || !inputLayer.IsSessionActive)
        {
            return;
        }

        var controllerConfig = emulatorMetadata?.ControllerConfig;

        if (controllerConfig == null || !SupportsDeviceBindingWrites(controllerConfig.Format))
        {
            return;
        }

        string configFileRelativePath = controllerConfig.ResolveConfigFileRelativePath(OS.GetName().ToLower());

        if (string.IsNullOrEmpty(configFileRelativePath))
        {
            return;
        }

        string configFilePath = Path.Combine(emulatorInstallDirectory, configFileRelativePath);

        if (!File.Exists(configFilePath))
        {
            GD.Print($"[InputLayer] {configFilePath} does not exist yet; leaving device bindings to the emulator.");
            return;
        }

        EmulatorDeviceView deviceView = NeedsDeviceProbe(controllerConfig)
            ? await ProbeEmulatorDevices(emulatorMetadata, emulatorInstallDirectory, executablePath, inputLayer)
            : null;

        RemoveStaleControllerProfiles(controllerConfig, configFilePath);

        foreach (ControllerSection controllerSection in controllerConfig.SectionsFor(OS.GetName().ToLower()))
        {
            RemoveStaleIndexedDeviceKeys(controllerSection, controllerConfig, configFilePath, deviceView);
        }

        foreach (ControllerSection controllerSection in controllerConfig.SectionsFor(OS.GetName().ToLower()))
        {
            if (controllerSection.OtherDevices)
            {
                WriteOtherDeviceBindings(controllerSection, configFilePath, deviceView);
                continue;
            }

            string sectionConfigFilePath = string.IsNullOrEmpty(controllerSection.ConfigFileRelativePath)
                ? configFilePath
                : Path.Combine(emulatorInstallDirectory, controllerSection.ConfigFileRelativePath);

            if (!File.Exists(sectionConfigFilePath))
            {
                GD.Print($"[InputLayer] {sectionConfigFilePath} does not exist yet; skipping its controller section.");
                continue;
            }

            WriteDeviceBindingsForSection(controllerSection, controllerConfig, sectionConfigFilePath, inputLayer, deviceView);
        }
    }

    private static bool NeedsDeviceProbe(ControllerConfig controllerConfig)
    {
        return OperatingSystem.IsWindows() && controllerConfig.SectionsFor(OS.GetName().ToLower()).Any(controllerSection =>
            controllerSection.OtherDevices
            || new[] { controllerSection.DeviceKey, controllerSection.DeviceTemplate, controllerSection.DeviceBindingTemplate }
                .Concat(controllerSection.Mappings?.Values ?? Enumerable.Empty<string>())
                .Any(template => template != null && ProbeDependentMacros.Any(template.Contains)));
    }

    private async Task<EmulatorDeviceView> ProbeEmulatorDevices(EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, string executablePath, InputLayer inputLayer)
    {
        string sdlLibraryPath = FindEmulatorSdlLibrary(emulatorInstallDirectory, out string sdlSource);

        if (sdlLibraryPath == null)
        {
            GD.PrintErr("[InputLayer] no SDL library to probe this emulator's devices with; falling back to player order.");
            return null;
        }

        SdlProbeResult probe = await SdlEnumerationProbe.RunAsync(BuildEmulatorStartInfo(executablePath, "", emulatorInstallDirectory, emulatorMetadata), sdlLibraryPath, DeviceProbeSettleMilliseconds);

        if (!string.IsNullOrEmpty(probe.Error))
        {
            GD.PrintErr($"[InputLayer] device probe failed ({probe.Error}); falling back to player order.");
            return null;
        }

        GD.Print($"[InputLayer] probed devices with {sdlSource} (SDL {probe.SdlVersion}), Steam overlay {(probe.SteamHooked ? "loaded" : "not loaded")}.");
        return BuildDeviceView(probe, emulatorMetadata.ControllerConfig, inputLayer);
    }

    private static EmulatorDeviceView BuildDeviceView(SdlProbeResult probe, ControllerConfig controllerConfig, InputLayer inputLayer)
    {
        var deviceView = new EmulatorDeviceView
        {
            Probe = probe,
            Devices = controllerConfig.SdlEnumeration == "all" ? probe.AllDevices : probe.Devices
        };

        var playerDevices = new SdlProbeDevice[inputLayer.ActivePlayerCount];
        var claimedDevices = new HashSet<SdlProbeDevice>();
        IEnumerable<int> playersBySlot = Enumerable.Range(0, inputLayer.ActivePlayerCount)
            .OrderBy(playerIndex => inputLayer.ResolvePlayerXInputSlot(playerIndex) < 0 ? int.MaxValue : inputLayer.ResolvePlayerXInputSlot(playerIndex));

        foreach (int playerIndex in playersBySlot)
        {
            int xinputSlot = inputLayer.ResolvePlayerXInputSlot(playerIndex);
            (ushort vendor, ushort product) = inputLayer.ResolvePlayerIdentity(playerIndex);
            List<SdlProbeDevice> sameIdentity = inputLayer.IsSteamInputSession
                ? new List<SdlProbeDevice>()
                : deviceView.Devices
                    .Where(candidate => candidate.Vendor == vendor && candidate.Product == product && !claimedDevices.Contains(candidate))
                    .ToList();

            SdlProbeDevice playerDevice =
                sameIdentity.FirstOrDefault(candidate => xinputSlot >= 0 && candidate.PlayerIndex == xinputSlot)
                ?? sameIdentity.FirstOrDefault()
                ?? deviceView.Devices.FirstOrDefault(candidate => xinputSlot >= 0 && candidate.PlayerIndex == xinputSlot && !claimedDevices.Contains(candidate))
                ?? (inputLayer.IsSteamInputSession ? deviceView.Devices.FirstOrDefault(candidate => !claimedDevices.Contains(candidate)) : null);

            if (playerDevice != null)
            {
                claimedDevices.Add(playerDevice);
            }

            playerDevices[playerIndex] = playerDevice;
        }

        for (int playerIndex = 0; playerIndex < playerDevices.Length; playerIndex++)
        {
            SdlProbeDevice playerDevice = playerDevices[playerIndex];
            deviceView.PlayerDevices.Add(playerDevice);
            GD.Print(playerDevice != null
                ? $"[InputLayer] player {playerIndex + 1} is \"{playerDevice.Name}\" {playerDevice.Vendor:X4}/{playerDevice.Product:X4} at index {playerDevice.Index} of this emulator's devices."
                : $"[InputLayer] player {playerIndex + 1} (XInput slot {inputLayer.ResolvePlayerXInputSlot(playerIndex)}) is not among this emulator's devices.");
        }

        return deviceView;
    }

    private void RemoveStaleControllerProfiles(ControllerConfig controllerConfig, string configFilePath)
    {
        if (controllerConfig.RemoveSectionPatterns == null)
        {
            return;
        }

        var sectionRemover = new IniSectionRemover();

        foreach (string sectionNamePattern in controllerConfig.RemoveSectionPatterns)
        {
            int removedSectionCount = sectionRemover.RemoveMatchingSections(configFilePath, sectionNamePattern);

            if (removedSectionCount > 0)
            {
                GD.Print($"[InputLayer] removed {removedSectionCount} per-controller profile section(s) matching '{sectionNamePattern}'");
            }
        }
    }

    private static readonly System.Text.RegularExpressions.Regex DeviceMacroPattern = new System.Text.RegularExpressions.Regex(@"\{(sdl_[a-z_]+|xinput_index)\}");

    private static void RemoveStaleIndexedDeviceKeys(ControllerSection controllerSection, ControllerConfig controllerConfig, string configFilePath, EmulatorDeviceView deviceView)
    {
        if (controllerConfig.Format != "ini" || deviceView == null || string.IsNullOrEmpty(controllerSection.DeviceKey) || !DeviceMacroPattern.IsMatch(controllerSection.DeviceKey))
        {
            return;
        }

        string keyPattern = "^" + string.Join(@"\d+", DeviceMacroPattern.Split(controllerSection.DeviceKey).Where((_, partIndex) => partIndex % 2 == 0).Select(System.Text.RegularExpressions.Regex.Escape)) + "$";
        string sectionName = (controllerSection.SectionTemplate ?? "").Replace("{port}", controllerSection.PortStart.ToString());
        int removedKeyCount = IniKeyRemover.RemoveMatchingKeys(configFilePath, sectionName, keyPattern);

        if (removedKeyCount > 0)
        {
            GD.Print($"[InputLayer] cleared {removedKeyCount} stale [{sectionName}] key(s) matching {keyPattern}");
        }
    }

    private static bool SupportsDeviceBindingWrites(string configurationFormat)
    {
        return configurationFormat == "ini" || configurationFormat == "flat" || configurationFormat == SectionDeviceIndexRewriter.IndentedSectionStyle;
    }

    private void WriteOtherDeviceBindings(ControllerSection controllerSection, string configFilePath, EmulatorDeviceView deviceView)
    {
        if (deviceView == null || string.IsNullOrEmpty(controllerSection.DeviceKey) || string.IsNullOrEmpty(controllerSection.DeviceTemplate))
        {
            return;
        }

        var iniUpdater = new IniConfigurationUpdater();
        string sectionName = (controllerSection.SectionTemplate ?? "").Replace("{port}", controllerSection.PortStart.ToString());
        int nextPort = controllerSection.PortStart;

        foreach (SdlProbeDevice otherDevice in deviceView.Devices.Where(candidate => !deviceView.PlayerDevices.Contains(candidate)))
        {
            string deviceKey = DeviceMacroPattern.Replace(controllerSection.DeviceKey, otherDevice.Index.ToString());
            string deviceValue = controllerSection.DeviceTemplate.Replace("{port}", nextPort.ToString());
            iniUpdater.UpdateValue(configFilePath, sectionName, deviceKey, deviceValue, deviceValue);
            GD.Print($"[InputLayer] {sectionName}/{deviceKey} = {deviceValue} (\"{otherDevice.Name}\", not a player)");
            nextPort++;
        }
    }

    private void WriteDeviceBindingsForSection(ControllerSection controllerSection, ControllerConfig controllerConfig, string configFilePath, InputLayer inputLayer, EmulatorDeviceView deviceView)
    {
        bool writesSections = controllerConfig.Format == "ini" || controllerConfig.Format == SectionDeviceIndexRewriter.IndentedSectionStyle;

        if (writesSections && string.IsNullOrEmpty(controllerSection.SectionTemplate))
        {
            return;
        }

        bool writesDeviceBinding = !string.IsNullOrEmpty(controllerSection.DeviceKey) && !string.IsNullOrEmpty(controllerSection.DeviceTemplate);
        bool writesPortOccupancy = writesSections && !string.IsNullOrEmpty(controllerSection.TypeKey);
        bool retargetsBindings = writesSections && !string.IsNullOrEmpty(controllerSection.DeviceBindingPattern);

        if (!writesDeviceBinding && !writesPortOccupancy && !retargetsBindings)
        {
            return;
        }

        var iniUpdater = new IniConfigurationUpdater();
        var flatUpdater = new FlatConfigurationUpdater();
        int portCount = controllerConfig.PortCount > 0 ? controllerConfig.PortCount : inputLayer.ActivePlayerCount;

        foreach (var staticValue in controllerSection.StaticValues ?? new Dictionary<string, string>())
        {
            if (writesSections)
            {
                string staticSectionName = controllerSection.SectionTemplate.Replace("{port}", controllerSection.PortStart.ToString());
                iniUpdater.UpdateValue(configFilePath, staticSectionName, staticValue.Key, staticValue.Value, staticValue.Value);
            }

            else
            {
                flatUpdater.UpdateValue(configFilePath, staticValue.Key, staticValue.Value);
            }

            GD.Print($"[InputLayer] {staticValue.Key} = {staticValue.Value}");
        }

        for (int playerIndex = 0; playerIndex < portCount; playerIndex++)
        {
            string portNumber = controllerConfig.ResolvePortNumber(controllerSection, playerIndex).ToString();
            bool playerIsPresent = playerIndex < inputLayer.ActivePlayerCount;
            string sectionName = writesSections ? controllerSection.SectionTemplate.Replace("{port}", portNumber) : "";

            if (writesPortOccupancy)
            {
                string portType = playerIsPresent ? controllerSection.TypeConnected : controllerSection.TypeDisconnected;
                string typeKey = controllerSection.TypeKey.Replace("{port}", portNumber);

                if (!string.IsNullOrEmpty(portType))
                {
                    iniUpdater.UpdateValue(configFilePath, sectionName, typeKey, portType, portType);
                    GD.Print($"[InputLayer] {sectionName}/{typeKey} = {portType}");
                }
            }

            if (writesSections && playerIsPresent && !string.IsNullOrEmpty(controllerSection.BindingsFromSection))
            {
                int copiedBindingCount = IniSectionCopier.CopyMissingKeys(configFilePath, controllerSection.BindingsFromSection, sectionName, new[] { controllerSection.DeviceKey });

                if (copiedBindingCount > 0)
                {
                    GD.Print($"[InputLayer] copied {copiedBindingCount} binding(s) from [{controllerSection.BindingsFromSection}] into [{sectionName}]");
                }
            }

            if (writesSections && playerIsPresent)
            {
                string bindingKeyPrefix = string.IsNullOrEmpty(controllerSection.BindingKeyPrefixTemplate)
                    ? null
                    : controllerSection.BindingKeyPrefixTemplate.Replace("{port}", portNumber);

                RewriteSectionDeviceBindings(controllerSection, controllerConfig, configFilePath, sectionName, playerIndex, inputLayer, bindingKeyPrefix, deviceView);

                if (controllerConfig.Format == "ini")
                {
                    WritePlayerButtonRemaps(controllerSection, controllerConfig, configFilePath, sectionName, playerIndex, inputLayer, deviceView);
                }
            }

            if (writesSections && playerIsPresent && controllerSection.BindingValueReplacements != null)
            {
                int replacedValueCount = IniValueReplacer.ReplaceInSection(configFilePath, sectionName, controllerSection.BindingValueReplacements);

                if (replacedValueCount > 0)
                {
                    GD.Print($"[InputLayer] renamed {replacedValueCount} binding(s) in [{sectionName}]");
                }
            }

            if (!writesDeviceBinding)
            {
                continue;
            }

            string deviceValue = playerIsPresent
                ? ResolveDeviceBindingMacros(controllerSection.DeviceTemplate, playerIndex, inputLayer, deviceView).Replace("{port}", portNumber)
                : controllerSection.DeviceDisconnected;

            if (string.IsNullOrEmpty(deviceValue))
            {
                continue;
            }

            string deviceKey = playerIsPresent
                ? ResolveDeviceBindingMacros(controllerSection.DeviceKey, playerIndex, inputLayer, deviceView).Replace("{port}", portNumber)
                : controllerSection.DeviceKey.Replace("{port}", portNumber);

            if (string.IsNullOrEmpty(deviceKey) || DeviceMacroPattern.IsMatch(deviceKey))
            {
                continue;
            }

            if (writesSections)
            {
                iniUpdater.UpdateValue(configFilePath, sectionName, deviceKey, deviceValue, deviceValue);
                GD.Print($"[InputLayer] {sectionName}/{deviceKey} = {deviceValue}");
                continue;
            }

            flatUpdater.UpdateValue(configFilePath, deviceKey, deviceValue);
            GD.Print($"[InputLayer] {deviceKey} = {deviceValue}");
        }
    }

    private static string ResolveDeviceBindingMacros(string deviceTemplate, int playerIndex, InputLayer inputLayer, EmulatorDeviceView deviceView)
    {
        int xinputSlot = inputLayer.ResolvePlayerXInputSlot(playerIndex);

        if ((deviceTemplate.Contains("{xinput_index}") || deviceTemplate.Contains("{sdl_player_index}") || deviceTemplate.Contains("{sdl_index_after_hidden}")) && xinputSlot < 0)
        {
            return "";
        }

        SdlProbeDevice playerDevice = deviceView != null && playerIndex < deviceView.PlayerDevices.Count ? deviceView.PlayerDevices[playerIndex] : null;

        if (deviceView != null && playerDevice == null && ProbeDependentMacros.Any(deviceTemplate.Contains))
        {
            return "";
        }

        string listIndex = (playerDevice?.Index ?? playerIndex).ToString();
        string nameIndex = playerDevice != null
            ? deviceView.Devices.TakeWhile(candidate => candidate != playerDevice).Count(candidate => candidate.Name == playerDevice.Name).ToString()
            : Enumerable.Range(0, playerIndex).Count(earlierPlayer => ResolveFallbackDeviceName(earlierPlayer, inputLayer) == ResolveFallbackDeviceName(playerIndex, inputLayer)).ToString();

        return deviceTemplate
            .Replace("{sdl_index_after_hidden}", xinputSlot.ToString())
            .Replace("{sdl_player_index}", xinputSlot.ToString())
            .Replace("{xinput_index}", xinputSlot.ToString())
            .Replace("{sdl_list_index}", listIndex)
            .Replace("{sdl_index}", listIndex)
            .Replace("{sdl_name_index}", nameIndex)
            .Replace("{controller_name}", playerDevice?.Name ?? ResolveFallbackDeviceName(playerIndex, inputLayer))
            .Replace("{controller_guid}", playerDevice?.Guid ?? inputLayer.ResolvePlayerGuid(playerIndex));
    }

    private static string ResolveFallbackDeviceName(int playerIndex, InputLayer inputLayer)
    {
        int physicalDeviceId = inputLayer.SessionPlayers[playerIndex].PhysicalDeviceId;
        Godot.Collections.Dictionary joypadInfo = Input.GetJoyInfo(physicalDeviceId);
        return joypadInfo.TryGetValue("raw_name", out Variant rawName) ? rawName.AsString() : Input.GetJoyName(physicalDeviceId);
    }

    private void RewriteSectionDeviceBindings(ControllerSection controllerSection, ControllerConfig controllerConfig, string configFilePath, string sectionName, int playerIndex, InputLayer inputLayer, string bindingKeyPrefix, EmulatorDeviceView deviceView)
    {
        if (string.IsNullOrEmpty(controllerSection.DeviceBindingPattern) || string.IsNullOrEmpty(controllerSection.DeviceBindingTemplate))
        {
            return;
        }

        string deviceReplacement = ResolveDeviceBindingMacros(controllerSection.DeviceBindingTemplate, playerIndex, inputLayer, deviceView);

        if (string.IsNullOrEmpty(deviceReplacement))
        {
            return;
        }

        GD.Print($"[InputLayer] retargeting [{sectionName}] player {playerIndex + 1} to {deviceReplacement} (key prefix {bindingKeyPrefix ?? "<none>"})");

        int rewrittenBindingCount = new SectionDeviceIndexRewriter().RewriteSection(
            configFilePath, sectionName, controllerSection.DeviceBindingPattern, deviceReplacement, bindingKeyPrefix, controllerConfig.Format);

        if (rewrittenBindingCount > 0)
        {
            GD.Print($"[InputLayer] retargeted {rewrittenBindingCount} binding(s) in [{sectionName}] to {deviceReplacement}");
            return;
        }

        WriteSectionBindingsFromMappings(controllerSection, controllerConfig, configFilePath, sectionName, playerIndex, inputLayer, deviceReplacement, deviceView);
    }

    private void WriteSectionBindingsFromMappings(ControllerSection controllerSection, ControllerConfig controllerConfig, string configFilePath, string sectionName, int playerIndex, InputLayer inputLayer, string deviceReplacement, EmulatorDeviceView deviceView)
    {
        if (controllerSection.Mappings == null || controllerSection.Mappings.Count == 0)
        {
            return;
        }

        var devicePattern = new System.Text.RegularExpressions.Regex(controllerSection.DeviceBindingPattern);
        var iniUpdater = new IniConfigurationUpdater();
        var indentedUpdater = new IndentedConfigurationUpdater();
        int writtenBindingCount = 0;

        foreach (var mapping in controllerSection.Mappings)
        {
            string bindingValue = ResolveDeviceBindingMacros(ResolvePlatformMacros(mapping.Value, ResolveRemapSystemSlug(inputLayer), controllerConfig, playerIndex), playerIndex, inputLayer, deviceView);

            if (bindingValue.Contains('{'))
            {
                continue;
            }

            bindingValue = devicePattern.Replace(bindingValue, deviceReplacement);
            string bindingKey = mapping.Key.Replace("{port}", controllerConfig.ResolvePortNumber(controllerSection, playerIndex).ToString());

            if (controllerConfig.Format == SectionDeviceIndexRewriter.IndentedSectionStyle)
            {
                indentedUpdater.UpdateValue(configFilePath, sectionName, bindingKey, bindingValue);
            }

            else
            {
                iniUpdater.UpdateValue(configFilePath, sectionName, bindingKey, bindingValue, bindingValue);
            }

            writtenBindingCount++;
        }

        if (writtenBindingCount > 0)
        {
            GD.Print($"[InputLayer] wrote {writtenBindingCount} binding(s) into [{sectionName}] for {deviceReplacement}");
        }
    }

    private static string ResolveRemapSystemSlug(InputLayer inputLayer)
    {
        return inputLayer.IsSteamInputSession ? inputLayer.SessionSystemSlug : null;
    }

    private void WritePlayerButtonRemaps(ControllerSection controllerSection, ControllerConfig controllerConfig, string configFilePath, string sectionName, int playerIndex, InputLayer inputLayer, EmulatorDeviceView deviceView)
    {
        string systemSlug = ResolveRemapSystemSlug(inputLayer);

        if (controllerSection.Mappings == null
            || string.IsNullOrEmpty(systemSlug)
            || !appInstance.configManager.PlatformInputMappings.TryGetValue(systemSlug, out var systemRemaps)
            || !systemRemaps.TryGetValue(playerIndex, out var playerRemaps)
            || playerRemaps.Count == 0)
        {
            return;
        }

        var iniUpdater = new IniConfigurationUpdater();
        int writtenRemapCount = 0;

        foreach (var mapping in controllerSection.Mappings)
        {
            if (!playerRemaps.Keys.Any(platformButton => mapping.Value.Contains($"{{Platform_{platformButton}}}")))
            {
                continue;
            }

            string bindingValue = ResolveDeviceBindingMacros(ResolvePlatformMacros(mapping.Value, systemSlug, controllerConfig, playerIndex), playerIndex, inputLayer, deviceView);

            if (string.IsNullOrEmpty(bindingValue) || bindingValue.Contains('{'))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(controllerSection.DeviceBindingPattern) && !string.IsNullOrEmpty(controllerSection.DeviceBindingTemplate))
            {
                string deviceReplacement = ResolveDeviceBindingMacros(controllerSection.DeviceBindingTemplate, playerIndex, inputLayer, deviceView);

                if (!string.IsNullOrEmpty(deviceReplacement))
                {
                    bindingValue = System.Text.RegularExpressions.Regex.Replace(bindingValue, controllerSection.DeviceBindingPattern, deviceReplacement);
                }
            }

            string bindingKey = mapping.Key.Replace("{port}", controllerConfig.ResolvePortNumber(controllerSection, playerIndex).ToString());
            iniUpdater.UpdateValue(configFilePath, sectionName, bindingKey, bindingValue, bindingValue);
            writtenRemapCount++;
        }

        if (writtenRemapCount > 0)
        {
            GD.Print($"[InputLayer] wrote {writtenRemapCount} remapped button(s) into [{sectionName}] for player {playerIndex + 1}");
        }
    }

    private void ApplyControllerMappings(EmulatorMeta emulatorMetadata, string emulatorInstallDirectory, GameSystem currentGameSystem)
    {
        if (SuspendControllerMapping)
        {
            GD.Print("Controller mapping is suspended; leaving emulator config untouched.");
            return;
        }

        if (emulatorMetadata.ControllerConfig == null)
        {
            return;
        }

        var controllerConfig = emulatorMetadata.ControllerConfig;
        var connectedControllers = controllerManager.GetConnectedControllers();
        int availableControllerCount = Math.Min(connectedControllers.Count, controllerConfig.MaxControllers);
        string configFileRelativePath = controllerConfig.ResolveConfigFileRelativePath(OS.GetName().ToLower());

        if (string.IsNullOrEmpty(configFileRelativePath))
        {
            GD.PrintErr("Controller config has no config_file_relative_path for this platform.");
            return;
        }

        string configFilePath = Path.Combine(emulatorInstallDirectory, configFileRelativePath);

        GD.Print($"Applying controller mappings: {availableControllerCount} of {controllerConfig.MaxControllers} max controllers");

        if (availableControllerCount == 0)
        {
            GD.Print("No controllers detected; leaving shipped controller config untouched.");
            return;
        }

        if (controllerConfig.Format == "ini" && controllerConfig.ControllerSections != null)
        {
            ApplyIniControllerMappings(controllerConfig, connectedControllers, availableControllerCount, configFilePath, currentGameSystem);
        }

        else if (controllerConfig.Format == "json")
        {
            ApplyJsonControllerMappings(controllerConfig, connectedControllers, availableControllerCount, configFilePath);
        }
    }

    private void ApplyIniControllerMappings(ControllerConfig controllerConfig, List<ConnectedController> connectedControllers, int availableControllerCount, string configFilePath, GameSystem currentGameSystem)
    {
        var iniUpdater = new IniConfigurationUpdater();

        foreach (var sectionDef in controllerConfig.ControllerSections)
        {
            for (int portOffset = 0; portOffset < controllerConfig.MaxControllers; portOffset++)
            {
                int portNumber = sectionDef.PortStart + portOffset;
                string sectionName = sectionDef.SectionTemplate.Replace("{port}", portNumber.ToString());
                bool isControllerConnected = portOffset < availableControllerCount;

                if (!string.IsNullOrEmpty(sectionDef.TypeKey))
                {
                    string typeValue = isControllerConnected ? sectionDef.TypeConnected : sectionDef.TypeDisconnected;
                    iniUpdater.UpdateValue(configFilePath, sectionName, sectionDef.TypeKey, typeValue, typeValue);
                }

                if (!string.IsNullOrEmpty(sectionDef.DeviceKey))
                {
                    if (isControllerConnected)
                    {
                        string existingDevice = iniUpdater.ReadValue(configFilePath, sectionName, sectionDef.DeviceKey);

                        if (string.IsNullOrEmpty(existingDevice))
                        {
                            string deviceValue = sectionDef.DeviceTemplate
                                .Replace("{sdl_index}", controllerManager.GetEnumerationIndex(connectedControllers[portOffset]).ToString())
                                .Replace("{controller_name}", connectedControllers[portOffset].ControllerName);
                            iniUpdater.UpdateValue(configFilePath, sectionName, sectionDef.DeviceKey, deviceValue, deviceValue);
                        }

                        else
                        {
                            GD.Print($"Keeping existing device for {sectionName}: {existingDevice}");
                        }
                    }

                    else if (!string.IsNullOrEmpty(sectionDef.DeviceDisconnected))
                    {
                        iniUpdater.UpdateValue(configFilePath, sectionName, sectionDef.DeviceKey, sectionDef.DeviceDisconnected, sectionDef.DeviceDisconnected);
                    }
                }

                if (isControllerConnected && sectionDef.Mappings != null)
                {
                    int sdlIndex = controllerManager.GetEnumerationIndex(connectedControllers[portOffset]);
                    string controllerName = connectedControllers[portOffset].ControllerName;

                    foreach (var mapping in sectionDef.Mappings)
                    {
                        string resolvedValue = ResolvePlatformMacros(mapping.Value, currentGameSystem?.Slug, controllerConfig, portOffset)
                            .Replace("{sdl_index}", sdlIndex.ToString())
                            .Replace("{controller_name}", controllerName);
                        iniUpdater.UpdateValue(configFilePath, sectionName, mapping.Key, resolvedValue, resolvedValue);
                    }
                }

                if (isControllerConnected && sectionDef.StaticValues != null)
                {
                    foreach (var staticEntry in sectionDef.StaticValues)
                    {
                        iniUpdater.UpdateValue(configFilePath, sectionName, staticEntry.Key, staticEntry.Value, staticEntry.Value);
                    }
                }
            }
        }
    }

    private string ResolvePlatformMacros(string value, string systemSlug, ControllerConfig config, int playerIndex)
    {
        if (string.IsNullOrEmpty(value) || config.PlatformLayout == null) return value;

        string result = value;

        foreach (var kvp in config.PlatformLayout)
        {
            string platformButton = kvp.Key;
            string defaultSdlInput = kvp.Value;
            string macro = $"{{Platform_{platformButton}}}";
            if (result.Contains(macro))
            {
                string mappedSdlInput = defaultSdlInput;
                if (!string.IsNullOrEmpty(systemSlug) &&
                    appInstance.configManager.PlatformInputMappings.ContainsKey(systemSlug) &&
                    appInstance.configManager.PlatformInputMappings[systemSlug].ContainsKey(playerIndex) &&
                    appInstance.configManager.PlatformInputMappings[systemSlug][playerIndex].ContainsKey(platformButton))
                {
                    mappedSdlInput = appInstance.configManager.PlatformInputMappings[systemSlug][playerIndex][platformButton];
                }

                string emulatorSpecificString = "";
                if (!string.IsNullOrEmpty(mappedSdlInput) && config.SdlStringMap != null && config.SdlStringMap.ContainsKey(mappedSdlInput))
                {
                    emulatorSpecificString = config.SdlStringMap[mappedSdlInput];
                }

                else if (config.SdlStringMap != null && config.SdlStringMap.ContainsKey(defaultSdlInput))
                {
                    GD.Print($"Controller mapping '{platformButton}' -> '{mappedSdlInput}' is not valid for this emulator; using default '{defaultSdlInput}'.");
                    emulatorSpecificString = config.SdlStringMap[defaultSdlInput];
                }

                result = result.Replace(macro, emulatorSpecificString);
            }
        }

        return result;
    }

    private void ApplyJsonControllerMappings(ControllerConfig controllerConfig, List<ConnectedController> connectedControllers, int availableControllerCount, string configFilePath)
    {
        if (string.IsNullOrEmpty(controllerConfig.AssignmentKeyPath) && string.IsNullOrEmpty(controllerConfig.EnabledKeyPath))
        {
            return;
        }

        JsonNode rootNode = null;

        if (System.IO.File.Exists(configFilePath))
        {
            try
            {
                string existingJson = System.IO.File.ReadAllText(configFilePath);
                rootNode = JsonNode.Parse(existingJson);
            }

            catch { }
        }

        if (rootNode == null)
        {
            rootNode = new JsonObject();
        }

        if (!string.IsNullOrEmpty(controllerConfig.AssignmentKeyPath))
        {
            var assignmentArray = new JsonArray();

            for (int i = 0; i < controllerConfig.MaxControllers; i++)
            {
                if (i < availableControllerCount && !string.IsNullOrEmpty(controllerConfig.AssignmentTemplate))
                {
                    string assignmentValue = controllerConfig.AssignmentTemplate
                        .Replace("{sdl_index}", controllerManager.GetEnumerationIndex(connectedControllers[i]).ToString())
                        .Replace("{controller_name}", connectedControllers[i].ControllerName);
                    assignmentArray.Add(assignmentValue);
                }

                else
                {
                    assignmentArray.Add("");
                }
            }

            SetNestedJsonValue(rootNode, controllerConfig.AssignmentKeyPath, assignmentArray);
        }

        if (!string.IsNullOrEmpty(controllerConfig.EnabledKeyPath))
        {
            var enabledArray = new JsonArray();

            for (int i = 0; i < controllerConfig.MaxControllers; i++)
            {
                enabledArray.Add(i < availableControllerCount);
            }

            SetNestedJsonValue(rootNode, controllerConfig.EnabledKeyPath, enabledArray);
        }

        System.IO.File.WriteAllText(configFilePath, rootNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private void SetNestedJsonValue(JsonNode rootNode, string dotSeparatedKeyPath, JsonNode valueToSet)
    {
        string[] pathSegments = dotSeparatedKeyPath.Split('.');
        JsonNode currentNode = rootNode;

        for (int i = 0; i < pathSegments.Length - 1; i++)
        {
            if (currentNode[pathSegments[i]] == null)
            {
                currentNode[pathSegments[i]] = new JsonObject();
            }

            currentNode = currentNode[pathSegments[i]];
        }

        currentNode[pathSegments.Last()] = valueToSet;
    }
}
