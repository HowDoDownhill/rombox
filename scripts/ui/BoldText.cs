using Godot;

// Bold versions of the theme's types. They live in the theme, so a style that brings its own lettering replaces these too.
public static class BoldText
{
    public const string Label = "BoldLabel";
    public const string TitleLabel = "BoldTitleLabel";
    public const string AccentLabel = "BoldAccentLabel";
    public const string ListButton = "BoldListButton";

    private static bool isAdded;

    // Runs before the first look is applied, because a style takes over the fonts that are in the theme by then.
    public static void AddToTheme()
    {
        Theme theme = ThemeDB.GetProjectTheme();
        if (isAdded || theme == null)
        {
            return;
        }

        isAdded = true;
        var bold = GD.Load<Font>("res://assets/fonts/Inter-Bold.woff2");
        Add(theme, Label, "Label", bold);
        Add(theme, TitleLabel, "TitleLabel", bold);
        Add(theme, AccentLabel, "AccentLabel", bold);
        Add(theme, ListButton, "ListButton", bold);

        // Bold words inside a longer text. The theme leaves this font to Godot's default one.
        if (!theme.HasFont("bold_font", "RichTextLabel") && ThemeDB.GetDefaultTheme().HasFont("bold_font", "RichTextLabel"))
        {
            theme.SetFont("bold_font", "RichTextLabel", ThemeDB.GetDefaultTheme().GetFont("bold_font", "RichTextLabel"));
        }
    }

    private static void Add(Theme theme, string name, string basedOn, Font font)
    {
        theme.AddType(name);
        theme.SetTypeVariation(name, basedOn);
        theme.SetFont("font", name, font);
    }
}
