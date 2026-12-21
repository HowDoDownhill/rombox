using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// One game, laid out like a film's page in a media request app: its artwork blurred across the
// background, the cover on the left, then the title, year, consoles and genres, a status badge
// and a large Request button. Below sit the summary and a box of facts.
public partial class GameRequestDetailPage : Control
{
    private const int CoverWidth = 300;
    private const int CoverHeight = 450;

    private readonly GameRequestPanel panel;

    private TextureRect backdrop;
    private TextureRect cover;
    private Label initialLabel;
    private Label titleLabel;
    private Label yearLabel;
    private Label factsLabel;
    private PanelContainer statusPill;
    private Button requestButton;
    private Button backButton;
    private Label messageLabel;
    private Label playNote;
    private Label summaryLabel;
    private VBoxContainer factsRows;

    private int shown;

    public RequestableGame Game { get; private set; }

    public GameRequestDetailPage()
    {
    }

    public GameRequestDetailPage(GameRequestPanel panel)
    {
        this.panel = panel;
        Build();
    }

    private void Build()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;

        backdrop = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
            Modulate = new Color(1, 1, 1, 0.6f),
            TextureFilter = TextureFilterEnum.Linear
        };
        AddChild(backdrop);
        Ui.Fill(backdrop);
        AddChild(RequestUi.Fade(new Color(0, 0, 0, 0.5f), new Color(0, 0, 0, 0.94f), false));

        var margin = Ui.Pad(new VBoxContainer(), RequestUi.PageMargin, 56, RequestUi.PageMargin, 40);
        AddChild(margin);
        Ui.Fill(margin);
        var page = margin.GetChild<VBoxContainer>(0);
        page.AddThemeConstantOverride("separation", 44);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 48);
        page.AddChild(header);

        Panel frame = RequestUi.CoverFrame(new Vector2(CoverWidth, CoverHeight), 12, out cover);
        initialLabel = Ui.Label("", 120, new Color(1, 1, 1, 0.3f));
        initialLabel.HorizontalAlignment = HorizontalAlignment.Center;
        initialLabel.VerticalAlignment = VerticalAlignment.Center;
        frame.AddChild(initialLabel);
        frame.MoveChild(initialLabel, 0);
        Ui.Fill(initialLabel);
        header.AddChild(frame);

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.End };
        info.AddThemeConstantOverride("separation", 10);
        header.AddChild(info);

        statusPill = RequestStatus.Pill(RequestState.None, 20);
        info.AddChild(statusPill);

        var titleLine = new HBoxContainer();
        titleLine.AddThemeConstantOverride("separation", 16);
        titleLabel = RequestUi.Bold("", 60, Colors.White, true);
        titleLabel.MaxLinesVisible = 2;
        titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        titleLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        titleLine.AddChild(titleLabel);
        info.AddChild(titleLine);

        yearLabel = RequestUi.Text("", 30, new Color(1, 1, 1, 0.7f));
        info.AddChild(yearLabel);

        factsLabel = RequestUi.Text("", 24, new Color(1, 1, 1, 0.8f));
        info.AddChild(factsLabel);

        info.AddChild(Ui.Spacer(0, 18));

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 18);
        requestButton = RequestUi.AccentButton("Request");
        requestButton.Pressed += () => panel.OpenPlatformDialog(Game);
        buttons.AddChild(requestButton);
        backButton = RequestUi.PlainButton("Back");
        backButton.Pressed += panel.GoBack;
        buttons.AddChild(backButton);
        info.AddChild(buttons);

        playNote = RequestUi.Text("", 22, new Color(1, 0.86f, 0.6f), true);
        playNote.Visible = false;
        info.AddChild(playNote);

        messageLabel = RequestUi.Text("", 22, new Color(1, 1, 1, 0.85f), true);
        messageLabel.CustomMinimumSize = new Vector2(0, 30);
        info.AddChild(messageLabel);

        var lower = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        lower.AddThemeConstantOverride("separation", 56);
        page.AddChild(lower);

        var overview = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        overview.AddThemeConstantOverride("separation", 12);
        overview.AddChild(RequestUi.Bold("Overview", 30, Colors.White));
        summaryLabel = RequestUi.Text("", 23, new Color(1, 1, 1, 0.85f), true);
        summaryLabel.MaxLinesVisible = 8;
        summaryLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        summaryLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        overview.AddChild(summaryLabel);
        lower.AddChild(overview);

        factsRows = new VBoxContainer();
        factsRows.AddThemeConstantOverride("separation", 0);
        var factsBox = new PanelContainer { CustomMinimumSize = new Vector2(520, 0), SizeFlagsVertical = SizeFlags.ShrinkBegin };
        factsBox.AddThemeStyleboxOverride("panel", Ui.Box(new Color(0, 0, 0, 0.35f), 12, 1, new Color(1, 1, 1, 0.16f), 0, 4));
        factsBox.AddChild(factsRows);
        lower.AddChild(factsBox);
    }

    public void Show(RequestableGame game)
    {
        Game = game;
        shown++;
        messageLabel.Text = "";
        backdrop.Texture = null;
        cover.Texture = null;
        initialLabel.Text = string.IsNullOrEmpty(game.Title) ? "" : game.Title.Substring(0, 1).ToUpperInvariant();
        Refresh();
        LoadArt(game, shown);

        if (!game.HasDetails && !string.IsNullOrEmpty(game.IgdbId))
        {
            LoadDetails(game, shown);
        }
    }

    private async void LoadDetails(RequestableGame game, int ticket)
    {
        RequestableGame details = await panel.GetDetailsAsync(game);

        if (ticket != shown || !IsInstanceValid(this))
        {
            return;
        }

        if (details == null)
        {
            if (string.IsNullOrWhiteSpace(Game.Summary)) summaryLabel.Text = "No summary for this game.";
            return;
        }

        Game = details;
        Refresh();
        LoadArt(details, ticket);
    }

    private async void LoadArt(RequestableGame game, int ticket)
    {
        Texture2D coverTexture = await panel.Art.GetCoverAsync(game, CoverWidth * 2);

        if (ticket != shown || !IsInstanceValid(this))
        {
            return;
        }

        if (coverTexture != null)
        {
            cover.Texture = coverTexture;
            initialLabel.Text = "";
        }

        string backdropUrl = game.Screenshots.FirstOrDefault() ?? game.CoverUrl;
        Texture2D blurred = await panel.Art.GetBlurredAsync(backdropUrl);

        if (ticket == shown && IsInstanceValid(this) && (blurred != null || backdrop.Texture == null))
        {
            backdrop.Texture = blurred ?? coverTexture;
        }
    }

    // Shows the game's details and where it stands. Called again after a request is sent.
    public void Refresh()
    {
        RequestableGame game = Game;

        if (game == null)
        {
            return;
        }

        RequestState state = panel.StateOf(game);
        RequestStatus.SetPill(statusPill, state, 20);
        titleLabel.Text = game.Title;
        yearLabel.Text = game.Year?.ToString() ?? "";
        yearLabel.Visible = game.Year.HasValue;

        var facts = new List<string>();
        if (game.Platforms.Count > 0) facts.Add(ShortList(game.Platforms, 3));
        if (game.Genres.Count > 0) facts.Add(ShortList(game.Genres, 3));
        factsLabel.Text = string.Join("   |   ", facts);

        summaryLabel.Text = string.IsNullOrWhiteSpace(game.Summary)
            ? (string.IsNullOrEmpty(game.IgdbId) ? "No summary for this game." : "Reading the game's details...")
            : game.Summary.Trim();

        if (game.HasDetails && string.IsNullOrWhiteSpace(game.Summary))
        {
            summaryLabel.Text = "No summary for this game.";
        }

        bool hasConsole = panel.RequestableConsolesFor(game).Count > 0;
        playNote.Visible = !panel.CanPlay(game) || !hasConsole;
        playNote.Text = hasConsole
            ? "RomBox has no emulator for this game's consoles yet. You can still request it, and it will be on the server when RomBox can play it."
            : game.Platforms.Count == 0
                ? "The request server doesn't say which consoles this game came out on, so it can't be requested."
                : "The server can't fetch games for this game's consoles yet, so it can't be requested.";

        // A game in the library can still be requested for a console it isn't there on.
        bool inLibrary = state == RequestState.InLibrary;
        bool hasOpenRequest = panel.RequestFor(game) is GameRequestRecord request && !GameRequestPanel.CanRequest(RequestStatus.FromServer(request.Status));
        bool canRequest = !string.IsNullOrEmpty(game.IgdbId)
            && (inLibrary ? !hasOpenRequest && panel.ConsolesToRequest(game).Count > 0 : hasConsole && GameRequestPanel.CanRequest(state));
        requestButton.Visible = canRequest;
        requestButton.Text = state == RequestState.TurnedDown || state == RequestState.Cancelled ? "Request Again" : inLibrary ? "Request for Another Console" : "Request";

        FillFacts(game, state);
    }

    private void FillFacts(RequestableGame game, RequestState state)
    {
        foreach (Node child in factsRows.GetChildren())
        {
            factsRows.RemoveChild(child);
            child.QueueFree();
        }

        AddFact("Status", state == RequestState.None ? "Not requested yet" : state == RequestState.InLibrary ? panel.DescribeInLibrary(game) : RequestStatus.Describe(state), state == RequestState.None ? null : RequestStatus.ColorOf(state).Lightened(0.35f));

        GameRequestRecord request = panel.RequestFor(game);
        if (request?.CreatedAt != null) AddFact("Requested", request.CreatedAt.Value.ToLocalTime().ToString("MMMM d, yyyy"));
        if (request != null && request.Platforms.Count > 0) AddFact("Requested for", string.Join(", ", request.Platforms));
        if (game.ReleaseDate.HasValue) AddFact("Released", game.ReleaseDate.Value.ToString("MMMM d, yyyy"));
        if (game.Platforms.Count > 0) AddFact("Consoles", string.Join(", ", game.Platforms));
        if (state != RequestState.InLibrary)
        {
            var playableConsoles = panel.ConsolesFor(game);
            AddFact("Playable on", playableConsoles.Count == 0 ? "None yet" : string.Join(", ", playableConsoles.Select(console => console.Name)));
        }
        if (game.Genres.Count > 0) AddFact("Genres", string.Join(", ", game.Genres));
        if (game.Companies.Count > 0) AddFact("Made by", ShortList(game.Companies, 3));
        if (game.Rating.HasValue) AddFact("Rating", $"{Math.Round(game.Rating.Value)} out of 100");
    }

    private void AddFact(string name, string value, Color? valueColor = null)
    {
        if (factsRows.GetChildCount() > 0)
        {
            var line = new ColorRect { Color = new Color(1, 1, 1, 0.12f), CustomMinimumSize = new Vector2(0, 1), MouseFilter = MouseFilterEnum.Ignore };
            factsRows.AddChild(line);
        }

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 20);
        Label nameLabel = RequestUi.Bold(name, 21, new Color(1, 1, 1, 0.9f));
        nameLabel.CustomMinimumSize = new Vector2(170, 0);
        nameLabel.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        row.AddChild(nameLabel);
        Label valueLabel = RequestUi.Text(value, 21, valueColor ?? new Color(1, 1, 1, 0.75f), true);
        valueLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        valueLabel.HorizontalAlignment = HorizontalAlignment.Right;
        valueLabel.MaxLinesVisible = 3;
        valueLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.AddChild(valueLabel);
        factsRows.AddChild(Ui.Pad(row, 22, 12, 22, 12));
    }

    private static string ShortList(List<string> items, int count)
    {
        return items.Count <= count ? string.Join(", ", items) : string.Join(", ", items.Take(count)) + $" and {items.Count - count} more";
    }

    public void RefreshLook()
    {
        RequestUi.StyleAccent(requestButton);
    }

    public void ShowMessage(string text)
    {
        messageLabel.Text = text ?? "";
    }

    public void FocusDefault()
    {
        if (requestButton.Visible) requestButton.GrabFocus();
        else backButton.GrabFocus();
    }

    public bool Owns(Control control) => control != null && IsAncestorOf(control);
}
