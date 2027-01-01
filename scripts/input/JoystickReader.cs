using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

public class RawJoystick
{
    public uint Id;
    public string Name;
    public string Guid;
    public ushort Vendor;
    public ushort Product;

    // Windows gives an Xbox controller its layout itself, and games read it that way.
    public bool IsXInput => Guid.Length == 32 && Guid.Substring(28, 2) == "78";
    public bool IsSteamVirtual => Vendor == 0x28DE && Product == 0x11FF;

    // Steam tells the programs it starts which controllers it handles for them.
    public bool IsHandledBySteam => (System.Environment.GetEnvironmentVariable("SDL_GAMECONTROLLER_IGNORE_DEVICES") ?? "")
        .Contains($"0x{Vendor:x4}/0x{Product:x4}", StringComparison.OrdinalIgnoreCase);
}

// A controller as it is, before any mapping. Godot applies the mappings built into its own SDL and
// hides the raw buttons, so this loads a second SDL. Both can run in one program.
public sealed class JoystickReader : IDisposable
{
    private const string Library = "SDL3";
    private const uint JoystickAndGamepad = 0x200 | 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SdlGuid
    {
        public ulong Low;
        public ulong High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VirtualJoystick
    {
        public uint Version;
        public ushort Type, Padding, Vendor, Product, Axes, Buttons, Balls, Hats, Touchpads, Sensors, Padding2, Padding3;
        public uint ButtonMask, AxisMask;
        public IntPtr Name, TouchpadList, SensorList, UserData, Update, SetPlayerIndex, Rumble, RumbleTriggers, SetLed, SendEffect, SetSensorsEnabled, Cleanup;
    }

    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_Init(uint flags);
    [DllImport(Library)] private static extern void SDL_QuitSubSystem(uint flags);
    [DllImport(Library)] private static extern IntPtr SDL_GetError();
    [DllImport(Library)] private static extern void SDL_free(IntPtr memory);
    [DllImport(Library)] private static extern void SDL_UpdateJoysticks();
    [DllImport(Library)] private static extern IntPtr SDL_GetJoysticks(out int count);
    [DllImport(Library)] private static extern IntPtr SDL_GetJoystickNameForID(uint id);
    [DllImport(Library)] private static extern SdlGuid SDL_GetJoystickGUIDForID(uint id);
    [DllImport(Library)] private static extern ushort SDL_GetJoystickVendorForID(uint id);
    [DllImport(Library)] private static extern ushort SDL_GetJoystickProductForID(uint id);
    [DllImport(Library)] private static extern IntPtr SDL_OpenJoystick(uint id);
    [DllImport(Library)] private static extern void SDL_CloseJoystick(IntPtr joystick);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_JoystickConnected(IntPtr joystick);
    [DllImport(Library)] private static extern int SDL_GetNumJoystickAxes(IntPtr joystick);
    [DllImport(Library)] private static extern int SDL_GetNumJoystickButtons(IntPtr joystick);
    [DllImport(Library)] private static extern int SDL_GetNumJoystickHats(IntPtr joystick);
    [DllImport(Library)] private static extern short SDL_GetJoystickAxis(IntPtr joystick, int axis);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GetJoystickButton(IntPtr joystick, int button);
    [DllImport(Library)] private static extern byte SDL_GetJoystickHat(IntPtr joystick, int hat);

    // For tests, which have no controller of their own.
    [DllImport(Library)] private static extern uint SDL_AttachVirtualJoystick(ref VirtualJoystick description);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetJoystickVirtualAxis(IntPtr joystick, int axis, short value);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetJoystickVirtualButton(IntPtr joystick, int button, [MarshalAs(UnmanagedType.I1)] bool down);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetJoystickVirtualHat(IntPtr joystick, int hat, byte value);
    [DllImport(Library)] private static extern int SDL_AddGamepadMapping([MarshalAs(UnmanagedType.LPUTF8Str)] string mapping);
    [DllImport(Library)] private static extern IntPtr SDL_OpenGamepad(uint id);
    [DllImport(Library)] private static extern void SDL_CloseGamepad(IntPtr gamepad);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GetGamepadButton(IntPtr gamepad, int button);
    [DllImport(Library)] private static extern short SDL_GetGamepadAxis(IntPtr gamepad, int axis);

    private static bool isResolverSet;
    private static string emulatorsFolder;
    private IntPtr joystick;
    private readonly uint chosenId;

    public short[] Axes { get; private set; }
    public bool[] Buttons { get; private set; }
    public byte[] Hats { get; private set; }

    private static IntPtr LoadLibrary(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Library)
        {
            return IntPtr.Zero;
        }

        var places = new List<string> { Library, "libSDL3.so.0" };

        // An emulator's own copy, for a GillCube without one.
        if (OperatingSystem.IsWindows() && Directory.Exists(emulatorsFolder))
        {
            places.AddRange(Directory.EnumerateFiles(emulatorsFolder, "SDL3.dll", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true }));
        }

        foreach (string place in places)
        {
            if (NativeLibrary.TryLoad(place, assembly, searchPath, out IntPtr handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    // Starts reading. Null when this computer has no SDL to read with.
    private static bool Start(string emulatorsPath)
    {
        emulatorsFolder = emulatorsPath;

        if (!isResolverSet)
        {
            NativeLibrary.SetDllImportResolver(typeof(JoystickReader).Assembly, LoadLibrary);
            isResolverSet = true;
        }

        try
        {
            SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");

            // Raw input belongs to one reader per program, and Godot's SDL is already using it.
            SDL_SetHint("SDL_JOYSTICK_RAWINPUT", "0");

            if (SDL_Init(JoystickAndGamepad))
            {
                return true;
            }

            GD.PrintErr($"[Mapper] SDL didn't start: {Text(SDL_GetError())}");
        }

        catch (Exception exception) when (exception is DllNotFoundException || exception is EntryPointNotFoundException || exception is BadImageFormatException)
        {
            GD.PrintErr($"[Mapper] no SDL to read controllers with: {exception.Message}");
        }

        return false;
    }

    // Every controller connected now, or null when they can't be read.
    public static List<RawJoystick> List(string emulatorsPath)
    {
        if (!Start(emulatorsPath))
        {
            return null;
        }

        try
        {
            SDL_UpdateJoysticks();
            IntPtr ids = SDL_GetJoysticks(out int count);
            var found = new List<RawJoystick>();

            for (int index = 0; index < count; index++)
            {
                found.Add(Describe((uint)Marshal.ReadInt32(ids, index * 4)));
            }

            SDL_free(ids);
            return found;
        }

        finally
        {
            SDL_QuitSubSystem(JoystickAndGamepad);
        }
    }

    private static RawJoystick Describe(uint id)
    {
        SdlGuid guid = SDL_GetJoystickGUIDForID(id);
        byte[] bytes = BitConverter.GetBytes(guid.Low).Concat(BitConverter.GetBytes(guid.High)).ToArray();

        return new RawJoystick
        {
            Id = id,
            Name = Text(SDL_GetJoystickNameForID(id)) ?? "Controller",
            Guid = Convert.ToHexString(bytes).ToLowerInvariant(),
            Vendor = SDL_GetJoystickVendorForID(id),
            Product = SDL_GetJoystickProductForID(id)
        };
    }

    private static string Text(IntPtr text) => Marshal.PtrToStringUTF8(text);

    private JoystickReader(uint id)
    {
        chosenId = id;
        joystick = SDL_OpenJoystick(id);
        Axes = new short[Math.Max(0, SDL_GetNumJoystickAxes(joystick))];
        Buttons = new bool[Math.Max(0, SDL_GetNumJoystickButtons(joystick))];
        Hats = new byte[Math.Max(0, SDL_GetNumJoystickHats(joystick))];
    }

    // Ids change with every start of SDL, so the controller is looked up again by its GUID.
    public static JoystickReader Open(string emulatorsPath, RawJoystick wanted)
    {
        if (!Start(emulatorsPath))
        {
            return null;
        }

        SDL_UpdateJoysticks();
        IntPtr ids = SDL_GetJoysticks(out int count);
        uint id = Enumerable.Range(0, count).Select(index => (uint)Marshal.ReadInt32(ids, index * 4)).FirstOrDefault(candidate => Describe(candidate).Guid == wanted.Guid);
        SDL_free(ids);

        if (id != 0)
        {
            var reader = new JoystickReader(id);

            if (reader.joystick != IntPtr.Zero)
            {
                return reader;
            }
        }

        SDL_QuitSubSystem(JoystickAndGamepad);
        return null;
    }

    // Reads what is pressed now. False once the controller is gone.
    public bool Read()
    {
        SDL_UpdateJoysticks();

        if (joystick == IntPtr.Zero || !SDL_JoystickConnected(joystick))
        {
            return false;
        }

        for (int index = 0; index < Axes.Length; index++) { Axes[index] = SDL_GetJoystickAxis(joystick, index); }
        for (int index = 0; index < Buttons.Length; index++) { Buttons[index] = SDL_GetJoystickButton(joystick, index); }
        for (int index = 0; index < Hats.Length; index++) { Hats[index] = SDL_GetJoystickHat(joystick, index); }
        return true;
    }

    public void Dispose()
    {
        if (joystick != IntPtr.Zero)
        {
            SDL_CloseJoystick(joystick);
            joystick = IntPtr.Zero;
            SDL_QuitSubSystem(JoystickAndGamepad);
        }
    }

    // ---- For tests ----

    public static (JoystickReader Reader, RawJoystick Joystick) OpenPretend(string emulatorsPath, string name, int axes, int buttons, int hats)
    {
        if (!Start(emulatorsPath))
        {
            return (null, null);
        }

        var description = new VirtualJoystick
        {
            Version = (uint)Marshal.SizeOf<VirtualJoystick>(), Vendor = 0x056E, Product = 0x2007,
            Axes = (ushort)axes, Buttons = (ushort)buttons, Hats = (ushort)hats, Name = Marshal.StringToCoTaskMemUTF8(name)
        };
        uint id = SDL_AttachVirtualJoystick(ref description);

        if (id == 0)
        {
            GD.PrintErr($"[Mapper] no pretend controller: {Text(SDL_GetError())}");
            return (null, null);
        }

        return (new JoystickReader(id), Describe(id));
    }

    // Sets an input written as in a mapping: b3, h0.4, +a2 or -a2.
    public void Pretend(string input, bool pressed, short rest = 0)
    {
        if (input[0] == 'b') { SDL_SetJoystickVirtualButton(joystick, int.Parse(input.Substring(1)), pressed); }
        else if (input[0] == 'h') { SDL_SetJoystickVirtualHat(joystick, input[1] - '0', pressed ? byte.Parse(input.Substring(3)) : (byte)0); }
        else { SDL_SetJoystickVirtualAxis(joystick, int.Parse(input.Substring(2)), pressed ? (input[0] == '+' ? short.MaxValue : short.MinValue) : rest); }
    }

    // What a game that uses this mapping sees: the pressed buttons and moved axes, by SDL's numbers.
    public string SeenByGame(string mapping)
    {
        SDL_AddGamepadMapping(mapping);
        IntPtr gamepad = SDL_OpenGamepad(chosenId);
        SDL_UpdateJoysticks();
        var seen = new List<string>();

        for (int button = 0; button < 15; button++) { if (SDL_GetGamepadButton(gamepad, button)) { seen.Add($"button {button}"); } }
        for (int axis = 0; axis < 6; axis++) { if (Math.Abs((int)SDL_GetGamepadAxis(gamepad, axis)) > 16000) { seen.Add($"axis {axis} {SDL_GetGamepadAxis(gamepad, axis)}"); } }

        SDL_CloseGamepad(gamepad);
        return seen.Count == 0 ? "nothing" : string.Join(", ", seen);
    }
}
