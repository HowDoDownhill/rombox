using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// A PC game arrives as one archive holding the game's folder. GillCube unpacks it into
// roms/win/<archive name>/ and starts a program inside it. No emulator is involved.
public static class PcGames
{
    public const string SystemSlug = "win";

    // Sits in the install folder once unpacking has finished. Its first line is the program that
    // starts the game, relative to the folder, and is empty until one has been chosen.
    private const string MarkerFileName = "rombox-game.txt";

    private const int MaximumProgramSearchDepth = 6;
    public const int MaximumProgramChoices = 12;
    private const int ClearWinnerScoreMargin = 60;

    private static readonly HashSet<string> SupportFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "_commonredist", "commonredist", "redist", "_redist", "redistributables", "redistributable", "directx", "dotnet",
        "dotnetfx", "vcredist", "__installer", "_installer", "installers", "prerequisites", "support", "extras", "tools",
        "easyanticheat", "battleye", "crashreportclient", "thirdparty"
    };

    private static readonly Regex SupportProgramName = new Regex(
        @"^(unins|uninstall|setup|install|vc_?redist|vcredist|dxsetup|dxwebsetup|dotnet|ndp\d|oalinst|physx|crashreport|crashhandler|unitycrashhandler|ue4prereq|ueprereq|crashpad|cefprocess|notification_helper|qtwebengineprocess|easyanticheat|battleye|beservice|bssndrpt|createdump|touchup|activation|cleanup|dxdiag|7z|python|ffmpeg|subprocess)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SideProgramName = new Regex(@"(config|settings|editor|server|benchmark|tool|report|helper|update|patch)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsPcGame(Game game)
    {
        return game != null && string.Equals(game.System?.Slug ?? game.PlatformSlug, SystemSlug, StringComparison.OrdinalIgnoreCase);
    }

    // Windows runs the game directly. Linux runs it through the Proton that Steam installed.
    public static bool IsSupportedHere => OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && ProtonRunner.FindProton() != null);

    public static string WhyUnsupportedHere()
    {
        return OperatingSystem.IsLinux() ? "Needs Proton From Steam" : "Not on This Device Yet";
    }

    public static string InstallFolder(ConfigManager configManager, Game game)
    {
        string archiveName = game?.Files != null && game.Files.Count > 0 ? game.Files[0].FileName : game?.LocalFilename;

        if (string.IsNullOrEmpty(archiveName))
        {
            return null;
        }

        string romsPath = ProjectSettings.GlobalizePath(configManager.RomsPath);
        return Path.GetFullPath(Path.Combine(romsPath, SystemSlug, Path.GetFileNameWithoutExtension(archiveName)));
    }

    // Where GillCube keeps the game's own Windows environment on Linux.
    public static string ProtonPrefixFolder(ConfigManager configManager, Game game)
    {
        string installFolder = InstallFolder(configManager, game);
        return installFolder == null ? null : installFolder + ".proton";
    }

    public static bool IsInstalled(ConfigManager configManager, Game game)
    {
        string installFolder = InstallFolder(configManager, game);
        return installFolder != null && File.Exists(Path.Combine(installFolder, MarkerFileName));
    }

    // Unpacks the archive with 7-Zip. Blocks until it has finished, so call it off the main thread.
    public static bool Install(string sevenZipPath, string archivePath, string installFolder, out string failure)
    {
        failure = null;

        try
        {
            if (Directory.Exists(installFolder))
            {
                Directory.Delete(installFolder, true);
            }

            Directory.CreateDirectory(installFolder);

            if (!OperatingSystem.IsWindows())
            {
                RunToCompletion("chmod", "+x", sevenZipPath);
            }

            int exitCode = RunToCompletion(sevenZipPath, "x", archivePath, $"-o{installFolder}", "-y");

            if (exitCode != 0)
            {
                failure = $"The archive could not be unpacked (7-Zip code {exitCode}).";
                Directory.Delete(installFolder, true);
                return false;
            }

            if (FindPrograms(installFolder, null).Count == 0)
            {
                failure = "The archive holds no Windows program.";
                Directory.Delete(installFolder, true);
                return false;
            }

            File.WriteAllText(Path.Combine(installFolder, MarkerFileName), "");
            return true;
        }

        catch (Exception exception)
        {
            failure = exception.Message;
            return false;
        }
    }

    public static bool Uninstall(ConfigManager configManager, Game game, out string failure)
    {
        failure = null;

        try
        {
            string installFolder = InstallFolder(configManager, game);

            if (installFolder != null && Directory.Exists(installFolder))
            {
                Directory.Delete(installFolder, true);
            }

            string prefixFolder = ProtonPrefixFolder(configManager, game);

            if (prefixFolder != null && Directory.Exists(prefixFolder))
            {
                Directory.Delete(prefixFolder, true);
            }

            return true;
        }

        catch (Exception exception)
        {
            failure = exception.Message;
            return false;
        }
    }

    // The program chosen for this game, as a full path. Null until one is chosen or when it is gone.
    public static string ChosenProgram(ConfigManager configManager, Game game)
    {
        string installFolder = InstallFolder(configManager, game);

        if (installFolder == null)
        {
            return null;
        }

        string markerPath = Path.Combine(installFolder, MarkerFileName);

        if (!File.Exists(markerPath))
        {
            return null;
        }

        string relativePath = File.ReadLines(markerPath).FirstOrDefault()?.Trim();

        if (string.IsNullOrEmpty(relativePath))
        {
            return null;
        }

        string programPath = Path.GetFullPath(Path.Combine(installFolder, relativePath));
        return File.Exists(programPath) ? programPath : null;
    }

    public static void RememberProgram(ConfigManager configManager, Game game, string relativePath)
    {
        string installFolder = InstallFolder(configManager, game);

        if (installFolder != null && Directory.Exists(installFolder))
        {
            File.WriteAllText(Path.Combine(installFolder, MarkerFileName), relativePath ?? "");
        }
    }

    // The programs that could start the game, most likely first, relative to the install folder.
    public static List<string> FindPrograms(ConfigManager configManager, Game game)
    {
        string installFolder = InstallFolder(configManager, game);
        return installFolder == null || !Directory.Exists(installFolder) ? new List<string>() : FindPrograms(installFolder, game?.Name);
    }

    // The one program worth starting without asking: the only candidate, or one well ahead of the rest.
    public static string PickProgramWithoutAsking(ConfigManager configManager, Game game)
    {
        string installFolder = InstallFolder(configManager, game);

        if (installFolder == null || !Directory.Exists(installFolder))
        {
            return null;
        }

        List<(string RelativePath, int Score)> scored = ScorePrograms(installFolder, game?.Name);

        if (scored.Count == 0)
        {
            return null;
        }

        return scored.Count == 1 || scored[0].Score - scored[1].Score >= ClearWinnerScoreMargin ? scored[0].RelativePath : null;
    }

    // The programs in any folder that could start the named game, most likely first, relative to the
    // folder, and the one worth starting without asking, if any. Recomps use this too.
    public static List<string> FindProgramsIn(string folder, string name, out string clearChoice)
    {
        List<(string RelativePath, int Score)> scored = Directory.Exists(folder) ? ScorePrograms(folder, name) : new List<(string RelativePath, int Score)>();
        clearChoice = scored.Count == 1 || (scored.Count > 1 && scored[0].Score - scored[1].Score >= ClearWinnerScoreMargin) ? scored[0].RelativePath : null;
        return scored.Select(program => program.RelativePath).Take(MaximumProgramChoices).ToList();
    }

    private static List<string> FindPrograms(string installFolder, string gameName)
    {
        return ScorePrograms(installFolder, gameName).Select(program => program.RelativePath).Take(MaximumProgramChoices).ToList();
    }

    private static List<(string RelativePath, int Score)> ScorePrograms(string installFolder, string gameName)
    {
        var scored = new List<(string RelativePath, int Score)>();
        string wantedName = Simplify(gameName);
        string folderName = Simplify(Path.GetFileName(installFolder));

        foreach ((string programPath, int depth) in EnumeratePrograms(installFolder, 0))
        {
            string programName = Path.GetFileNameWithoutExtension(programPath);
            string simpleName = Simplify(programName);
            int score = -depth * 20;

            if (simpleName.Length > 0 && (simpleName == wantedName || simpleName == folderName))
            {
                score += 200;
            }

            else if (simpleName.Length >= 3 && (Overlaps(simpleName, wantedName) || Overlaps(simpleName, folderName)))
            {
                score += 120;
            }

            if (SideProgramName.IsMatch(programName))
            {
                score -= 60;
            }

            if (programName.Contains("launcher", StringComparison.OrdinalIgnoreCase))
            {
                score -= 30;
            }

            long megabytes = Math.Max(1, new FileInfo(programPath).Length / (1024 * 1024));
            score += (int)(Math.Log2(megabytes) * 5);

            scored.Add((Path.GetRelativePath(installFolder, programPath), score));
        }

        return scored.OrderByDescending(program => program.Score).ThenBy(program => program.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<(string ProgramPath, int Depth)> EnumeratePrograms(string folder, int depth)
    {
        string[] programs;
        string[] subfolders;

        try
        {
            programs = Directory.GetFiles(folder, "*.exe");
            subfolders = depth < MaximumProgramSearchDepth ? Directory.GetDirectories(folder) : Array.Empty<string>();
        }

        catch (Exception)
        {
            yield break;
        }

        foreach (string program in programs)
        {
            if (!SupportProgramName.IsMatch(Path.GetFileName(program)))
            {
                yield return (program, depth);
            }
        }

        foreach (string subfolder in subfolders)
        {
            if (SupportFolders.Contains(Path.GetFileName(subfolder)))
            {
                continue;
            }

            foreach ((string ProgramPath, int Depth) found in EnumeratePrograms(subfolder, depth + 1))
            {
                yield return found;
            }
        }
    }

    private static bool Overlaps(string programName, string otherName)
    {
        return !string.IsNullOrEmpty(otherName) && otherName.Length >= 3 && (programName.Contains(otherName) || otherName.Contains(programName));
    }

    private static string Simplify(string name)
    {
        return string.IsNullOrEmpty(name) ? "" : new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }

    public static ProcessStartInfo BuildStartInfo(ConfigManager configManager, Game game)
    {
        string programPath = ChosenProgram(configManager, game);

        if (programPath == null)
        {
            return null;
        }

        if (OperatingSystem.IsWindows())
        {
            return new ProcessStartInfo(programPath) { WorkingDirectory = Path.GetDirectoryName(programPath), UseShellExecute = false };
        }

        return ProtonRunner.BuildStartInfo(programPath, ProtonPrefixFolder(configManager, game));
    }

    private static int RunToCompletion(string executablePath, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(executablePath) { UseShellExecute = false, CreateNoWindow = true };

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo);
        process.WaitForExit();
        return process.ExitCode;
    }
}
