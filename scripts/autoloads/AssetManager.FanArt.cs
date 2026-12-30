using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

// The selected game's fan art, a picture large enough to fill the window. RomM keeps it when fan art
// is among its scan media. Unlike covers, it is downloaded only for the game the player stops on.
public partial class AssetManager
{
    private const int FanArtSettleMilliseconds = 250;
    private const int FanArtMaximumWidth = 1920;

    // A game without fan art is asked about again after this long, since the server may get it.
    private static readonly TimeSpan FanArtMissingFor = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, DateTime> fanArtMissingSince = new();
    private int? fanArtGameId;
    private int fanArtSelection;

    // The picture for the last game given to SelectFanArt, or null when it has none. Raised on the
    // main thread.
    public event Action<Texture2D> FanArtChanged;

    // Call when the selected game changes. Only the last game of a quick scroll is looked up. Null
    // clears the picture.
    public async void SelectFanArt(Game game)
    {
        if (game?.Id == fanArtGameId && fanArtSelection > 0)
        {
            return;
        }

        fanArtGameId = game?.Id;
        int selection = ++fanArtSelection;
        Texture2D picture = null;

        if (game != null && appInstance.Library.Has(LibraryFeatures.Artwork))
        {
            await Task.Delay(FanArtSettleMilliseconds);

            if (selection != fanArtSelection)
            {
                return;
            }

            try
            {
                picture = await LoadFanArtAsync(game);
            }

            catch (Exception exception)
            {
                GD.PrintErr($"[Art] the fan art of {game.Name} could not be loaded: {exception.Message}");
            }
        }

        if (selection == fanArtSelection)
        {
            FanArtChanged?.Invoke(picture);
        }
    }

    private async Task<Texture2D> LoadFanArtAsync(Game game)
    {
        string assetsPath = appInstance.configManager.AssetsPath;

        if (string.IsNullOrEmpty(assetsPath))
        {
            return null;
        }

        string filePath = Path.Combine(assetsPath, "fanart", $"{game.Id}.png");

        if (!File.Exists(filePath))
        {
            // RomM keeps the file here whatever its format.
            string url = $"{appInstance.rommApi.ApiHost}/assets/romm/resources/roms/{game.PlatformId}/{game.Id}/fanart/fanart.png";

            if (fanArtMissingSince.TryGetValue(url, out DateTime missingSince) && DateTime.UtcNow - missingSince < FanArtMissingFor)
            {
                return null;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(filePath));

            if (!await appInstance.rommApi.DownloadAssetAsync(url, filePath))
            {
                fanArtMissingSince[url] = DateTime.UtcNow;
                return null;
            }
        }

        Image image = await Task.Run(() => DecodeFanArt(filePath));
        return image == null ? null : ImageTexture.CreateFromImage(image);
    }

    private static Image DecodeFanArt(string filePath)
    {
        Image image = AsyncImageLoader.Decode(filePath);

        if (image == null)
        {
            // Not a picture, so the next visit downloads it again.
            File.Delete(filePath);
            return null;
        }

        if (image.GetWidth() > FanArtMaximumWidth)
        {
            image.Resize(FanArtMaximumWidth, Math.Max(1, image.GetHeight() * FanArtMaximumWidth / image.GetWidth()), Image.Interpolation.Bilinear);
        }

        return image;
    }
}
