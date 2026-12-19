using Godot;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Linq;
using System.Threading.Tasks;
using FileAccess = Godot.FileAccess;

public partial class CacheManager : Node
{
    private string systemsCacheFilePath;
    private string gamesCacheFilePath;
    private string romHashCacheFilePath;
    private string libraryStateFilePath;

    // One write to the saved library at a time, from any thread.
    private readonly object libraryWriteLock = new object();

    private Dictionary<string, RomHashEntry> romHashesByPath;

    private AppInstance appInstance;

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        appInstance.cacheManager = this;

        InitializeCacheFilePaths();
    }

    public void InitializeCacheFilePaths()
    {
        string applicationRootDirectory = GetNode<ConfigManager>("/root/ConfigManager").ApplicationRootDirectory;
        systemsCacheFilePath = applicationRootDirectory + "/systems.cache";
        gamesCacheFilePath = applicationRootDirectory + "/games.cache";
        romHashCacheFilePath = applicationRootDirectory + "/romhashes.cache";
        libraryStateFilePath = applicationRootDirectory + "/library.state";
    }

    public string GetStoredRomHash(string romFilePath)
    {
        var currentStamp = ResolveRomFileStamp(romFilePath);

        if (currentStamp == null)
        {
            return null;
        }

        EnsureRomHashesLoaded();

        if (!romHashesByPath.TryGetValue(romFilePath, out RomHashEntry storedEntry))
        {
            return null;
        }

        bool stampMatches = storedEntry.SizeBytes == currentStamp.SizeBytes
            && storedEntry.ModifiedUnix == currentStamp.ModifiedUnix;

        return stampMatches ? storedEntry.Md5 : null;
    }

    public void StoreRomHash(string romFilePath, string romHash)
    {
        var currentStamp = ResolveRomFileStamp(romFilePath);

        if (currentStamp == null || string.IsNullOrEmpty(romHash))
        {
            return;
        }

        EnsureRomHashesLoaded();

        currentStamp.Md5 = romHash;
        romHashesByPath[romFilePath] = currentStamp;

        WriteJsonToFile(romHashCacheFilePath, romHashesByPath, RommJsonContext.Default.DictionaryStringRomHashEntry);
    }

    private static RomHashEntry ResolveRomFileStamp(string romFilePath)
    {
        if (string.IsNullOrEmpty(romFilePath) || !File.Exists(romFilePath))
        {
            return null;
        }

        var romFileInfo = new FileInfo(romFilePath);

        return new RomHashEntry
        {
            SizeBytes = romFileInfo.Length,
            ModifiedUnix = new System.DateTimeOffset(romFileInfo.LastWriteTimeUtc).ToUnixTimeSeconds()
        };
    }

    private void EnsureRomHashesLoaded()
    {
        romHashesByPath ??= ReadJsonFromFile(romHashCacheFilePath, RommJsonContext.Default.DictionaryStringRomHashEntry)
            ?? new Dictionary<string, RomHashEntry>();
    }

    // Saves the library. With no state given, the saved state (if there is one) keeps its server
    // and cutoff and takes the new game counts, so it goes on describing what is saved.
    public void SaveCache(List<GameSystem> gameSystems, Dictionary<int, List<Game>> gameCacheBySystemId, LibraryState state = null)
    {
        WriteLibrary(
            JsonSerializer.SerializeToUtf8Bytes(gameSystems, CacheJsonContext.Default.ListGameSystem),
            WithoutCollections(gameCacheBySystemId, copyLists: false),
            state);
    }

    // The same save, with the large games file written off the main thread. The lists are copied
    // first, so the library can go on changing while the copy is written.
    public Task SaveCacheInBackground(List<GameSystem> gameSystems, Dictionary<int, List<Game>> gameCacheBySystemId, LibraryState state = null)
    {
        byte[] systemsJson = JsonSerializer.SerializeToUtf8Bytes(gameSystems, CacheJsonContext.Default.ListGameSystem);
        Dictionary<int, List<Game>> gamesToSave = WithoutCollections(gameCacheBySystemId, copyLists: true);

        return Task.Run(() => WriteLibrary(systemsJson, gamesToSave, state));
    }

    private void WriteLibrary(byte[] systemsJson, Dictionary<int, List<Game>> gamesBySystemId, LibraryState state)
    {
        lock (libraryWriteLock)
        {
            bool saved = WriteFileSafely(systemsCacheFilePath, stream => stream.Write(systemsJson))
                && WriteJsonToFile(gamesCacheFilePath, gamesBySystemId, CacheJsonContext.Default.DictionaryInt32ListGame);

            if (!saved)
            {
                return;
            }

            state ??= LoadLibraryState();

            if (state != null)
            {
                state.Counts = CountGames(gamesBySystemId);
                WriteJsonToFile(libraryStateFilePath, state, CacheJsonContext.Default.LibraryState);
            }
        }
    }

    // Collections are groupings of the same games under ids below zero. They are rebuilt from the
    // server's collections at every start, so they stay out of the saved library.
    private static Dictionary<int, List<Game>> WithoutCollections(Dictionary<int, List<Game>> gamesBySystemId, bool copyLists)
    {
        var systemGames = new Dictionary<int, List<Game>>();

        foreach (var entry in gamesBySystemId)
        {
            if (entry.Key >= 0 && entry.Value != null)
            {
                systemGames[entry.Key] = copyLists ? new List<Game>(entry.Value) : entry.Value;
            }
        }

        return systemGames;
    }

    public static Dictionary<int, int> CountGames(Dictionary<int, List<Game>> gamesBySystemId)
    {
        return gamesBySystemId
            .Where(entry => entry.Key >= 0 && entry.Value != null)
            .ToDictionary(entry => entry.Key, entry => entry.Value.Count);
    }

    // Null when no state is saved, or the file can't be read.
    public LibraryState LoadLibraryState()
    {
        LibraryState state = ReadJsonFromFile(libraryStateFilePath, CacheJsonContext.Default.LibraryState);
        return state != null && state.Version == LibraryState.CurrentVersion ? state : null;
    }

    public void SaveLibraryState(LibraryState state)
    {
        lock (libraryWriteLock)
        {
            WriteJsonToFile(libraryStateFilePath, state, CacheJsonContext.Default.LibraryState);
        }
    }

    // A local library has no cache to delete; reloading rescans its folders. The RomM cache stays
    // for when the source switches back.
    public void RebuildGameCache()
    {
        if (appInstance.Library.Has(LibraryFeatures.Cache))
        {
            lock (libraryWriteLock)
            {
                File.Delete(systemsCacheFilePath);
                File.Delete(gamesCacheFilePath);
                File.Delete(libraryStateFilePath);
            }
        }

        GetTree().ChangeSceneToFile("res://scenes/login/loading_screen.tscn");
    }

    public (List<GameSystem> systems, Dictionary<int, List<Game>> games) LoadCache()
    {
        var cachedSystems = ReadJsonFromFile(systemsCacheFilePath, CacheJsonContext.Default.ListGameSystem);
        var cachedGames = ReadJsonFromFile(gamesCacheFilePath, CacheJsonContext.Default.DictionaryInt32ListGame);

        if (cachedSystems != null && cachedGames != null)
        {
            // Older versions could save the collection groupings with the games.
            CollectionProjection.RemoveProjectedCollections(cachedGames);

            bool isCacheValid = true;
            bool foundAnyGameWithFiles = false;

            foreach (var gamesList in cachedGames.Values)
            {
                foreach(var game in gamesList)
                {
                    if (game.Files != null && game.Files.Count > 0)
                    {
                        foundAnyGameWithFiles = true;
                        break;
                    }
                }


                if (foundAnyGameWithFiles)
                {
                    break;
                }
            }

            if (cachedGames.Values.Any(list => list.Count > 0) && !foundAnyGameWithFiles)
            {
                isCacheValid = false;
            }

            if (isCacheValid)
            {
                if (IsIndentedJsonFile(gamesCacheFilePath))
                {
                    long indentedBytes = (long)FileAccess.GetFileAsBytes(gamesCacheFilePath).Length;
                    SaveCache(cachedSystems, cachedGames);
                    GD.Print($"Compacted the game cache from {indentedBytes / 1024} KB to {(long)FileAccess.GetFileAsBytes(gamesCacheFilePath).Length / 1024} KB.");
                }

                return (cachedSystems, cachedGames);
            }

            else 
            {
                GD.Print("Cache invalid (missing Files). Rebuilding cache...");
            }
        }

        return (null, null);
    }

    private static bool WriteJsonToFile<T>(string filePath, T dataToSerialize, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        return WriteFileSafely(filePath, stream => JsonSerializer.Serialize(stream, dataToSerialize, typeInfo));
    }

    // Writes a new copy beside the file and swaps it in once it is complete. A write that is cut
    // short leaves the file as it was.
    private static bool WriteFileSafely(string filePath, System.Action<Stream> write)
    {
        string unfinishedFilePath = filePath + ".tmp";

        try
        {
            using (var unfinishedFile = new FileStream(unfinishedFilePath, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, 1 << 16))
            {
                write(unfinishedFile);
                unfinishedFile.Flush(true);
            }

            File.Move(unfinishedFilePath, filePath, true);
            return true;
        }

        catch (System.Exception exception) when (exception is IOException || exception is System.UnauthorizedAccessException)
        {
            GD.PrintErr($"Failed to write {filePath}: {exception.Message}");

            try { File.Delete(unfinishedFilePath); } catch (System.Exception) { }

            return false;
        }
    }

    private static bool IsIndentedJsonFile(string filePath)
    {
        using var fileHandle = FileAccess.Open(filePath, FileAccess.ModeFlags.Read);

        if (fileHandle == null || fileHandle.GetLength() < 2)
        {
            return false;
        }

        byte[] leadingBytes = fileHandle.GetBuffer(System.Math.Min(16, (long)fileHandle.GetLength()));
        return System.Array.IndexOf(leadingBytes, (byte)'\n') >= 0;
    }

    private T ReadJsonFromFile<T>(string filePath, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo) where T : class
    {
        if (!FileAccess.FileExists(filePath))
        {
            return null;
        }

        byte[] fileJsonBytes = FileAccess.GetFileAsBytes(filePath);

        if (fileJsonBytes == null || fileJsonBytes.Length == 0)
        {
            GD.PrintErr($"Failed to read file: {filePath}");
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(fileJsonBytes, typeInfo);
        }

        // A file that was cut short or damaged counts as missing, and is read from the server again.
        catch (JsonException exception)
        {
            GD.PrintErr($"{filePath} can't be read and will be rebuilt: {exception.Message}");
            return null;
        }
    }
}
