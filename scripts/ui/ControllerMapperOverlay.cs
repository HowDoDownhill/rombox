using Godot;
using System;
using System.Threading.Tasks;

// Asks for one button after the other. It reads the controller itself, and keeps what it sends from
// the menus behind it.
public partial class ControllerMapperOverlay : Overlay
{
    private const string IconRoot = "res://addons/controller_icons/assets/";

    private readonly TaskCompletionSource<ButtonMapper> result = new();
    private readonly JoystickReader reader;
    private readonly ButtonMapper mapper;
    private readonly string name;
    private readonly string guid;
    private TextureRect icon;
    private Label stepLabel;
    private Label countLabel;
    private Label noteLabel;
    private Button backButton;
    private bool isFinished;
    private double time;

    // The finished mapper, or null when the player left.
    public Task<ButtonMapper> Result => result.Task;

    public ButtonMapper Mapper => mapper;

    public ControllerMapperOverlay() { }

    public ControllerMapperOverlay(JoystickReader reader, RawJoystick joystick, MapperStep[] steps)
    {
        this.reader = reader;
        name = joystick.Name;
        guid = ControllerMappings.PlainGuid(joystick.Guid);
        mapper = new ButtonMapper(steps);
    }

    protected override void Build(PanelContainer panel)
    {
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(620, 0) };
        column.AddThemeConstantOverride("separation", 14);
        panel.AddChild(Ui.Pad(column, 32, 26, 32, 22));

        column.AddChild(Centered(Ui.Label(name, 24, variation: "CaptionLabel")));

        icon = new TextureRect { CustomMinimumSize = new Vector2(0, 150), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
        column.AddChild(icon);
        TintIcon();
        Appearance.Changed += TintIcon;
        TreeExiting += () => Appearance.Changed -= TintIcon;

        stepLabel = Centered(Ui.Label("", 36, variation: "TitleLabel"));
        column.AddChild(stepLabel);

        // Always there, so that the panel keeps its size.
        noteLabel = Centered(Ui.Label("", 22, variation: "CaptionLabel"));
        noteLabel.CustomMinimumSize = new Vector2(0, 32);
        column.AddChild(noteLabel);

        countLabel = Centered(Ui.Label("", 20, variation: "CaptionLabel"));
        column.AddChild(countLabel);

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 14);
        backButton = MouseButton("Previous", mapper.Back);
        row.AddChild(backButton);
        row.AddChild(MouseButton("Skip", mapper.Skip));
        row.AddChild(MouseButton("Cancel", Dismiss));
        column.AddChild(row);
        Refresh();
    }

    private void TintIcon() => icon.SelfModulate = Appearance.IconTint;

    private static Label Centered(Label label)
    {
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return label;
    }

    // Reached with the mouse. The controller is busy being mapped.
    private static Button MouseButton(string text, Action pressed)
    {
        Button button = Ui.Button(text, pressed);
        button.FocusMode = FocusModeEnum.None;
        return button;
    }

    private void Refresh()
    {
        MapperStep step = mapper.Current;

        if (step == null)
        {
            return;
        }

        icon.Texture = GD.Load<Texture2D>($"{IconRoot}{step.Icon}.png");
        stepLabel.Text = step.Label;
        countLabel.Text = $"{mapper.Index + 1} of {mapper.Count}";
        noteLabel.Text = mapper.Problem ?? "Hold any button to skip";
        backButton.Disabled = mapper.Index == 0;
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (isFinished || reader == null)
        {
            return;
        }

        time += delta;

        if (!reader.Read())
        {
            Dismiss();
            return;
        }

        mapper.Feed(time, reader.Axes, reader.Buttons, reader.Hats);

        if (mapper.IsDone)
        {
            isFinished = true;
            Dismiss();
            return;
        }

        Refresh();
    }

    public override bool OnRawInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            Dismiss();
            return true;
        }

        if (e is InputEventJoypadButton or InputEventJoypadMotion && ControllerMappings.PlainGuid(Input.GetJoyGuid(e.Device)) == guid)
        {
            if (e is InputEventJoypadButton { Pressed: true } button) { mapper.SeeMenuButton((int)button.ButtonIndex); }
            if (e is InputEventJoypadMotion motion) { mapper.SeeMenuAxis((int)motion.Axis, motion.AxisValue); }
        }

        return e is InputEventJoypadButton or InputEventJoypadMotion or InputEventAction or InputEventKey;
    }

    public override void OnDismissed() => result.TrySetResult(isFinished ? mapper : null);
}
