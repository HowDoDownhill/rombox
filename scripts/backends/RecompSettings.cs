using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

// One setting of a built game, such as its resolution, as its result file (recomp.json) lists it.
public class RecompSetting
{
    public string Id { get; set; }
    public string Name { get; set; }

    // The page of the settings menu it belongs on, such as Display.
    public string Group { get; set; }

    // The other setting, and its value, this one needs before it does anything.
    public string NeedsId { get; set; }
    public string NeedsValue { get; set; }

    // The mode whose own list it comes from. The player's pick is then kept for that mode alone.
    public string ModeId { get; set; }

    // The values it can have, with the name the player sees for each.
    public List<(string Value, string Name)> Choices { get; } = new List<(string, string)>();

    // The value it has while the player hasn't picked one. It is passed to the game only with
    // SendDefault; without, the game uses its own setting.
    public string Default { get; set; }
    public bool SendDefault { get; set; }

    // How the value reaches the game: an argument, variables, or a key in a settings file.
    public string Argument { get; set; }
    public Dictionary<string, string> Environment { get; } = new Dictionary<string, string>();
    public string IniFile { get; set; }
    public string IniKey { get; set; }

    // What a yes or no setting passes on in place of true and false.
    public string TrueText { get; set; } = "true";
    public string FalseText { get; set; } = "false";
    public bool IsYesNo { get; set; }

    public string NameOf(string value) => Choices.FirstOrDefault(choice => choice.Value == value).Name ?? value;

    public string TextFor(string value) => !IsYesNo ? value : value == "true" ? TrueText : FalseText;
}

// The settings list of a result file, and the player's picks, which GillCube keeps in
// recomp-settings.json beside it so that a new build leaves them alone.
public static class RecompSettings
{
    public const string PicksFileName = "recomp-settings.json";
    private const int MostNumbers = 60;

    // Reads the list. An entry GillCube can't use is left out: the game then has its own way.
    // inside gives the full path of a path in the file, or null when it leaves the recomp's folder.
    public static List<RecompSetting> Read(JsonArray list, Func<string, string> inside, string modeId = null)
    {
        var settings = new List<RecompSetting>();

        foreach (JsonObject node in (list ?? new JsonArray()).OfType<JsonObject>())
        {
            var setting = new RecompSetting { Id = Text(node["id"]), Default = Text(node["default"]), SendDefault = Text(node["send_default"]) == "true" };
            setting.Name = Text(node["name"]) ?? setting.Id;
            setting.Group = Text(node["group"]);
            setting.ModeId = modeId;

            if (node["needs"] is JsonObject needs && Text(needs["id"]) is string neededId && Text(needs["value"]) is string neededValue)
            {
                setting.NeedsId = neededId;
                setting.NeedsValue = neededValue;
            }

            if (string.IsNullOrEmpty(setting.Id) || !ReadChoices(node, setting) || !ReadApply(node["apply"] as JsonObject, setting, inside))
            {
                continue;
            }

            settings.Add(setting);
        }

        return settings;
    }

    private static bool ReadChoices(JsonObject node, RecompSetting setting)
    {
        switch (Text(node["type"]))
        {
            case "bool":
                setting.IsYesNo = true;
                setting.Choices.Add(("true", "On"));
                setting.Choices.Add(("false", "Off"));
                break;

            case "choice":
                foreach (JsonObject choice in (node["choices"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    if (Text(choice["value"]) is string value)
                    {
                        setting.Choices.Add((value, Text(choice["name"]) ?? value));
                    }
                }

                break;

            case "int":
                if (int.TryParse(Text(node["min"]), out int lowest) && int.TryParse(Text(node["max"]), out int highest) && highest >= lowest && highest - lowest < MostNumbers)
                {
                    setting.Choices.AddRange(Enumerable.Range(lowest, highest - lowest + 1).Select(number => (number.ToString(), number.ToString())));
                }

                break;
        }

        return setting.Choices.Count > 1;
    }

    private static bool ReadApply(JsonObject apply, RecompSetting setting, Func<string, string> inside)
    {
        if (apply == null)
        {
            return false;
        }

        setting.TrueText = Text(apply["true"]) ?? setting.TrueText;
        setting.FalseText = Text(apply["false"]) ?? setting.FalseText;
        setting.Argument = Text(apply["arg"]);

        if (apply["env"] is JsonObject variables)
        {
            foreach (var variable in variables)
            {
                setting.Environment[variable.Key] = Text(variable.Value) ?? "{value}";
            }
        }

        else if (Text(apply["env"]) is string variableName)
        {
            setting.Environment[variableName] = "{value}";
        }

        if (apply["ini"] is JsonObject ini && inside(Text(ini["file"])) is string file && Text(ini["key"]) is string key)
        {
            setting.IniFile = file;
            setting.IniKey = Text(ini["section"]) is string section ? $"{section}/{key}" : key;
        }

        return setting.Argument != null || setting.Environment.Count > 0 || setting.IniFile != null;
    }

    // The player's picks by setting id, for one mode: the picks every mode shares, then that
    // mode's own. Empty when there are none, or the file can't be read.
    public static Dictionary<string, string> ReadPicks(string folder, string modeId = null)
    {
        // A port with no settings of its own has no folder for them.
        if (folder == null)
        {
            return new Dictionary<string, string>();
        }

        var picks = new Dictionary<string, string>();

        try
        {
            string path = Path.Combine(folder, PicksFileName);
            JsonNode root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null;
            var lists = new[] { root?["values"] as JsonObject, modeId == null ? null : (root?["modes"] as JsonObject)?[modeId] as JsonObject };

            foreach (JsonObject values in lists.Where(list => list != null))
            {
                foreach (var value in values)
                {
                    if (Text(value.Value) is string text)
                    {
                        picks[value.Key] = text;
                    }
                }
            }
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is JsonException || exception is InvalidOperationException)
        {
            Godot.GD.PrintErr($"[Recomps] the picked settings in {folder} can't be read: {exception.Message}");
        }

        return picks;
    }

    // Keeps a pick. Null goes back to the game's own setting.
    public static void Pick(string folder, RecompSetting setting, string value)
    {
        string path = Path.Combine(folder, PicksFileName);

        try
        {
            JsonObject root = null;

            try
            {
                root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null;
            }

            catch (JsonException)
            {
                // A file that can't be read is written anew.
            }

            root ??= new JsonObject();
            root["schema_version"] = 1;
            JsonObject values = Section(root, "values");

            if (setting.ModeId != null)
            {
                // A setting from a mode's own list keeps its pick with that mode.
                values = Section(Section(root, "modes"), setting.ModeId);
            }

            if (value == null)
            {
                values.Remove(setting.Id);
            }

            else
            {
                values[setting.Id] = value == "true" || value == "false" ? JsonValue.Create(value == "true") : JsonValue.Create(value);
            }

            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            Godot.GD.PrintErr($"[Recomps] the picked settings in {folder} can't be saved: {exception.Message}");
        }
    }

    // The value to start the game with, or null to leave the setting to the game. A pick the list
    // no longer has counts as none.
    public static string ValueToSend(RecompSetting setting, Dictionary<string, string> picks)
    {
        return picks.TryGetValue(setting.Id, out string pick) && setting.Choices.Any(choice => choice.Value == pick)
            ? pick
            : setting.SendDefault ? setting.Default : null;
    }

    private static JsonObject Section(JsonObject parent, string name)
    {
        if (parent[name] is not JsonObject section)
        {
            section = new JsonObject();
            parent[name] = section;
        }

        return section;
    }

    // The value a setting has now: the player's pick, or what the game's settings file holds, or its
    // default. Null when the game decides, or when its file holds a value the list lacks.
    public static string CurrentValue(RecompSetting setting, Dictionary<string, string> picks)
    {
        if (picks.TryGetValue(setting.Id, out string pick) && setting.Choices.Any(choice => choice.Value == pick))
        {
            return pick;
        }

        if (setting.SendDefault || setting.IniFile == null || ReadFromFile(setting.IniFile, setting.IniKey) is not string written)
        {
            return setting.Default;
        }

        return setting.Choices.FirstOrDefault(choice => SameText(setting.TextFor(choice.Value), written)).Value;
    }

    // The value of a key, given as key or section/key, in an ini or TOML file. Null without the file or the key.
    private static string ReadFromFile(string path, string key)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            int slash = key.LastIndexOf('/');
            string wantedSection = slash < 0 ? "" : key.Substring(0, slash);
            string name = key.Substring(slash + 1);
            string section = "";

            foreach (string line in File.ReadLines(path).Select(line => line.Trim()))
            {
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    section = line.Trim('[', ']').Trim();
                    continue;
                }

                int equals = line.IndexOf('=');

                if (equals > 0 && line[0] != '#' && line[0] != ';' && SameSection(section, wantedSection)
                    && string.Equals(line.Substring(0, equals).Trim().Trim('"'), name, StringComparison.OrdinalIgnoreCase))
                {
                    return WithoutComment(line.Substring(equals + 1).Trim());
                }
            }
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            Godot.GD.PrintErr($"[Recomps] {path} can't be read: {exception.Message}");
        }

        return null;
    }

    private static bool SameSection(string one, string other) => string.Equals(one.Replace('/', '.'), other.Replace('/', '.'), StringComparison.OrdinalIgnoreCase);

    private static string WithoutComment(string value)
    {
        // TOML writes text in either kind of quotes.
        if ((value.StartsWith('"') || value.StartsWith('\'')) && value.IndexOf(value[0], 1) is int end && end > 0)
        {
            return value.Substring(1, end - 1);
        }

        int comment = value.IndexOfAny(new[] { '#', ';' });
        return comment > 0 && char.IsWhiteSpace(value[comment - 1]) ? value.Substring(0, comment).TrimEnd() : value;
    }

    // 60 and 60.0 are the same value, and so are True and true.
    private static bool SameText(string one, string other)
    {
        one = one.Trim().Trim('"');
        return string.Equals(one, other, StringComparison.OrdinalIgnoreCase)
            || (double.TryParse(one, NumberStyles.Float, CultureInfo.InvariantCulture, out double first)
                && double.TryParse(other, NumberStyles.Float, CultureInfo.InvariantCulture, out double second) && first == second);
    }

    // Whether this one waits for another setting, which has another value now. It can be changed when
    // it needs nothing, the list lacks the other one, or the game decides the other one.
    public static bool WaitsFor(RecompSetting setting, List<RecompSetting> settings, Dictionary<string, string> picks)
    {
        RecompSetting other = setting.NeedsId == null ? null : settings.FirstOrDefault(candidate => candidate.Id == setting.NeedsId);
        return other != null && CurrentValue(other, picks) is string value && value != setting.NeedsValue;
    }

    private static readonly string[] GroupOrder = { "Display", "Graphics", "Controls", "Gameplay", "Audio" };
    public const string OtherGroup = "Other";

    public static string GroupOf(RecompSetting setting) => string.IsNullOrWhiteSpace(setting.Group) ? OtherGroup : setting.Group.Trim();

    // The pages of the settings menu: the usual ones in their usual order, then any others as the
    // list names them. A list with one page, or without groups, has no pages.
    public static List<string> Groups(List<RecompSetting> settings)
    {
        List<string> named = settings.Select(GroupOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        List<string> groups = GroupOrder.Where(group => named.Contains(group, StringComparer.OrdinalIgnoreCase))
            .Concat(named.Where(group => !GroupOrder.Contains(group, StringComparer.OrdinalIgnoreCase) && group != OtherGroup))
            .Concat(named.Where(group => group == OtherGroup))
            .ToList();
        return groups.Count > 1 ? groups : new List<string>();
    }

    // Puts an argument in place of the one with the same name, or at the end when there is none.
    public static void SetArgument(List<string> arguments, string argument)
    {
        int equals = argument.IndexOf('=');
        int index = equals < 0 ? arguments.IndexOf(argument) : arguments.FindIndex(existing => existing.StartsWith(argument.Substring(0, equals + 1), StringComparison.Ordinal));

        if (index < 0)
        {
            arguments.Add(argument);
        }

        else
        {
            arguments[index] = argument;
        }
    }

    // A text, a number or a yes or no, as text.
    private static string Text(JsonNode node)
    {
        return node is not JsonValue value ? null : value.TryGetValue(out string text) ? text : value.ToJsonString();
    }
}
