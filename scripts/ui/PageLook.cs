using Godot;

// The look of the panels RomBox builds in its scenes. The top and bottom bars are raised panels
// with rounded corners, set in from the window edge as far as the page between them. Panels inside
// a page have the same look. All follow the palette, because FishUI recolours the shared style in
// place.
public static class PageLook
{
    // The gap between a bar and the window edge, the same as around the page's own panels.
    private const int BarInset = 10;

    // top says which bar it is: each keeps its gap to the window edge and sits flush to the page.
    public static void Bar(Node root, string path, bool top)
    {
        Control panel = root.GetNode<Control>(path);
        panel.AddThemeStyleboxOverride("panel", Appearance.SurfaceStyle);

        if (panel.GetParent() is MarginContainer margins)
        {
            margins.AddThemeConstantOverride("margin_left", BarInset);
            margins.AddThemeConstantOverride("margin_right", BarInset);
            margins.AddThemeConstantOverride(top ? "margin_top" : "margin_bottom", BarInset);
        }
    }

    public static void Surface(Node root, string path)
    {
        root.GetNode<Control>(path).AddThemeStyleboxOverride("panel", Appearance.SurfaceStyle);
    }
}
