using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

public enum FriendState { Offline, Online, Playing, Hosting }

// Another player on the same RomM server, as their GillCube last described them.
// LobbyKey is there while they host and can let someone in. JoinKey says how asking works.
public sealed record Friend(string Name, FriendState State, string Game, int Players, DateTimeOffset LastSeen,
    string LobbyKey = null, JoinAsk Ask = null, IReadOnlyList<JoinAnswer> Answers = null);

// A player asks to be let into the lobby with this id.
public sealed record JoinAsk(string Id, string Lobby, string Key);

// The host's answer to a request. Without a sealed join code it is a no.
public sealed record JoinAnswer(string Id, string SealedCode);

// What this GillCube says about its own player.
public sealed record OwnStatus(FriendState State, string Game = null, int Players = 0,
    string LobbyKey = null, JoinAsk Ask = null, IReadOnlyList<JoinAnswer> Answers = null);

// RomM has no list of who is online that an ordinary account can read. Every account can read the public
// notes on a game, though, with their author and the time of the last change. So each GillCube keeps one
// public note on the server's first game that says what its player is doing.
//
// A join code holds the host's IP address, so it only goes into a note sealed for the one player the host
// let in. The owner decided that on 2026-12-30.
public static class FriendStatus
{
    public const string TitlePrefix = "RomBox status ";
    public const string Tag = "rombox-status";

    // A note is written at least this often while GillCube is open.
    public static readonly TimeSpan RenewEvery = TimeSpan.FromMinutes(2);

    // Without news for this long, the player is offline: GillCube or the PC stopped without saying so.
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    private const int LongestText = 80;
    private const int LongestId = 32;
    private const int MostAnswers = 8;

    public static string TitleFor(string deviceKey) => TitlePrefix + deviceKey;

    // RomM only moves a note's time when its text changed, so the time is part of the text.
    public static string Write(OwnStatus status, DateTimeOffset now)
    {
        var content = new JsonObject { ["state"] = status.State.ToString().ToLowerInvariant(), ["at"] = now.ToUnixTimeSeconds() };

        if (!string.IsNullOrEmpty(status.Game))
        {
            content["game"] = status.Game;
        }

        if (status.State == FriendState.Hosting)
        {
            content["players"] = status.Players;
        }

        if (status.LobbyKey != null)
        {
            content["lobby"] = status.LobbyKey;
        }

        if (status.Ask != null)
        {
            content["ask"] = new JsonObject { ["id"] = status.Ask.Id, ["lobby"] = status.Ask.Lobby, ["key"] = status.Ask.Key };
        }

        if (status.Answers is { Count: > 0 })
        {
            content["answers"] = new JsonArray(status.Answers.TakeLast(MostAnswers).Select(answer => (JsonNode)new JsonObject { ["id"] = answer.Id, ["code"] = answer.SealedCode }).ToArray());
        }

        return content.ToJsonString();
    }

    // The number of the note with this title that this account wrote, or 0.
    public static int FindOwnNote(string notesJson, string title, string ownName)
    {
        using JsonDocument notes = JsonDocument.Parse(notesJson);
        return Notes(notes)
            .Where(note => Text(note, "title") == title && IsSameName(Text(note, "username"), ownName))
            .Select(note => note.GetProperty("id").GetInt32())
            .FirstOrDefault();
    }

    // Everyone else, with the ones who are hosting first. A player with several PCs is listed once.
    public static List<Friend> Merge(IEnumerable<Friend> everyDevice) =>
        everyDevice
            .GroupBy(friend => friend.Name, StringComparer.OrdinalIgnoreCase)
            .Select(devices => devices.OrderByDescending(friend => friend.State).ThenByDescending(friend => friend.LastSeen).First())
            .OrderByDescending(friend => friend.State)
            .ThenBy(friend => friend.State == FriendState.Offline ? -friend.LastSeen.ToUnixTimeSeconds() : 0)
            .ThenBy(friend => friend.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    // What every PC of everyone else says.
    public static List<Friend> Read(string notesJson, string ownName, DateTimeOffset serverTime)
    {
        using JsonDocument notes = JsonDocument.Parse(notesJson);
        return Notes(notes)
            .Where(note => (Text(note, "title") ?? "").StartsWith(TitlePrefix, StringComparison.Ordinal))
            .Select(note => ReadOne(note, serverTime))
            .Where(friend => friend != null && !IsSameName(friend.Name, ownName))
            .ToList();
    }

    private static IEnumerable<JsonElement> Notes(JsonDocument notes) =>
        notes.RootElement.ValueKind == JsonValueKind.Array
            ? notes.RootElement.EnumerateArray().Where(note => note.ValueKind == JsonValueKind.Object)
            : Enumerable.Empty<JsonElement>();

    // The text comes from other players, so anything unexpected in it is left out.
    private static Friend ReadOne(JsonElement note, DateTimeOffset serverTime)
    {
        string name = Short(Text(note, "username"));

        if (string.IsNullOrEmpty(name) || !DateTimeOffset.TryParse(Text(note, "updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset lastSeen))
        {
            return null;
        }

        try
        {
            using JsonDocument content = JsonDocument.Parse(Text(note, "content") ?? "");
            JsonElement status = content.RootElement;

            if (status.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            FriendState state = Text(status, "state") switch
            {
                "online" => FriendState.Online,
                "playing" => FriendState.Playing,
                "hosting" => FriendState.Hosting,
                _ => FriendState.Offline
            };

            if (serverTime - lastSeen > StaleAfter)
            {
                state = FriendState.Offline;
            }

            if (state == FriendState.Offline)
            {
                return new Friend(name, state, null, 0, lastSeen);
            }

            int players = status.TryGetProperty("players", out JsonElement count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out int number) ? Math.Clamp(number, 0, 99) : 0;
            return new Friend(name, state, Short(Text(status, "game")), players, lastSeen,
                state == FriendState.Hosting ? Limited(Text(status, "lobby"), JoinKey.LongestKey) : null, ReadAsk(status), ReadAnswers(status));
        }

        catch (JsonException)
        {
            return null;
        }
    }

    private static JoinAsk ReadAsk(JsonElement status)
    {
        if (!status.TryGetProperty("ask", out JsonElement ask) || ask.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string id = Limited(Text(ask, "id"), LongestId);
        string lobby = Limited(Text(ask, "lobby"), LongestId);
        string key = Limited(Text(ask, "key"), JoinKey.LongestKey);
        return id != null && lobby != null && key != null ? new JoinAsk(id, lobby, key) : null;
    }

    private static List<JoinAnswer> ReadAnswers(JsonElement status) =>
        status.TryGetProperty("answers", out JsonElement answers) && answers.ValueKind == JsonValueKind.Array
            ? answers.EnumerateArray()
                .Where(answer => answer.ValueKind == JsonValueKind.Object)
                .Take(MostAnswers)
                .Select(answer => new JoinAnswer(Limited(Text(answer, "id"), LongestId), Limited(Text(answer, "code"), JoinKey.LongestSealed)))
                .Where(answer => answer.Id != null)
                .ToList()
            : new List<JoinAnswer>();

    // Null when it is missing or longer than GillCube writes it.
    private static string Limited(string text, int longest) => !string.IsNullOrEmpty(text) && text.Length <= longest ? text : null;

    private static bool IsSameName(string name, string other) => string.Equals(name?.Trim(), other?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Short(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        string clean = new string(text.Where(character => !char.IsControl(character)).ToArray()).Trim();
        return clean.Length > LongestText ? clean[..LongestText] : clean;
    }
}
