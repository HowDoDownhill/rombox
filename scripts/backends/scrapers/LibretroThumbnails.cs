using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HttpClient = System.Net.Http.HttpClient;

// Box art, logos, title screens and screenshots from RetroArch's thumbnail server. It needs no
// account. Each system's box art listing is fetched once and kept on disk, so matching a game costs
// no request and a game with no art never touches the server.
public sealed class LibretroThumbnails : IArtworkScraper
{
    private const string ServerUrl = "https://thumbnails.libretro.com/";
    private const string BoxArtFolder = "Named_Boxarts";
    private const string IndexFolderName = "libretro";

    private static readonly TimeSpan IndexMaximumAge = TimeSpan.FromDays(30);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(5);
    private static readonly Regex ListingEntry = new Regex("href=\"([^\"?/][^\"]*\\.png)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // This client carries no credentials. RomMAPI's would send the user's server login to this host.
    private static readonly HttpClient Client = CreateClient();

    private static readonly Dictionary<string, string> FolderBySlug = new Dictionary<string, string>
    {
        { "nes", "Nintendo - Nintendo Entertainment System" },
        { "famicom", "Nintendo - Nintendo Entertainment System" },
        { "fds", "Nintendo - Family Computer Disk System" },
        { "snes", "Nintendo - Super Nintendo Entertainment System" },
        { "sfam", "Nintendo - Super Nintendo Entertainment System" },
        { "n64", "Nintendo - Nintendo 64" },
        { "gb", "Nintendo - Game Boy" },
        { "gbc", "Nintendo - Game Boy Color" },
        { "gba", "Nintendo - Game Boy Advance" },
        { "nds", "Nintendo - Nintendo DS" },
        { "nintendo-dsi", "Nintendo - Nintendo DSi" },
        { "new-nintendo-3ds", "Nintendo - Nintendo 3DS" },
        { "3ds", "Nintendo - Nintendo 3DS" },
        { "ngc", "Nintendo - GameCube" },
        { "wii", "Nintendo - Wii" },
        { "wiiu", "Nintendo - Wii U" },
        { "virtual-boy", "Nintendo - Virtual Boy" },
        { "virtualboy", "Nintendo - Virtual Boy" },
        { "psx", "Sony - PlayStation" },
        { "ps2", "Sony - PlayStation 2" },
        { "ps3", "Sony - PlayStation 3" },
        { "ps4", "Sony - PlayStation 4" },
        { "psp", "Sony - PlayStation Portable" },
        { "xbox", "Microsoft - Xbox" },
        { "xbox360", "Microsoft - Xbox 360" },
        { "genesis", "Sega - Mega Drive - Genesis" },
        { "sms", "Sega - Master System - Mark III" },
        { "game-gear", "Sega - Game Gear" },
        { "gamegear", "Sega - Game Gear" },
        { "segacd", "Sega - Mega-CD - Sega CD" },
        { "sega32", "Sega - 32X" },
        { "saturn", "Sega - Saturn" },
        { "dc", "Sega - Dreamcast" },
        { "sg-1000", "Sega - SG-1000" },
        { "sg1000", "Sega - SG-1000" },
        { "pce", "NEC - PC Engine - TurboGrafx 16" },
        { "tg16", "NEC - PC Engine - TurboGrafx 16" },
        { "turbografx-cd", "NEC - PC Engine CD - TurboGrafx-CD" },
        { "supergrafx", "NEC - PC Engine SuperGrafx" },
        { "pcfx", "NEC - PC-FX" },
        { "pc-fx", "NEC - PC-FX" },
        { "arcade", "MAME" },
        { "mame", "MAME" },
        { "mame-advmame", "MAME" },
        { "fbneo", "FBNeo - Arcade Games" },
        { "fba", "FBNeo - Arcade Games" },
        { "naomi", "Sega - Naomi" },
        { "atomiswave", "Atomiswave" },
        { "neogeomvs", "SNK - Neo Geo" },
        { "neo-geo-cd", "SNK - Neo Geo CD" },
        { "neo-geo-pocket", "SNK - Neo Geo Pocket" },
        { "neo-geo-pocket-color", "SNK - Neo Geo Pocket Color" },
        { "atari2600", "Atari - 2600" },
        { "atari5200", "Atari - 5200" },
        { "atari7800", "Atari - 7800" },
        { "lynx", "Atari - Lynx" },
        { "jaguar", "Atari - Jaguar" },
        { "wonderswan", "Bandai - WonderSwan" },
        { "wonderswan-color", "Bandai - WonderSwan Color" },
        { "3do", "The 3DO Company - 3DO" },
        { "colecovision", "Coleco - ColecoVision" },
        { "intellivision", "Mattel - Intellivision" },
        { "msx", "Microsoft - MSX" },
        { "msx2", "Microsoft - MSX2" },
        { "c64", "Commodore - 64" },
        { "amiga", "Commodore - Amiga" },
        { "vectrex", "GCE - Vectrex" },
        { "philips-cd-i", "Philips - CD-i" },
        { "amiga-cd32", "Commodore - CD32" },
        { "odyssey-2", "Magnavox - Odyssey2" },
        { "videopac-g7400", "Philips - Videopac+" },
        { "dos", "DOS" },
        { "atari-st", "Atari - ST" },
        { "atari8bit", "Atari - 8-bit Family" },
        { "atari800", "Atari - 8-bit Family" },
        { "zxs", "Sinclair - ZX Spectrum" },
        { "zx81", "Sinclair - ZX 81" },
        { "acpc", "Amstrad - CPC" },
        { "vic-20", "Commodore - VIC-20" },
        { "cpet", "Commodore - PET" },
        { "sharp-x68000", "Sharp - X68000" },
        { "pc-8800-series", "NEC - PC-88" },
        { "pc-9800-series", "NEC - PC-98" },
        { "psp-minis", "Sony - PlayStation Portable" },
        { "naomi2", "Sega - Naomi 2" },
        { "naomigd", "Sega - Naomi" },
        { "swancrystal", "Bandai - WonderSwan Color" },
        { "atari-xegs", "Atari - 8-bit Family" },
        { "amstrad-gx4000", "Amstrad - GX4000" },
        { "c16", "Commodore - Plus-4" },
        { "c-plus-4", "Commodore - Plus-4" },
        { "commodore-cdtv", "Commodore - CDTV" },
        { "pc-8000", "NEC - PC-88" },
        { "segacd32", "Sega - Mega-CD - Sega CD" },
        { "sega-pico", "Sega - PICO" },
        { "satellaview", "Nintendo - Satellaview" },
        { "pc-booter", "DOS" },
        { "pc-jr", "DOS" },
        { "pokemon-mini", "Nintendo - Pokemon Mini" },
        { "g-and-w", "Handheld Electronic Game" },
        { "supervision", "Watara - Supervision" },
        { "fairchild-channel-f", "Fairchild - Channel F" },
        { "creativision", "VTech - CreatiVision" },
        { "thomson-mo5", "Thomson - MOTO" },
        { "thomson-to", "Thomson - MOTO" },
        { "x1", "Sharp - X1" },
        { "tic-80", "TIC-80" },
        { "wasm-4", "WASM-4" },
        { "arduboy", "Arduboy Inc - Arduboy" },
        { "lowresnx", "LowRes NX" },
        { "vircon32", "Vircon32" }
    };

    private readonly ConcurrentDictionary<string, Lazy<Task<LibretroThumbnailMatcher.Index>>> indexes = new();
    private readonly ConcurrentDictionary<string, DateTime> failedAt = new();

    public string DisplayName => "libretro thumbnails";

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(HttpHandlers.Create()) { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GillCube/1.0");
        return client;
    }

    public async Task<List<ScrapedAsset>> FindAsync(Game game, string assetsPath)
    {
        var assets = new List<ScrapedAsset>();
        string slug = game.System?.Slug ?? game.PlatformSlug;

        if (string.IsNullOrEmpty(slug) || string.IsNullOrEmpty(game.LocalFilename) || !FolderBySlug.TryGetValue(slug, out string folder))
        {
            return assets;
        }

        LibretroThumbnailMatcher.Index index = await GetIndexAsync(slug, folder, assetsPath);

        if (index == null)
        {
            return assets;
        }

        string match = LibretroThumbnailMatcher.Find(index, Path.GetFileNameWithoutExtension(game.LocalFilename));

        if (match == null)
        {
            return assets;
        }

        // The other art folders use the box art's name, and a game missing from one just returns 404.
        assets.Add(new ScrapedAsset("box2d", ArtUrl(folder, BoxArtFolder, match), Path.Combine(assetsPath, "covers_2d", $"{game.Id}.png")));
        assets.Add(new ScrapedAsset("marquee", ArtUrl(folder, "Named_Logos", match), Path.Combine(assetsPath, "marquees", $"{game.Id}.png")));
        assets.Add(new ScrapedAsset("screenshot", ArtUrl(folder, "Named_Titles", match), Path.Combine(assetsPath, "screenshots", $"{game.Id}_0.jpg")));
        assets.Add(new ScrapedAsset("screenshot", ArtUrl(folder, "Named_Snaps", match), Path.Combine(assetsPath, "screenshots", $"{game.Id}_1.jpg")));
        assets.RemoveAll(asset => File.Exists(asset.LocalFilePath));
        return assets;
    }

    private static string ArtUrl(string folder, string artFolder, string name)
    {
        return $"{ServerUrl}{Uri.EscapeDataString(folder)}/{artFolder}/{Uri.EscapeDataString(name + ".png")}";
    }

    private Task<LibretroThumbnailMatcher.Index> GetIndexAsync(string slug, string folder, string assetsPath)
    {
        if (failedAt.TryGetValue(slug, out DateTime lastFailure) && DateTime.UtcNow - lastFailure < RetryAfterFailure)
        {
            return Task.FromResult<LibretroThumbnailMatcher.Index>(null);
        }

        // Lazy, so a screen of cards appearing at once fetches the listing a single time.
        Lazy<Task<LibretroThumbnailMatcher.Index>> entry = indexes.GetOrAdd(
            slug,
            _ => new Lazy<Task<LibretroThumbnailMatcher.Index>>(() => Task.Run(() => LoadIndexAsync(slug, folder, assetsPath))));

        return AwaitIndex(slug, entry);
    }

    private async Task<LibretroThumbnailMatcher.Index> AwaitIndex(string slug, Lazy<Task<LibretroThumbnailMatcher.Index>> entry)
    {
        LibretroThumbnailMatcher.Index index = await entry.Value;

        if (index == null)
        {
            failedAt[slug] = DateTime.UtcNow;
            indexes.TryRemove(slug, out _);
        }

        return index;
    }

    private static async Task<LibretroThumbnailMatcher.Index> LoadIndexAsync(string slug, string folder, string assetsPath)
    {
        string indexPath = Path.Combine(assetsPath, IndexFolderName, slug + ".txt");
        bool haveSavedIndex = File.Exists(indexPath);

        if (haveSavedIndex && DateTime.UtcNow - File.GetLastWriteTimeUtc(indexPath) < IndexMaximumAge)
        {
            return LibretroThumbnailMatcher.BuildIndex(File.ReadAllLines(indexPath));
        }

        try
        {
            string listing = await Client.GetStringAsync($"{ServerUrl}{Uri.EscapeDataString(folder)}/{BoxArtFolder}/");
            List<string> names = ListingEntry.Matches(listing)
                .Select(match => Uri.UnescapeDataString(WebUtility.HtmlDecode(match.Groups[1].Value)))
                .Select(file => file.Substring(0, file.Length - ".png".Length))
                .ToList();

            if (names.Count > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(indexPath));
                File.WriteAllLines(indexPath, names);
                GD.Print($"[Scraper] listed {names.Count} {slug} thumbnails.");
                return LibretroThumbnailMatcher.BuildIndex(names);
            }

            GD.PrintErr($"[Scraper] the {slug} thumbnail listing had no entries.");
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException || exception is IOException)
        {
            GD.PrintErr($"[Scraper] couldn't list {slug} thumbnails: {exception.Message}");
        }

        // An old listing beats none when the server can't be reached.
        return haveSavedIndex ? LibretroThumbnailMatcher.BuildIndex(File.ReadAllLines(indexPath)) : null;
    }

    public async Task<bool> DownloadAsync(string url, string destinationFilePath)
    {
        string partialPath = $"{destinationFilePath}.{Guid.NewGuid():N}.part";

        try
        {
            using HttpResponseMessage response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    GD.PrintErr($"[Scraper] {url} returned {(int)response.StatusCode}.");
                }

                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destinationFilePath));

            using (var source = await response.Content.ReadAsStreamAsync())
            using (var destination = new FileStream(partialPath, FileMode.Create, System.IO.FileAccess.Write, FileShare.None))
            {
                await source.CopyToAsync(destination);
            }

            File.Move(partialPath, destinationFilePath, true);
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException || exception is IOException)
        {
            GD.PrintErr($"[Scraper] couldn't download {url}: {exception.Message}");

            try
            {
                File.Delete(partialPath);
            }
            catch (IOException)
            {
            }

            return false;
        }
    }
}
