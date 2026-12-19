using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// The player's requests, one wide card each: the game's artwork as a banner, its cover, title,
// console, the date it was asked for and a coloured status pill. Filters along the top narrow
// the list to one status.
public partial class MyRequestsPage : Control
{
    private const int CardHeight = 168;

    private static readonly (string Label, RequestState? State)[] Filters =
    {
        ("All", null),
        ("Waiting", RequestState.Waiting),
        ("Approved", RequestState.Approved),
        ("Added", RequestState.Added),
        ("Turned Down", RequestState.TurnedDown)
    };

    private readonly GameRequestPanel panel;
    private readonly List<Button> filterButtons = new List<Button>();
    private readonly List<RequestCard> cards = new List<RequestCard>();

    private VBoxContainer list;
    private ScrollContainer scroll;
    private Label messageLabel;
    private Label countLabel;
    private int filterIndex;
    private List<GameRequestRecord> records;

    public MyRequestsPage()
    {
    }

    public MyRequestsPage(GameRequestPanel panel)
    {
        this.panel = panel;
        Build();
    }

    private void Build()
    {
        MouseFilter = MouseFilterEnum.Ignore;

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 18);
        var margin = Ui.Pad(column, RequestUi.PageMargin, 44, RequestUi.PageMargin, 0);
        AddChild(margin);
        Ui.Fill(margin);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 20);
        var titles = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        titles.AddChild(Ui.Label("My Requests", 44, variation: "TitleLabel"));
        countLabel = Ui.Label("", 22, variation: "CaptionLabel");
        titles.AddChild(countLabel);
        header.AddChild(titles);

        var filterRow = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        filterRow.AddThemeConstantOverride("separation", 10);

        for (int i = 0; i < Filters.Length; i++)
        {
            int index = i;
            var button = new Button { Text = Filters[i].Label, FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 50) };
            button.AddThemeFontSizeOverride("font_size", 21);
            button.Pressed += () => SetFilter(index);
            RequestUi.RingOnFocus(button);
            filterRow.AddChild(button);
            filterButtons.Add(button);
        }

        header.AddChild(filterRow);
        column.AddChild(header);

        messageLabel = Ui.Label("", 26, variation: "CaptionLabel");
        messageLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(messageLabel);

        scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 18);
        var content = Ui.Pad(list, 8, 8, 8, 40);
        scroll.AddChild(content);
        FocusScroller.KeepVisible(scroll, content, 24, vertical: true);
        column.AddChild(scroll);

        StyleFilters();
    }

    public void StyleFilters()
    {
        for (int i = 0; i < filterButtons.Count; i++)
        {
            Button button = filterButtons[i];
            bool current = i == filterIndex;
            Color fill = current ? Appearance.Accent : new Color(Appearance.Text, 0.08f);
            Color ink = current ? (fill.Luminance > 0.55f ? new Color(0.05f, 0.06f, 0.1f) : Colors.White) : Appearance.Text;
            foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus" })
            {
                Color box = state == "hover" && !current ? new Color(Appearance.Text, 0.16f) : fill;
                button.AddThemeStyleboxOverride(state, Ui.Box(box, 25, current ? 0 : 1, new Color(Appearance.Text, 0.18f), 22, 6));
            }
            foreach (string color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" })
            {
                button.AddThemeColorOverride(color, ink);
            }
        }
    }

    public void ShowLoading()
    {
        Clear();
        messageLabel.Text = "Reading your requests...";
        messageLabel.Visible = true;
        countLabel.Text = "";
    }

    public void ShowError(string text)
    {
        Clear();
        messageLabel.Text = text;
        messageLabel.Visible = true;
    }

    public void SetRecords(List<GameRequestRecord> newRecords)
    {
        records = newRecords ?? new List<GameRequestRecord>();
        int waiting = records.Count(record => RequestStatus.FromServer(record.Status) == RequestState.Waiting);
        countLabel.Text = records.Count == 0
            ? ""
            : $"{records.Count} {(records.Count == 1 ? "request" : "requests")}, {waiting} waiting for approval. A game shows in your library once it's added.";
        Fill();
    }

    private void SetFilter(int index)
    {
        if (index == filterIndex) return;
        filterIndex = index;
        StyleFilters();
        Fill();
        filterButtons[index].GrabFocus();
    }

    private void Clear()
    {
        foreach (RequestCard card in cards)
        {
            list.RemoveChild(card);
            card.QueueFree();
        }

        cards.Clear();
    }

    private void Fill()
    {
        Clear();

        if (records == null)
        {
            return;
        }

        RequestState? filter = Filters[filterIndex].State;
        IEnumerable<GameRequestRecord> shown = records.Where(record => filter == null || RequestStatus.FromServer(record.Status) == filter);

        foreach (GameRequestRecord record in shown)
        {
            var card = new RequestCard(panel, record);
            card.Pressed += () => panel.OpenRequest(record);
            list.AddChild(card);
            cards.Add(card);
        }

        for (int i = 0; i < cards.Count; i++)
        {
            cards[i].FocusNeighborTop = i == 0 ? filterButtons[filterIndex].GetPath() : cards[i - 1].GetPath();
            cards[i].FocusNeighborBottom = i == cards.Count - 1 ? cards[i].GetPath() : cards[i + 1].GetPath();
            cards[i].FocusNeighborLeft = cards[i].GetPath();
            cards[i].FocusNeighborRight = cards[i].GetPath();
        }

        foreach (Button button in filterButtons)
        {
            button.FocusNeighborBottom = cards.Count > 0 ? cards[0].GetPath() : button.GetPath();
        }

        messageLabel.Visible = cards.Count == 0;
        messageLabel.Text = records.Count == 0
            ? "You haven't requested any games yet. Find one in Discover or Search, then press Request."
            : "No requests with this status.";
    }

    // Focus goes to the first request, or to the filters when the list is empty.
    public void FocusDefault()
    {
        if (cards.Count > 0) cards[0].GrabFocus();
        else filterButtons[filterIndex].GrabFocus();
    }

    public bool Owns(Control control) => control != null && IsAncestorOf(control);

    public bool IsFilter(Control control) => control is Button button && filterButtons.Contains(button);

    public bool IsFirstCard(Control control) => cards.Count > 0 && control == cards[0];

    // One request, laid out like a request card in a media request app.
    private partial class RequestCard : Button
    {
        private readonly GameRequestPanel panel;
        private readonly GameRequestRecord record;
        private TextureRect banner;
        private TextureRect cover;
        private Label initial;
        private Label yearLabel;

        public RequestCard()
        {
        }

        public RequestCard(GameRequestPanel panel, GameRequestRecord record)
        {
            this.panel = panel;
            this.record = record;
            Build();
            LoadArt();
        }

        private void Build()
        {
            FocusMode = FocusModeEnum.All;
            CustomMinimumSize = new Vector2(0, CardHeight);
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            ClipChildren = ClipChildrenMode.AndDraw;
            var fill = new Color(0.12f, 0.13f, 0.17f);
            AddThemeStyleboxOverride("normal", Ui.Box(fill, 12));
            AddThemeStyleboxOverride("hover", Ui.Box(fill.Lightened(0.06f), 12));
            AddThemeStyleboxOverride("pressed", Ui.Box(fill, 12));
            AddThemeStyleboxOverride("hover_pressed", Ui.Box(fill, 12));
            AddThemeStyleboxOverride("focus", Ui.Box(fill, 12));
            RequestUi.RingOnFocus(this);

            banner = new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                MouseFilter = MouseFilterEnum.Ignore,
                TextureFilter = TextureFilterEnum.Linear
            };
            AddChild(banner);
            Ui.Fill(banner);
            AddChild(RequestUi.Fade(new Color(0.12f, 0.13f, 0.17f, 0.72f), new Color(0.12f, 0.13f, 0.17f, 1.0f), true));

            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 26);
            var pad = Ui.Pad(row, 18, 16, 30, 16);
            pad.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(pad);
            Ui.Fill(pad);

            Panel frame = RequestUi.CoverFrame(new Vector2(90, 135), 8, out cover);
            initial = Ui.Label(string.IsNullOrEmpty(record.Title) ? "" : record.Title.Substring(0, 1).ToUpperInvariant(), 44, new Color(1, 1, 1, 0.3f));
            initial.HorizontalAlignment = HorizontalAlignment.Center;
            initial.VerticalAlignment = VerticalAlignment.Center;
            frame.AddChild(initial);
            frame.MoveChild(initial, 0);
            Ui.Fill(initial);
            row.AddChild(frame);

            var game = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            game.AddThemeConstantOverride("separation", 2);
            yearLabel = RequestUi.Text("", 20, new Color(1, 1, 1, 0.7f));
            yearLabel.Visible = false;
            game.AddChild(yearLabel);
            game.AddChild(RequestUi.Bold(record.Title, 32, Colors.White));
            game.AddChild(RequestUi.Text(record.Platforms.Count > 0 ? string.Join(", ", record.Platforms) : "Any console", 21, new Color(1, 1, 1, 0.8f)));
            row.AddChild(game);

            var facts = new VBoxContainer { CustomMinimumSize = new Vector2(560, 0), Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            facts.AddThemeConstantOverride("separation", 8);
            RequestState state = RequestStatus.FromServer(record.Status);
            facts.AddChild(Fact("Status", RequestStatus.Pill(state, 19)));
            if (record.CreatedAt.HasValue) facts.AddChild(Fact("Requested", RequestUi.Text(record.CreatedAt.Value.ToLocalTime().ToString("MMMM d, yyyy"), 21, new Color(1, 1, 1, 0.85f))));
            if (record.UpdatedAt.HasValue && record.CreatedAt.HasValue && (record.UpdatedAt.Value - record.CreatedAt.Value).TotalMinutes > 1)
            {
                facts.AddChild(Fact("Changed", RequestUi.Text(record.UpdatedAt.Value.ToLocalTime().ToString("MMMM d, yyyy"), 21, new Color(1, 1, 1, 0.85f))));
            }
            row.AddChild(facts);
        }

        private static Control Fact(string name, Control value)
        {
            var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            line.AddThemeConstantOverride("separation", 16);
            Label nameLabel = RequestUi.Bold(name, 21, new Color(1, 1, 1, 0.95f));
            nameLabel.CustomMinimumSize = new Vector2(140, 0);
            line.AddChild(nameLabel);
            if (value is Label) value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(value);
            return line;
        }

        private async void LoadArt()
        {
            RequestableGame game = await panel.FindGameAsync(record.Title);

            if (game == null || !IsInstanceValid(this))
            {
                return;
            }

            if (game.Year.HasValue)
            {
                yearLabel.Text = game.Year.ToString();
                yearLabel.Visible = true;
            }

            Texture2D coverTexture = await panel.Art.GetCoverAsync(game, 180);

            if (!IsInstanceValid(this))
            {
                return;
            }

            if (coverTexture != null)
            {
                cover.Texture = coverTexture;
                initial.Text = "";
            }

            string bannerUrl = game.Screenshots.FirstOrDefault() ?? game.CoverUrl;
            Texture2D bannerTexture = string.IsNullOrEmpty(bannerUrl) ? null : await panel.Art.GetAsync(bannerUrl, 640);

            if (IsInstanceValid(this) && bannerTexture != null)
            {
                banner.Texture = bannerTexture;
            }
        }
    }
}
