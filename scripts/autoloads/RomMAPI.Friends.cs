using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

// Reading and writing the notes that carry each player's status. FriendStatus has the format.
public partial class RomMAPI
{
    private static readonly TimeSpan StatusRequestTime = TimeSpan.FromSeconds(10);

    // The game every GillCube on this server keeps its status on: the one with the lowest number. 0 when there is none.
    public async Task<int> FindStatusGameAsync()
    {
        using var timeout = new CancellationTokenSource(StatusRequestTime);
        using HttpResponseMessage answer = await httpClient.GetAsync(
            $"{apiHostUrl}/api/roms?limit=1&offset=0&order_by=id&order_dir=asc&with_files=false&with_provider_metadata=false&with_char_index=false&with_filter_values=false", timeout.Token);
        answer.EnsureSuccessStatusCode();
        using JsonDocument page = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(timeout.Token));
        return page.RootElement.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
            ? items[0].GetProperty("id").GetInt32()
            : 0;
    }

    // The status notes on that game, with the server's clock. Null when the game is gone.
    public async Task<(string Json, DateTimeOffset ServerTime)?> GetStatusNotesAsync(int romId)
    {
        using var timeout = new CancellationTokenSource(StatusRequestTime);
        using HttpResponseMessage answer = await httpClient.GetAsync(
            $"{apiHostUrl}/api/roms/{romId}/notes?public_only=true&search={Uri.EscapeDataString(FriendStatus.TitlePrefix)}", timeout.Token);

        if (answer.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadAsStringAsync(timeout.Token), answer.Headers.Date ?? DateTimeOffset.UtcNow);
    }

    // Writes this player's note and returns its number. 0 means the note or its game is gone.
    public async Task<int> SaveStatusNoteAsync(int romId, int noteId, string title, string content, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(StatusRequestTime);
        var payload = new JsonObject { ["title"] = title, ["content"] = content, ["is_public"] = true, ["tags"] = new JsonArray(FriendStatus.Tag) };
        string address = $"{apiHostUrl}/api/roms/{romId}/notes" + (noteId > 0 ? $"/{noteId}" : "");
        using var request = new HttpRequestMessage(noteId > 0 ? HttpMethod.Put : HttpMethod.Post, address)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        using HttpResponseMessage answer = await httpClient.SendAsync(request, timeout.Token).ConfigureAwait(false);

        if (answer.StatusCode == HttpStatusCode.NotFound)
        {
            return 0;
        }

        answer.EnsureSuccessStatusCode();
        using JsonDocument note = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
        return note.RootElement.GetProperty("id").GetInt32();
    }

    public async Task DeleteStatusNoteAsync(int romId, int noteId)
    {
        using var timeout = new CancellationTokenSource(StatusRequestTime);
        using HttpResponseMessage answer = await httpClient.DeleteAsync($"{apiHostUrl}/api/roms/{romId}/notes/{noteId}", timeout.Token);

        if (answer.StatusCode != HttpStatusCode.NotFound)
        {
            answer.EnsureSuccessStatusCode();
        }
    }
}
