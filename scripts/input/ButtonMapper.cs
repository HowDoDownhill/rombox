using System;
using System.Collections.Generic;
using System.Linq;

// One thing the player is asked to press.
public record MapperStep(string Target, string Label, string Icon);

// Turns what the player presses into an SDL mapping line. It is fed the controller's raw state many
// times a second and knows nothing of the screen.
public class ButtonMapper
{
    public static readonly MapperStep[] Gamepad =
    {
        new("a", "Bottom Button", "positional/south"), new("b", "Right Button", "positional/east"),
        new("x", "Left Button", "positional/west"), new("y", "Top Button", "positional/north"),
        new("dpup", "D-Pad Up", "xbox360/dpad_up"), new("dpdown", "D-Pad Down", "xbox360/dpad_down"),
        new("dpleft", "D-Pad Left", "xbox360/dpad_left"), new("dpright", "D-Pad Right", "xbox360/dpad_right"),
        new("leftshoulder", "Left Bumper", "xbox360/lb"), new("rightshoulder", "Right Bumper", "xbox360/rb"),
        new("lefttrigger", "Left Trigger", "xbox360/lt"), new("righttrigger", "Right Trigger", "xbox360/rt"),
        new("back", "View or Select", "xboxone/view"), new("start", "Menu or Start", "xboxone/menu"),
        new("leftx", "Left Stick to the Right", "xbox360/l_stick"), new("lefty", "Left Stick Down", "xbox360/l_stick"),
        new("leftstick", "Press the Left Stick In", "xbox360/l_stick_click"),
        new("rightx", "Right Stick to the Right", "xbox360/r_stick"), new("righty", "Right Stick Down", "xbox360/r_stick"),
        new("rightstick", "Press the Right Stick In", "xbox360/r_stick_click")
    };

    // The places an Xbox 360 guitar has them, which is what guitar games expect.
    public static readonly MapperStep[] Guitar =
    {
        new("a", "Green", "positional/south"), new("b", "Red", "positional/east"), new("y", "Yellow", "positional/north"),
        new("x", "Blue", "positional/west"), new("leftshoulder", "Orange", "xbox360/lb"),
        new("dpup", "Strum Up", "xbox360/dpad_up"), new("dpdown", "Strum Down", "xbox360/dpad_down"),
        new("start", "Start or Plus", "xboxone/menu"), new("back", "Select or Minus", "xboxone/view"),
        new("rightx", "Whammy Bar", "xbox360/r_stick"), new("righty", "Tilt the Guitar Up", "xbox360/r_stick"),
        new("dpleft", "Left", "xbox360/dpad_left"), new("dpright", "Right", "xbox360/dpad_right")
    };

    private const int Movement = 14000;
    private const int RestNoise = 8000;
    private const int AlmostFull = 24000;
    private const double RestSeconds = 0.3;
    private const double FirstRestSeconds = 1.0;
    private const double StuckSeconds = 3;
    private const double SkipSeconds = 1.2;
    private const double SettleSeconds = 0.15;
    private const double HeldAxisSeconds = 3;

    private enum Phase { Rest, Wait, Press, Settle }

    private readonly MapperStep[] steps;
    private readonly string[] bindings;
    private readonly string[] menuBindings;
    private Phase phase = Phase.Rest;
    private double since;
    private double pressedAt;
    private bool isFirstRest = true;
    private int[] rest;
    private int[] low;
    private int[] high;
    private bool[] isNoisy;
    private bool[] restButtons;
    private byte[] restHats;
    private readonly List<string> digital = new List<string>();
    private readonly Dictionary<int, int> peaks = new Dictionary<int, int>();

    public ButtonMapper(MapperStep[] steps)
    {
        this.steps = steps;
        bindings = new string[steps.Length];
        menuBindings = new string[steps.Length];
    }

    public int Index { get; private set; }
    public int Count => steps.Length;
    public bool IsDone => Index >= steps.Length;
    public MapperStep Current => IsDone ? null : steps[Index];

    // True while the controller has to be let go of.
    public bool IsResting => phase == Phase.Rest;

    // Why the last press didn't count, or null.
    public string Problem { get; private set; }

    public bool HasAny => bindings.Any(binding => binding != null);

    public void Skip()
    {
        if (!IsDone)
        {
            menuBindings[Index] = null;
            bindings[Index++] = null;
            Problem = null;
            Restart();
        }
    }

    public void Back()
    {
        Index = Math.Max(0, Index - 1);
        bindings[Index] = null;
        menuBindings[Index] = null;
        Problem = null;
        Restart();
    }

    // ---- What GillCube's menus see ----

    // Godot has its own mapping for many controllers, and a mapping made here goes on top of it. So
    // the menus need the same presses as Godot reports them.
    private readonly List<int> menuButtons = new List<int>();
    private readonly Dictionary<int, float> menuAxes = new Dictionary<int, float>();
    private readonly Dictionary<int, float> menuPeaks = new Dictionary<int, float>();
    private Dictionary<int, float> menuRest = new Dictionary<int, float>();

    public void SeeMenuButton(int button)
    {
        if (phase is Phase.Wait or Phase.Press && !menuButtons.Contains(button)) { menuButtons.Add(button); }
    }

    public void SeeMenuAxis(int axis, float value)
    {
        menuAxes[axis] = value;

        if (phase is Phase.Wait or Phase.Press && Math.Abs(value - MenuRest(axis)) > Math.Max(0.4f, menuPeaks.TryGetValue(axis, out float peak) ? Math.Abs(peak - MenuRest(axis)) : 0))
        {
            menuPeaks[axis] = value;
        }
    }

    private float MenuRest(int axis) => menuRest.TryGetValue(axis, out float value) ? value : 0;

    private string ChooseForMenus()
    {
        string target = Current.Target;
        bool isStick = IsStick(target);

        if (menuButtons.Count > 0 && !((IsTrigger(target) || isStick) && menuPeaks.Count > 0))
        {
            return $"{(isStick ? "+" : "")}{target}:b{menuButtons[0]}";
        }

        if (menuPeaks.Count == 0)
        {
            return null;
        }

        (int axis, float peak) = menuPeaks.OrderByDescending(entry => Math.Abs(entry.Value - MenuRest(entry.Key))).Select(entry => (entry.Key, entry.Value)).First();
        bool goesUp = peak > MenuRest(axis);
        return isStick ? $"{target}:a{axis}{(goesUp ? "" : "~")}" : $"{target}:{(goesUp ? "+" : "-")}a{axis}";
    }

    public string MenuBindings => string.Join(",", menuBindings.Where(binding => binding != null));

    private static bool IsTrigger(string target) => target is "lefttrigger" or "righttrigger";
    private static bool IsStick(string target) => target is "leftx" or "lefty" or "rightx" or "righty";

    private void Restart()
    {
        phase = Phase.Rest;
        since = 0;
        low = null;
        menuButtons.Clear();
        menuPeaks.Clear();
    }

    public void Feed(double now, short[] axes, bool[] buttons, byte[] hats)
    {
        if (IsDone)
        {
            return;
        }

        switch (phase)
        {
            case Phase.Rest: FeedRest(now, axes, buttons, hats); break;
            case Phase.Wait: FeedWait(now, axes, buttons, hats); break;
            case Phase.Press: FeedPress(now, axes, buttons, hats); break;
            case Phase.Settle: FeedSettle(now, axes); break;
        }
    }

    // Learns where everything is when nobody touches it. A whammy bar can rest anywhere, and a
    // button that stays down on its own is left out.
    private void FeedRest(double now, short[] axes, bool[] buttons, byte[] hats)
    {
        bool isSame = low != null && buttons.SequenceEqual(restButtons) && hats.SequenceEqual(restHats);

        if (!isSame)
        {
            since = now;
            restButtons = (bool[])buttons.Clone();
            restHats = (byte[])hats.Clone();
            low = axes.Select(value => (int)value).ToArray();
            high = (int[])low.Clone();
            return;
        }

        for (int axis = 0; axis < axes.Length; axis++)
        {
            low[axis] = Math.Min(low[axis], axes[axis]);
            high[axis] = Math.Max(high[axis], axes[axis]);
        }

        bool isHeld = buttons.Any(down => down) || hats.Any(hat => hat != 0);

        if (now - since < (isHeld ? StuckSeconds : isFirstRest ? FirstRestSeconds : RestSeconds))
        {
            return;
        }

        rest = axes.Select(value => (int)value).ToArray();
        isNoisy = axes.Select((_, axis) => neverRests.Contains(axis) || high[axis] - low[axis] > RestNoise).ToArray();

        // A stick on its way back also moves, so it gets another try. A tilt sensor never stops.
        if (Enumerable.Range(0, axes.Length).Any(axis => isNoisy[axis] && !neverRests.Contains(axis)) && now - since < StuckSeconds)
        {
            bool isStill = axes.Select((value, axis) => Math.Abs(value - previous(axis)) < RestNoise / 4).All(still => still);
            lastAxes = (short[])axes.Clone();

            if (isStill && now - since > RestSeconds * 2)
            {
                low = null;
            }

            return;
        }

        neverRests.UnionWith(Enumerable.Range(0, axes.Length).Where(axis => isNoisy[axis]));
        isFirstRest = false;
        menuRest = new Dictionary<int, float>(menuAxes);
        phase = Phase.Wait;

        int previous(int axis) => lastAxes != null && axis < lastAxes.Length ? lastAxes[axis] : int.MinValue / 2;
    }

    private short[] lastAxes;
    private readonly HashSet<int> neverRests = new HashSet<int>();

    private void FeedWait(double now, short[] axes, bool[] buttons, byte[] hats)
    {
        digital.Clear();
        peaks.Clear();

        // A button held on since the last step counts again once it was let go of.
        for (int button = 0; button < buttons.Length; button++) { restButtons[button] &= buttons[button]; }
        for (int hat = 0; hat < hats.Length; hat++) { restHats[hat] &= hats[hat]; }
        Collect(axes, buttons, hats);

        if (digital.Count > 0 || peaks.Count > 0)
        {
            Problem = null;
            pressedAt = now;
            phase = Phase.Press;
        }
    }

    private void Collect(short[] axes, bool[] buttons, byte[] hats)
    {
        for (int button = 0; button < buttons.Length; button++)
        {
            if (buttons[button] && !restButtons[button]) { Add($"b{button}"); }
        }

        for (int hat = 0; hat < hats.Length; hat++)
        {
            // One direction at a time. A corner press waits until one of the two is let go.
            if (hats[hat] != restHats[hat] && hats[hat] is 1 or 2 or 4 or 8) { Add($"h{hat}.{hats[hat]}"); }
        }

        for (int axis = 0; axis < axes.Length; axis++)
        {
            int moved = Math.Abs(axes[axis] - rest[axis]);

            if (!isNoisy[axis] && moved > Movement && moved > (peaks.TryGetValue(axis, out int peak) ? Math.Abs(peak - rest[axis]) : 0))
            {
                peaks[axis] = axes[axis];
            }
        }

        void Add(string input)
        {
            if (!digital.Contains(input)) { digital.Add(input); }
        }
    }

    private void FeedPress(double now, short[] axes, bool[] buttons, byte[] hats)
    {
        Collect(axes, buttons, hats);
        bool isDown = buttons.Where((down, button) => down && !restButtons[button]).Any() || hats.Where((value, hat) => value != 0 && value != restHats[hat]).Any();

        if (isDown && now - pressedAt > SkipSeconds)
        {
            Skip();
            return;
        }

        // A trigger that was never touched can read as half pressed until its first move, so "back"
        // means away from where it was pushed to.
        bool isAxisBack = peaks.All(peak => Math.Abs(axes[peak.Key] - peak.Value) > Movement);

        if (!isDown && (isAxisBack || now - pressedAt > HeldAxisSeconds))
        {
            since = now;
            phase = Phase.Settle;
        }
    }

    private void FeedSettle(double now, short[] axes)
    {
        if (now - since < SettleSeconds)
        {
            return;
        }

        string binding = Choose(axes);
        int usedBy = binding == null ? -1 : Array.FindIndex(bindings, used => used != null && InputOf(used) == InputOf(binding));

        if (binding == null)
        {
            Restart();
            return;
        }

        if (usedBy >= 0)
        {
            Problem = $"That one is already {steps[usedBy].Label}.";
            Restart();
            return;
        }

        menuBindings[Index] = ChooseForMenus();
        bindings[Index++] = binding;
        Restart();
    }

    private static string InputOf(string binding) => binding.Substring(binding.IndexOf(':') + 1).TrimEnd('~');

    private string Choose(short[] axes)
    {
        string target = Current.Target;
        bool isTrigger = IsTrigger(target);
        bool isStick = IsStick(target);

        // Many controllers report a trigger both as a button and as an axis. The axis knows how far.
        if (digital.Count > 0 && !((isTrigger || isStick) && peaks.Count > 0))
        {
            string input = digital.FirstOrDefault(candidate => candidate[0] == 'b') ?? digital[0];
            return $"{(isStick ? "+" : "")}{target}:{input}";
        }

        if (peaks.Count == 0)
        {
            return null;
        }

        (int axis, int peak) = peaks.OrderByDescending(entry => Math.Abs(entry.Value - rest[entry.Key])).Select(entry => (entry.Key, entry.Value)).First();
        int resting = Math.Abs(axes[axis] - peak) > Movement ? axes[axis] : rest[axis];
        bool goesUp = peak > resting;

        // A stick keeps its whole way. So does an axis that rests at one end. Any other gives the half
        // it was pushed to.
        return isStick || Math.Abs(resting) > AlmostFull
            ? $"{target}:a{axis}{(goesUp ? "" : "~")}"
            : $"{target}:{(goesUp ? "+" : "-")}a{axis}";
    }

    private static readonly (string Target, int Direction)[] HatDirections = { ("dpup", 1), ("dpright", 2), ("dpdown", 4), ("dpleft", 8) };

    // The D-pad directions the player skipped, on the hat that has the others. A guitar only has up and
    // down, and a line with half a hat lost the whole D-pad in Steam.
    private IEnumerable<string> RestOfHat()
    {
        List<string> used = bindings.Where(binding => binding != null).ToList();
        List<string> onHat = used.Where(binding => binding.StartsWith("dp") && binding.Contains(":h")).ToList();
        string hat = onHat.Count == 0 ? null : InputOf(onHat[0]).Split('.')[0];

        // A hat that is turned or shared with something else stays as the player made it.
        if (hat == null || onHat.Any(binding => !HatDirections.Any(place => binding == $"{place.Target}:{hat}.{place.Direction}")))
        {
            return Array.Empty<string>();
        }

        return HatDirections.Where(place => !used.Any(binding => binding.StartsWith(place.Target + ":") || InputOf(binding) == $"{hat}.{place.Direction}"))
            .Select(place => $"{place.Target}:{hat}.{place.Direction}");
    }

    public string MappingLine(string guid, string name)
    {
        string platform = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "Mac OS X" : "Linux";
        return $"{ControllerMappings.PlainGuid(guid)},{name.Replace(',', ' ').Trim()},{string.Join(",", bindings.Where(binding => binding != null).Concat(RestOfHat()))},platform:{platform},";
    }
}
