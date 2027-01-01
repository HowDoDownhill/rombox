using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

// The mappings the player made, one SDL line per controller model, in a file of SDL's own format.
public static class ControllerMappings
{
    private const string FileName = "controller_mappings.txt";
    private const string GameVariable = "SDL_GAMECONTROLLERCONFIG";
    private const string AskedPrefix = "# asked ";
    private const string MenusPrefix = "# menus ";

    private static string filePath;
    private static List<string> lines = new List<string>();

    // Controllers Godot only knows because of a line from here.
    private static readonly HashSet<string> added = new HashSet<string>();

    public static void Load(string folder)
    {
        filePath = Path.Combine(folder, FileName);

        try
        {
            lines = File.Exists(filePath) ? File.ReadAllLines(filePath).Where(line => !string.IsNullOrWhiteSpace(line)).ToList() : new List<string>();
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            GD.PrintErr($"[Mapper] the controller mappings couldn't be read: {exception.Message}");
        }

        foreach (int device in Input.GetConnectedJoypads())
        {
            ApplyTo(device);
        }
    }

    // SDL puts a checksum of the name into a GUID. Without it the line fits every version of SDL.
    public static string PlainGuid(string guid) => guid is { Length: 32 } ? guid.Substring(0, 4) + "0000" + guid.Substring(8) : guid ?? "";

    private static bool IsFor(string line, string guid) => !line.StartsWith('#') && line.StartsWith(PlainGuid(guid) + ",", StringComparison.OrdinalIgnoreCase);

    public static bool Has(string guid) => lines.Any(line => IsFor(line, guid));

    public static string LineFor(string guid) => lines.FirstOrDefault(line => IsFor(line, guid));

    // The player is asked about an unknown controller once per model.
    public static bool WasAsked(string guid) => lines.Contains(AskedPrefix + PlainGuid(guid));

    public static void RememberAsked(string guid)
    {
        lines.Add(AskedPrefix + PlainGuid(guid));
        Write();
    }

    private static bool IsMenusFor(string line, string guid) => line.StartsWith($"{MenusPrefix}{PlainGuid(guid)} ", StringComparison.OrdinalIgnoreCase);

    // menuBindings is null for a controller Godot has no mapping for. The menus then use the line itself.
    public static void Save(string guid, string line, string menuBindings)
    {
        lines.RemoveAll(existing => IsFor(existing, guid) || IsMenusFor(existing, guid));
        lines.Add(line);

        if (menuBindings != null)
        {
            lines.Add($"{MenusPrefix}{PlainGuid(guid)} {menuBindings}");
        }

        Write();
        Try(guid, line, menuBindings);
    }

    public static void Remove(string guid)
    {
        lines.RemoveAll(line => IsFor(line, guid) || IsMenusFor(line, guid));
        Write();
        ShowUnmapped(guid);
    }

    private static void Write()
    {
        try
        {
            File.WriteAllLines(filePath, lines);
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            GD.PrintErr($"[Mapper] the controller mappings couldn't be saved: {exception.Message}");
        }
    }

    // ---- GillCube's own menus ----

    public static bool IsKnownToGodot(string guid) =>
        Input.GetConnectedJoypads().Any(device => PlainGuid(Input.GetJoyGuid(device)) == PlainGuid(guid) && Input.IsJoyKnown(device) && !added.Contains(Input.GetJoyGuid(device)));

    private static void ApplyTo(int device)
    {
        string guid = Input.GetJoyGuid(device);

        if (LineFor(guid) is not string line)
        {
            return;
        }

        string menus = lines.FirstOrDefault(candidate => IsMenusFor(candidate, guid));

        // A newer Godot can know a controller it didn't when the mapping was made. Its own mapping stays then.
        if (menus != null || !IsKnownToGodot(guid))
        {
            Use(guid, line, menus?.Substring(MenusPrefix.Length + PlainGuid(guid).Length + 1));
        }
    }

    // Without a button to choose with, the menus keep what they had.
    private static void Use(string connectedGuid, string line, string menuBindings)
    {
        string[] parts = line.Split(',', 3);
        string bindings = menuBindings ?? parts[2];

        if (!bindings.Split(',').Any(binding => binding.StartsWith("a:")))
        {
            return;
        }

        if (menuBindings == null)
        {
            added.Add(connectedGuid);
        }

        Input.RemoveJoyMapping(connectedGuid);
        Input.AddJoyMapping($"{connectedGuid},{parts[1]},{bindings}", true);
    }

    public static void OnConnected(int device) => ApplyTo(device);

    // Uses a mapping in the menus before it is saved, so the player answers the question with it.
    public static void Try(string guid, string line, string menuBindings)
    {
        foreach (string connected in ConnectedGuids(guid))
        {
            Use(connected, line, menuBindings);
        }
    }

    // The controller as Godot has it, for mapping it.
    public static void ShowUnmapped(string guid)
    {
        foreach (string connected in ConnectedGuids(guid))
        {
            Input.RemoveJoyMapping(connected);
        }
    }

    // Back to the saved mapping, if there is one.
    public static void StopTrying(string guid)
    {
        ShowUnmapped(guid);

        foreach (int device in Input.GetConnectedJoypads().Where(device => PlainGuid(Input.GetJoyGuid(device)) == PlainGuid(guid)))
        {
            ApplyTo(device);
        }
    }

    private static List<string> ConnectedGuids(string guid) =>
        Input.GetConnectedJoypads().Select(device => Input.GetJoyGuid(device)).Where(connected => PlainGuid(connected) == PlainGuid(guid)).Distinct().ToList();

    // ---- Games ----

    // True when nothing connected reaches a game that reads only Xbox controllers.
    public static bool OnlyMappedControllersConnected()
    {
        Godot.Collections.Array<int> devices = Input.GetConnectedJoypads();
        return devices.Any(device => Has(Input.GetJoyGuid(device)))
            && !devices.Any(device => Input.GetJoyInfo(device).ContainsKey("xinput_index") || Input.GetJoyInfo(device).ContainsKey("steam_input_index"));
    }

    // A game that reads controllers through SDL takes these at its start. Steam and a port may have
    // lines there of their own, so the player's come after them, where they count.
    public static void ApplyToGame(ProcessStartInfo startInfo)
    {
        List<string> made = lines.Where(line => !line.StartsWith('#')).ToList();

        if (startInfo == null || made.Count == 0)
        {
            return;
        }

        startInfo.Environment.TryGetValue(GameVariable, out string existing);
        startInfo.Environment[GameVariable] = string.Join("\n", new[] { existing?.TrimEnd('\n') }.Where(text => !string.IsNullOrEmpty(text)).Concat(made));
    }
}
