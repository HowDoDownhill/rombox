using Godot;

// Shared pieces for the request screens: the accent ring on focus, the large accent button, a
// rounded frame for covers, and the dark fades laid over artwork so text stays readable.
public static class RequestUi
{
    public const int PageMargin = 60;

    // The selection ring that glides between cards also marks these controls while they have focus.
    public static void RingOnFocus(Control control, float grow = 0)
    {
        control.FocusEntered += () => SelectionHighlighter.Set(control, control, true, grow, FocusHighlight.RingGap);
        control.FocusExited += () => SelectionHighlighter.Set(control, control, false);
    }

    public static void ClearButtonBoxes(Button button)
    {
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
        {
            button.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        }
    }

    // The main action on a page, such as Request: filled with the accent colour.
    public static Button AccentButton(string text, int fontSize = 26)
    {
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 64) };
        StyleAccent(button);
        button.AddThemeFontSizeOverride("font_size", fontSize);
        RingOnFocus(button);
        return button;
    }

    // Colours an accent button with the current accent. Called again when the look changes.
    public static void StyleAccent(Button button)
    {
        Color fill = Appearance.Accent;
        Color ink = fill.Luminance > 0.55f ? new Color(0.05f, 0.06f, 0.1f) : Colors.White;
        button.AddThemeStyleboxOverride("normal", Ui.Box(fill, 10, padX: 34, padY: 10));
        button.AddThemeStyleboxOverride("hover", Ui.Box(fill.Lightened(0.12f), 10, padX: 34, padY: 10));
        button.AddThemeStyleboxOverride("pressed", Ui.Box(fill.Darkened(0.1f), 10, padX: 34, padY: 10));
        button.AddThemeStyleboxOverride("hover_pressed", Ui.Box(fill.Darkened(0.1f), 10, padX: 34, padY: 10));
        button.AddThemeStyleboxOverride("focus", Ui.Box(fill.Lightened(0.12f), 10, padX: 34, padY: 10));
        button.AddThemeStyleboxOverride("disabled", Ui.Box(new Color(fill, 0.35f), 10, padX: 34, padY: 10));
        foreach (string color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" })
        {
            button.AddThemeColorOverride(color, ink);
        }
        button.AddThemeColorOverride("font_disabled_color", new Color(ink, 0.6f));
    }

    // A quieter button beside the accent one.
    public static Button PlainButton(string text, int fontSize = 24)
    {
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 64) };
        Color fill = new Color(1, 1, 1, 0.12f);
        button.AddThemeStyleboxOverride("normal", Ui.Box(fill, 10, 1, new Color(1, 1, 1, 0.2f), 28, 10));
        button.AddThemeStyleboxOverride("hover", Ui.Box(new Color(1, 1, 1, 0.2f), 10, 1, new Color(1, 1, 1, 0.3f), 28, 10));
        button.AddThemeStyleboxOverride("pressed", Ui.Box(new Color(1, 1, 1, 0.08f), 10, 1, new Color(1, 1, 1, 0.2f), 28, 10));
        button.AddThemeStyleboxOverride("hover_pressed", Ui.Box(new Color(1, 1, 1, 0.08f), 10, 1, new Color(1, 1, 1, 0.2f), 28, 10));
        button.AddThemeStyleboxOverride("focus", Ui.Box(new Color(1, 1, 1, 0.2f), 10, 1, new Color(1, 1, 1, 0.3f), 28, 10));
        button.AddThemeStyleboxOverride("disabled", Ui.Box(new Color(1, 1, 1, 0.05f), 10, 1, new Color(1, 1, 1, 0.1f), 28, 10));
        foreach (string color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" })
        {
            button.AddThemeColorOverride(color, Colors.White);
        }
        button.AddThemeFontSizeOverride("font_size", fontSize);
        RingOnFocus(button);
        return button;
    }

    private const string RoundedCornersShader = @"shader_type canvas_item;
uniform vec2 size = vec2(100.0);
uniform float radius = 8.0;
varying vec2 local;
void vertex() {
    local = VERTEX;
}
void fragment() {
    vec4 c = texture(TEXTURE, UV);
    vec2 corner = abs(local - size * 0.5) - (size * 0.5 - vec2(radius));
    float outside = length(max(corner, 0.0)) - radius;
    COLOR = vec4(c.rgb, c.a * clamp(0.5 - outside, 0.0, 1.0));
}";

    private static Shader roundedCorners;

    // A cover in a frame with rounded corners. The picture fills the frame, cut to its shape.
    public static Panel CoverFrame(Vector2 size, int radius, out TextureRect image)
    {
        var frame = new Panel { CustomMinimumSize = size, MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        frame.AddThemeStyleboxOverride("panel", Ui.Box(new Color(1, 1, 1, 0.08f), radius));

        roundedCorners ??= new Shader { Code = RoundedCornersShader };
        var material = new ShaderMaterial { Shader = roundedCorners };
        material.SetShaderParameter("radius", (float)radius);
        material.SetShaderParameter("size", size);

        var picture = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = material
        };
        picture.Resized += () => material.SetShaderParameter("size", picture.Size);
        frame.AddChild(picture);
        Ui.Fill(picture);
        image = picture;
        return frame;
    }

    // A fade from one colour to another, top to bottom or left to right, stretched over a control.
    public static TextureRect Fade(Color from, Color to, bool sideways)
    {
        var gradient = new Gradient();
        gradient.SetColor(0, from);
        gradient.SetColor(1, to);
        var texture = new GradientTexture2D
        {
            Gradient = gradient,
            FillFrom = Vector2.Zero,
            FillTo = sideways ? new Vector2(1, 0) : new Vector2(0, 1),
            Width = sideways ? 128 : 4,
            Height = sideways ? 4 : 128
        };
        var rect = new TextureRect
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        Ui.Fill(rect);
        return rect;
    }

    public static Label Text(string text, int size, Color color, bool wrap = false)
    {
        var label = Ui.Label(text, size, color);

        if (wrap)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }
        else
        {
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }

        return label;
    }

    public static Label Bold(string text, int size, Color color, bool wrap = false)
    {
        Label label = Text(text, size, color, wrap);
        label.ThemeTypeVariation = "TitleLabel";
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
}
