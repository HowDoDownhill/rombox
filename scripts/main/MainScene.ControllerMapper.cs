using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class MainScene
{
    private bool isMappingController;

    // "Map a Controller" in the settings.
    public async void OnMapControllerPressed()
    {
        if (isMappingController)
        {
            return;
        }

        isMappingController = true;

        try
        {
            await ChooseControllerToMapAsync();
        }

        finally
        {
            isMappingController = false;
        }
    }

    private async Task ChooseControllerToMapAsync()
    {
        List<RawJoystick> connected = JoystickReader.List(appInstance.configManager.EmulatorsPath);

        if (connected == null)
        {
            feed.Post("Map a Controller", OperatingSystem.IsLinux() ? "This needs SDL3. Install your system's SDL3 package." : "GillCube can't read controllers on this computer.", MessageKind.Problem);
            return;
        }

        List<RawJoystick> own = connected.Where(joystick => !joystick.IsSteamVirtual && !joystick.IsXInput && !joystick.IsHandledBySteam)
            .GroupBy(joystick => joystick.Guid).Select(same => same.First()).ToList();

        if (own.Count == 0)
        {
            bool isSteam = connected.Any(joystick => joystick.IsSteamVirtual || joystick.IsHandledBySteam);
            feed.Post(connected.Count == 0 ? "No controller is connected."
                : isSteam ? "Steam Input is handling your controller. Turn it off for this controller in Steam to map it here."
                : "Xbox controllers don't need a mapping.");
            return;
        }

        int which = own.Count == 1 ? 0 : await overlays.ChooseAsync("Which Controller?", own.Select(joystick => joystick.Name).ToList());

        if (which >= 0)
        {
            await MapControllerAsync(own[which]);
        }
    }

    private async Task MapControllerAsync(RawJoystick joystick)
    {
        var choices = new List<string> { "Controller", "Guitar" };

        if (ControllerMappings.Has(joystick.Guid))
        {
            choices.Add("Remove Mapping");
        }

        int kind = await overlays.ChooseAsync($"Map {joystick.Name}", choices);

        if (kind == 2)
        {
            ControllerMappings.Remove(joystick.Guid);
            feed.Post(joystick.Name, "Mapping removed", MessageKind.Done);
        }

        else if (kind >= 0)
        {
            await MapAsync(joystick, kind == 1 ? ButtonMapper.Guitar : ButtonMapper.Gamepad, () => JoystickReader.Open(appInstance.configManager.EmulatorsPath, joystick));
        }
    }

    private async Task MapAsync(RawJoystick joystick, MapperStep[] steps, System.Func<JoystickReader> open)
    {
        bool isKnown = ControllerMappings.IsKnownToGodot(joystick.Guid);

        while (true)
        {
            ButtonMapper mapper;
            ControllerMappings.ShowUnmapped(joystick.Guid);

            using (JoystickReader reader = open())
            {
                if (reader == null)
                {
                    ControllerMappings.StopTrying(joystick.Guid);
                    feed.Post(joystick.Name, "GillCube can't read this controller", MessageKind.Problem);
                    return;
                }

                var overlay = new ControllerMapperOverlay(reader, joystick, steps);
                overlays.Open(overlay);
                mapper = await overlay.Result;
            }

            if (mapper == null || !mapper.HasAny)
            {
                ControllerMappings.StopTrying(joystick.Guid);
                return;
            }

            string line = mapper.MappingLine(joystick.Guid, joystick.Name);
            string menuBindings = isKnown ? mapper.MenuBindings : null;
            GD.Print($"[Mapper] made: {line}{(isKnown ? $" menus: {menuBindings}" : "")}");
            ControllerMappings.Try(joystick.Guid, line, menuBindings);
            int answer = await overlays.ChooseAsync("Use This Mapping?", new List<string> { "Save", "Start Over", "Cancel" });

            if (answer == 0)
            {
                ControllerMappings.Save(joystick.Guid, line, menuBindings);
                feed.Post(joystick.Name, "Mapping saved", MessageKind.Done);
                return;
            }

            ControllerMappings.StopTrying(joystick.Guid);

            if (answer != 1)
            {
                return;
            }
        }
    }

    // ---- A controller GillCube doesn't know ----

    private void WatchForUnknownControllers()
    {
        Input.JoyConnectionChanged += OnControllerPluggedIn;
        TreeExiting += () => Input.JoyConnectionChanged -= OnControllerPluggedIn;

        foreach (int device in Input.GetConnectedJoypads())
        {
            OfferToMap(device);
        }
    }

    private void OnControllerPluggedIn(long device, bool connected)
    {
        if (connected)
        {
            ControllerMappings.OnConnected((int)device);
            OfferToMap((int)device);
        }
    }

    private async void OfferToMap(int device)
    {
        string guid = Input.GetJoyGuid(device);

        if (OS.HasFeature("android") || Input.IsJoyKnown(device) || ControllerMappings.Has(guid) || ControllerMappings.WasAsked(guid))
        {
            return;
        }

        // Other questions and the first look at the library come first.
        await ToSignal(GetTree().CreateTimer(2.0), SceneTreeTimer.SignalName.Timeout);

        if (!IsInsideTree() || isMappingController || overlays.HasOverlay || !IsGameListInFront || appInstance.emulatorManager.HasActiveSession
            || ControllerMappings.WasAsked(guid) || !Input.GetConnectedJoypads().Contains(device))
        {
            return;
        }

        isMappingController = true;

        try
        {
            ControllerMappings.RememberAsked(guid);

            if (await overlays.ChooseAsync("Map This Controller?", new List<string> { "Map It", "Not Now" }, $"GillCube doesn't know the buttons of {Input.GetJoyName(device)}.") != 0)
            {
                return;
            }

            RawJoystick joystick = JoystickReader.List(appInstance.configManager.EmulatorsPath)?.FirstOrDefault(candidate => ControllerMappings.PlainGuid(candidate.Guid) == ControllerMappings.PlainGuid(guid));

            if (joystick == null)
            {
                feed.Post(Input.GetJoyName(device), "GillCube can't read this controller", MessageKind.Problem);
                return;
            }

            await MapControllerAsync(joystick);
        }

        finally
        {
            isMappingController = false;
        }
    }

    // ---- For tests ----

    // --ui-capture-map=<guitar|gamepad> maps a pretend controller. --ui-capture-map-inputs=b0,b1,h0.1,skip,...
    // is what it presses for each step, and =stop leaves the screen open there for the picture.
    private async Task MapPretendControllerAsync()
    {
        bool isGuitar = CaptureArgument("--ui-capture-map=") == "guitar";
        MapperStep[] steps = isGuitar ? ButtonMapper.Guitar : ButtonMapper.Gamepad;
        var rests = (CaptureArgument("--ui-capture-map-rests=") ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries).Select(short.Parse).ToList();
        (JoystickReader reader, RawJoystick joystick) = JoystickReader.OpenPretend(appInstance.configManager.EmulatorsPath, "Pretend, Guitar", 6, 16, 1);

        if (reader == null)
        {
            return;
        }

        short RestOf(string input) => input[^2] == 'a' && input[^1] - '0' < rests.Count ? rests[input[^1] - '0'] : (short)0;

        for (int axis = 0; axis < rests.Count; axis++)
        {
            reader.Pretend($"+a{axis}", false, rests[axis]);
        }

        Task mapping = MapAsync(joystick, steps, () => reader);
        ButtonMapper first = (overlays.Top as ControllerMapperOverlay)?.Mapper;

        for (int axis = 0; axis < rests.Count; axis++)
        {
            first?.SeeMenuAxis(axis, rests[axis] / 32768f);
        }

        var pressed = new List<string>();

        async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

        await Wait(1.6);

        foreach (string input in (CaptureArgument("--ui-capture-map-inputs=") ?? "").Split(','))
        {
            if (input == "stop")
            {
                return;
            }

            bool skips = input.StartsWith("skip");
            string name = skips ? "b15" : input;
            reader.Pretend(name, true);
            ButtonMapper shown = (overlays.Top as ControllerMapperOverlay)?.Mapper;

            // The menus' side of the press, as Godot would tell it.
            if (name[0] == 'b') { shown?.SeeMenuButton(int.Parse(name.Substring(1))); }
            else if (name[0] != 'h') { shown?.SeeMenuAxis(name[^1] - '0', name[0] == '+' ? 1 : -1); }

            await Wait(skips ? 1.4 : 0.2);
            reader.Pretend(name, false, RestOf(name));
            if (name[0] is '+' or '-') { shown?.SeeMenuAxis(name[^1] - '0', RestOf(name) / 32768f); }
            await Wait(0.75);

            if (!skips)
            {
                pressed.Add(input);
            }
        }

        GD.Print($"[Mapper] for the menus: {first?.MenuBindings}");
        await PressCaptureSteps();
        await mapping;

        // A game's view of the same presses.
        string line = ControllerMappings.LineFor(joystick.Guid);
        (JoystickReader game, _) = JoystickReader.OpenPretend(appInstance.configManager.EmulatorsPath, "Pretend, Guitar", 6, 16, 1);
        GD.Print($"[Mapper] saved: {line ?? "nothing"}");

        foreach (string input in line == null ? new List<string>() : pressed)
        {
            for (int axis = 0; axis < rests.Count; axis++) { game.Pretend($"+a{axis}", false, rests[axis]); }
            game.Pretend(input, true);
            GD.Print($"[Mapper] pressing {input}, a game sees {game.SeenByGame(line)}");
            game.Pretend(input, false, RestOf(input));
        }

        game.Dispose();
    }
}
