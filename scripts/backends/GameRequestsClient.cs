using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

// A game the request server found, ready to ask for.
public class RequestableGame
{
    public string IgdbId { get; set; } = "";
    public string Title { get; set; } = "";
    public int? Year { get; set; }
    public List<string> Platforms { get; set; } = new List<string>();
}

// One of the player's own requests and where it stands.
public class GameRequestRecord
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "";
    public List<string> Platforms { get; set; } = new List<string>();
    public DateTime? CreatedAt { get; set; }
}

public class GameRequestResult
{
    public bool Sent { get; set; }
    public string Status { get; set; } = "";
    public string Message { get; set; } = "";
}

// Talks to a GG Requestz server with the player's own account. RomBox never talks to ROMarr: an
// approved request reaches it from GG Requestz, and ROMarr adds the game to RomM.
public class GameRequestsClient
{
    // The server answers in under a second on a home network. Searching IGDB can take a few.
    private static readonly HttpClient httpClient = CreateHttpClient();
    private const string SessionCookieName = "basic_auth_session";

    private readonly string baseUrl;
    private readonly string username;
    private readonly string password;
    private string sessionCookie;

    public GameRequestsClient(string host, string username, string password)
    {
        baseUrl = NormaliseHost(host);
        this.username = username ?? "";
        this.password = password ?? "";
    }

    public static GameRequestsClient FromConfig(ConfigManager config)
    {
        return IsConfigured(config)
            ? new GameRequestsClient(config.GameRequestsHost, config.GameRequestsUsername, config.GameRequestsPassword)
            : null;
    }

    public static bool IsConfigured(ConfigManager config)
    {
        return config != null
            && !string.IsNullOrWhiteSpace(config.GameRequestsHost)
            && !string.IsNullOrWhiteSpace(config.GameRequestsUsername)
            && !string.IsNullOrEmpty(config.GameRequestsPassword);
    }

    // "192.168.1.12:12142" and "requests.example.com" work as typed. A host without a scheme is
    // taken as http on a private address and https anywhere else.
    public static string NormaliseHost(string host)
    {
        string trimmed = (host ?? "").Trim().TrimEnd('/');

        if (trimmed.Length == 0 || trimmed.Contains("://"))
        {
            return trimmed;
        }

        string hostName = trimmed.Split('/')[0].Split(':')[0];
        bool isPrivate = hostName == "localhost"
            || (IPAddress.TryParse(hostName, out IPAddress address) && IsPrivateAddress(address));
        return (isPrivate ? "http://" : "https://") + trimmed;
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        byte[] bytes = address.GetAddressBytes();
        if (bytes.Length != 4) return false;
        return bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127);
    }

    private static HttpClient CreateHttpClient()
    {
        // Cookies are handled by hand: the server marks its session cookie Secure when it runs
        // behind HTTPS, and a cookie store would then drop it on a plain http address.
        var handler = HttpHandlers.Create();
        handler.UseCookies = false;
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RomBox/1.0");
        return client;
    }

    // Signs in and keeps the session. The message says what went wrong in plain words.
    public async Task<(bool SignedIn, string Message)> SignInAsync()
    {
        if (string.IsNullOrEmpty(baseUrl))
        {
            return (false, "Enter the request server's address.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/auth/basic/login")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["username"] = username,
                    ["password"] = password
                })
            };
            // The server refuses a form sent from another site, and tells them apart by Origin.
            request.Headers.TryAddWithoutValidation("Origin", baseUrl);

            using HttpResponseMessage response = await httpClient.SendAsync(request);
            string body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                return (false, response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.BadRequest
                    ? "The username or password is wrong."
                    : $"The request server answered {(int)response.StatusCode}.");
            }

            sessionCookie = ReadSessionCookie(response);

            if (string.IsNullOrEmpty(sessionCookie))
            {
                return (false, "The request server didn't sign you in.");
            }

            string shownName = username;

            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                if (document.RootElement.TryGetProperty("user", out JsonElement user) && user.TryGetProperty("username", out JsonElement name))
                {
                    shownName = name.GetString() ?? username;
                }
            }
            catch (JsonException)
            {
            }

            return (true, $"Signed in as {shownName}.");
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException)
        {
            return (false, "Couldn't reach the request server. Check the address.");
        }
    }

    private static string ReadSessionCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string> cookies))
        {
            return null;
        }

        foreach (string cookie in cookies)
        {
            string pair = cookie.Split(';')[0].Trim();
            if (pair.StartsWith(SessionCookieName + "=", StringComparison.Ordinal))
            {
                return pair;
            }
        }

        return null;
    }

    // Sends a request with the session, signing in first or again when the session is missing
    // or has run out.
    private async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpMethod method, string path, object jsonBody = null)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (string.IsNullOrEmpty(sessionCookie))
            {
                var (signedIn, message) = await SignInAsync();
                if (!signedIn) throw new GameRequestsException(message);
            }

            using var request = new HttpRequestMessage(method, baseUrl + path);
            request.Headers.TryAddWithoutValidation("Origin", baseUrl);
            request.Headers.TryAddWithoutValidation("Cookie", sessionCookie);

            if (jsonBody != null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(jsonBody), Encoding.UTF8, "application/json");
            }

            HttpResponseMessage response;

            try
            {
                response = await httpClient.SendAsync(request);
            }
            catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException)
            {
                throw new GameRequestsException("Couldn't reach the request server.");
            }

            using (response)
            {
                string body = await response.Content.ReadAsStringAsync();

                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                {
                    sessionCookie = null;
                    continue;
                }

                return (response.StatusCode, body);
            }
        }

        throw new GameRequestsException("The request server didn't accept your sign-in.");
    }

    public async Task<List<RequestableGame>> SearchAsync(string text)
    {
        var (status, body) = await SendAsync(HttpMethod.Get, "/api/search?per_page=30&q=" + Uri.EscapeDataString(text ?? ""));

        if (status != HttpStatusCode.OK)
        {
            throw new GameRequestsException($"Search didn't work ({(int)status}).");
        }

        var games = new List<RequestableGame>();
        using JsonDocument document = JsonDocument.Parse(body);

        if (!document.RootElement.TryGetProperty("hits", out JsonElement hits) || hits.ValueKind != JsonValueKind.Array)
        {
            return games;
        }

        foreach (JsonElement hit in hits.EnumerateArray())
        {
            JsonElement game = hit.TryGetProperty("document", out JsonElement inner) ? inner : hit;
            string igdbId = ReadString(game, "igdb_id") ?? ReadString(game, "id");
            string title = ReadString(game, "title") ?? ReadString(game, "name");

            if (string.IsNullOrEmpty(igdbId) || string.IsNullOrEmpty(title))
            {
                continue;
            }

            games.Add(new RequestableGame
            {
                IgdbId = igdbId,
                Title = title,
                Year = ReadYear(game),
                Platforms = ReadNames(game, "platforms")
            });
        }

        return games;
    }

    public async Task<GameRequestResult> RequestAsync(RequestableGame game, string platform)
    {
        var platforms = string.IsNullOrEmpty(platform) ? game.Platforms : new List<string> { platform };
        var (status, body) = await SendAsync(HttpMethod.Post, "/api/request", new
        {
            request_type = "game",
            title = game.Title,
            igdb_id = game.IgdbId,
            platforms,
            priority = "medium",
            description = "Requested from RomBox",
            game_data = new { title = game.Title, platforms = game.Platforms }
        });

        using JsonDocument document = TryParse(body);
        JsonElement root = document?.RootElement ?? default;

        if (status == HttpStatusCode.Conflict)
        {
            return new GameRequestResult { Sent = false, Status = "duplicate", Message = $"{game.Title} has already been requested." };
        }

        if ((int)status >= 300)
        {
            string error = document != null ? ReadString(root, "error") : null;
            return new GameRequestResult { Sent = false, Message = error ?? $"The request didn't go through ({(int)status})." };
        }

        string requestStatus = document != null && root.TryGetProperty("request", out JsonElement request) ? ReadString(request, "status") ?? "" : "";
        return new GameRequestResult
        {
            Sent = true,
            Status = requestStatus,
            Message = requestStatus == "approved"
                ? $"Requested {game.Title}. It's approved and on its way."
                : $"Requested {game.Title}. It waits for approval."
        };
    }

    public async Task<List<GameRequestRecord>> MyRequestsAsync()
    {
        var (status, body) = await SendAsync(HttpMethod.Get, "/api/request?limit=50");

        if (status != HttpStatusCode.OK)
        {
            throw new GameRequestsException($"Your requests couldn't be read ({(int)status}).");
        }

        var records = new List<GameRequestRecord>();
        using JsonDocument document = JsonDocument.Parse(body);

        if (!document.RootElement.TryGetProperty("requests", out JsonElement requests) || requests.ValueKind != JsonValueKind.Array)
        {
            return records;
        }

        foreach (JsonElement request in requests.EnumerateArray())
        {
            records.Add(new GameRequestRecord
            {
                Id = ReadString(request, "id") ?? "",
                Title = ReadString(request, "title") ?? "",
                Status = ReadString(request, "status") ?? "",
                Platforms = ReadNames(request, "platforms"),
                CreatedAt = DateTime.TryParse(ReadString(request, "created_at"), out DateTime created) ? created : null
            });
        }

        return records;
    }

    // What a request's state means to the player.
    public static string DescribeStatus(string status)
    {
        return (status ?? "").ToLowerInvariant() switch
        {
            "pending" => "Waiting for approval",
            "approved" => "Approved, being found",
            "fulfilled" => "Added to the library",
            "rejected" => "Turned down",
            "cancelled" => "Cancelled",
            _ => string.IsNullOrEmpty(status) ? "Unknown" : char.ToUpperInvariant(status[0]) + status.Substring(1)
        };
    }

    private static JsonDocument TryParse(string body)
    {
        try
        {
            return string.IsNullOrWhiteSpace(body) ? null : JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ReadString(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    // A list given as plain names or as objects with a name.
    private static List<string> ReadNames(JsonElement element, string name)
    {
        var names = new List<string>();

        if (!element.TryGetProperty(name, out JsonElement list))
        {
            return names;
        }

        if (list.ValueKind == JsonValueKind.String)
        {
            using JsonDocument inner = TryParse(list.GetString());
            return inner != null ? ReadNamesFromArray(inner.RootElement) : names;
        }

        return ReadNamesFromArray(list);
    }

    private static List<string> ReadNamesFromArray(JsonElement list)
    {
        var names = new List<string>();
        if (list.ValueKind != JsonValueKind.Array) return names;

        foreach (JsonElement item in list.EnumerateArray())
        {
            string itemName = item.ValueKind == JsonValueKind.String ? item.GetString() : ReadString(item, "name");
            if (!string.IsNullOrWhiteSpace(itemName) && !names.Contains(itemName)) names.Add(itemName);
        }

        return names;
    }

    // release_date comes as an ISO date or milliseconds, first_release_date as seconds.
    private static int? ReadYear(JsonElement game)
    {
        string release = ReadString(game, "release_date");

        if (!string.IsNullOrEmpty(release))
        {
            if (long.TryParse(release, out long milliseconds) && milliseconds > 0)
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).Year;
            }

            if (DateTime.TryParse(release, out DateTime date))
            {
                return date.Year;
            }
        }

        if (long.TryParse(ReadString(game, "first_release_date"), out long seconds) && seconds > 0)
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds).Year;
        }

        return null;
    }
}

public class GameRequestsException : Exception
{
    public GameRequestsException(string message) : base(message)
    {
    }
}
