using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// The player's requests, one wide card each: the game's artwork faintly behind, its cover, title,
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
        var margin = Ui.Pad(column, RequestUi.PageMargin, 28, RequestUi.PageMargin, 0);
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
            Button button = RequestUi.Action(Filters[i].Label, () => SetFilter(index), 22);
            button.CustomMinimumSize = new Vector2(0, 52);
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
        var content = Ui.Pad(list, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom, 40);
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
            button.AddThemeStyleboxOverride("normal", i == filterIndex ? Ui.CurrentMarker() : Ui.LiveBox(() => Ui.Box(new Color(1, 1, 1, 0), padX: 18, padY: 8)));
            RequestUi.StyleHover(button);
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
        int waiting = records.Count(record => panel.StateOf(record) == RequestState.Waiting);
        countLabel.Text = records.Count == 0
            ? ""
            : $"{records.Count} {(records.Count == 1 ? "request" : "requests")}" + (waiting > 0 ? $", {waiting} waiting for approval" : "");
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
        IEnumerable<GameRequestRecord> shown = records.Where(record => filter == null || panel.StateOf(record) == filter);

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
            // The shared raised highlight marks the card while it has focus.
            ThemeTypeVariation = "ListButton";
            foreach (string box in new[] { "normal", "pressed", "hover_pressed", "focus" })
            {
                AddThemeStyleboxOverride(box, box == "focus" ? new StyleBoxEmpty() : Ui.LiveBox(() => Ui.Box(Ui.Surface)));
            }
            AddThemeStyleboxOverride("hover", Ui.LiveBox(() => Ui.Box(Ui.SurfaceHi)));

            banner = RequestUi.Backdrop(() => Ui.Radius, 0.16f, true);
            AddChild(banner);

            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 26);
            var pad = Ui.Pad(row, 18, 16, 30, 16);
            pad.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(pad);
            Ui.Fill(pad);

            Panel frame = RequestUi.CoverFrame(new Vector2(90, 135), () => Ui.Rounded(8), out cover);
            initial = Ui.Label(string.IsNullOrEmpty(record.Title) ? "" : record.Title.Substring(0, 1).ToUpperInvariant(), 44, variation: "MutedLabel");
            initial.HorizontalAlignment = HorizontalAlignment.Center;
            initial.VerticalAlignment = VerticalAlignment.Center;
            frame.AddChild(initial);
            frame.MoveChild(initial, 0);
            Ui.Fill(initial);
            Ui.KeepColors(frame);
            row.AddChild(frame);

            var game = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            game.AddThemeConstantOverride("separation", 2);
            yearLabel = RequestUi.Text("", 20, "CaptionLabel");
            yearLabel.Visible = false;
            game.AddChild(yearLabel);
            game.AddChild(RequestUi.Bold(record.Title, 32));
            game.AddChild(RequestUi.Text(record.Platforms.Count > 0 ? string.Join(", ", record.Platforms) : "Any console", 21, "CaptionLabel"));
            row.AddChild(game);

            var facts = new VBoxContainer { CustomMinimumSize = new Vector2(400, 0), Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            facts.AddThemeConstantOverride("separation", 8);
            RequestState state = panel.StateOf(record);
            Control pill = RequestStatus.Pill(state, 19);
            Ui.KeepColors(pill);
            facts.AddChild(Fact("Status", pill));
            if (record.CreatedAt.HasValue) facts.AddChild(Fact("Requested", RequestUi.Text(record.CreatedAt.Value.ToLocalTime().ToString("MMMM d, yyyy"), 21)));
            if (record.UpdatedAt.HasValue && record.CreatedAt.HasValue && (record.UpdatedAt.Value - record.CreatedAt.Value).TotalMinutes > 1)
            {
                facts.AddChild(Fact("Changed", RequestUi.Text(record.UpdatedAt.Value.ToLocalTime().ToString("MMMM d, yyyy"), 21)));
            }
            row.AddChild(facts);
        }

        private static Control Fact(string name, Control value)
        {
            var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            line.AddThemeConstantOverride("separation", 16);
            Label nameLabel = RequestUi.Text(name, 21, "CaptionLabel");
            nameLabel.CustomMinimumSize = new Vector2(140, 0);
            line.AddChild(nameLabel);
            if (value is Label) value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(value);
            return line;
        }

        private async void LoadArt()
        {
            RequestableGame game = await panel.FindGameAsync(record);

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
