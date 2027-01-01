using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

// A library can hold several versions of one game as separate games, such as "Mario Kart World
// (v1.8.0)" and "Mario Kart World (v1.9.0)". They are told apart by the version in the file's name.
// Games whose names differ in anything else, such as the region or the disc, are never versions of
// each other.
public static class GameVersions
{
    private static readonly Regex VersionTag = new Regex(
        @"[\(\[]\s*(?<version>v\d[\w.]*|(?:rev|revision|ver|version)\.?\s*(?:\d[\w.]*|[a-z]))\s*[\)\]]|(?<=[\s_-])(?<version>v\d+(?:\.\d+)+)(?=$|[\s_\)\]-])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A folder's name has no extension, so the end of "Game v1.20" stays.
    private static string WithoutExtension(string fileName) => Regex.Replace(fileName ?? "", @"\.(?=[A-Za-z0-9]*[A-Za-z])[A-Za-z0-9]{2,4}$", "");

    // The version in a file's name, such as v1.8.0 or Rev 1. Null when the name has none.
    public static string LabelOf(string fileName)
    {
        Match tag = VersionTag.Match(WithoutExtension(fileName));
        return tag.Success ? tag.Groups["version"].Value : null;
    }

    public static string LabelOf(Game game) => LabelOf(game?.LocalFilename);

    // What a list of versions calls this one: its version, or its file's name when that has none.
    public static string ShownLabelOf(Game game) => LabelOf(game) ?? WithoutExtension(game?.LocalFilename);

    // The same for every version of a game, and different for any other game.
    private static string FamilyOf(Game game)
    {
        if (string.IsNullOrEmpty(game?.LocalFilename))
        {
            return null;
        }

        string name = VersionTag.Replace(WithoutExtension(game.LocalFilename), " ");
        string letters = new string(name.ToLowerInvariant().Where(letter => char.IsLetterOrDigit(letter) || letter is '+' or '&').ToArray());
        return letters.Length == 0 ? null : letters;
    }

    private static Dictionary<int, List<Game>> versionsByGameId = new Dictionary<int, List<Game>>();

    // Looks the whole library over again. Call it when the library changes.
    public static void Index(Dictionary<int, List<Game>> gamesBySystem)
    {
        var found = new Dictionary<int, List<Game>>();

        foreach (List<Game> games in (gamesBySystem ?? new Dictionary<int, List<Game>>()).Where(entry => entry.Key >= 0 && entry.Value != null).Select(entry => entry.Value))
        {
            foreach (IGrouping<string, Game> family in games.Where(game => FamilyOf(game) != null).GroupBy(FamilyOf))
            {
                List<Game> versions = family.ToList();

                // Two files with one version, or none, are copies. Nothing tells the player which is which.
                if (versions.Count < 2 || versions.Select(LabelOf).Distinct(StringComparer.OrdinalIgnoreCase).Count() < versions.Count)
                {
                    continue;
                }

                versions.Sort((one, other) => CompareLabels(LabelOf(other), LabelOf(one)));

                foreach (Game game in versions)
                {
                    found[game.Id] = versions;
                }
            }
        }

        versionsByGameId = found;
    }

    public static bool HasAny => versionsByGameId.Count > 0;

    // Names the game for the player's choice, the same for all its versions.
    public static string KeyOf(Game game) => $"{game.System?.Slug ?? game.PlatformSlug}/{FamilyOf(game)}";

    public static bool AreVersionsOfOneGame(Game one, Game other) => one != null && other != null && (one.Id == other.Id || Of(one).Any(version => version.Id == other.Id));

    // The version whose name, pictures and description are shown for all of them. Libraries often
    // recognise only one.
    public static Game DetailsOf(Game game)
    {
        IReadOnlyList<Game> versions = Of(game);
        return versions.Count == 0 || HasCover(game) ? game : versions.FirstOrDefault(HasCover) ?? game;
    }

    private static bool HasCover(Game game) => !string.IsNullOrEmpty(game.PathCover3d) || !string.IsNullOrEmpty(game.PathCoverLarge) || !string.IsNullOrEmpty(game.CoverArtUrl);

    // Every version of this game in the library, newest first. Empty when there is only one.
    public static IReadOnlyList<Game> Of(Game game)
    {
        return game != null && versionsByGameId.TryGetValue(game.Id, out List<Game> versions) ? versions : Array.Empty<Game>();
    }

    // By the numbers in them, so v1.10 comes after v1.9. A name without a version is the oldest.
    public static int CompareLabels(string one, string other)
    {
        long[] first = Regex.Matches(one ?? "", @"\d+").Select(number => long.TryParse(number.Value, out long value) ? value : long.MaxValue).ToArray();
        long[] second = Regex.Matches(other ?? "", @"\d+").Select(number => long.TryParse(number.Value, out long value) ? value : long.MaxValue).ToArray();

        for (int index = 0; index < Math.Max(first.Length, second.Length); index++)
        {
            long left = index < first.Length ? first[index] : -1;
            long right = index < second.Length ? second[index] : -1;

            if (left != right)
            {
                return left.CompareTo(right);
            }
        }

        return string.Compare(one, other, StringComparison.OrdinalIgnoreCase);
    }

    // ---- The content of a game's file ----

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> KnownFingerprints = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();

    private const int HeadBytes = 1024 * 1024;
    private const int SampleBytes = 64 * 1024;
    private const int SampleCount = 24;

    private static readonly string[] IndexExtensions = { ".cue", ".m3u", ".gdi", ".ccd" };

    // Names what a game's file holds: its size, its start and samples from the rest of it. A moved
    // or renamed file keeps it, and another version of the game has another. Reading all of a large
    // file would hold up every start. Null when the file can't be read.
    public static string FingerprintOf(string path)
    {
        try
        {
            FileInfo file = MainFileOf(path, 0);

            if (file == null)
            {
                return null;
            }

            return KnownFingerprints.GetOrAdd($"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}", _ =>
            {
                using FileStream stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] buffer = new byte[HeadBytes];
                hash.AppendData(buffer, 0, stream.ReadAtLeast(buffer, HeadBytes, false));

                for (int sample = 1; sample <= SampleCount && stream.Length > HeadBytes; sample++)
                {
                    stream.Position = Math.Max(HeadBytes, (stream.Length - SampleBytes) * sample / SampleCount);
                    hash.AppendData(buffer, 0, stream.ReadAtLeast(buffer.AsSpan(0, SampleBytes), SampleBytes, false));
                }

                return $"{stream.Length}:{Convert.ToHexString(hash.GetHashAndReset())[..32].ToLowerInvariant()}";
            });
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
        {
            return null;
        }
    }

    // Names what a folder of add-ons holds, by the names and sizes of its files. Null without any.
    public static string FolderFingerprintOf(string folder)
    {
        try
        {
            string[] files = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(file => !file.Name.StartsWith('.'))
                .Select(file => $"{Path.GetRelativePath(folder, file.FullName).Replace('\\', '/')}|{file.Length}")
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            return files.Length == 0 ? null : Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", files))))[..32].ToLowerInvariant();
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
        {
            return null;
        }
    }

    // A disc's .cue and the like only list the files that hold the game, and a folder holds many.
    // The largest one stands for the game.
    private static FileInfo MainFileOf(string path, int depth)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (Directory.Exists(path))
        {
            return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).OrderByDescending(file => file.Length).ThenBy(file => file.FullName, StringComparer.Ordinal).FirstOrDefault();
        }

        var chosen = new FileInfo(path);

        if (!chosen.Exists)
        {
            return null;
        }

        if (depth < 2 && chosen.Length < HeadBytes && IndexExtensions.Contains(chosen.Extension, StringComparer.OrdinalIgnoreCase))
        {
            string text = File.ReadAllText(path);

            return chosen.Directory.EnumerateFiles()
                .Where(file => file.FullName != chosen.FullName && text.Contains(file.Name, StringComparison.OrdinalIgnoreCase))
                .Select(file => MainFileOf(file.FullName, depth + 1))
                .OrderByDescending(file => file.Length)
                .FirstOrDefault() ?? chosen;
        }

        return chosen;
    }
}
