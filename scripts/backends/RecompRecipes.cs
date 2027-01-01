using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

// GillCube's own setup for recomps, downloaded from gh-pages beside the catalog. Nothing about a
// recomp's setup ships with the app: a fix reaches players within the hour, with no release.
//
// The file holds families (setup shared by every recomp built on one runtime) and recipes (one
// recomp's own setup). A recomp's setup is its family's, then its own manifest from the catalog
// over that, then its recipe over both. Objects merge key by key; anything else replaces, and a
// null removes what the layers below said.
public static class RecompRecipes
{
    private const string RecipesUrl = "https://howdodownhill.github.io/rombox/recomps/recipes.json";
    private const string RecipesFileName = "recipes.json";

    // The recipe format this GillCube reads. A file of another format is ignored, and recomps fall
    // back to their manifests, so a newer format never breaks an older app.
    public const int SupportedFormat = 1;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);

    // Keys of a recipe that describe the recipe itself and are not part of the setup.
    private static readonly HashSet<string> RecipeOnlyKeys = new HashSet<string> { "family", "vars", "hide", "accepted_dumps", "notes", "rating", "rating_note" };

    private static string loadedStamp;
    private static volatile Dictionary<string, JsonObject> families = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
    private static volatile Dictionary<string, JsonObject> recipes = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);

    public static string RecipesPath(ConfigManager configManager) => Path.Combine(RecompCatalog.CatalogDirectory(configManager), RecipesFileName);

    public static bool HasRecipe(string recompId) => recompId != null && recipes.ContainsKey(recompId);

    // Downloads the recipes when the copy on disk is older than an hour. Returns true when a
    // different set of recipes was read.
    public static async Task<bool> RefreshAsync(ConfigManager configManager, HttpClient httpClient, bool force)
    {
        CachedDownload.Outcome outcome = await CachedDownload.RefreshAsync(
            httpClient, RecipesUrl, RecipesPath(configManager), RefreshInterval, force,
            downloadedPath =>
            {
                JsonNode root = JsonNode.Parse(File.ReadAllText(downloadedPath));

                if (root is not JsonObject)
                {
                    throw new InvalidDataException("the download is not a recipe file");
                }
            },
            "[Recomps]");

        if (outcome == CachedDownload.Outcome.Replaced)
        {
            Godot.GD.Print("[Recomps] downloaded new recomp recipes.");
        }

        return LoadFromDisk(configManager);
    }

    // Reads the copy on disk if it changed since it was last read. Safe to call often.
    public static bool LoadFromDisk(ConfigManager configManager)
    {
        string recipesPath = RecipesPath(configManager);

        if (!File.Exists(recipesPath))
        {
            return false;
        }

        string stamp = $"{File.GetLastWriteTimeUtc(recipesPath).Ticks}|{new FileInfo(recipesPath).Length}{ServerRecomps.Stamp(configManager)}";

        if (stamp == loadedStamp)
        {
            return false;
        }

        loadedStamp = stamp;

        try
        {
            if (JsonNode.Parse(File.ReadAllText(recipesPath)) is not JsonObject root)
            {
                return false;
            }

            int format = root["format"] is JsonValue formatValue && formatValue.TryGetValue(out int number) ? number : 0;

            if (format != SupportedFormat)
            {
                Godot.GD.PrintErr($"[Recomps] the recipes are format {format}; this GillCube reads format {SupportedFormat}. Recomps use their own manifests until GillCube is updated.");
                families = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
                recipes = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
                return true;
            }

            Dictionary<string, JsonObject> readFamilies = ReadObjects(root["families"]);
            Dictionary<string, JsonObject> readRecipes = ReadObjects(root["recomps"]);
            AddServerRecipes(configManager, readFamilies, readRecipes);
            families = readFamilies;
            recipes = readRecipes;
            Godot.GD.Print($"[Recomps] read {recipes.Count} recipe(s) in {families.Count} famil{(families.Count == 1 ? "y" : "ies")}.");
            return true;
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Recomps] could not read the recomp recipes: {exception.Message}");
            return false;
        }
    }

    // The setup of the server's own recomps, over the public one of the same id.
    private static void AddServerRecipes(ConfigManager configManager, Dictionary<string, JsonObject> readFamilies, Dictionary<string, JsonObject> readRecipes)
    {
        string text = ServerRecomps.ReadText(configManager);

        if (text == null)
        {
            return;
        }

        try
        {
            JsonNode serverRoot = JsonNode.Parse(text);

            foreach (var (name, family) in ReadObjects(serverRoot["families"]))
            {
                readFamilies[name] = family;
            }

            foreach (var (name, recipe) in ReadObjects(serverRoot["recomps"]))
            {
                readRecipes[name] = recipe;
            }
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Recomps] could not read the setup of the server's recomps: {exception.Message}");
        }
    }

    private static Dictionary<string, JsonObject> ReadObjects(JsonNode node)
    {
        var objects = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);

        if (node is JsonObject container)
        {
            foreach (var (name, value) in container)
            {
                if (value is JsonObject entry)
                {
                    objects[name] = entry;
                }
            }
        }

        return objects;
    }

    // Why GillCube leaves this recomp out, when its recipe says to. Null for every other recomp.
    public static string HiddenReason(string recompId)
    {
        return recompId != null && recipes.TryGetValue(recompId, out JsonObject recipe) && recipe["hide"] is JsonValue hide && hide.TryGetValue(out string reason) && !string.IsNullOrEmpty(reason)
            ? reason
            : null;
    }

    // How the recomp starts with GillCube's setup, from its recipe: gold (Play goes straight into the
    // game), silver (through its own launcher or menu, all of it with a controller) or bronze (it
    // needs a mouse or keyboard). Null until someone has rated it.
    public static string Rating(string recompId)
    {
        string rating = recompId != null && recipes.TryGetValue(recompId, out JsonObject recipe) && recipe["rating"] is JsonValue value && value.TryGetValue(out string text) ? text : null;
        return rating == "gold" || rating == "silver" || rating == "bronze" ? rating : null;
    }

    // Whether setting the recomp up takes a mouse and keyboard: yes for a bronze recipe or a download
    // that is an installer, no for gold and silver, null while nobody has tried it.
    public static bool? NeedsMouseAndKeyboard(string recompId, bool downloadIsInstaller = false)
    {
        if (downloadIsInstaller) return true;

        return Rating(recompId) switch { "gold" => false, "silver" => false, "bronze" => true, _ => null };
    }

    // The recomp's name with what setting it up takes after it, for lists.
    public static string NameWithSetup(string recompId, string name, bool downloadIsInstaller = false)
    {
        return NeedsMouseAndKeyboard(recompId, downloadIsInstaller) switch
        {
            false => $"{name} · Works with a controller",
            true => $"{name} · Needs a mouse and keyboard to set up",
            null => name
        };
    }

    // Controller recomps first (straight into the game before its own menu), then recomps nobody
    // has tried yet, then those that need a mouse and keyboard.
    public static int RatingOrder(string recompId, bool downloadIsInstaller = false)
    {
        if (downloadIsInstaller) return 3;

        return Rating(recompId) switch { "gold" => 0, "silver" => 1, "bronze" => 3, _ => 2 };
    }

    // The copies of the game the recipe says the recomp accepts, or null when it doesn't say.
    public static List<RecompAcceptedDump> AcceptedDumps(string recompId)
    {
        if (recompId == null || !recipes.TryGetValue(recompId, out JsonObject recipe) || recipe["accepted_dumps"] is not JsonArray dumps)
        {
            return null;
        }

        var accepted = new List<RecompAcceptedDump>();

        foreach (JsonNode dump in dumps)
        {
            string checksum = CatalogRecomp.NormaliseCrc32(dump?["crc32"]?.GetValue<string>());

            if (checksum != null)
            {
                accepted.Add(new RecompAcceptedDump
                {
                    Name = dump["name"]?.GetValue<string>(),
                    Crc32 = checksum,
                    SizeBytes = dump["size"] is JsonValue size && size.TryGetValue(out long bytes) ? bytes : 0
                });
            }
        }

        return accepted;
    }

    // The recomp's whole setup: family, then manifest, then recipe. vars holds the values the
    // family and recipe give for their own placeholders, such as {game_id}.
    public static JsonObject Resolve(CatalogRecomp entry, out Dictionary<string, string> vars)
    {
        vars = new Dictionary<string, string>(StringComparer.Ordinal);
        var setup = new JsonObject();
        string recompId = entry?.Id;

        recipes.TryGetValue(recompId ?? "", out JsonObject recipe);
        string familyName = recipe?["family"] is JsonValue familyValue && familyValue.TryGetValue(out string name) ? name : null;

        if (familyName != null && families.TryGetValue(familyName, out JsonObject family))
        {
            AddVars(vars, family["vars"]);
            MergeInto(setup, family, RecipeOnlyKeys);
        }

        if (entry?.HasManifest == true)
        {
            try
            {
                if (JsonNode.Parse(entry.ManifestJson) is JsonObject manifest)
                {
                    MergeInto(setup, manifest, null);
                }
            }

            catch (JsonException) { }
        }

        if (recipe != null)
        {
            AddVars(vars, recipe["vars"]);
            MergeInto(setup, recipe, RecipeOnlyKeys);
        }

        return setup;
    }

    private static void AddVars(Dictionary<string, string> vars, JsonNode node)
    {
        if (node is not JsonObject container)
        {
            return;
        }

        foreach (var (name, value) in container)
        {
            if (value is JsonValue text && text.TryGetValue(out string stringValue))
            {
                vars[name] = stringValue;
            }
        }
    }

    public static void MergeInto(JsonObject target, JsonObject layer, HashSet<string> skippedKeys)
    {
        foreach (var (key, value) in layer.ToList())
        {
            if (skippedKeys?.Contains(key) == true)
            {
                continue;
            }

            if (value == null)
            {
                target.Remove(key);
                continue;
            }

            if (value is JsonObject layerObject && target[key] is JsonObject targetObject)
            {
                MergeInto(targetObject, layerObject, null);
                continue;
            }

            target[key] = value.DeepClone();
        }
    }
}
