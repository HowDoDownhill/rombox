using Godot;

// A small filled label on a game's card or row, such as RECOMP.
public partial class GameBadge : PanelContainer
{
    private const int FontSize = 13;
    private const int CornerRadius = 6;

    private readonly Label label = new Label();

    public GameBadge()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        Visible = false;

        AddThemeStyleboxOverride("panel", Ui.LiveBox(() => Ui.Box(Appearance.Accent, Ui.Rounded(CornerRadius), padX: 8, padY: 2)));

        label.MouseFilter = MouseFilterEnum.Ignore;
        label.AddThemeFontSizeOverride("font_size", FontSize);
        AddChild(label);
    }

    public override void _EnterTree()
    {
        Appearance.Changed += Restyle;
        Restyle();
    }

    public override void _ExitTree()
    {
        Appearance.Changed -= Restyle;
    }

    private void Restyle()
    {
        label.AddThemeColorOverride("font_color", Appearance.Accent.Luminance > 0.5f ? new Color(0.05f, 0.06f, 0.1f) : Colors.White);
    }

    public string Text
    {
        set
        {
            label.Text = (value ?? "").ToUpperInvariant();
            Visible = !string.IsNullOrEmpty(value);
        }
    }
}
