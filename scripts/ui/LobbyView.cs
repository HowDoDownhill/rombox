using Godot;
using System;
using System.Collections.Generic;

// The lobby in the panel beside the game list: the game on top, the players under it, then the join
// code, the browser link and the mode as setting rows, the main button and Leave Lobby.
// MainSceneNetplayHandler decides what it shows and what the buttons do.
public class LobbyView
{
    public record Player(string Name, string Tag, string State, bool IsReady);

    private const int CoverHeight = 132;
    private const int CoverWidth = 200;
    private static int CoverRadius => Ui.Radius;
    private const int PlayersPerColumn = 5;
    private const int RowPadding = 16;

    private static Color ReadyDot => new Color(Appearance.IsLight ? "2e9e55" : "58c77a");
    private static readonly Font Bold = GD.Load<Font>("res://assets/fonts/Inter-Bold.woff2");

    public LobbyRow Code { get; }
    public LobbyRow BrowserLink { get; }
    public LobbyRow Mode { get; }
    public Button Action { get; }
    public Button Leave { get; }

    // The buttons from top to bottom.
    public IReadOnlyList<Button> Buttons { get; }

    // What the A button does on the selected row, for the prompt in the footer.
    public event Action SelectionChanged;

    private readonly Panel cover;
    private readonly TextureRect coverPicture;
    private readonly Label title;
    private readonly Label system;
    private readonly Label hint;
    private readonly Label playersHeading;
    private readonly GridContainer players;
    private readonly Panel progress;

    public LobbyView(Control panel)
    {
        var page = new VBoxContainer();
        page.AddThemeConstantOverride("separation", 0);
        MarginContainer inset = Ui.Pad(page, 26, 26, 26, 18);
        inset.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        panel.AddChild(inset);

        coverPicture = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore };
        cover = new Panel { ClipChildren = CanvasItem.ClipChildrenMode.Only, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        cover.AddThemeStyleboxOverride("panel", Ui.LiveBox(() => Ui.Box(Colors.White, CoverRadius)));
        cover.AddChild(coverPicture);
        Ui.Fill(coverPicture);
        CardShine.Attach(cover, cover);

        title = Ui.Label("", 38, variation: "TitleLabel");
        title.AddThemeFontOverride("font", Bold);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.MaxLinesVisible = 2;
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        system = Ui.Label("", 24, variation: "CaptionLabel");
        hint = Ui.Label("", 24, variation: "AccentLabel");
        hint.AddThemeFontOverride("font", Bold);

        var facts = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        facts.AddThemeConstantOverride("separation", 4);
        facts.AddChild(title);
        facts.AddChild(system);
        facts.AddChild(hint);

        var game = new HBoxContainer { CustomMinimumSize = new Vector2(0, CoverHeight) };
        game.AddThemeConstantOverride("separation", 24);
        game.AddChild(cover);
        game.AddChild(facts);
        page.AddChild(game);

        playersHeading = Ui.Label("", 20, variation: "CaptionLabel");
        page.AddChild(Ui.Pad(playersHeading, RowPadding, 20, 0, 8));

        players = new GridContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        players.AddThemeConstantOverride("h_separation", 6);
        players.AddThemeConstantOverride("v_separation", 6);
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = false };
        scroll.AddChild(players);
        page.AddChild(scroll);

        Code = new LobbyRow("Join Code");
        BrowserLink = new LobbyRow("Browser Link");
        Mode = new LobbyRow("Mode");
        Action = Ui.Button("");
        Action.Name = "LobbyAction";
        Action.CustomMinimumSize = new Vector2(0, 74);
        Action.ClipText = true;
        Action.AddThemeFontOverride("font", Bold);
        Action.AddThemeFontSizeOverride("font_size", 30);

        // The main button keeps a face of its own, also while it isn't selected.
        Action.AddThemeStyleboxOverride("normal", Ui.LiveBox(() => Ui.Box(Ui.SurfaceHi, padX: 18)));
        Action.AddThemeStyleboxOverride("hover", Ui.LiveBox(() => Ui.Box(Ui.SurfaceHi, padX: 18)));
        Action.AddThemeStyleboxOverride("disabled", Ui.LiveBox(() => Ui.Box(Ui.Surface, padX: 18)));

        // Behind the button's own box, so the text and the selection stay on top.
        progress = new Panel { ShowBehindParent = true, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        progress.AddThemeStyleboxOverride("panel", Ui.LiveBox(() => Ui.Box(Ui.AccentDim)));
        Action.AddChild(progress);
        Leave = Ui.Button("Leave Lobby");
        Leave.Name = "LobbyLeave";
        Leave.CustomMinimumSize = new Vector2(0, 54);

        Buttons = new Button[] { Code, BrowserLink, Mode, Action, Leave };
        var controls = new VBoxContainer();
        controls.AddThemeConstantOverride("separation", 2);

        foreach (Button button in Buttons)
        {
            if (button == Action)
            {
                controls.AddChild(Ui.Spacer(height: 10));
            }

            controls.AddChild(button);

            // Left and right belong to the row, so they never move the selection into the game list.
            button.FocusNeighborLeft = new NodePath(".");
            button.FocusNeighborRight = new NodePath(".");
            button.FocusEntered += () => SelectionChanged?.Invoke();

            if (button == Action)
            {
                controls.AddChild(Ui.Spacer(height: 4));
            }
        }

        page.AddChild(Ui.Pad(controls, 0, 14, 0, 0));
    }

    public void ShowGame(string name, string systemName, string lanHint)
    {
        title.Text = name;
        system.Text = systemName ?? "";
        system.Visible = !string.IsNullOrEmpty(systemName);
        hint.Text = lanHint ?? "";
        hint.Visible = !string.IsNullOrEmpty(lanHint);
    }

    public void ShowCover(Texture2D picture)
    {
        cover.Visible = picture != null;
        coverPicture.Texture = picture;

        if (picture != null)
        {
            float width = CoverHeight * (float)picture.GetWidth() / Math.Max(1, picture.GetHeight());
            float fit = Math.Min(1f, CoverWidth / width);
            cover.CustomMinimumSize = new Vector2(width * fit, CoverHeight * fit);
        }
    }

    public void ShowPlayers(IReadOnlyList<Player> shown)
    {
        foreach (Node row in players.GetChildren())
        {
            players.RemoveChild(row);
            row.QueueFree();
        }

        playersHeading.Text = $"Players  {shown.Count}";
        players.Columns = shown.Count > PlayersPerColumn ? 2 : 1;

        foreach (Player player in shown)
        {
            players.AddChild(PlayerRow(player));
        }
    }

    public void ShowAction(string text, bool usable)
    {
        progress.Visible = false;
        Action.RemoveThemeColorOverride("font_disabled_color");
        Action.Text = text;
        Action.Disabled = !usable;
    }

    // The main button while something for the game is on its way. share runs from 0 to 1.
    public void ShowDownload(string text, float share)
    {
        ShowAction(text, false);
        Action.AddThemeColorOverride("font_disabled_color", Ui.Text);
        progress.Visible = share > 0;
        progress.AnchorRight = share;
        progress.AnchorBottom = 1;
    }

    private static Control PlayerRow(Player player)
    {
        var dot = new Panel { CustomMinimumSize = new Vector2(13, 13), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        dot.AddThemeStyleboxOverride("panel", Ui.LiveBox(() => Ui.Box(player.IsReady ? ReadyDot : Appearance.WarningText, Ui.Rounded(7))));

        Label name = Ui.Label(player.Name);
        name.AddThemeFontOverride("font", Bold);
        Label tag = Ui.Label(player.Tag, 19, variation: "CaptionLabel");
        Label state = Ui.Label(player.State, 23, variation: "CaptionLabel");
        state.HorizontalAlignment = HorizontalAlignment.Right;

        var line = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        line.AddChild(name);
        line.AddChild(tag);
        line.AddChild(state);
        line.Resized += () => LayOutPlayer(line.Size, name, tag, state);

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 14);
        row.AddChild(dot);
        row.AddChild(line);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(0, 56), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", Ui.LiveBox(() => Ui.Box(Ui.Surface, padX: RowPadding)));
        panel.AddChild(row);
        return panel;
    }

    // The most of a player's line that the state takes from a long name.
    private const float LongestState = 0.72f;
    private const float PlayerGap = 14;

    // The name, the tag right behind it, and the state at the right edge. When they don't all fit, the
    // name is cut short first, and the state only once it would fill most of the line.
    private static void LayOutPlayer(Vector2 size, Label name, Label tag, Label state)
    {
        float nameWidth = FullWidth(name);
        float tagWidth = tag.Text == "" ? 0 : FullWidth(tag) + PlayerGap;
        float free = size.X - tagWidth - PlayerGap;
        float stateWidth = Mathf.Min(FullWidth(state), Mathf.Max(free - nameWidth, free * LongestState));
        nameWidth = Mathf.Max(0, Mathf.Min(nameWidth, free - stateWidth));

        Place(name, 0, nameWidth, size.Y);
        Place(tag, nameWidth + PlayerGap, tagWidth, size.Y);
        Place(state, size.X - stateWidth, stateWidth, size.Y);
    }

    private static float FullWidth(Label label)
    {
        label.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        return Mathf.Ceil(label.GetMinimumSize().X);
    }

    private static void Place(Label label, float left, float width, float height)
    {
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Position = new Vector2(left, 0);
        label.Size = new Vector2(width, height);
    }
}

// A line of the lobby with its name on the left and its value on the right. Left and right change
// the value of a row with choices.
public partial class LobbyRow : Button
{
    public event Action<int> Stepped;

    private readonly Label value;

    public LobbyRow()
    {
    }

    public LobbyRow(string name)
    {
        Name = "Lobby" + name.Replace(" ", "");
        Text = name;
        ThemeTypeVariation = "ListButton";
        Alignment = HorizontalAlignment.Left;
        CustomMinimumSize = new Vector2(0, 54);

        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
        {
            AddThemeStyleboxOverride(state, Ui.LiveBox(() => Ui.Box(new Color(1, 1, 1, 0), padX: 16)));
        }

        value = Ui.Label("", 24, variation: "CaptionLabel");
        value.HorizontalAlignment = HorizontalAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        AddChild(value);
        Ui.Fill(value);
        value.OffsetRight = -16;
    }

    // dimmed is for a row that can't be used here. A row that only informs stays easy to read.
    public void Show(string text, bool usable, bool dimmed = false)
    {
        bool hasChoices = usable && Stepped != null;
        value.Text = hasChoices ? $"‹  {text}  ›" : text;
        Visible = true;
        Disabled = !usable;
        Modulate = new Color(1, 1, 1, dimmed ? 0.5f : 1f);
        AddThemeColorOverride("font_disabled_color", Ui.Text);
    }

    public override void _GuiInput(InputEvent @event)
    {
        int direction = @event.IsActionPressed("ui_left") ? -1 : @event.IsActionPressed("ui_right") ? 1 : 0;

        if (direction != 0 && Stepped != null && !Disabled)
        {
            Stepped(direction);
            AcceptEvent();
        }
    }
}
