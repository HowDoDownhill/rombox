using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

// One answer to a port report the signed-in player sent.
public sealed class PortReply
{
    public int Report { get; init; }
    public string Game { get; init; }
    public string State { get; init; }
    public string Text { get; init; }
    public DateTime At { get; init; }

    // A second answer to the same report is a new one.
    public string Key => $"{Report}|{At.Ticks}";

    public string StateName => State switch
    {
        "looking" => "Being Fixed",
        "fixed" => "Fixed",
        "waiting" => "Waiting for an Update",
        "question" => "Question",
        "updated" => "Updated",
        "needs-you" => "Needs You",
        _ => "Answered"
    };
}

// Answers to port reports. They are in replies.json beside the server's port list, which only
// someone signed in can read. Each names its player by a hash of the account's number.
public static class PortReplies
{
    private const int MostText = 600;

    // The signed-in account's mark in the file, and the login it was asked for with.
    private static string playerMark;
    private static string playerMarkLogin;

    // The signed-in player's answers, newest first. Null when the server couldn't be asked.
    public static async Task<List<PortReply>> FetchAsync(RomMAPI romMAPI)
    {
        string authorization = ServerRecomps.Authorization(romMAPI);

        if (string.IsNullOrEmpty(romMAPI?.ApiHost) || authorization == null)
        {
            return null;
        }

        try
        {
            using var client = new HttpClient(HttpHandlers.CreateForApi()) { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GillCube/1.0");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);

            string login = romMAPI.ApiHost + "\n" + authorization;

            if (playerMark == null || playerMarkLogin != login)
            {
                JsonNode account = JsonNode.Parse(await client.GetStringAsync(romMAPI.ApiHost + "/api/users/me"));
                playerMark = Mark((int)account["id"]);
                playerMarkLogin = login;
            }

            using HttpResponseMessage answer = await client.GetAsync(romMAPI.ApiHost + ServerRecomps.FolderPath + "replies.json");
            return answer.IsSuccessStatusCode ? Read(await answer.Content.ReadAsStringAsync(), playerMark) : null;
        }

        catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException || exception is System.Text.Json.JsonException || exception is InvalidOperationException || exception is FormatException || exception is NullReferenceException)
        {
            Godot.GD.Print($"[Reports] the answers could not be read: {exception.Message}");
            return null;
        }
    }

    public static string Mark(int accountNumber)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"romm-user:{accountNumber}"))).ToLowerInvariant();
    }

    public static List<PortReply> Read(string text, string mark)
    {
        var replies = new List<PortReply>();

        // RomM answers an address it doesn't know with its web page.
        if (text.TrimStart().StartsWith('<') || JsonNode.Parse(text) is not JsonObject root || root["replies"] is not JsonArray entries)
        {
            return replies;
        }

        foreach (JsonObject entry in entries.OfType<JsonObject>())
        {
            if ((string)entry["for"] != mark || string.IsNullOrWhiteSpace((string)entry["text"]))
            {
                continue;
            }

            string words = (string)entry["text"];

            replies.Add(new PortReply
            {
                Report = (int)entry["report"],
                Game = (string)entry["game"] ?? "",
                State = (string)entry["state"] ?? "",
                Text = words.Length > MostText ? words.Substring(0, MostText) : words,
                At = DateTime.Parse((string)entry["at"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)
            });
        }

        return replies.OrderByDescending(reply => reply.At).ToList();
    }

    // The answers this PC hasn't shown yet, oldest first, which counts them as shown.
    public static List<PortReply> TakeNew(ConfigManager configManager, IReadOnlyList<PortReply> replies)
    {
        string shownPath = Path.Combine(RecompCatalog.CatalogDirectory(configManager), "replies-shown.txt");

        try
        {
            var shown = new HashSet<string>(File.Exists(shownPath) ? File.ReadAllLines(shownPath) : Array.Empty<string>());
            List<PortReply> fresh = replies.Where(reply => !shown.Contains(reply.Key)).OrderBy(reply => reply.At).ToList();

            if (fresh.Count > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(shownPath));
                File.AppendAllLines(shownPath, fresh.Select(reply => reply.Key));
            }

            return fresh;
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            Godot.GD.PrintErr($"[Reports] could not note which answers were shown: {exception.Message}");
            return new List<PortReply>();
        }
    }
}
