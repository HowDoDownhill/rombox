using FishUI;
using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// Starts a Windows program on Linux through a Proton that Steam has installed. Each game gets its
// own prefix folder, which holds its Windows settings and any saves it writes to "Documents".
public static class ProtonRunner
{
    private const string ProtonScriptName = "proton";
    private const string ToolManifestName = "toolmanifest.vdf";
    private const string RuntimeEntryPointName = "_v2-entry-point";
    private const string LaunchVerb = "waitforexitandrun";
    private const string PreferredProtonFolder = "Proton - Experimental";

    private static readonly Regex RequiredToolLine = new Regex("\"require_tool_appid\"\\s*\"(\\d+)\"", RegexOptions.Compiled);
    private static readonly Regex InstallFolderLine = new Regex("\"installdir\"\\s*\"([^\"]+)\"", RegexOptions.Compiled);

    private static readonly Regex LibraryPathLine = new Regex("\"path\"\\s*\"([^\"]+)\"", RegexOptions.Compiled);
    private static readonly Regex VersionNumber = new Regex(@"(\d+)(?:[.\-](\d+))?", RegexOptions.Compiled);

    private static string cachedProtonFolder;
    private static bool hasSearched;

    // The folder of the Proton to use, or null when Steam has none installed.
    public static string FindProton()
    {
        if (hasSearched)
        {
            return cachedProtonFolder;
        }

        hasSearched = true;

        try
        {
            string steamRoot = SteamShortcuts.FindSteamRoot();

            if (steamRoot == null)
            {
                GD.Print("[Proton] Steam was not found, so PC games cannot start.");
                return null;
            }

            List<string> candidates = EnumerateProtonFolders(steamRoot).Distinct().ToList();
            cachedProtonFolder = candidates.FirstOrDefault(folder => Path.GetFileName(folder) == PreferredProtonFolder)
                ?? candidates.OrderByDescending(VersionOf).FirstOrDefault();

            GD.Print(cachedProtonFolder != null
                ? $"[Proton] using {cachedProtonFolder}."
                : "[Proton] Steam has no Proton installed. Install Proton Experimental from the Steam library (Tools).");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Proton] could not look for Proton: {exception.Message}");
        }

        return cachedProtonFolder;
    }

    private static IEnumerable<string> EnumerateProtonFolders(string steamRoot)
    {
        var searchFolders = new List<string> { Path.Combine(steamRoot, "compatibilitytools.d") };

        foreach (string library in EnumerateLibraries(steamRoot))
        {
            searchFolders.Add(Path.Combine(library, "steamapps", "common"));
        }

        foreach (string searchFolder in searchFolders.Where(Directory.Exists))
        {
            foreach (string folder in Directory.GetDirectories(searchFolder))
            {
                if (File.Exists(Path.Combine(folder, ProtonScriptName)) && File.Exists(Path.Combine(folder, ToolManifestName)))
                {
                    yield return folder;
                }
            }
        }
    }

    private static IEnumerable<string> EnumerateLibraries(string steamRoot)
    {
        yield return steamRoot;

        string libraryListPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");

        if (!File.Exists(libraryListPath))
        {
            yield break;
        }

        foreach (Match library in LibraryPathLine.Matches(File.ReadAllText(libraryListPath)))
        {
            yield return library.Groups[1].Value.Replace("\\\\", "\\");
        }
    }

    private static Version VersionOf(string protonFolder)
    {
        Match number = VersionNumber.Match(Path.GetFileName(protonFolder));

        if (!number.Success)
        {
            return new Version(0, 0);
        }

        int minor = number.Groups[2].Success ? int.Parse(number.Groups[2].Value) : 0;
        return new Version(int.Parse(number.Groups[1].Value), minor);
    }

    public static ProcessStartInfo BuildStartInfo(string programPath, string prefixFolder)
    {
        string protonFolder = FindProton();
        string steamRoot = SteamShortcuts.FindSteamRoot();

        if (protonFolder == null || steamRoot == null || string.IsNullOrEmpty(prefixFolder))
        {
            return null;
        }

        Directory.CreateDirectory(prefixFolder);

        string protonScript = Path.Combine(protonFolder, ProtonScriptName);
        string runtimeEntryPoint = FindRuntimeEntryPoint(steamRoot, protonFolder);
        string gameFolder = Path.GetDirectoryName(programPath);

        var startInfo = new ProcessStartInfo(runtimeEntryPoint ?? protonScript)
        {
            WorkingDirectory = gameFolder,
            UseShellExecute = false
        };

        // Proton is built to run inside the Steam Linux Runtime it names in its manifest. Steam
        // starts it through that runtime's entry point, and so does this when the runtime is installed.
        if (runtimeEntryPoint != null)
        {
            startInfo.ArgumentList.Add($"--verb={LaunchVerb}");
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add(protonScript);
        }

        else
        {
            GD.Print("[Proton] the Steam Linux Runtime this Proton asks for is not installed; starting Proton without it.");
        }

        startInfo.ArgumentList.Add(LaunchVerb);
        startInfo.ArgumentList.Add(programPath);
        startInfo.Environment["STEAM_COMPAT_DATA_PATH"] = prefixFolder;
        startInfo.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = steamRoot;
        startInfo.Environment["STEAM_COMPAT_INSTALL_PATH"] = gameFolder;

        // The runtime shows the game only the folders it is told about, beyond the home folder.
        string foldersToShare = string.Join(":", new[] { gameFolder, prefixFolder });
        startInfo.Environment["STEAM_COMPAT_MOUNTS"] = foldersToShare;
        startInfo.Environment["PRESSURE_VESSEL_FILESYSTEMS_RW"] = foldersToShare;
        return startInfo;
    }

    // The entry point of the Steam Linux Runtime the Proton's manifest asks for, found through
    // that runtime's own app manifest. Null when Steam has not installed it.
    private static string FindRuntimeEntryPoint(string steamRoot, string protonFolder)
    {
        try
        {
            Match requiredTool = RequiredToolLine.Match(File.ReadAllText(Path.Combine(protonFolder, ToolManifestName)));

            if (!requiredTool.Success)
            {
                return null;
            }

            foreach (string library in EnumerateLibraries(steamRoot).Distinct())
            {
                string appManifestPath = Path.Combine(library, "steamapps", $"appmanifest_{requiredTool.Groups[1].Value}.acf");

                if (!File.Exists(appManifestPath))
                {
                    continue;
                }

                Match installFolder = InstallFolderLine.Match(File.ReadAllText(appManifestPath));
                string entryPoint = installFolder.Success ? Path.Combine(library, "steamapps", "common", installFolder.Groups[1].Value, RuntimeEntryPointName) : null;

                if (entryPoint != null && File.Exists(entryPoint))
                {
                    return entryPoint;
                }
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Proton] could not look for the Steam Linux Runtime: {exception.Message}");
        }

        return null;
    }
}
