using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

// Recomps the player's own RomM server offers beside the public list. The server keeps them under
// /rombox-recomps/ and answers only to someone signed in to RomM, so GillCube asks with the login it
// already has. Someone whose server has no such folder sees no recomps anywhere in GillCube.
//
// recomps.json there holds apps (entries like the public list's), and families and recomps (setup
// like the public recipes'). Each replaces the public one of the same id. An app's file url is
// relative to the folder. tools/recomps/server_list.py writes it.
public static class ServerRecomps
{
    public const string FolderPath = "/rombox-recomps/";

    // The copy on disk is one server's, so signing in to another server doesn't show the first one's.
    private static string ListPath(ConfigManager configManager)
    {
        string host = configManager.RomMHost;

        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        int scheme = host.IndexOf("://", StringComparison.Ordinal);
        string name = (scheme < 0 ? host : host.Substring(scheme + 3)).Trim().TrimEnd('/').ToLowerInvariant();
        var safeName = new StringBuilder("server-");

        foreach (char character in name)
        {
            safeName.Append(char.IsAsciiLetterOrDigit(character) ? character : '-');
        }

        return Path.Combine(RecompCatalog.CatalogDirectory(configManager), safeName + ".json");
    }

    // Whether GillCube shows recomps: it is signed in to a RomM server that offers them. The copy on
    // disk answers, so they stay while the server is offline.
    public static bool AreOffered(ConfigManager configManager)
    {
        if (configManager == null || configManager.LibrarySource != LibrarySources.RomM
            || (string.IsNullOrWhiteSpace(configManager.RomMUsername) && string.IsNullOrEmpty(configManager.RomMApiKey)))
        {
            return false;
        }

        string listPath = ListPath(configManager);
        return listPath != null && File.Exists(listPath);
    }

    // Changes when the copy on disk does, or when GillCube is signed in to another server.
    public static string Stamp(ConfigManager configManager)
    {
        string listPath = ListPath(configManager);
        return listPath != null && File.Exists(listPath) ? $"{listPath}|{File.GetLastWriteTimeUtc(listPath).Ticks}|{new FileInfo(listPath).Length}" : "";
    }

    // The text of the copy on disk, or null when the server offers none.
    public static string ReadText(ConfigManager configManager)
    {
        string listPath = ListPath(configManager);

        try
        {
            return listPath != null && File.Exists(listPath) ? File.ReadAllText(listPath) : null;
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            Godot.GD.PrintErr($"[Recomps] could not read the server's recomps: {exception.Message}");
            return null;
        }
    }

    // The list asked for since GillCube started.
    private static string askedListPath;

    // Asks the server for its recomps once after each start and each change of server, and after
    // that when the copy on disk is older than maxAge.
    // Returns false when a server that has offered recomps before couldn't be read. patience is how
    // long the server gets to answer, a minute when left out.
    public static async Task<bool> RefreshAsync(ConfigManager configManager, RomMAPI romMAPI, TimeSpan maxAge, bool force, TimeSpan? patience = null)
    {
        string listPath = ListPath(configManager);
        string authorization = Authorization(romMAPI);

        if (listPath == null || authorization == null)
        {
            return true;
        }

        force |= askedListPath != listPath;
        askedListPath = listPath;

        using var client = new HttpClient(HttpHandlers.CreateForApi()) { Timeout = patience ?? TimeSpan.FromMinutes(1) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GillCube/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);

        CachedDownload.Outcome outcome = await CachedDownload.RefreshAsync(
            client, romMAPI.ApiHost + FolderPath + "recomps.json", listPath, maxAge, force,
            downloadedPath =>
            {
                // RomM answers an address it doesn't know with its web page.
                string text = File.ReadAllText(downloadedPath);

                if (text.TrimStart().StartsWith('<'))
                {
                    throw new InvalidDataException("this server offers no recomps of its own");
                }

                if (JsonNode.Parse(text) is not JsonObject root || root["apps"] is not JsonArray)
                {
                    throw new InvalidDataException("the download has no list of recomps");
                }
            },
            "[Recomps]",
            optional: true);

        if (outcome == CachedDownload.Outcome.Replaced)
        {
            Godot.GD.Print("[Recomps] downloaded a new copy of the server's recomps.");
        }

        return outcome != CachedDownload.Outcome.Failed || !File.Exists(listPath);
    }

    // The address of a file in the server's folder, or null when the url leads out of it.
    public static string FileUrl(RomMAPI romMAPI, string relativeUrl)
    {
        if (romMAPI?.ApiHost == null || string.IsNullOrEmpty(relativeUrl) || relativeUrl.StartsWith('/') || relativeUrl.Contains(':') || relativeUrl.Contains('\\') || relativeUrl.Split('/').Any(part => part == ".." || part == ""))
        {
            return null;
        }

        return romMAPI.ApiHost + FolderPath + string.Join("/", relativeUrl.Split('/').Select(Uri.EscapeDataString));
    }

    // The login GillCube sends the server, as "Bearer ...", or null when signed out.
    public static string Authorization(RomMAPI romMAPI)
    {
        const string prefix = "Authorization: ";
        string header = romMAPI?.GetAuthHeaders().FirstOrDefault();
        return header != null && header.StartsWith(prefix, StringComparison.Ordinal) ? header.Substring(prefix.Length) : null;
    }
}
