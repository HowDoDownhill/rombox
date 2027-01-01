using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Godot;

// A player's report about GillCube itself: what the PC is, what was selected, and the end of
// GillCube's own log. Names, addresses and codes are taken out before anything is sent or saved.
public static class AppReport
{
    public const string TitlePrefix = "App report";
    public const string Tag = "rombox-app-report";
    private const string IssuePage = "https://github.com/HowDoDownhill/rombox/issues/new";
    private const int MostLogLetters = 16000;
    private const int MostLineLetters = 400;

    // The first word of each pair goes into the report.
    public static readonly (string Kind, string Label)[] Kinds =
    {
        ("crash", "Crashes or Freezes"),
        ("no-start", "A Game Won't Start"),
        ("install", "Download or Install Problem"),
        ("controller", "Controller Problem"),
        ("saves", "Save Problem"),
        ("library", "Library or Artwork Problem"),
        ("together", "Playing Together Problem"),
        ("display", "Display Problem"),
        ("other", "Something Else")
    };

    // The lines that say which GillCube and which PC. Port reports have them too.
    public static List<string> AboutThisPc()
    {
        Vector2I screen = DisplayServer.ScreenGetSize();

        return new List<string>
        {
            $"rombox: {AppUpdater.CurrentVersion}",
            $"system: {(OS.GetDistributionName() == OS.GetName() ? OS.GetName() : OS.GetName() + " " + OS.GetDistributionName())} {OS.GetVersion()}".Trim(),
            $"processor: {OS.GetProcessorName()}",
            $"graphics: {RenderingServer.GetVideoAdapterName()}",
            $"screen: {screen.X}x{screen.Y}"
        };
    }

    public static string Build(ConfigManager config, string kind, Game game, string emulator, string details)
    {
        var lines = new List<string> { $"report: {kind}" };
        lines.AddRange(AboutThisPc());

        if (game != null)
        {
            lines.Add($"selected: {game.Name} ({game.PlatformSlug})");
            lines.Add($"emulator: {emulator}");
        }

        lines.Add($"details: {details.Trim()}");

        // After a crash the interesting log is the one from before this start.
        string earlier = kind == "crash" ? EarlierLogPath() : null;
        int share = earlier == null ? MostLogLetters : MostLogLetters / 2;

        if (earlier != null)
        {
            lines.Add("\nlog of the start before:\n" + LogEnd(config, earlier, share));
        }

        lines.Add("\nlog:\n" + LogEnd(config, LogPath(), share));
        return string.Join("\n", lines);
    }

    // The page for a new issue with the version and system filled in. The log stays on the PC, for
    // the player to look over and attach.
    public static string IssueAddress(string label)
    {
        string body = "What happened:\n\n\nWhat were you doing:\n\n\n" + string.Join("\n", AboutThisPc()) + "\n";
        return $"{IssuePage}?title={Uri.EscapeDataString(label + ": ")}&body={Uri.EscapeDataString(body)}";
    }

    // Saves a report beside the logs and returns where it is. Null when it couldn't be written.
    public static string Save(string text)
    {
        try
        {
            string path = Path.Combine(ProjectSettings.GlobalizePath("user://logs"), $"problem-report-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            return path;
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            GD.PrintErr($"[Reports] the report could not be saved: {exception.Message}");
            return null;
        }
    }

    private static string LogPath()
    {
        return ProjectSettings.GlobalizePath((string)ProjectSettings.GetSetting("debug/file_logging/log_path", "user://logs/godot.log"));
    }

    // Godot renames the last log when it starts, so the newest dated one is from the start before.
    private static string EarlierLogPath()
    {
        try
        {
            string current = LogPath();
            string name = Path.GetFileNameWithoutExtension(current);
            return Directory.GetFiles(Path.GetDirectoryName(current), name + "*.log")
                .Where(path => !string.Equals(Path.GetFileName(path), Path.GetFileName(current), StringComparison.OrdinalIgnoreCase) && new FileInfo(path).Length > 0)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string LogEnd(ConfigManager config, string path, int mostLetters)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(-Math.Min(stream.Length, mostLetters * 40L), SeekOrigin.End);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return LogEnd(reader.ReadToEnd().Split('\n'), PrivateWords(config), mostLetters);
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return $"(not readable: {exception.GetType().Name})";
        }
    }

    // The last lines that fit. Lines that repeat all the time, such as a setup's progress, are left
    // out, and so is all but the start of an error's trace.
    public static string LogEnd(IEnumerable<string> lines, IReadOnlyList<string> privateWords, int mostLetters)
    {
        var kept = new List<string>();
        int letters = 0;

        foreach (string line in lines.Select(line => line.TrimEnd('\r', ' ')).Where(IsWorthSending).Reverse())
        {
            string clean = Clean(line, privateWords);

            if (clean.Length > MostLineLetters)
            {
                clean = clean.Substring(0, MostLineLetters) + "...";
            }

            if (letters + clean.Length + 1 > mostLetters)
            {
                break;
            }

            letters += clean.Length + 1;
            kept.Add(clean);
        }

        kept.Reverse();
        return string.Join("\n", kept);
    }

    private static bool IsWorthSending(string line)
    {
        return line.Length > 0
            && !line.StartsWith("[Input] while the game runs", StringComparison.Ordinal)
            && !line.StartsWith("[Recomps] on screen:", StringComparison.Ordinal)
            && !line.Contains(">> progress", StringComparison.Ordinal)
            && !Regex.IsMatch(line, @"^\s+\[(?:[6-9]|\d\d+)\] ");
    }

    // Every name, address and secret GillCube knows of, longest first so that none hides part of another.
    private static List<string> PrivateWords(ConfigManager config)
    {
        var words = new List<string>
        {
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), System.Environment.UserName, System.Environment.MachineName,
            HostName(config.RomMHost), config.RomMUsername, config.RomMPassword, config.RomMApiKey, config.RomMDeviceId,
            HostName(config.GameRequestsHost), config.GameRequestsUsername, config.GameRequestsPassword
        };

        foreach (ConfigManager.Account account in config.Accounts)
        {
            words.AddRange(new[]
            {
                HostName(account.Host), account.Username, account.Password, account.ApiKey, account.DeviceId,
                HostName(account.RequestsHost), account.RequestsUsername, account.RequestsPassword
            });
        }

        return words.Where(word => !string.IsNullOrWhiteSpace(word) && word.Trim().Length > 1).Select(word => word.Trim()).Distinct().OrderByDescending(word => word.Length).ToList();
    }

    private static string HostName(string address)
    {
        return Uri.TryCreate(address, UriKind.Absolute, out Uri parsed) && parsed.Host.Length > 0 ? parsed.Host : address;
    }

    public static string Clean(string line, IReadOnlyList<string> privateWords)
    {
        foreach (string word in privateWords)
        {
            // Paths are written with either slash. A short name only counts as a whole word.
            string pattern = Regex.Escape(word).Replace(@"\\", @"[\\/]+").Replace("/", @"[\\/]+");
            line = Regex.Replace(line, $@"(?<![\p{{L}}\p{{N}}]){pattern}(?![\p{{L}}\p{{N}}])", "(private)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        line = Regex.Replace(line, @"(?i)(?<![\p{L}\p{N}])([a-z]:[\\/]+users|/home|/users)[\\/]+(?:[^\\/""'\r\n:]+(?=[\\/])|[^\\/\s""']+)", "$1/(private)");
        line = Regex.Replace(line, @"(?i)(https?://)[^/\s""']+@", "$1");
        line = Regex.Replace(line, @"(https?://[^\s?""']+)\?[^\s""']+", "$1?(private)");
        line = Regex.Replace(line, @"[\w.+-]+@[\w-]+(\.[\w-]+)+", "(private)");
        line = Regex.Replace(line, @"(?<![\d.])\d{1,3}(\.\d{1,3}){3}(?!\d|\.\d)", match => match.Value is "127.0.0.1" or "0.0.0.0" ? match.Value : "(address)");
        line = Regex.Replace(line, @"(?i)(?<![0-9a-f:])(?:[0-9a-f]{1,4}:){4,7}[0-9a-f]{1,4}(?![0-9a-f:])|(?<![0-9a-f:])(?:[0-9a-f]{1,4}:){1,6}(?::[0-9a-f]{1,4}){1,6}(?![0-9a-f:])", "(address)");
        line = Regex.Replace(line, @"(?i)(join code:?\s+)\S+", "$1(private)");
        return Regex.Replace(line, @"(?i)\b((?:user(?:name)?|localhost|host|password|token|api_?key|authorization|bearer)\s*[=:]\s*)(?:""[^""]*""|\S+)", "$1(private)");
    }
}
