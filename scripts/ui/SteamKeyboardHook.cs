using FishUI;
using Godot;

// Opens Steam's on-screen keyboard when a controller starts typing in any text field. The keys
// Steam sends arrive as ordinary key presses.
public partial class SteamKeyboardHook : Node
{
    private const ulong RepeatGuardMilliseconds = 800;

    private bool lastInputWasController;
    private ulong lastShownAt;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        GetViewport().GuiFocusChanged += OnFocusChanged;
    }

    public override void _Input(InputEvent inputEvent)
    {
        if (inputEvent is InputEventJoypadButton { Pressed: true })
        {
            lastInputWasController = true;
        }
        else if (inputEvent is InputEventMouseButton { Pressed: true })
        {
            lastInputWasController = false;
        }
    }

    private void OnFocusChanged(Control focused)
    {
        if (focused is not LineEdit field || field.HasMeta("steam_keyboard"))
        {
            return;
        }

        field.SetMeta("steam_keyboard", true);
        field.EditingToggled += isEditing =>
        {
            if (isEditing)
            {
                ShowForController();
            }
        };

        if (field.IsEditing())
        {
            ShowForController();
        }
    }

    private void ShowForController()
    {
        ulong now = Time.GetTicksMsec();

        if (!lastInputWasController || !DeviceKeyboard.InUse || now - lastShownAt < RepeatGuardMilliseconds)
        {
            return;
        }

        lastShownAt = now;
        GD.Print($"[Keyboard] Steam keyboard asked for: {(DeviceKeyboard.Show() ? "sent" : "failed")}.");
    }
}
