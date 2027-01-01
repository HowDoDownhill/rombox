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
    public DateTime? ReleaseDate { get; set; }
    public List<string> Platforms { get; set; } = new List<string>();
    public List<string> Genres { get; set; } = new List<string>();
    public List<string> Companies { get; set; } = new List<string>();
    public string Summary { get; set; } = "";
    public double? Rating { get; set; }
    // How many people rated the game on IGDB, the server's measure of how well known it is.
    public double Popularity { get; set; }

    // Image addresses as the server gives them: a path on the request server, or an IGDB address.
    public string CoverUrl { get; set; }
    public List<string> Screenshots { get; set; } = new List<string>();

    // The request server says the game is in the RomM library. Its RomM id, when it gave one.
    public bool InLibrary { get; set; }
    public long? LibraryId { get; set; }

    // True once the full details have been read with GetGameAsync.
    public bool HasDetails { get; set; }
}

// One of the player's own requests and where it stands.
public class GameRequestRecord
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    // The game's IGDB id, when the request was sent with it. Empty for any other.
    public string IgdbId { get; set; } = "";
    public string Status { get; set; } = "";
    public List<string> Platforms { get; set; } = new List<string>();
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class GameRequestResult
{
    public bool Sent { get; set; }
    public string Status { get; set; } = "";
    public string Message { get; set; } = "";
}

// Talks to a GG Requestz server with the player's own account. GillCube never talks to ROMarr: an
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

    // Pages ask for several lists at once. One sign-in serves them all.
    private readonly System.Threading.SemaphoreSlim signInLock = new System.Threading.SemaphoreSlim(1, 1);

    public string Username => username;

    // True when the client signs in with the player's RomM username and password.
    public bool UsesRomMLogin { get; private set; }

    public GameRequestsClient(string host, string username, string password)
    {
        baseUrl = NormaliseHost(host);
        this.username = username ?? "";
        this.password = password ?? "";
    }

    public static GameRequestsClient FromConfig(ConfigManager config)
    {
        if (!IsConfigured(config))
        {
            return null;
        }

        var (username, password, isRomMLogin) = LoginFor(config);
        return new GameRequestsClient(HostFor(config), username, password) { UsesRomMLogin = isRomMLogin };
    }

    // Game requests are set up once there is an address and a login to use. Both can come from
    // Settings or from RomM.
    public static bool IsConfigured(ConfigManager config)
    {
        if (config == null || string.IsNullOrEmpty(HostFor(config)))
        {
            return false;
        }

        var (username, password, _) = LoginFor(config);
        return !string.IsNullOrWhiteSpace(username) && !string.IsNullOrEmpty(password);
    }

    // The request server's address. A typed address always wins. With none typed, it is the
    // address the RomM server gave during this run, or empty when it gave none.
    public static string HostFor(ConfigManager config)
    {
        if (config == null)
        {
            return "";
        }

        return string.IsNullOrWhiteSpace(config.GameRequestsHost) ? DiscoveredHostFor(config) : config.GameRequestsHost.Trim();
    }

    // The login for the request server. A typed username or password always wins. With both left
    // empty, it is the RomM username and password, which the request server mirrors.
    public static (string Username, string Password, bool IsRomMLogin) LoginFor(ConfigManager config)
    {
        if (config == null)
        {
            return ("", "", false);
        }

        if (!string.IsNullOrWhiteSpace(config.GameRequestsUsername) || !string.IsNullOrEmpty(config.GameRequestsPassword))
        {
            return (config.GameRequestsUsername ?? "", config.GameRequestsPassword ?? "", false);
        }

        return HasRomMLogin(config) ? (config.RomMUsername.Trim(), config.RomMPassword, true) : ("", "", false);
    }

    // GillCube keeps a RomM username and password only for a library that comes from RomM.
    public static bool HasRomMLogin(ConfigManager config)
    {
        return config != null
            && config.LibrarySource == LibrarySources.RomM
            && !string.IsNullOrWhiteSpace(config.RomMUsername)
            && !string.IsNullOrEmpty(config.RomMPassword);
    }

    // Where a RomM server says which request server goes with it. The file holds
    // {"requests_url": "https://requests.example.com"}.
    public const string DiscoveryPath = "/.well-known/rombox.json";

    private const int LargestDiscoveryFileLength = 16 * 1024;
    private static readonly TimeSpan DiscoveryTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DiscoveryRetryWait = TimeSpan.FromSeconds(30);

    // What the RomM server answered during this run. Nothing is written to the settings file.
    private static readonly object discoveryLock = new object();
    private static string discoveryRomMHost = "";
    private static string discoveredHost = "";
    private static Task discoveryTask = Task.CompletedTask;
    private static DateTime discoveryFinishedAt = DateTime.MinValue;

    // The address the RomM server gave for the RomM server in use now. Empty before it has been
    // asked, and when it gave none.
    public static string DiscoveredHostFor(ConfigManager config)
    {
        string rommHost = RomMHostFor(config);

        if (rommHost.Length == 0)
        {
            return "";
        }

        lock (discoveryLock)
        {
            return discoveryRomMHost == rommHost ? discoveredHost : "";
        }
    }

    // Asks the RomM server for the request server's address when Settings has none. Finishes
    // straight away when the answer is already known. An answer of "none" is asked again after a
    // short wait, or at once with askAgain.
    public static Task DiscoverAsync(ConfigManager config, bool askAgain = false)
    {
        string rommHost = RomMHostFor(config);

        if (rommHost.Length == 0 || !string.IsNullOrWhiteSpace(config.GameRequestsHost))
        {
            return Task.CompletedTask;
        }

        lock (discoveryLock)
        {
            bool isSameServer = discoveryRomMHost == rommHost;

            if (isSameServer && !discoveryTask.IsCompleted)
            {
                return discoveryTask;
            }

            if (isSameServer && discoveredHost.Length > 0)
            {
                return Task.CompletedTask;
            }

            if (isSameServer && !askAgain && DateTime.UtcNow - discoveryFinishedAt < DiscoveryRetryWait)
            {
                return Task.CompletedTask;
            }

            discoveryRomMHost = rommHost;
            discoveredHost = "";
            discoveryTask = RunDiscoveryAsync(rommHost);
            return discoveryTask;
        }
    }

    private static async Task RunDiscoveryAsync(string rommHost)
    {
        string found = await FetchDiscoveredHostAsync(rommHost);

        lock (discoveryLock)
        {
            if (discoveryRomMHost == rommHost)
            {
                discoveredHost = found;
                discoveryFinishedAt = DateTime.UtcNow;
            }
        }
    }

    private static string RomMHostFor(ConfigManager config)
    {
        if (config == null || config.LibrarySource != LibrarySources.RomM)
        {
            return "";
        }

        return (config.RomMHost ?? "").Trim().TrimEnd('/');
    }

    // Reads the request server's address from a RomM server. Empty when the file is missing, is
    // unreadable, or the server can't be reached.
    public static async Task<string> FetchDiscoveredHostAsync(string rommHost)
    {
        string root = (rommHost ?? "").Trim().TrimEnd('/');

        if (root.Length == 0)
        {
            return "";
        }

        try
        {
            using var timeout = new System.Threading.CancellationTokenSource(DiscoveryTimeout);
            using HttpResponseMessage response = await httpClient.GetAsync(root + DiscoveryPath, timeout.Token);

            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > LargestDiscoveryFileLength)
            {
                return "";
            }

            return ReadDiscoveryFile(await response.Content.ReadAsStringAsync(timeout.Token));
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is OperationCanceledException
            || exception is InvalidOperationException || exception is UriFormatException)
        {
            return "";
        }
    }

    // The "requests_url" of a discovery file when it is an http or https address. Empty for
    // anything else, such as the web page a RomM server sends for a file it doesn't have.
    public static string ReadDiscoveryFile(string body)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Length > LargestDiscoveryFileLength)
        {
            return "";
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);

            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("requests_url", out JsonElement address)
                || address.ValueKind != JsonValueKind.String)
            {
                return "";
            }

            string url = (address.GetString() ?? "").Trim();

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri parsed)
                || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
                || string.IsNullOrEmpty(parsed.Host)
                || !string.IsNullOrEmpty(parsed.UserInfo))
            {
                return "";
            }

            return url.TrimEnd('/');
        }
        catch (JsonException)
        {
            return "";
        }
    }

    // "192.168.1.20:3000" and "requests.example.com" work as typed. A host without a scheme is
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
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GillCube/1.0");
        return client;
    }

    // Signs in and keeps the session. The message says what went wrong in plain words.
    public async Task<(bool SignedIn, string Message)> SignInAsync()
    {
        var (signedIn, message, wasRefused) = await SignInAsAsync(username);
        string lowerCaseName = username?.ToLowerInvariant();

        // RomM takes a username in any mix of capitals and keeps it in small letters. The request
        // server wants it exactly as it is kept.
        if (wasRefused && lowerCaseName != username)
        {
            (signedIn, message, _) = await SignInAsAsync(lowerCaseName);
        }

        return (signedIn, message);
    }

    private async Task<(bool SignedIn, string Message, bool WasRefused)> SignInAsAsync(string username)
    {
        if (string.IsNullOrEmpty(baseUrl))
        {
            return (false, "Enter the request server's address.", false);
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
                if (response.StatusCode != HttpStatusCode.Unauthorized && response.StatusCode != HttpStatusCode.BadRequest)
                {
                    return (false, $"The request server answered {(int)response.StatusCode}.", false);
                }

                return (false, UsesRomMLogin
                    ? "The request server didn't accept your RomM username and password. Enter your request account in Settings > Game Requests."
                    : "The username or password is wrong.", true);
            }

            sessionCookie = ReadSessionCookie(response);

            if (string.IsNullOrEmpty(sessionCookie))
            {
                return (false, "The request server didn't sign you in.", false);
            }

            string shownName = username;

            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("user", out JsonElement user))
                {
                    shownName = ReadString(user, "username") ?? username;
                }
            }
            catch (JsonException)
            {
            }

            return (true, $"Signed in as {shownName}.", false);
        }
        catch (Exception exception) when (IsConnectionProblem(exception))
        {
            return (false, "Couldn't reach the request server. Check the address.", false);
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
        if (string.IsNullOrEmpty(baseUrl))
        {
            throw new GameRequestsException("Enter the request server's address.");
        }

        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (string.IsNullOrEmpty(sessionCookie))
            {
                await signInLock.WaitAsync();

                try
                {
                    if (string.IsNullOrEmpty(sessionCookie))
                    {
                        var (signedIn, message) = await SignInAsync();
                        if (!signedIn) throw new GameRequestsException(message);
                    }
                }
                finally
                {
                    signInLock.Release();
                }
            }

            string cookie = sessionCookie;

            using var request = new HttpRequestMessage(method, baseUrl + path);
            request.Headers.TryAddWithoutValidation("Origin", baseUrl);
            request.Headers.TryAddWithoutValidation("Cookie", cookie);

            if (jsonBody != null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(jsonBody), Encoding.UTF8, "application/json");
            }

            try
            {
                using HttpResponseMessage response = await httpClient.SendAsync(request);
                string body = await response.Content.ReadAsStringAsync();

                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                {
                    // Another request may have signed in again already.
                    if (sessionCookie == cookie) sessionCookie = null;
                    continue;
                }

                return (response.StatusCode, body);
            }
            catch (Exception exception) when (IsConnectionProblem(exception))
            {
                throw new GameRequestsException("Couldn't reach the request server.");
            }
        }

        throw new GameRequestsException("The request server didn't accept your sign-in.");
    }

    // The connection failed, timed out, was cut off part way, or the address isn't a usable one.
    private static bool IsConnectionProblem(Exception exception)
    {
        return exception is HttpRequestException || exception is TaskCanceledException || exception is System.IO.IOException
            || exception is InvalidOperationException || exception is UriFormatException;
    }

    // The server answers from the games it has stored whenever five of them mention the words
    // anywhere, and only asks IGDB otherwise. Its stored search takes the text as it is, while IGDB
    // ignores spaces at the end, so these spaces make it ask IGDB.
    private const string AskIgdb = "   ";
    private const int EnoughNameMatches = 5;

    // Finds games by name, in no particular order. The stored games answer for a word that is still
    // being typed, and IGDB for everything the server hasn't stored yet.
    public async Task<List<RequestableGame>> SearchAsync(string text)
    {
        text = (text ?? "").Trim();
        Task<List<RequestableGame>> storedSearch = SearchServerAsync(text, 60);
        Task<List<RequestableGame>> igdbSearch = SearchServerAsync(text + AskIgdb, 100);

        try
        {
            await Task.WhenAll(storedSearch, igdbSearch);
        }
        catch (GameRequestsException) when (storedSearch.IsCompletedSuccessfully || igdbSearch.IsCompletedSuccessfully)
        {
            // One of the two answered, and its games are worth showing.
        }

        // A stored game that only mentions the words in its description is left out.
        List<RequestableGame> igdbGames = igdbSearch.IsCompletedSuccessfully ? igdbSearch.Result : new List<RequestableGame>();
        List<RequestableGame> storedGames = storedSearch.IsCompletedSuccessfully ? storedSearch.Result : new List<RequestableGame>();
        var found = igdbGames.Concat(storedGames.Where(game => GameSearchRanking.MatchesName(text, game.Title))).ToList();
        int lastSpace = text.LastIndexOf(' ');

        // IGDB finds whole words only. With the last word half typed, search for the words before it.
        if (lastSpace >= 2 && found.Count(game => GameSearchRanking.MatchesName(text, game.Title)) < EnoughNameMatches)
        {
            try
            {
                List<RequestableGame> wider = await SearchServerAsync(text.Substring(0, lastSpace).TrimEnd() + AskIgdb, 100);
                found.AddRange(wider.Where(game => GameSearchRanking.MatchesName(text, game.Title)));
            }
            catch (GameRequestsException) when (found.Count > 0)
            {
            }
        }

        return found.GroupBy(game => string.IsNullOrEmpty(game.IgdbId) ? game.Title : game.IgdbId).Select(copies => copies.First()).ToList();
    }

    private async Task<List<RequestableGame>> SearchServerAsync(string text, int count)
    {
        var (status, body) = await SendAsync(HttpMethod.Get, $"/api/search?per_page={count}&q=" + Uri.EscapeDataString(text));

        if (status != HttpStatusCode.OK)
        {
            throw new GameRequestsException($"Search didn't work ({(int)status}).");
        }

        var games = new List<RequestableGame>();
        using JsonDocument document = ParseAnswer(body);

        if (!document.RootElement.TryGetProperty("hits", out JsonElement hits) || hits.ValueKind != JsonValueKind.Array)
        {
            return games;
        }

        foreach (JsonElement hit in hits.EnumerateArray())
        {
            JsonElement game = hit.ValueKind == JsonValueKind.Object && hit.TryGetProperty("document", out JsonElement inner) ? inner : hit;
            RequestableGame parsed = ReadGame(game);

            if (parsed != null)
            {
                games.Add(parsed);
            }
        }

        return games;
    }

    // The most popular games on IGDB, for the Discover page.
    public Task<List<RequestableGame>> PopularAsync(int limit = 20)
    {
        return ReadGameListAsync("/api/games/popular?limit=" + limit);
    }

    // Games that came out most recently, for the Discover page.
    public Task<List<RequestableGame>> NewReleasesAsync(int limit = 20)
    {
        return ReadGameListAsync("/api/games/recent?limit=" + limit);
    }

    // Games added to the RomM library most recently. Empty when the request server can't read RomM.
    public async Task<List<RequestableGame>> RecentlyAddedAsync(int limit = 20)
    {
        var (status, body) = await SendAsync(HttpMethod.Get, "/api/romm/recent?limit=" + limit);
        return status == HttpStatusCode.OK ? ParseGameList(body) : new List<RequestableGame>();
    }

    private async Task<List<RequestableGame>> ReadGameListAsync(string path)
    {
        var (status, body) = await SendAsync(HttpMethod.Get, path);

        if (status != HttpStatusCode.OK)
        {
            throw new GameRequestsException($"The game list couldn't be read ({(int)status}).");
        }

        return ParseGameList(body);
    }

    // Lists come back as "games" or, when empty, "items".
    private static List<RequestableGame> ParseGameList(string body)
    {
        var games = new List<RequestableGame>();
        using JsonDocument document = ParseAnswer(body);

        foreach (string name in new[] { "games", "items" })
        {
            if (document.RootElement.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in list.EnumerateArray())
                {
                    RequestableGame game = ReadGame(item);
                    if (game != null) games.Add(game);
                }
            }
        }

        return games;
    }

    // Everything the server knows about one game, with screenshots and who made it. Null when
    // the server doesn't know the game.
    public async Task<RequestableGame> GetGameAsync(string igdbId)
    {
        if (string.IsNullOrEmpty(igdbId) || !long.TryParse(igdbId, out _))
        {
            return null;
        }

        var (status, body) = await SendAsync(HttpMethod.Get, "/api/games/" + igdbId);

        if (status != HttpStatusCode.OK)
        {
            return null;
        }

        using JsonDocument document = TryParse(body);
        RequestableGame game = document != null ? ReadGame(document.RootElement) : null;

        if (game != null)
        {
            game.HasDetails = true;
        }

        return game;
    }

    // Finds a game by its exact name, for requests the server lists without their IGDB id.
    public async Task<RequestableGame> FindByTitleAsync(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        string wanted = SimplifyTitle(title);

        foreach (string text in new[] { title.Trim(), title.Trim() + AskIgdb })
        {
            List<RequestableGame> found = await SearchServerAsync(text, 20);
            RequestableGame match = found.Where(game => SimplifyTitle(game.Title) == wanted).MaxBy(game => game.Popularity);
            if (match != null) return match;
        }

        return null;
    }

    // Lower case letters and digits only, so "Chrono Trigger" and "chrono trigger" match.
    public static string SimplifyTitle(string title)
    {
        return new string((title ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }

    // Downloads a picture from the request server. IGDB pictures go through the server's own
    // picture relay. Pictures on any other site are skipped. Null when the picture can't be read.
    public async Task<byte[]> DownloadImageAsync(string url)
    {
        string address = ResolveImageUrl(url);

        if (address == null)
        {
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            using HttpResponseMessage response = await httpClient.SendAsync(request);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
        }
        catch (Exception exception) when (IsConnectionProblem(exception))
        {
            return null;
        }
    }

    public string ResolveImageUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrEmpty(baseUrl))
        {
            return null;
        }

        if (url.StartsWith("//", StringComparison.Ordinal))
        {
            url = "https:" + url;
        }

        if (url.StartsWith("/", StringComparison.Ordinal))
        {
            return baseUrl + url;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri address))
        {
            return null;
        }

        if (address.Host.Equals("images.igdb.com", StringComparison.OrdinalIgnoreCase))
        {
            return baseUrl + "/api/images/proxy?url=" + Uri.EscapeDataString(address.AbsoluteUri);
        }

        return Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri server) && address.Host.Equals(server.Host, StringComparison.OrdinalIgnoreCase) && address.Port == server.Port
            ? address.AbsoluteUri
            : null;
    }

    // One game in the shape the server uses for search results, lists and details.
    private static RequestableGame ReadGame(JsonElement game)
    {
        if (game.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string igdbId = ReadString(game, "igdb_id") ?? ReadString(game, "id");
        string title = ReadString(game, "title") ?? ReadString(game, "name");

        if (string.IsNullOrEmpty(igdbId) || string.IsNullOrEmpty(title))
        {
            return null;
        }

        bool inLibrary = ReadBool(game, "in_library") || ReadBool(game, "is_romm_game");
        long? libraryId = long.TryParse(ReadString(game, "romm_id") ?? ReadString(game, "library_id"), out long rommId) ? rommId : null;

        // A RomM game without an IGDB id is listed under its RomM id instead.
        if (inLibrary && libraryId.HasValue && igdbId == libraryId.Value.ToString())
        {
            igdbId = "";
        }

        DateTime? released = ReadReleaseDate(game);

        return new RequestableGame
        {
            IgdbId = igdbId,
            Title = title,
            ReleaseDate = released,
            Year = released?.Year,
            Platforms = ReadNames(game, "platforms"),
            Genres = ReadNames(game, "genres"),
            Companies = ReadNames(game, "companies"),
            Summary = ReadString(game, "summary") ?? "",
            Rating = double.TryParse(ReadString(game, "rating"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double rating) ? rating : null,
            Popularity = double.TryParse(ReadString(game, "popularity_score"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double popularity) ? popularity : 0,
            CoverUrl = ReadString(game, "cover_url"),
            Screenshots = ReadNames(game, "screenshots"),
            InLibrary = inLibrary,
            LibraryId = inLibrary ? libraryId : null
        };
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
            description = DescriptionFor(game.IgdbId),
            game_data = new
            {
                title = game.Title,
                platforms = game.Platforms,
                summary = game.Summary,
                cover_url = game.CoverUrl,
                rating = game.Rating,
                release_date = game.ReleaseDate.HasValue ? new DateTimeOffset(game.ReleaseDate.Value, TimeSpan.Zero).ToUnixTimeMilliseconds() : (long?)null,
                genres = game.Genres,
                screenshots = game.Screenshots,
                companies = game.Companies
            }
        });

        using JsonDocument document = TryParse(body);
        JsonElement root = document != null && document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement : default;

        if (status == HttpStatusCode.Conflict)
        {
            return new GameRequestResult { Sent = false, Status = "duplicate", Message = $"{game.Title} has already been requested." };
        }

        if ((int)status >= 300)
        {
            string error = ReadString(root, "error");
            return new GameRequestResult { Sent = false, Message = error ?? $"The request didn't go through ({(int)status})." };
        }

        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("request", out JsonElement request))
        {
            throw new GameRequestsException(UnreadableAnswer);
        }

        string requestStatus = ReadString(request, "status") ?? "";
        return new GameRequestResult
        {
            Sent = true,
            Status = requestStatus,
            Message = requestStatus == "approved"
                ? $"Requested {game.Title}. It's approved and on its way."
                : $"Requested {game.Title}. It waits for approval."
        };
    }

    // The server's request list leaves out the IGDB id and gives back the description, so the id
    // travels in there. Two games of the same name stay apart that way.
    private const string DescriptionStart = "Requested from RomBox";

    public static string DescriptionFor(string igdbId)
    {
        return long.TryParse(igdbId, out long id) && id > 0 ? $"{DescriptionStart} (IGDB {id})" : DescriptionStart;
    }

    public static string IgdbIdFrom(string description)
    {
        var match = System.Text.RegularExpressions.Regex.Match(description ?? "", @"^Requested from RomBox \(IGDB ([0-9]+)\)");
        return match.Success ? match.Groups[1].Value : "";
    }

    private const int RequestsPerPage = 100;
    private const int MostRequestPages = 20;

    // Every request the player has made, newest first.
    public async Task<List<GameRequestRecord>> MyRequestsAsync()
    {
        var records = new List<GameRequestRecord>();
        var seen = new HashSet<string>();

        for (int page = 0; page < MostRequestPages; page++)
        {
            List<GameRequestRecord> found = await ReadRequestsPageAsync(page * RequestsPerPage);
            // A request sent while the pages are read moves the rest along by one.
            records.AddRange(found.Where(record => record.Id.Length == 0 || seen.Add(record.Id)));
            if (found.Count < RequestsPerPage) break;
        }

        return records;
    }

    private async Task<List<GameRequestRecord>> ReadRequestsPageAsync(int offset)
    {
        var (status, body) = await SendAsync(HttpMethod.Get, $"/api/request?limit={RequestsPerPage}&offset={offset}");

        if (status != HttpStatusCode.OK)
        {
            throw new GameRequestsException($"Your requests couldn't be read ({(int)status}).");
        }

        var records = new List<GameRequestRecord>();
        using JsonDocument document = ParseAnswer(body);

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
                IgdbId = IgdbIdFrom(ReadString(request, "description")),
                Status = ReadString(request, "status") ?? "",
                Platforms = ReadNames(request, "platforms"),
                CreatedAt = DateTime.TryParse(ReadString(request, "created_at"), out DateTime created) ? created : null,
                UpdatedAt = DateTime.TryParse(ReadString(request, "updated_at"), out DateTime updated) ? updated : null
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

    private const string UnreadableAnswer = "The request server sent something GillCube couldn't read.";

    // The server's answer as a JSON object. A proxy in front of it can answer with a web page.
    private static JsonDocument ParseAnswer(string body)
    {
        JsonDocument document = TryParse(body);

        if (document?.RootElement.ValueKind == JsonValueKind.Object)
        {
            return document;
        }

        document?.Dispose();
        throw new GameRequestsException(UnreadableAnswer);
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

        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out JsonElement list))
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

    private static bool ReadBool(JsonElement element, string name)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
    }

    // release_date comes as an ISO date or milliseconds, first_release_date as seconds.
    private static DateTime? ReadReleaseDate(JsonElement game)
    {
        string release = ReadString(game, "release_date");

        if (!string.IsNullOrEmpty(release))
        {
            if (long.TryParse(release, out long milliseconds) && milliseconds > 0)
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
            }

            if (DateTime.TryParse(release, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out DateTime date))
            {
                return date;
            }
        }

        if (long.TryParse(ReadString(game, "first_release_date"), out long seconds) && seconds > 0)
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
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
