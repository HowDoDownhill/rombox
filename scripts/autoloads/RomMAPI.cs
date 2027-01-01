using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

public partial class RomMAPI : Node
{
    // Bytes the API client has sent and received over the network, as compressed.
    public TransferCounter ApiTransfer { get; } = new TransferCounter();

    // RomM's API answers in JSON, which the server compresses to about a sixth of its size.
    private readonly System.Net.Http.HttpClient httpClient;

    // Art, saves and other files arrive as stored, so their Content-Length is the file's size.
    private readonly System.Net.Http.HttpClient fileClient = new System.Net.Http.HttpClient(HttpHandlers.Create());

    public RomMAPI()
    {
        httpClient = new System.Net.Http.HttpClient(HttpHandlers.CreateForApi(ApiTransfer));
    }

    public string ApiHost => apiHostUrl;
    private string apiHostUrl;
    private string authenticationToken;

    private const int TransferBufferSizeBytes = 1024 * 1024;

    private AppInstance appInstance;

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        appInstance.rommApi = this;
    }

    // checkPassword is off only for the library check's own test run, which signs in with the
    // key alone so that it sends nothing but GET requests.
    public async Task<(bool isSuccess, string errorMessage)> AuthenticateAsync(string username, string password, string host, string apiKey, bool checkPassword = true)
    {
        apiHostUrl = host.EndsWith("/") ? host.TrimEnd('/') : host;

        if (!apiHostUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !apiHostUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Host must start with http:// or https://");
        }

        httpClient.DefaultRequestHeaders.Clear();
        httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        fileClient.DefaultRequestHeaders.Clear();
        authenticationToken = null;
        signInPlatforms = null;

        apiKey = CleanApiKey(apiKey);

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password) || string.IsNullOrEmpty(apiKey))
        {
            return (false, "Enter your username, password and API key.");
        }

        if (apiKey.Any(character => character > 127))
        {
            return (false, "That API key has characters an API key can't have. Copy it from RomM again.");
        }

        try
        {
            if (checkPassword && !await IsPasswordAcceptedAsync(username, password))
            {
                return (false, "RomM didn't accept that username and password.");
            }

            using var keyCheck = new HttpRequestMessage(HttpMethod.Get, $"{apiHostUrl}/api/platforms");
            keyCheck.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using HttpResponseMessage keyResponse = await httpClient.SendAsync(keyCheck);

            if (!keyResponse.IsSuccessStatusCode)
            {
                GD.Print($"[Login] RomM answered the API key check with {(int)keyResponse.StatusCode}.");
                return (false, "RomM didn't accept that API key.");
            }

            // The key check's answer is the console list, which the library check at start reads.
            string platformsJson = await keyResponse.Content.ReadAsStringAsync();

            string keyOwner = await ReadKeyOwnerAsync(apiKey);

            if (keyOwner != null && !string.Equals(keyOwner, username.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return (false, "That API key belongs to a different RomM user.");
            }

            signInPlatforms = (platformsJson, System.Diagnostics.Stopwatch.StartNew());
        }

        catch (HttpRequestException exception)
        {
            GD.PrintErr($"Authentication request failed: {exception.Message}");
            return (false, "Could not connect to server.");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"An unexpected error occurred: {exception.Message}");
            return (false, "An unexpected error occurred.");
        }

        // Every request after sign-in uses the key. The password is only checked here.
        authenticationToken = apiKey;
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        fileClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return (true, null);
    }

    // RomM takes a password at its token endpoint. Older servers take it as Basic authentication instead.
    private async Task<bool> IsPasswordAcceptedAsync(string username, string password)
    {
        var tokenRequestBody = new Dictionary<string, string>
        {
            { "grant_type", "password" },
            { "username", username },
            { "password", password },
            { "scope", "platforms.read roms.read assets.read assets.write devices.read devices.write" }
        };

        using (HttpResponseMessage tokenResponse = await httpClient.PostAsync($"{apiHostUrl}/api/token", new FormUrlEncodedContent(tokenRequestBody)))
        {
            if (tokenResponse.IsSuccessStatusCode)
            {
                return true;
            }
        }

        using var basicCheck = new HttpRequestMessage(HttpMethod.Get, $"{apiHostUrl}/api/platforms");
        basicCheck.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));
        using HttpResponseMessage basicResponse = await httpClient.SendAsync(basicCheck);
        return basicResponse.IsSuccessStatusCode;
    }

    // The username the key was made for, or null when the key's scopes don't allow asking.
    private async Task<string> ReadKeyOwnerAsync(string apiKey)
    {
        using var ownerCheck = new HttpRequestMessage(HttpMethod.Get, $"{apiHostUrl}/api/users/me");
        ownerCheck.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using HttpResponseMessage ownerResponse = await httpClient.SendAsync(ownerCheck);

        if (!ownerResponse.IsSuccessStatusCode)
        {
            return null;
        }

        try
        {
            using JsonDocument owner = JsonDocument.Parse(await ownerResponse.Content.ReadAsStringAsync());
            return owner.RootElement.TryGetProperty("username", out JsonElement name) && name.ValueKind == JsonValueKind.String
                ? name.GetString()?.Trim()
                : null;
        }

        catch (JsonException)
        {
            return null;
        }
    }

    // Copying a key from a web page can bring spaces and invisible characters with it.
    private static string CleanApiKey(string apiKey)
    {
        return new string((apiKey ?? "")
            .Where(character => !char.IsWhiteSpace(character) && char.GetUnicodeCategory(character) != UnicodeCategory.Format)
            .ToArray());
    }

    private (string json, System.Diagnostics.Stopwatch age)? signInPlatforms;

    // The console list that sign-in fetched, when it is no older than maximumAge. Each console
    // carries the number of games the server has for it.
    public List<GameSystem> TakeSignInPlatforms(TimeSpan maximumAge)
    {
        var kept = signInPlatforms;
        signInPlatforms = null;

        if (kept == null || kept.Value.age.Elapsed > maximumAge)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(kept.Value.json, RommJsonContext.Default.ListGameSystem);
        }

        catch (JsonException)
        {
            return null;
        }
    }

    public sealed class ApiReply<T>
    {
        public T Value;

        // The server's clock when it answered, from the Date header.
        public DateTimeOffset? ServerTime;
    }

    // One GET for the library check. Throws when the server can't be reached, answers with an
    // error, or sends something that isn't the expected JSON.
    public async Task<ApiReply<T>> GetJsonAsync<T>(string pathAndQuery, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await httpClient
            .GetAsync($"{apiHostUrl}{pathAndQuery}", HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        using System.IO.Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        T value = await JsonSerializer.DeserializeAsync(body, typeInfo, cancellationToken).ConfigureAwait(false);

        return new ApiReply<T> { Value = value, ServerTime = response.Headers.Date };
    }

    // What every request for games asks for: each game's files, and none of the bulky details
    // GillCube doesn't read.
    public const string GameListOptions = "with_files=true&with_provider_metadata=false&with_char_index=false&with_filter_values=false";

    // The server's clock when it last answered GetSystemsAsync, from the Date header.
    public DateTimeOffset? SystemsServerTime { get; private set; }

    public async Task<List<GameSystem>> GetSystemsAsync()
    {
        signInPlatforms = null;

        try
        {
            HttpResponseMessage platformsResponse = await httpClient.GetAsync($"{apiHostUrl}/api/platforms");

            if (platformsResponse.IsSuccessStatusCode)
            {
                SystemsServerTime = platformsResponse.Headers.Date;
                string platformsResponseBody = await platformsResponse.Content.ReadAsStringAsync();
                List<GameSystem> allGameSystems = JsonSerializer.Deserialize(platformsResponseBody, RommJsonContext.Default.ListGameSystem);

                if (allGameSystems != null)
                {
                    foreach (var gameSystem in allGameSystems)
                    {
                        if (appInstance.emulatorManager.GetMappedEmulator(gameSystem.Slug) != "")
                        {
                            gameSystem.MappedEmulator = appInstance.emulatorManager.GetMappedEmulator(gameSystem.Slug);
                        }
                    }

                    return allGameSystems.Where(system => system.RomCount > 0).ToList();
                }
            }

            else
            {
                GD.PrintErr($"Failed to fetch systems. Status code: {platformsResponse.StatusCode}");
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"GetSystems request failed: {exception.Message}");
        }

        return new List<GameSystem>();
    }

    public async Task<List<Collection>> GetCollectionsAsync()
    {
        var mergedCollections = new List<Collection>();

        foreach (string collectionsEndpoint in new[] { "/api/collections", "/api/collections/smart" })
        {
            try
            {
                HttpResponseMessage collectionsResponse = await httpClient.GetAsync($"{apiHostUrl}{collectionsEndpoint}");

                if (!collectionsResponse.IsSuccessStatusCode)
                {
                    GD.PrintErr($"Failed to fetch {collectionsEndpoint}. Status code: {collectionsResponse.StatusCode}");
                    continue;
                }

                string collectionsResponseBody = await collectionsResponse.Content.ReadAsStringAsync();
                var fetchedCollections = JsonSerializer.Deserialize(collectionsResponseBody, RommJsonContext.Default.ListCollection);

                if (fetchedCollections != null)
                {
                    mergedCollections.AddRange(fetchedCollections);
                }
            }

            catch (Exception exception)
            {
                GD.PrintErr($"GetCollections request to {collectionsEndpoint} failed: {exception.Message}");
            }
        }

        return mergedCollections;
    }

    // Saves a note on a game for the signed-in user. Port reports are kept this way, on the player's own server.
    public async Task<bool> AddRomNoteAsync(int romId, string title, string content, IEnumerable<string> tags)
    {
        try
        {
            var tagList = new System.Text.Json.Nodes.JsonArray();

            foreach (string tag in tags)
            {
                tagList.Add(tag);
            }

            var payload = new System.Text.Json.Nodes.JsonObject
            {
                ["title"] = title,
                ["content"] = content,
                ["is_public"] = false,
                ["tags"] = tagList
            };

            using var requestMessage = new HttpRequestMessage(HttpMethod.Post, $"{apiHostUrl}/api/roms/{romId}/notes")
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
            };

            HttpResponseMessage noteResponse = await httpClient.SendAsync(requestMessage);

            if (noteResponse.IsSuccessStatusCode)
            {
                return true;
            }

            GD.PrintErr($"Failed to save a note for rom {romId}. Status code: {noteResponse.StatusCode}");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"AddRomNote request failed: {exception.Message}");
        }

        return false;
    }

    public async Task<bool> SetRomInCollectionAsync(int collectionId, int romId, bool shouldBeInCollection)
    {
        try
        {
            var payload = new CollectionRomsPayload { RomIds = new List<int> { romId } };
            string serialisedPayload = JsonSerializer.Serialize(payload, RommJsonContext.Default.CollectionRomsPayload);

            var httpMethod = shouldBeInCollection ? HttpMethod.Post : HttpMethod.Delete;

            using var requestMessage = new HttpRequestMessage(httpMethod, $"{apiHostUrl}/api/collections/{collectionId}/roms")
            {
                Content = new StringContent(serialisedPayload, Encoding.UTF8, "application/json")
            };

            HttpResponseMessage collectionResponse = await httpClient.SendAsync(requestMessage);

            if (collectionResponse.IsSuccessStatusCode)
            {
                return true;
            }

            GD.PrintErr($"Failed to update collection {collectionId} for rom {romId}. Status code: {collectionResponse.StatusCode}");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"SetRomInCollection request failed: {exception.Message}");
        }

        return false;
    }

    public async Task<GameResponse> GetGamesAsync(GameSystem gameSystem, int pageNumber = 1, int pageSize = 100)
    {
        try
        {
            int queryOffset = (pageNumber - 1) * pageSize;
            string gamesRequestUrl = $"{apiHostUrl}/api/roms?platform_ids={gameSystem.Id}&limit={pageSize}&offset={queryOffset}&{GameListOptions}";
            HttpResponseMessage gamesResponse = await httpClient.GetAsync(gamesRequestUrl);
            string gamesResponseBody = await gamesResponse.Content.ReadAsStringAsync();

            if (gamesResponse.IsSuccessStatusCode)
            {
                return JsonSerializer.Deserialize(gamesResponseBody, RommJsonContext.Default.GameResponse);
            }

            else
            {
                GD.PrintErr($"GetGamesAsync failed for system {gameSystem.Name}. Status: {gamesResponse.StatusCode}. Body: {gamesResponseBody}");
            }
        }

        catch (HttpRequestException exception)
        {
            GD.PrintErr($"GetGames request failed: {exception.Message}");
        }

        catch (JsonException exception)
        {
            GD.PrintErr($"GetGames JSON deserialization failed: {exception.Message}");
        }

        catch (UriFormatException exception)
        {
            GD.PrintErr($"Invalid URL format: {exception.Message}");
        }

        return null;
    }

    // One game as the server has it now, or null when it couldn't be asked within a few seconds.
    public async Task<Game> TryGetGameAsync(int gameId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(System.TimeSpan.FromSeconds(8));
            GameResponse answer = (await GetJsonAsync($"/api/roms?rom_ids={gameId}&limit=1&{GameListOptions}", RommJsonContext.Default.GameResponse, timeout.Token)).Value;
            return answer?.Games?.FirstOrDefault(game => game.Id == gameId);
        }

        catch (System.Exception exception)
        {
            GD.PrintErr($"Could not ask the server about game {gameId}: {exception.Message}");
            return null;
        }
    }

    // One file of a game, sent as it is in the library. Asking for several files at once, or for
    // the whole game, would get them wrapped in a zip.
    public string GetRomFileContentUrl(Game game, RomFile file)
    {
        if (game == null || string.IsNullOrEmpty(file?.FileName))
        {
            return null;
        }

        return $"{apiHostUrl}/api/roms/{game.Id}/content/{System.Uri.EscapeDataString(file.FileName)}?file_ids={file.Id}";
    }

    public string[] GetAuthHeaders()
    {
        if (httpClient.DefaultRequestHeaders.Authorization == null)
        {
            return new string[0];
        }

        return new string[] { $"Authorization: {httpClient.DefaultRequestHeaders.Authorization}" };
    }

    public async Task<List<Firmware>> GetFirmwareAsync(int? platformId = null)
    {
        return await TryGetFirmwareAsync(platformId) ?? new List<Firmware>();
    }

    // The server's firmware files, for one console when platformId is given. Null when the
    // server could not be asked or gave no usable answer.
    public async Task<List<Firmware>> TryGetFirmwareAsync(int? platformId = null)
    {
        try
        {
            string firmwareRequestUrl = $"{apiHostUrl}/api/firmware";

            if (platformId.HasValue)
            {
                firmwareRequestUrl += $"?platform_id={platformId.Value}";
            }

            HttpResponseMessage firmwareResponse = await httpClient.GetAsync(firmwareRequestUrl);

            if (firmwareResponse.IsSuccessStatusCode)
            {
                string firmwareResponseBody = await firmwareResponse.Content.ReadAsStringAsync();
                List<Firmware> firmwareList = JsonSerializer.Deserialize(firmwareResponseBody, RommJsonContext.Default.ListFirmware);

                return firmwareList ?? new List<Firmware>();
            }

            else
            {
                GD.PrintErr($"Failed to fetch firmware. Status code: {firmwareResponse.StatusCode}");
            }
        }

        catch (HttpRequestException exception)
        {
            GD.PrintErr($"GetFirmware request failed: {exception.Message}");
        }

        catch (JsonException exception)
        {
            GD.PrintErr($"GetFirmware JSON deserialization failed: {exception.Message}");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"An unexpected error occurred: {exception.Message}");
        }

        return null;
    }

    public async Task<Firmware> GetFirmwareByIdAsync(int firmwareId)
    {
        try
        {
            string firmwareByIdRequestUrl = $"{apiHostUrl}/api/firmware/{firmwareId}";

            HttpResponseMessage firmwareResponse = await httpClient.GetAsync(firmwareByIdRequestUrl);

            if (firmwareResponse.IsSuccessStatusCode)
            {
                string firmwareResponseBody = await firmwareResponse.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize(firmwareResponseBody, RommJsonContext.Default.Firmware);
            }

            else
            {
                GD.PrintErr($"Failed to fetch firmware ID {firmwareId}. Status code: {firmwareResponse.StatusCode}");
            }
        }

        catch (HttpRequestException exception)
        {
            GD.PrintErr($"GetFirmwareById request failed: {exception.Message}");
        }

        catch (JsonException exception)
        {
            GD.PrintErr($"GetFirmwareById JSON deserialization failed: {exception.Message}");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"An unexpected error occurred: {exception.Message}");
        }

        return null;
    }

    public string GetFirmwareDownloadUrl(Firmware firmware)
    {
        if (firmware == null)
        {
            return null;
        }

        string urlEncodedFileName = Uri.EscapeDataString(firmware.FileName);

        return $"{apiHostUrl}/api/firmware/{firmware.Id}/content/{urlEncodedFileName}";
    }

    private static readonly TimeSpan AssetStallLimit = TimeSpan.FromSeconds(30);

    // onProgress receives the bytes received so far and the file's size, which is 0 when the
    // server does not say.
    public async Task<bool> DownloadAssetAsync(string assetUrl, string destinationFilePath, string displayName = null, Action<long, long> onProgress = null)
    {
        var externalTransfer = string.IsNullOrEmpty(displayName) ? null : appInstance?.downloadManager?.BeginExternalTransfer(displayName);
        string partialFilePath = $"{destinationFilePath}.{Guid.NewGuid():N}.part";

        try
        {
            var assetResponse = await fileClient.GetAsync(assetUrl, HttpCompletionOption.ResponseHeadersRead);

            if (assetResponse.IsSuccessStatusCode)
            {
                long totalBytes = assetResponse.Content.Headers.ContentLength ?? 0;

                using (var assetStream = await assetResponse.Content.ReadAsStreamAsync())
                using (var destinationFileStream = new System.IO.FileStream(partialFilePath, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None, TransferBufferSizeBytes, true))
                {
                    var transferBuffer = new byte[TransferBufferSizeBytes];
                    long bytesTransferred = 0;

                    // The client's own time limit ends with the headers, so a stalled body is given up here.
                    using var stalled = new CancellationTokenSource();

                    while (true)
                    {
                        stalled.CancelAfter(AssetStallLimit);
                        int bytesRead = await assetStream.ReadAsync(transferBuffer, 0, transferBuffer.Length, stalled.Token);

                        if (bytesRead == 0)
                        {
                            break;
                        }

                        await destinationFileStream.WriteAsync(transferBuffer, 0, bytesRead);
                        bytesTransferred += bytesRead;
                        appInstance?.downloadManager?.ReportExternalTransferProgress(externalTransfer, bytesTransferred, totalBytes);
                        onProgress?.Invoke(bytesTransferred, totalBytes);
                    }
                }

                System.IO.File.Move(partialFilePath, destinationFilePath, true);
                appInstance?.downloadManager?.CompleteExternalTransfer(externalTransfer, true);
                return true;
            }

            else if (assetResponse.StatusCode != System.Net.HttpStatusCode.NotFound)
            {
                GD.PrintErr($"Failed to download asset {assetUrl}. Status: {assetResponse.StatusCode} {assetResponse.ReasonPhrase}");
            }
        }

        catch (Exception exception)
        {
            GD.PrintErr($"Failed to download asset {assetUrl}: {exception.Message}");
        }

        try { System.IO.File.Delete(partialFilePath); } catch { }
        appInstance?.downloadManager?.CompleteExternalTransfer(externalTransfer, false);
        return false;
    }

    public async Task<SyncNegotiateResponse> NegotiateSyncAsync(SyncNegotiatePayload payload)
    {
        try
        {
            var json = JsonSerializer.Serialize(payload, RommJsonContext.Default.SyncNegotiatePayload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await httpClient.PostAsync($"{apiHostUrl}/api/sync/negotiate", content);
            
            if (response.IsSuccessStatusCode)
            {
                string responseBody = await response.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize(responseBody, RommJsonContext.Default.SyncNegotiateResponse);
            }

            else
            {
                string errorBody = await response.Content.ReadAsStringAsync();
                GD.PrintErr($"NegotiateSyncAsync failed: {response.StatusCode} - {errorBody}");
            }
        }

        catch (Exception ex)
        {
            GD.PrintErr($"NegotiateSyncAsync error: {ex.Message}");
        }

        return null;
    }

    public async Task<bool> CompleteSyncAsync(SyncCompletePayload payload, int sessionId)
    {
        try
        {
            var json = JsonSerializer.Serialize(payload, RommJsonContext.Default.SyncCompletePayload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await httpClient.PostAsync($"{apiHostUrl}/api/sync/sessions/{sessionId}/complete", content);
            
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            // RomM 5.5 takes play sessions only from a key with "Modify user-rom properties"
            // (roms.user.write). The sync still completes without them.
            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden && payload.PlaySessions != null && payload.PlaySessions.Count > 0)
            {
                GD.PrintErr("[Sync] RomM refused the play time. Give the API key the \"Modify user-rom properties\" permission to record it. Completing the sync without it.");
                var withoutPlayTime = new SyncCompletePayload
                {
                    OperationsCompleted = payload.OperationsCompleted,
                    OperationsFailed = payload.OperationsFailed,
                    PlaySessions = new List<SyncPlaySessionEntry>()
                };

                return await CompleteSyncAsync(withoutPlayTime, sessionId);
            }

            string errorBody = await response.Content.ReadAsStringAsync();
            GD.PrintErr($"CompleteSyncAsync failed: {response.StatusCode} for session {sessionId} - sent {json} - got {errorBody}");
        }

        catch (Exception ex)
        {
            GD.PrintErr($"CompleteSyncAsync error: {ex.Message}");
        }

        return false;
    }

    public enum SaveUploadStatus
    {
        Uploaded,
        // Another device uploaded to this slot since this device last synced it.
        NewerOnServer,
        Failed
    }

    public class SaveUploadResult
    {
        public SaveUploadStatus Status;
        public int SaveId;
        public string ContentHash;
    }

    // Files a save as the next version in a slot (RomM 5.5). RomM keeps the slot's earlier
    // versions. Without overwrite, RomM refuses the upload when another device uploaded to the
    // slot since this device last synced it.
    public async Task<SaveUploadResult> UploadSaveToSlotAsync(int romId, string filePath, string uploadName, string slot, string emulatorSlug, string deviceId, string contentHash, int? sessionId, bool overwrite)
    {
        try
        {
            using var formData = new MultipartFormDataContent();

            using var fileStream = new System.IO.FileStream(filePath, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite);
            var fileContent = new StreamContent(fileStream);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("application/octet-stream");
            formData.Add(fileContent, "saveFile", uploadName);

            var query = new List<string>
            {
                $"rom_id={romId}",
                $"slot={Uri.EscapeDataString(slot)}",
                "autocleanup=true",
                $"autocleanup_limit={SaveVersionsKept}"
            };

            if (!string.IsNullOrEmpty(emulatorSlug)) query.Add($"emulator={Uri.EscapeDataString(emulatorSlug)}");
            if (!string.IsNullOrEmpty(deviceId)) query.Add($"device_id={Uri.EscapeDataString(deviceId)}");
            if (!string.IsNullOrEmpty(contentHash)) query.Add($"content_hash={Uri.EscapeDataString(contentHash)}");
            if (sessionId.HasValue) query.Add($"session_id={sessionId.Value}");
            if (overwrite) query.Add("overwrite=true");

            var response = await httpClient.PostAsync($"{apiHostUrl}/api/saves?{string.Join("&", query)}", formData);
            string body = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                var result = new SaveUploadResult { Status = SaveUploadStatus.Uploaded };

                try
                {
                    using JsonDocument saved = JsonDocument.Parse(body);

                    if (saved.RootElement.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.Number) result.SaveId = id.GetInt32();
                    if (saved.RootElement.TryGetProperty("content_hash", out JsonElement hash) && hash.ValueKind == JsonValueKind.String) result.ContentHash = hash.GetString();
                }

                catch (JsonException)
                {
                }

                return result;
            }

            if (response.StatusCode == System.Net.HttpStatusCode.Conflict && !overwrite)
            {
                GD.Print($"[Saves] RomM has a newer {slot} from another device: {body}");
                return new SaveUploadResult { Status = SaveUploadStatus.NewerOnServer };
            }

            GD.PrintErr($"[Saves] upload of {uploadName} failed: {(int)response.StatusCode} - {body}");
        }

        catch (Exception ex)
        {
            GD.PrintErr($"[Saves] upload of {uploadName} failed: {ex.Message}");
        }

        return new SaveUploadResult { Status = SaveUploadStatus.Failed };
    }

    // Versions RomM keeps in each slot. RomM's sync channels keep the same number of snapshots.
    private const int SaveVersionsKept = 10;

    // With the device, RomM records that this device now holds the save, so a later upload from
    // this device is not mistaken for an outdated copy.
    public string GetSaveDownloadUrl(int saveId, string deviceId = null, int? sessionId = null)
    {
        var query = new List<string>();

        if (!string.IsNullOrEmpty(deviceId)) query.Add($"device_id={Uri.EscapeDataString(deviceId)}");
        if (sessionId.HasValue) query.Add($"session_id={sessionId.Value}");

        return $"{apiHostUrl}/api/saves/{saveId}/content" + (query.Count > 0 ? "?" + string.Join("&", query) : "");
    }

    // Removes saves from RomM. RomM refuses saves a sync channel holds.
    public async Task<bool> DeleteSavesAsync(IEnumerable<int> saveIds)
    {
        try
        {
            string json = "{\"saves\":[" + string.Join(",", saveIds) + "]}";
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            HttpResponseMessage response = await httpClient.PostAsync($"{apiHostUrl}/api/saves/delete", content);

            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            GD.PrintErr($"[Saves] RomM did not remove saves {string.Join(", ", saveIds)}: {(int)response.StatusCode} - {await response.Content.ReadAsStringAsync()}");
        }

        catch (Exception ex)
        {
            GD.PrintErr($"[Saves] could not remove saves {string.Join(", ", saveIds)}: {ex.Message}");
        }

        return false;
    }

    // One way RomM can write a converted save.
    public class SaveLayout
    {
        // It needs a user profile, or a file the game already made.
        public bool NeedsMore;
        // The emulator settings the files depend on, with the value RomM assumes for each.
        // An empty value means RomM can do without it.
        public readonly Dictionary<string, string> Options = new Dictionary<string, string>();

        public bool IsSimple => !NeedsMore && Options.Count == 0;
    }

    // The save layouts RomM 5.5 can convert a platform's saves to, by the id its content route
    // takes as `core`. Null when the server can't convert this platform's saves, or predates conversion.
    public async Task<Dictionary<string, SaveLayout>> GetSaveLayoutsAsync(string platformSlug)
    {
        try
        {
            using HttpResponseMessage response = await httpClient.GetAsync($"{apiHostUrl}/api/saves/layouts?platform={Uri.EscapeDataString(platformSlug)}");

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using JsonDocument layouts = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var layoutsById = new Dictionary<string, SaveLayout>(StringComparer.OrdinalIgnoreCase);

            foreach (JsonElement layout in layouts.RootElement.EnumerateArray())
            {
                if (!layout.TryGetProperty("id", out JsonElement id) || id.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var saveLayout = new SaveLayout
                {
                    NeedsMore = (layout.TryGetProperty("profiles", out JsonElement profiles) && profiles.ValueKind == JsonValueKind.True)
                        || (layout.TryGetProperty("needs_existing", out JsonElement needsExisting) && needsExisting.ValueKind == JsonValueKind.True)
                };

                if (layout.TryGetProperty("options", out JsonElement options) && options.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement option in options.EnumerateArray())
                    {
                        if (option.TryGetProperty("key", out JsonElement key) && key.ValueKind == JsonValueKind.String)
                        {
                            saveLayout.Options[key.GetString()] = option.TryGetProperty("default", out JsonElement assumed) && assumed.ValueKind == JsonValueKind.String ? assumed.GetString() : "";
                        }

                        else
                        {
                            saveLayout.NeedsMore = true;
                        }
                    }
                }

                layoutsById[id.GetString()] = saveLayout;
            }

            return layoutsById;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Saves] could not read the save layouts for {platformSlug}: {exception.Message}");
            return null;
        }
    }

    public class ConvertedSave
    {
        public byte[] Content;
        public string RelativePath;
        public bool IsZip;
    }

    // A save converted by the server for one layout: one file named by X-Save-Path, or a zip of
    // several. Null when the server can't convert it.
    public async Task<ConvertedSave> DownloadConvertedSaveAsync(int saveId, string layoutId, Dictionary<string, string> options)
    {
        try
        {
            string optionQuery = string.Concat(options.Select(option => "&option=" + Uri.EscapeDataString($"{option.Key}:{option.Value}")));
            using HttpResponseMessage response = await httpClient.GetAsync($"{apiHostUrl}/api/saves/{saveId}/content?core={Uri.EscapeDataString(layoutId)}{optionQuery}");

            if (!response.IsSuccessStatusCode)
            {
                GD.Print($"[Saves] RomM could not convert save {saveId} for {layoutId}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
                return null;
            }

            string savePath = response.Headers.TryGetValues("X-Save-Path", out var savePathValues) ? Uri.UnescapeDataString(savePathValues.FirstOrDefault() ?? "") : null;
            string contentType = response.Content.Headers.ContentType?.MediaType ?? "";

            return new ConvertedSave
            {
                Content = await response.Content.ReadAsByteArrayAsync(),
                RelativePath = savePath,
                IsZip = string.IsNullOrEmpty(savePath) && contentType.Contains("zip")
            };
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Saves] could not download save {saveId} converted for {layoutId}: {exception.Message}");
            return null;
        }
    }

    // A save as it was uploaded. Null when it can't be fetched.
    public async Task<byte[]> DownloadSaveContentAsync(int saveId)
    {
        try
        {
            return await httpClient.GetByteArrayAsync($"{apiHostUrl}/api/saves/{saveId}/content");
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Saves] could not fetch save {saveId}: {exception.Message}");
            return null;
        }
    }

    // The console's own id for a game, such as ULUS-10391, which RomM 5.5 reads from its file.
    // Null when RomM has none.
    public async Task<string> GetTitleIdAsync(int romId)
    {
        try
        {
            using JsonDocument rom = JsonDocument.Parse(await httpClient.GetStringAsync($"{apiHostUrl}/api/roms/{romId}"));
            return rom.RootElement.TryGetProperty("title_id", out JsonElement titleId) && titleId.ValueKind == JsonValueKind.String ? titleId.GetString() : null;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Saves] could not read the title id of RomM id {romId}: {exception.Message}");
            return null;
        }
    }

    // An array, which is empty when the game has no saves. Anything else means RomM could not be asked,
    // and must not be taken for a game without saves. A connection that drops is tried once more; one
    // that took long to fail is not, so a server that is off holds the game up only once.
    public async Task<JsonElement> GetSavesAsync(int romId)
    {
        for (int attempt = 1; ; attempt++)
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            bool canRetry;

            try
            {
                using var response = await httpClient.GetAsync($"{apiHostUrl}/api/saves?rom_id={romId}");

                if (response.IsSuccessStatusCode)
                {
                    string responseBody = await response.Content.ReadAsStringAsync();
                    return JsonSerializer.Deserialize(responseBody, RommJsonContext.Default.JsonElement);
                }

                GD.PrintErr($"GetSavesAsync failed: {(int)response.StatusCode}");
                canRetry = (int)response.StatusCode >= 500;
            }

            catch (Exception ex)
            {
                GD.PrintErr($"GetSavesAsync error: {ex.Message}");
                canRetry = true;
            }

            if (!canRetry || attempt == 2 || elapsed.Elapsed > TimeSpan.FromSeconds(5))
            {
                return default;
            }

            await Task.Delay(1000);
        }
    }

    private async Task<bool> DeviceStillExistsAsync(string deviceId)
    {
        try
        {
            HttpResponseMessage deviceResponse = await httpClient.GetAsync($"{apiHostUrl}/api/devices/{deviceId}");
            return deviceResponse.IsSuccessStatusCode;
        }

        catch (Exception)
        {
            return false;
        }
    }

    public async Task<string> GetOrCreateDeviceAsync()
    {
        string storedDeviceId = appInstance?.configManager?.RomMDeviceId;

        if (!string.IsNullOrEmpty(storedDeviceId) && await DeviceStillExistsAsync(storedDeviceId))
        {
            return storedDeviceId;
        }

        try
        {
            var payload = new DevicePayload
            {
                Name = "rombox",
                Client = "rombox",
                Platform = OS.GetName().ToLower(),
                Hostname = System.Environment.MachineName,
                SyncMode = "api",
                AllowExisting = true
            };
            var json = JsonSerializer.Serialize(payload, RommJsonContext.Default.DevicePayload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await httpClient.PostAsync($"{apiHostUrl}/api/devices", content);

            if (response.IsSuccessStatusCode)
            {
                string responseBody = await response.Content.ReadAsStringAsync();
                using var document = JsonDocument.Parse(responseBody);

                if (document.RootElement.TryGetProperty("device_id", out var idElement))
                {
                    string registeredDeviceId = idElement.GetString();
                    appInstance?.configManager?.SaveDeviceId(registeredDeviceId);
                    return registeredDeviceId;
                }
            }

            else
            {
                string errorBody = await response.Content.ReadAsStringAsync();
                GD.PrintErr($"GetOrCreateDeviceAsync failed: {response.StatusCode} - {errorBody}");
            }
        }

        catch (Exception ex)
        {
            GD.PrintErr($"GetOrCreateDeviceAsync error: {ex.Message}");
        }

        return null;
    }
}


