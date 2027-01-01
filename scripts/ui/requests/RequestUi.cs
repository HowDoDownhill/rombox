using Godot;

// Shared pieces for the request screens: the action button, rounded frames for covers and artwork,
// and labels that follow the chosen theme.
public static class RequestUi
{
    public const int PageMargin = 60;

    // An action on a page, such as Request. It is bare until selected, as GillCube's other buttons are.
    public static Button Action(string text, System.Action pressed, int fontSize = 24)
    {
        Button button = Ui.ActionButton(text, pressed);
        button.Alignment = HorizontalAlignment.Center;
        button.CustomMinimumSize = new Vector2(150, 60);
        button.AddThemeFontSizeOverride("font_size", fontSize);
        return button;
    }

    // Gives a button the wash for the current theme. Called again when the look changes.
    public static void StyleHover(Button button)
    {
        button.AddThemeStyleboxOverride("hover", Ui.LiveBox(() => Ui.Box(Ui.SurfaceHi, padX: 18, padY: 8)));
    }

    private const string RoundedCornersShader = @"shader_type canvas_item;
uniform vec2 size = vec2(100.0);
uniform float radius = 8.0;
// How strongly the picture shows at its start and at its end, along the direction below.
uniform float start_opacity = 1.0;
uniform float end_opacity = 1.0;
uniform vec2 direction = vec2(0.0, 1.0);
varying vec2 local;
void vertex() {
    local = VERTEX;
}
void fragment() {
    vec4 c = texture(TEXTURE, UV);
    vec2 corner = abs(local - size * 0.5) - (size * 0.5 - vec2(radius));
    float outside = length(max(corner, 0.0)) + min(max(corner.x, corner.y), 0.0) - radius;
    float along = clamp(dot(local / size, direction), 0.0, 1.0);
    COLOR = vec4(c.rgb, c.a * clamp(0.5 - outside, 0.0, 1.0) * mix(start_opacity, end_opacity, along));
}";

    private static Shader roundedCorners;

    // Cuts a picture to corners that follow the style.
    public static ShaderMaterial Rounded(Control picture, Vector2 size, System.Func<int> radius)
    {
        roundedCorners ??= new Shader { Code = RoundedCornersShader };
        var material = new ShaderMaterial { Shader = roundedCorners };
        void FollowStyle() => material.SetShaderParameter("radius", (float)radius());
        FollowStyle();
        picture.TreeEntered += () =>
        {
            Appearance.Changed += FollowStyle;
            FollowStyle();
        };
        picture.TreeExited += () => Appearance.Changed -= FollowStyle;
        material.SetShaderParameter("size", size);
        picture.Material = material;
        picture.Resized += () => material.SetShaderParameter("size", picture.Size);
        return material;
    }

    // A cover in a frame with rounded corners. The picture fills the frame, cut to its shape.
    public static Panel CoverFrame(Vector2 size, System.Func<int> radius, out TextureRect image)
    {
        var frame = new Panel { CustomMinimumSize = size, MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        frame.AddThemeStyleboxOverride("panel", Ui.LiveBox(() => Ui.Box(new Color(0, 0, 0, Appearance.IsLight ? 0.07f : 0.25f), radius())));

        TextureRect picture = Picture();
        Rounded(picture, size, radius);
        frame.AddChild(picture);
        Ui.Fill(picture);
        image = picture;
        return frame;
    }

    // Artwork laid faintly over a panel, behind its text. It fades away downwards or to the right.
    public static TextureRect Backdrop(System.Func<int> radius, float opacity, bool sideways)
    {
        TextureRect picture = Picture();
        picture.TextureFilter = CanvasItem.TextureFilterEnum.Linear;
        ShaderMaterial material = Rounded(picture, new Vector2(100, 100), radius);
        material.SetShaderParameter("start_opacity", opacity);
        material.SetShaderParameter("end_opacity", 0.0f);
        material.SetShaderParameter("direction", sideways ? Vector2.Right : Vector2.Down);
        Ui.Fill(picture);
        return picture;
    }

    private static TextureRect Picture() => new TextureRect
    {
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    // A label in one of the theme's text styles, so its colour follows the theme.
    public static Label Text(string text, int size, string variation = null, bool wrap = false)
    {
        var label = Ui.Label(text, size, variation: variation);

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

    public static Label Bold(string text, int size, bool wrap = false) => Text(text, size, "TitleLabel", wrap);
}
