using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Covers and screenshots for the request screens. Pictures come from the request server, are kept
// on disk so the next visit shows them at once, and the latest few stay in memory.
public class RequestArt
{
    private const int MaximumDownloadsAtOnce = 4;
    private const int MaximumTexturesInMemory = 160;
    private const int MaximumFilesOnDisk = 600;
    private const int BlurredWidth = 40;

    private readonly string directory;
    private readonly SemaphoreSlim downloadSlots = new SemaphoreSlim(MaximumDownloadsAtOnce);
    private readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
    private readonly LinkedList<string> useOrder = new LinkedList<string>();
    private readonly Dictionary<string, Task<Texture2D>> loading = new Dictionary<string, Task<Texture2D>>();

    public GameRequestsClient Client { get; set; }

    // A cover already on this machine for a game in the RomM library, by its RomM id.
    public Func<long, Task<string>> LibraryCoverPath { get; set; }

    public RequestArt(string directory)
    {
        this.directory = directory;
    }

    // A picture no wider than maximumWidth. Null when there is none or it can't be read.
    public Task<Texture2D> GetAsync(string url, int maximumWidth)
    {
        return GetCachedAsync(url, maximumWidth, false);
    }

    // The same picture shrunk until it is soft, for the background behind a game's details.
    public Task<Texture2D> GetBlurredAsync(string url)
    {
        return GetCachedAsync(url, BlurredWidth, true);
    }

    // The game's cover: the server's own, or the one GillCube already has for a library game.
    public async Task<Texture2D> GetCoverAsync(RequestableGame game, int maximumWidth)
    {
        if (game == null)
        {
            return null;
        }

        Texture2D texture = await GetAsync(game.CoverUrl, maximumWidth);

        if (texture == null && game.LibraryId.HasValue && LibraryCoverPath != null && await LibraryCoverPath(game.LibraryId.Value) is string path && File.Exists(path))
        {
            texture = await GetCachedAsync("file:" + path, maximumWidth, false);
        }

        return texture;
    }

    private Task<Texture2D> GetCachedAsync(string url, int width, bool blurred)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return Task.FromResult<Texture2D>(null);
        }

        string key = $"{(blurred ? "blur" : width.ToString())}|{url}";

        if (textures.TryGetValue(key, out Texture2D texture))
        {
            useOrder.Remove(key);
            useOrder.AddFirst(key);
            return Task.FromResult(texture);
        }

        if (loading.TryGetValue(key, out Task<Texture2D> pending))
        {
            return pending;
        }

        Task<Texture2D> task = LoadAsync(key, url, width, blurred);

        if (!task.IsCompleted)
        {
            loading[key] = task;
        }

        return task;
    }

    private async Task<Texture2D> LoadAsync(string key, string url, int width, bool blurred)
    {
        try
        {
            string path = url.StartsWith("file:", StringComparison.Ordinal) ? url.Substring(5) : await DownloadAsync(url);
            Image image = path == null ? null : await Task.Run(() => Decode(path, width, blurred));

            if (image == null)
            {
                return null;
            }

            Texture2D texture = ImageTexture.CreateFromImage(image);
            Remember(key, texture);
            return texture;
        }
        finally
        {
            loading.Remove(key);
        }
    }

    private void Remember(string key, Texture2D texture)
    {
        textures[key] = texture;
        useOrder.AddFirst(key);

        while (useOrder.Count > MaximumTexturesInMemory)
        {
            textures.Remove(useOrder.Last.Value);
            useOrder.RemoveLast();
        }
    }

    // The file on disk for this address, downloading it first when it isn't there yet.
    private async Task<string> DownloadAsync(string url)
    {
        if (Client == null || string.IsNullOrEmpty(directory))
        {
            return null;
        }

        string path = Path.Combine(directory, FileNameFor(url));

        if (File.Exists(path))
        {
            return path;
        }

        await downloadSlots.WaitAsync();

        try
        {
            if (File.Exists(path))
            {
                return path;
            }

            byte[] bytes = await Client.DownloadImageAsync(url);

            if (bytes == null || bytes.Length < 12)
            {
                return null;
            }

            Directory.CreateDirectory(directory);
            string partial = path + ".part";
            await File.WriteAllBytesAsync(partial, bytes);
            File.Move(partial, path, true);
            return path;
        }
        catch (IOException)
        {
            return null;
        }
        finally
        {
            downloadSlots.Release();
        }
    }

    private static string FileNameFor(string url)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(url));
        return Convert.ToHexString(hash).ToLowerInvariant() + ".img";
    }

    private static Image Decode(string path, int width, bool blurred)
    {
        Image image;

        try
        {
            image = AsyncImageLoader.Decode(path);
        }
        catch (Exception exception)
        {
            GD.PrintErr($"Request art couldn't be read from {path}: {exception.Message}");
            return null;
        }

        if (image == null)
        {
            return null;
        }

        if (width > 0 && image.GetWidth() > width)
        {
            int height = Math.Max(1, (int)Math.Round((double)image.GetHeight() * width / image.GetWidth()));
            image.Resize(width, height, Image.Interpolation.Bilinear);
        }

        if (blurred)
        {
            // Shrunk to a few dozen pixels and grown again smoothly, the picture turns into soft colour.
            image.Resize(image.GetWidth() * 8, image.GetHeight() * 8, Image.Interpolation.Cubic);
        }

        return image;
    }

    // Keeps the folder from growing forever: the oldest pictures go first.
    public void TrimDisk()
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                var files = new DirectoryInfo(directory).GetFiles("*.img").OrderByDescending(file => file.LastWriteTimeUtc).Skip(MaximumFilesOnDisk);

                foreach (FileInfo file in files)
                {
                    file.Delete();
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        });
    }
}
