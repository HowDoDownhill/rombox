using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

// One setting of a built game, such as its resolution, as its result file (recomp.json) lists it.
public class RecompSetting
{
    public string Id { get; set; }
    public string Name { get; set; }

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

// The settings list of a result file, and the player's picks, which RomBox keeps in
// recomp-settings.json beside it so that a new build leaves them alone.
public static class RecompSettings
{
    public const string PicksFileName = "recomp-settings.json";
    private const int MostNumbers = 60;

    // Reads the list. An entry RomBox can't use is left out: the game then has its own way.
    // inside gives the full path of a path in the file, or null when it leaves the recomp's folder.
    public static List<RecompSetting> Read(JsonArray list, Func<string, string> inside)
    {
        var settings = new List<RecompSetting>();

        foreach (JsonObject node in (list ?? new JsonArray()).OfType<JsonObject>())
        {
            var setting = new RecompSetting { Id = Text(node["id"]), Default = Text(node["default"]), SendDefault = Text(node["send_default"]) == "true" };
            setting.Name = Text(node["name"]) ?? setting.Id;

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

    // The player's picks by setting id. Empty when there are none, or the file can't be read.
    public static Dictionary<string, string> ReadPicks(string folder)
    {
        var picks = new Dictionary<string, string>();

        try
        {
            string path = Path.Combine(folder, PicksFileName);

            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path))?["values"] is JsonObject values)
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
        Dictionary<string, string> picks = ReadPicks(folder);

        if (value == null)
        {
            picks.Remove(setting.Id);
        }

        else
        {
            picks[setting.Id] = value;
        }

        var values = new JsonObject();

        foreach (var pick in picks)
        {
            values[pick.Key] = pick.Value == "true" || pick.Value == "false" ? JsonValue.Create(pick.Value == "true") : JsonValue.Create(pick.Value);
        }

        try
        {
            File.WriteAllText(Path.Combine(folder, PicksFileName), new JsonObject { ["schema_version"] = 1, ["values"] = values }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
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
