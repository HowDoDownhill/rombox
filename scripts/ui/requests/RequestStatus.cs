using Godot;

// Where a game stands for the player: in the library, requested and at which step, or neither.
// The colours follow the request screens' badges: green when the game is there to play, yellow
// while it waits, indigo once approved, red when turned down, grey when cancelled.
public enum RequestState
{
    None,
    InLibrary,
    Waiting,
    Approved,
    Added,
    TurnedDown,
    Cancelled
}

public static class RequestStatus
{
    public static readonly Color Green = new Color("22c55e");
    public static readonly Color Yellow = new Color("eab308");
    public static readonly Color Indigo = new Color("6366f1");
    public static readonly Color Red = new Color("ef4444");
    public static readonly Color Grey = new Color("6b7280");

    public static RequestState FromServer(string status)
    {
        return (status ?? "").ToLowerInvariant() switch
        {
            "pending" => RequestState.Waiting,
            "approved" => RequestState.Approved,
            "fulfilled" => RequestState.Added,
            "rejected" => RequestState.TurnedDown,
            "cancelled" => RequestState.Cancelled,
            _ => RequestState.None
        };
    }

    public static string Describe(RequestState state)
    {
        return state switch
        {
            RequestState.InLibrary => "In your library",
            RequestState.Waiting => GameRequestsClient.DescribeStatus("pending"),
            RequestState.Approved => GameRequestsClient.DescribeStatus("approved"),
            RequestState.Added => GameRequestsClient.DescribeStatus("fulfilled"),
            RequestState.TurnedDown => GameRequestsClient.DescribeStatus("rejected"),
            RequestState.Cancelled => GameRequestsClient.DescribeStatus("cancelled"),
            _ => ""
        };
    }

    public static Color ColorOf(RequestState state)
    {
        return state switch
        {
            RequestState.InLibrary or RequestState.Added => Green,
            RequestState.Waiting => Yellow,
            RequestState.Approved => Indigo,
            RequestState.TurnedDown => Red,
            _ => Grey
        };
    }

    // A rounded pill with the state in words, for detail pages and request cards.
    public static PanelContainer Pill(RequestState state, int fontSize = 18, bool solid = false)
    {
        var pill = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        SetPill(pill, state, fontSize, solid);
        return pill;
    }

    public static void SetPill(PanelContainer pill, RequestState state, int fontSize = 18, bool solid = false)
    {
        foreach (Node child in pill.GetChildren())
        {
            pill.RemoveChild(child);
            child.QueueFree();
        }

        Color color = ColorOf(state);
        var style = new StyleBoxFlat { BgColor = solid ? color.Darkened(0.2f) : new Color(color, 0.8f), BorderColor = color.Lightened(0.25f), AntiAliasing = true };
        style.SetCornerRadiusAll(fontSize + 8);
        style.SetBorderWidthAll(1);
        style.ContentMarginLeft = fontSize * 0.75f;
        style.ContentMarginRight = fontSize * 0.75f;
        style.ContentMarginTop = 2;
        style.ContentMarginBottom = 3;
        pill.AddThemeStyleboxOverride("panel", style);

        var label = new Label { Text = Describe(state), MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", Colors.White);
        pill.AddChild(label);
        pill.Visible = state != RequestState.None;
    }
}
