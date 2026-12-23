using Godot;
using System.Collections.Generic;

public partial class SystemJumpPopup : UiPanel
{
    private GridContainer gridContainer;
    private ScrollContainer scrollContainer;
    private List<GameSystem> systems;


    [Signal]
    public delegate void SystemSelectedEventHandler(int index);

    public SystemJumpPopup()
    {
        BackdropDim = 0.7f;
    }

    public override void _Ready()
    {
        base._Ready();
        CloseOnOutsidePress = true;

        ZIndex = 200;

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 30 - GridPad);
        margin.AddThemeConstantOverride("margin_top", 30 - GridPad);
        margin.AddThemeConstantOverride("margin_right", 30 - GridPad);
        margin.AddThemeConstantOverride("margin_bottom", 30 - GridPad);
        ContentRoot.AddChild(margin);

        // The grid sits in a scroll area, so a long console list stays on screen.
        scrollContainer = new ScrollContainer
        {
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        margin.AddChild(scrollContainer);

        gridContainer = new GridContainer();
        gridContainer.Columns = MinColumns;
        gridContainer.AddThemeConstantOverride("h_separation", ColumnGap);
        gridContainer.AddThemeConstantOverride("v_separation", RowGap);

        // Room around the grid, so the scroll area doesn't cut the raised tile or its shadow.
        var gridRoom = new MarginContainer();
        foreach (string side in new[] { "margin_left", "margin_top", "margin_right", "margin_bottom" })
        {
            gridRoom.AddThemeConstantOverride(side, GridPad);
        }

        gridRoom.AddChild(gridContainer);
        scrollContainer.AddChild(gridRoom);
    }

    private static readonly Vector2 TileSize = new Vector2(180, 200);
    private const int TileInset = 16;
    private const int GridPad = 14;

    // The selected tile rises a little over its neighbours, as a game card does.
    private const float LiftScale = 1.06f;
    private const float LiftDuration = 0.12f;
    private const int ColumnGap = 20;
    private const int RowGap = 12;
    private const int MinColumns = 5;
    private const int MaxColumns = 8;
    private const int ScrollBarRoom = 20;
    // Share of the screen the popup may fill, and the room its own margins and frame take.
    private const float ScreenShare = 0.9f;
    private const int FrameRoom = 100;

    // Picks the column count and the height of the scroll area for this many consoles.
    private void FitToScreen(int count)
    {
        Vector2 screen = GetViewportRect().Size;
        float roomWide = screen.X * ScreenShare - FrameRoom - ScrollBarRoom;
        float roomTall = screen.Y * ScreenShare - FrameRoom;

        int columns = MinColumns;
        int rowsThatFit = Mathf.Max(1, Mathf.FloorToInt((roomTall + RowGap) / (TileSize.Y + RowGap)));

        // A list too long for five columns gets more of them, as far as the screen is wide.
        while (columns < MaxColumns
            && Mathf.CeilToInt(count / (float)columns) > rowsThatFit
            && (columns + 1) * TileSize.X + columns * ColumnGap <= roomWide)
        {
            columns++;
        }

        gridContainer.Columns = columns;

        int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)columns));
        float gridWide = columns * TileSize.X + (columns - 1) * ColumnGap;
        float gridTall = rows * TileSize.Y + (rows - 1) * RowGap;
        bool scrolls = gridTall > roomTall;

        // A whole number of rows shows when the list scrolls, so no row is cut in half.
        float shownTall = scrolls ? rowsThatFit * TileSize.Y + (rowsThatFit - 1) * RowGap : gridTall;

        scrollContainer.VerticalScrollMode = scrolls ? ScrollContainer.ScrollMode.Auto : ScrollContainer.ScrollMode.Disabled;
        scrollContainer.CustomMinimumSize = new Vector2(gridWide + (scrolls ? ScrollBarRoom : 0) + GridPad * 2, shownTall + GridPad * 2);
        scrollContainer.ScrollVertical = 0;
    }

    // The selected tile: a lighter face with a soft shadow under it.
    private static StyleBoxFlat RaisedStyle()
    {
        StyleBoxFlat style = Ui.Box(Appearance.IsLight ? new Color(1, 1, 1) : Ui.SurfaceHi);
        style.ShadowColor = new Color(0, 0, 0, Appearance.IsLight ? 0.18f : 0.45f);
        style.ShadowSize = 12;
        style.ShadowOffset = new Vector2(0, 5);
        return style;
    }

    private static void Lift(Button tile, bool up)
    {
        if (!IsInstanceValid(tile) || !tile.IsInsideTree())
        {
            return;
        }

        tile.PivotOffset = tile.Size * 0.5f;
        tile.ZIndex = up ? 1 : 0;
        tile.CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out)
            .TweenProperty(tile, "scale", up ? new Vector2(LiftScale, LiftScale) : Vector2.One, LiftDuration);
    }

    public void Populate(List<GameSystem> systems, int currentIndex = 0)
    {
        this.systems = systems;

        foreach (Node child in gridContainer.GetChildren())
        {
            gridContainer.RemoveChild(child);
            child.QueueFree();
        }

        for (int i = 0; i < systems.Count; i++)
        {
            var system = systems[i];
            int index = i;

            var entryBtn = new Button();
            entryBtn.CustomMinimumSize = TileSize;
            entryBtn.ThemeTypeVariation = "ListButton";
            entryBtn.SetMeta(SelectionHighlighter.RaisesItselfMeta, true);
            entryBtn.AddThemeStyleboxOverride("normal", Ui.Box(Ui.Surface));
            entryBtn.AddThemeStyleboxOverride("hover", Ui.Box(Ui.SurfaceHi));
            entryBtn.AddThemeStyleboxOverride("focus", RaisedStyle());
            entryBtn.FocusEntered += () => Lift(entryBtn, true);
            entryBtn.FocusExited += () => Lift(entryBtn, false);

            var vbox = new VBoxContainer();
            vbox.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, TileInset);
            vbox.Alignment = BoxContainer.AlignmentMode.Center;
            entryBtn.AddChild(vbox);

            Texture2D texture = null;
            if (!string.IsNullOrEmpty(system.IgdbSlug)) texture = FindPlatformIcon(system.IgdbSlug, "res://assets/platforms/titles/", new[] { ".svg", ".png" });
            if (texture == null && !string.IsNullOrEmpty(system.Slug)) texture = FindPlatformIcon(system.Slug, "res://assets/platforms/titles/", new[] { ".svg", ".png" });

            if (texture != null)
            {
                var icon = new TextureRect { Texture = texture, Material = Appearance.LogoMaterial, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(100, 80) };
                vbox.AddChild(icon);
            }

            var label = new Label { Text = system.Name, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(TileSize.X - TileInset * 2, 0), MaxLinesVisible = 3, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            label.ThemeTypeVariation = "CaptionLabel";
            vbox.AddChild(label);

            entryBtn.Pressed += () =>
            {
                EmitSignal(SignalName.SystemSelected, index);
            };

            gridContainer.AddChild(entryBtn);
        }

        FitToScreen(systems.Count);
    }


    private Texture2D FindPlatformIcon(string stub, string basePath, string[] extensions)
    {
        foreach (var ext in extensions)
        {
            string path = $"{basePath}{stub}{ext}";
            if (ResourceLoader.Exists(path)) return (Texture2D)ResourceLoader.Load(path);
        }
        return null;
    }

    public void FocusSystem(int index)
    {
        if (gridContainer.GetChildCount() > index)
        {
            var btn = gridContainer.GetChild<Button>(index);
            btn.GrabFocus();
            scrollContainer.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, btn);
        }
    }

    public override bool HandleInput(InputEvent @event)
    {
        if (State == PanelState.Closing) return true;

        if (@event.IsActionPressed("Back") || @event.IsActionPressed("ui_cancel"))
        {
            Close();
            return true;
        }

        if (@event.IsActionPressed("Select") || @event.IsActionPressed("ui_accept"))
        {
            int idx = GetFocusedIndex();
            if (idx >= 0) EmitSignal(SignalName.SystemSelected, idx);
            return true;
        }

        int current = GetFocusedIndex();
        if (current < 0) return true;

        int columns = gridContainer.Columns;
        int count = gridContainer.GetChildCount();
        int target = current;

        if (@event.IsActionPressed("ui_left", true))
        {
            if (current % columns > 0) target = current - 1;
        }
        else if (@event.IsActionPressed("ui_right", true))
        {
            if (current % columns < columns - 1 && current + 1 < count) target = current + 1;
        }
        else if (@event.IsActionPressed("MoveUp", true) || @event.IsActionPressed("ui_up", true))
        {
            if (current - columns >= 0) target = current - columns;
        }
        else if (@event.IsActionPressed("MoveDown", true) || @event.IsActionPressed("ui_down", true))
        {
            if (current + columns < count) target = current + columns;
            // From above a short last row, Down lands on that row's last console.
            else if (current / columns < (count - 1) / columns) target = count - 1;
        }

        if (target != current) FocusSystem(target);

        return true;
    }

    private int GetFocusedIndex()
    {
        var focused = GetViewport().GuiGetFocusOwner();
        if (focused == null) return -1;
        for (int i = 0; i < gridContainer.GetChildCount(); i++)
        {
            if (gridContainer.GetChild(i) == focused) return i;
        }
        return -1;
    }
}
