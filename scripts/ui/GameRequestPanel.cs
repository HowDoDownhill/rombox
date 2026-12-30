using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

// Request a Game, laid out like Settings: a title bar, a sidebar and a page as raised panels, and
// a bar of button prompts. The sidebar holds three pages:
// - Discover: a search bar over rows of covers (your requests, popular games, new releases,
//   games just added to the library).
// - Search: an on-screen keyboard beside a wall of covers that fills in as you type.
// - My Requests: one card per request with its status, and filters along the top.
// Picking a cover opens the game's page, and Request on that page asks which console to send.
// A keyboard types straight into the search. A controller uses the on-screen keys.
public partial class GameRequestPanel : UiPanel
{
    private enum Page { Discover, Search, Detail, MyRequests }

    private const int SidebarWidth = 300;
    // As tall as the bars on RomBox's other pages.
    private const int BarHeight = 80;
    private const int RowCoverWidth = 176;
    private const int GridCoverWidth = 160;
    private const int RowLength = 20;
    private const int MaximumQueryLength = 60;
    private const int MaximumResults = 60;
    private const double TypingPause = 0.6;
    // The actions X and Y are bound to on RomBox's game pages, for their glyphs in the bar of prompts.
    private const string DeleteAction = "DeleteGame";
    private const string SearchAction = "ToggleDownloadsPage";

    private static readonly string[] KeyRows = { "ABCDEF", "GHIJKL", "MNOPQR", "STUVWX", "YZ1234", "567890" };

    // Set by the main scene before opening.
    public Func<GameRequestsClient> ClientFactory;
    // What the library holds now. Read each time the panel opens.
    public Func<LibraryGameIndex> Library;
    public Func<long, Task<string>> LibraryCoverPath;
    // RomM slugs of the consoles RomBox can play on this computer.
    public Func<HashSet<string>> PlayableSystems;
    public string ArtDirectory;

    public GameRequestsClient Client { get; private set; }
    public RequestArt Art { get; private set; }

    private Page page = Page.Discover;
    private readonly List<Page> history = new List<Page>();
    private readonly Dictionary<Page, Control> lastFocus = new Dictionary<Page, Control>();

    private List<GameRequestRecord> myRequests;
    private HashSet<string> playableSlugs = new HashSet<string>();
    private Task<List<GameRequestRecord>> myRequestsLoading;
    // Finding requested games by name is a search on the server each, so a few run at a time.
    private readonly System.Threading.SemaphoreSlim lookupSlots = new System.Threading.SemaphoreSlim(3);
    private readonly Dictionary<string, RequestableGame> gamesByTitle = new Dictionary<string, RequestableGame>();
    private readonly Dictionary<string, Task<RequestableGame>> titleLookups = new Dictionary<string, Task<RequestableGame>>();
    private readonly Dictionary<string, RequestableGame> detailsById = new Dictionary<string, RequestableGame>();
    private int discoverLoad;
    private int searchLoad;
    private int requestOpening;

    // Sidebar
    private Button discoverNav;
    private Button searchNav;
    private Button myRequestsNav;
    private Label accountLabel;
    private Button searchPrompt;
    private Button deletePrompt;
    private PanelContainer searchFieldBox;
    private TextureRect searchFieldIcon;

    // Pages
    private Control pageHost;
    private Control discoverPage;
    private Button searchBar;
    private RowPage discoverRows;
    private Control searchPage;
    private Label searchField;
    private GridContainer keyGrid;
    private readonly List<Button> keys = new List<Button>();
    private Label searchHeading;
    private Label searchStatus;
    private CardGrid searchResults;
    private Timer typingTimer;
    private GameRequestDetailPage detailPage;
    private MyRequestsPage myRequestsPage;
    private GameRequestPlatformDialog platformDialog;

    private string query = "";
    private string searchedQuery;

    public GameRequestPanel()
    {
        BackdropDim = 0.0f;
        Transition = PanelTransition.Fade;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // The page covers the library, so its frost blurs the background the two share.
        UseMica = false;
        ContentRoot = BuildChrome();
        base._Ready();
        ZIndex = 200;

        GetViewport().GuiFocusChanged += RememberFocus;
    }

    public override void _ExitTree()
    {
        GetViewport().GuiFocusChanged -= RememberFocus;
    }

    private void RememberFocus(Control focused)
    {
        if (focused != null && IsInstanceValid(focused) && pageHost.IsAncestorOf(focused) && !platformDialog.Owns(focused))
        {
            lastFocus[page] = focused;
        }
    }

    private Control BuildChrome()
    {
        // The same moving background as the pages underneath.
        var root = new PanelContainer();
        AddChild(root);
        Ui.Fill(root);
        root.AddChild(new ColorRect { Material = GD.Load<Material>(FishPaths.BackgroundMaterial), MouseFilter = MouseFilterEnum.Stop });

        var layers = new Control { MouseFilter = MouseFilterEnum.Ignore };
        root.AddChild(layers);

        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", Ui.PanelGap);
        MarginContainer frame = Ui.Pad(rows, Ui.PanelGap, Ui.PanelGap, Ui.PanelGap, Ui.PanelGap);
        layers.AddChild(frame);
        Ui.Fill(frame);

        Label title = Ui.Label("Game Requests", variation: "DisplayLabel");
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.VerticalAlignment = VerticalAlignment.Center;
        rows.AddChild(Bar(title));

        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", Ui.PanelGap);
        rows.AddChild(columns);
        columns.AddChild(BuildSidebar());

        PanelContainer pagePanel = Surface();
        pagePanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        columns.AddChild(pagePanel);
        pageHost = new Control { ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
        pagePanel.AddChild(pageHost);

        rows.AddChild(Bar(BuildPrompts()));

        discoverPage = BuildDiscoverPage();
        searchPage = BuildSearchPage();
        detailPage = new GameRequestDetailPage(this);
        myRequestsPage = new MyRequestsPage(this);

        foreach (Control pageControl in new[] { discoverPage, searchPage, detailPage, myRequestsPage })
        {
            pageHost.AddChild(pageControl);
            Ui.Fill(pageControl);
            pageControl.Visible = false;
        }

        platformDialog = new GameRequestPlatformDialog(this);
        layers.AddChild(platformDialog);
        Ui.Fill(platformDialog);

        typingTimer = new Timer { OneShot = true, WaitTime = TypingPause };
        typingTimer.Timeout += () => Search(false);
        AddChild(typingTimer);

        return root;
    }

    private static PanelContainer Surface()
    {
        var panel = new PanelContainer();
        Ui.Raise(panel);
        PanelLight.RaiseEdge(panel, Ui.PanelRadius);
        return panel;
    }

    private static Control Bar(Control content)
    {
        PanelContainer bar = Surface();
        bar.CustomMinimumSize = new Vector2(0, BarHeight);
        bar.AddChild(content);
        return bar;
    }

    private Control BuildPrompts()
    {
        var prompts = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        prompts.AddThemeConstantOverride("separation", 42);
        prompts.AddChild(Ui.GroupHint("Pages", () => StepPage(1), PadInput.LB, PadInput.RB));
        deletePrompt = Ui.Hint(DeleteAction, "Delete");
        prompts.AddChild(deletePrompt);
        searchPrompt = Ui.Hint(SearchAction, "Search");
        prompts.AddChild(searchPrompt);
        prompts.AddChild(Ui.Hint("Select", "Select"));
        prompts.AddChild(Ui.Hint("Back", "Back"));
        return Ui.Pad(prompts, 24, 0, 29, 0);
    }

    private Control BuildSidebar()
    {
        PanelContainer sidebar = Surface();
        sidebar.CustomMinimumSize = new Vector2(SidebarWidth, 0);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 6);
        sidebar.AddChild(Ui.Pad(column, 12, 12, 12, 20));

        discoverNav = NavButton("Discover", "home", () => SwitchTo(Page.Discover));
        searchNav = NavButton("Search", "search", () => SwitchTo(Page.Search));
        myRequestsNav = NavButton("My Requests", "inbox", () => SwitchTo(Page.MyRequests));
        column.AddChild(discoverNav);
        column.AddChild(searchNav);
        column.AddChild(myRequestsNav);

        column.AddChild(Ui.Spacer(0, 0, true));

        accountLabel = Ui.Label("", 19, variation: "CaptionLabel");
        accountLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(Ui.Pad(accountLabel, 14, 0, 0, 0));

        return sidebar;
    }

    private static Button NavButton(string text, string icon, Action pressed)
    {
        Button button = Ui.Button(text, pressed);
        button.Icon = Ui.NavIcon(icon);
        button.Alignment = HorizontalAlignment.Left;
        button.CustomMinimumSize = new Vector2(0, 58);
        button.AddThemeConstantOverride("icon_max_width", 28);
        button.AddThemeConstantOverride("h_separation", 16);
        button.AddThemeFontSizeOverride("font_size", 24);
        return button;
    }

    private void MarkNav()
    {
        Page section = page == Page.Detail ? history.LastOrDefault(entry => entry != Page.Detail) : page;

        foreach (var (button, owner) in new[] { (discoverNav, Page.Discover), (searchNav, Page.Search), (myRequestsNav, Page.MyRequests) })
        {
            if (owner == section) button.AddThemeStyleboxOverride("normal", Ui.CurrentMarker());
            else button.RemoveThemeStyleboxOverride("normal");
        }
    }

    private Button NavFor(Page target)
    {
        Page section = target == Page.Detail ? history.LastOrDefault(entry => entry != Page.Detail) : target;
        return section switch
        {
            Page.Search => searchNav,
            Page.MyRequests => myRequestsNav,
            _ => discoverNav
        };
    }

    private Control BuildDiscoverPage()
    {
        var pageControl = new Control { MouseFilter = MouseFilterEnum.Ignore };
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 4);
        pageControl.AddChild(column);
        Ui.Fill(column);

        searchBar = SearchBox("Search for a game", true);
        searchBar.Pressed += () => OpenSearch(true);
        column.AddChild(Ui.Pad(searchBar, Ui.Margin, 24, Ui.Margin, 8));

        discoverRows = new RowPage();
        column.AddChild(discoverRows);

        return pageControl;
    }

    // The rounded search field at the top of Discover and Search.
    private static Button SearchBox(string placeholder, bool focusable)
    {
        var box = new Button
        {
            Text = placeholder,
            ThemeTypeVariation = "ListButton",
            Icon = Ui.NavIcon("search"),
            Alignment = HorizontalAlignment.Left,
            FocusMode = focusable ? FocusModeEnum.All : FocusModeEnum.None,
            CustomMinimumSize = new Vector2(0, 62),
            MouseFilter = focusable ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore
        };
        box.AddThemeConstantOverride("icon_max_width", 26);
        box.AddThemeConstantOverride("h_separation", 16);
        box.AddThemeFontSizeOverride("font_size", 24);
        return box;
    }

    // Colours that follow the chosen theme, set each time the panel opens.
    private void RefreshLook()
    {
        foreach (string state in new[] { "normal", "pressed", "hover_pressed", "disabled" })
        {
            searchBar.AddThemeStyleboxOverride(state, Ui.Box(Ui.Surface, padX: 26, padY: 8));
        }
        searchBar.AddThemeStyleboxOverride("hover", Ui.Box(Ui.SurfaceHi, padX: 26, padY: 8));
        searchBar.AddThemeStyleboxOverride("focus", Ui.Box(new Color(1, 1, 1, 0), padX: 26, padY: 8));
        searchBar.AddThemeColorOverride("font_color", Appearance.CaptionText);
        searchBar.AddThemeColorOverride("font_hover_color", Appearance.Text);
        searchBar.AddThemeColorOverride("font_focus_color", Appearance.Text);
        foreach (Button button in new[] { searchBar, discoverNav, searchNav, myRequestsNav })
        {
            foreach (string color in new[] { "icon_normal_color", "icon_focus_color", "icon_hover_color", "icon_pressed_color", "icon_hover_pressed_color" })
            {
                button.AddThemeColorOverride(color, Appearance.IconTint);
            }
        }

        searchFieldIcon.Modulate = Appearance.IconTint;
        searchFieldBox.AddThemeStyleboxOverride("panel", Ui.Box(Ui.Surface, padX: 26, padY: 8));

        foreach (Button key in keys)
        {
            key.RemoveThemeStyleboxOverride("normal");
            key.AddThemeStyleboxOverride("hover", Ui.Box(Ui.SurfaceHi));
        }

        myRequestsPage.StyleFilters();
        detailPage.RefreshLook();
        platformDialog.RefreshLook();
        ShowQuery();
    }

    private Control BuildSearchPage()
    {
        var pageControl = new Control { MouseFilter = MouseFilterEnum.Ignore };
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 18);
        pageControl.AddChild(column);
        Ui.Fill(column);

        // The same rounded field as Discover's search bar, showing what has been typed.
        var field = new PanelContainer { CustomMinimumSize = new Vector2(0, 62), MouseFilter = MouseFilterEnum.Ignore };
        searchFieldBox = field;
        var fieldRow = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        fieldRow.AddThemeConstantOverride("separation", 16);
        searchFieldIcon = new TextureRect
        {
            Texture = Ui.NavIcon("search"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(26, 26),
            MouseFilter = MouseFilterEnum.Ignore
        };
        fieldRow.AddChild(searchFieldIcon);
        searchField = Ui.Label("", 24);
        searchField.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        fieldRow.AddChild(searchField);
        field.AddChild(fieldRow);
        column.AddChild(Ui.Pad(field, Ui.Margin, 24, Ui.Margin, 0));

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 0);
        column.AddChild(body);

        var keyboard = new VBoxContainer();
        keyboard.AddThemeConstantOverride("separation", 8);
        MarginContainer keyboardPad = Ui.Pad(keyboard, Ui.Margin, 22, 0, 0);
        keyboardPad.SizeFlagsHorizontal = SizeFlags.Fill;
        body.AddChild(keyboardPad);

        keyGrid = new GridContainer { Columns = KeyRows[0].Length };
        keyGrid.AddThemeConstantOverride("h_separation", 8);
        keyGrid.AddThemeConstantOverride("v_separation", 8);
        foreach (char character in string.Concat(KeyRows))
        {
            string typed = character.ToString();
            keyGrid.AddChild(MakeKey(typed, 66, () => Type(typed)));
        }
        keyboard.AddChild(keyGrid);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 8);
        actions.AddChild(MakeKey("Space", 142, () => Type(" ")));
        actions.AddChild(MakeKey("Delete", 142, DeleteLastCharacter));
        actions.AddChild(MakeKey("Clear", 142, ClearQuery));
        keyboard.AddChild(actions);

        var results = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        results.AddThemeConstantOverride("separation", 2);
        body.AddChild(results);

        searchHeading = Ui.Label("Search Results", 30);
        results.AddChild(Ui.Pad(searchHeading, Ui.Margin, 14, Ui.Margin, 0));
        searchStatus = Ui.Label("", 22, variation: "CaptionLabel");
        searchStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        results.AddChild(Ui.Pad(searchStatus, Ui.Margin, 0, Ui.Margin, 0));

        searchResults = new CardGrid(26, 22) { LoadsImagesNearView = true, NearEndCards = 0 };
        results.AddChild(searchResults);

        return pageControl;
    }

    private Button MakeKey(string text, int width, Action pressed)
    {
        Button key = Ui.Button(text, pressed);
        key.CustomMinimumSize = new Vector2(width, 62);
        key.Alignment = HorizontalAlignment.Center;
        key.AddThemeFontSizeOverride("font_size", text.Length == 1 ? 26 : 21);
        keys.Add(key);
        return key;
    }

    // Opens on Discover.
    public void OpenDiscover()
    {
        OpenPanel();
        ResetTo(Page.Discover);
    }

    // Opens straight onto the player's requests.
    public void OpenMyRequests()
    {
        OpenPanel();
        ResetTo(Page.MyRequests);
    }

    private void OpenPanel()
    {
        Client = ClientFactory?.Invoke();
        playableSlugs = PlayableSystems?.Invoke() ?? new HashSet<string>();
        library = Library?.Invoke();
        Art ??= new RequestArt(ArtDirectory) { LibraryCoverPath = LibraryCoverPath };
        Art.Client = Client;
        Art.TrimDisk();
        accountLabel.Text = Client == null ? "" : $"Signed in as {Client.Username}";
        // Pictures taken for the README leave the account name out.
        accountLabel.Visible = !OS.GetCmdlineUserArgs().Any(argument => argument.StartsWith("--ui-capture="));
        myRequests = null;
        myRequestsLoading = null;
        titleLookups.Clear();
        platformDialog.Visible = false;
        RefreshLook();
        Open();
        LoadDiscover();
    }

    private void ResetTo(Page target)
    {
        history.Clear();
        ShowPage(target);
        FocusPage();
    }

    private void SwitchTo(Page target)
    {
        if (page == target && history.Count <= 1)
        {
            FocusPage();
            return;
        }

        history.Clear();
        ShowPage(target);
        FocusPage();
    }

    private void Push(Page target)
    {
        ShowPage(target);
    }

    private void ShowPage(Page target)
    {
        page = target;
        history.RemoveAll(entry => entry == target && target != Page.Detail);
        history.Add(target);

        discoverPage.Visible = target == Page.Discover;
        searchPage.Visible = target == Page.Search;
        detailPage.Visible = target == Page.Detail;
        myRequestsPage.Visible = target == Page.MyRequests;
        MarkNav();
        searchPrompt.Text = target == Page.Search ? "Clear" : "Search";
        deletePrompt.Visible = target == Page.Search;

        if (target == Page.Search) ShowQuery();
        if (target == Page.MyRequests) LoadMyRequestsPage();
    }

    // B: closes the console question, then steps back a page, then closes the panel.
    public void GoBack()
    {
        if (platformDialog.IsShowing)
        {
            platformDialog.Close();
            return;
        }

        if (history.Count <= 1)
        {
            if (page != Page.Discover)
            {
                SwitchTo(Page.Discover);
                return;
            }

            Close();
            return;
        }

        history.RemoveAt(history.Count - 1);
        Page previous = history[history.Count - 1];
        history.RemoveAt(history.Count - 1);
        ShowPage(previous);
        if (previous == Page.Detail && detailPage.Game != null) detailPage.Refresh();
        FocusPage();
    }

    private void FocusPage()
    {
        if (lastFocus.TryGetValue(page, out Control remembered) && IsInstanceValid(remembered) && remembered.IsVisibleInTree() && page != Page.Detail)
        {
            remembered.GrabFocus();
            return;
        }

        switch (page)
        {
            case Page.Discover:
                if (discoverRows.Rows.Count > 0) discoverRows.Focus();
                else searchBar.GrabFocus();
                break;
            case Page.Search:
                if (searchResults.Cards.Count > 0 && searchedQuery == query && query.Length > 0 && lastFocus.ContainsKey(Page.Search)) searchResults.Focus();
                else keys[0].GrabFocus();
                break;
            case Page.Detail:
                detailPage.FocusDefault();
                break;
            case Page.MyRequests:
                myRequestsPage.FocusDefault();
                break;
        }
    }

    // ---- Data -------------------------------------------------------------------------------

    public RequestState StateOf(RequestableGame game)
    {
        if (game == null) return RequestState.None;
        if (game.InLibrary || LibraryConsolesFor(game).Count > 0) return RequestState.InLibrary;
        GameRequestRecord request = RequestFor(game);
        return request == null ? RequestState.None : StateOf(request);
    }

    // Where a request stands. The server can still call a game approved after it has arrived, so a
    // game the library holds on the console asked for counts as added.
    public RequestState StateOf(GameRequestRecord request)
    {
        RequestState state = RequestStatus.FromServer(request?.Status);
        return IsOpen(state) && HasArrived(request) ? RequestState.Added : state;
    }

    public static bool IsOpen(RequestState state) => state == RequestState.Waiting || state == RequestState.Approved;

    private bool HasArrived(GameRequestRecord request)
    {
        // A request without a console is never known to have arrived.
        if (request.Platforms.Count == 0) return false;
        List<GameSystem> held = LibraryConsolesFor(new RequestableGame { IgdbId = request.IgdbId, Title = request.Title, Platforms = request.Platforms });
        return held.Any(system => LibraryGameIndex.IsSameConsole(system, request.Platforms[0]));
    }

    private LibraryGameIndex library;

    // The consoles this game is already in the library on.
    public List<GameSystem> LibraryConsolesFor(RequestableGame game) => library?.ConsolesWith(game) ?? new List<GameSystem>();

    // "In your library on Xbox 360", or on no named console when only the server says it's there.
    public string DescribeInLibrary(RequestableGame game)
    {
        List<string> names = LibraryConsolesFor(game).Select(system => system.Name).ToList();
        return names.Count == 0 ? "In your library" : $"In your library on {string.Join(", ", names)}";
    }

    // The consoles a request can still name: every one the library doesn't hold the game on. When
    // only the server says the game is there, the console isn't known, so there is nothing to ask for.
    public List<RequestConsoles.Console> ConsolesToRequest(RequestableGame game)
    {
        List<GameSystem> held = LibraryConsolesFor(game);
        if (held.Count == 0 && game?.InLibrary == true) return new List<RequestConsoles.Console>();
        return RequestableConsolesFor(game).Where(console => !held.Any(system => LibraryGameIndex.IsSameConsole(system, console.SendAs))).ToList();
    }

    // The consoles RomBox can play this game on.
    public List<RequestConsoles.Console> ConsolesFor(RequestableGame game)
    {
        return RequestConsoles.Playable(game?.Platforms, playableSlugs);
    }

    // Every console a request can name for this game: the playable ones first, then the rest.
    public List<RequestConsoles.Console> RequestableConsolesFor(RequestableGame game)
    {
        return RequestConsoles.Requestable(game?.Platforms, playableSlugs);
    }

    public bool IsPlayable(RequestConsoles.Console console) => RequestConsoles.IsPlayable(console, playableSlugs);

    // Whether the server can fetch the game for at least one of its consoles.
    public bool CanBeRequested(RequestableGame game) => RequestableConsolesFor(game).Count > 0;

    // Whether RomBox can play the game: it's in the library, or it came out on a console RomBox plays.
    public bool CanPlay(RequestableGame game)
    {
        return game != null && (StateOf(game) == RequestState.InLibrary || ConsolesFor(game).Count > 0);
    }

    public static bool CanRequest(RequestState state)
    {
        return state == RequestState.None || state == RequestState.TurnedDown || state == RequestState.Cancelled;
    }

    // The player's request for this game: one still open, or else the latest.
    public GameRequestRecord RequestFor(RequestableGame game)
    {
        if (myRequests == null || game == null) return null;
        var matches = myRequests.Where(request => IsRequestFor(request, game)).ToList();
        return matches.FirstOrDefault(request => IsOpen(StateOf(request))) ?? matches.FirstOrDefault();
    }

    // Matched by IGDB id when the request carries one. Otherwise by name, for a game that came out on
    // the console asked for: a phone game can share its name with the console one.
    private bool IsRequestFor(GameRequestRecord request, RequestableGame game)
    {
        if (!string.IsNullOrEmpty(request.IgdbId) && !string.IsNullOrEmpty(game.IgdbId)) return request.IgdbId == game.IgdbId;
        if (request.Platforms.Count > 0 && game.Platforms.Count > 0
            && !request.Platforms.Any(platform => game.Platforms.Contains(platform) || RequestableConsolesFor(game).Any(console => console.SendAs == platform))) return false;
        string title = GameRequestsClient.SimplifyTitle(game.Title);
        // A name in another alphabet, or of signs alone, simplifies to nothing.
        return title.Length > 0 ? GameRequestsClient.SimplifyTitle(request.Title) == title : request.Title == game.Title;
    }

    private Task<List<GameRequestRecord>> LoadMyRequestsAsync(bool fresh = false)
    {
        if (Client == null) return Task.FromResult<List<GameRequestRecord>>(null);
        if (!fresh && myRequestsLoading != null) return myRequestsLoading;
        myRequestsLoading = ReadMyRequestsAsync();
        return myRequestsLoading;
    }

    private async Task<List<GameRequestRecord>> ReadMyRequestsAsync()
    {
        try
        {
            List<GameRequestRecord> records = await Client.MyRequestsAsync();
            myRequests = records;
            return records;
        }
        catch (Exception exception)
        {
            // The next visit tries again.
            myRequestsLoading = null;
            if (exception is GameRequestsException) throw;
            throw new GameRequestsException("Your requests couldn't be read.");
        }
    }

    private void Remember(IEnumerable<RequestableGame> games)
    {
        foreach (RequestableGame game in games)
        {
            if (game.InLibrary && string.IsNullOrEmpty(game.IgdbId)) continue;
            string key = GameRequestsClient.SimplifyTitle(game.Title);
            if (!gamesByTitle.ContainsKey(key) || game.HasDetails) gamesByTitle[key] = game;
        }
    }

    // Finds a request's game: by its IGDB id when the request carries one, and by name otherwise.
    // The server lists requests without their covers.
    public async Task<RequestableGame> FindGameAsync(GameRequestRecord request)
    {
        if (!string.IsNullOrEmpty(request.IgdbId))
        {
            await lookupSlots.WaitAsync();

            try
            {
                RequestableGame known = await GetDetailsAsync(new RequestableGame { IgdbId = request.IgdbId, Title = request.Title, Platforms = request.Platforms });
                if (known != null) return known;
            }
            finally
            {
                lookupSlots.Release();
            }
        }

        return await FindGameAsync(request.Title);
    }

    private Task<RequestableGame> FindGameAsync(string title)
    {
        string key = GameRequestsClient.SimplifyTitle(title);
        if (gamesByTitle.TryGetValue(key, out RequestableGame known)) return Task.FromResult(known);
        if (titleLookups.TryGetValue(key, out Task<RequestableGame> pending)) return pending;
        if (Client == null) return Task.FromResult<RequestableGame>(null);
        Task<RequestableGame> lookup = LookUpAsync(key, title);
        titleLookups[key] = lookup;
        return lookup;
    }

    private async Task<RequestableGame> LookUpAsync(string key, string title)
    {
        await lookupSlots.WaitAsync();

        try
        {
            RequestableGame game = await Client.FindByTitleAsync(title);
            if (game != null) gamesByTitle[key] = game;
            return game;
        }
        catch (GameRequestsException)
        {
            titleLookups.Remove(key);
            return null;
        }
        finally
        {
            lookupSlots.Release();
        }
    }

    public async Task<RequestableGame> GetDetailsAsync(RequestableGame game)
    {
        if (Client == null || string.IsNullOrEmpty(game?.IgdbId)) return null;
        if (detailsById.TryGetValue(game.IgdbId, out RequestableGame cached)) return cached;

        try
        {
            RequestableGame details = await Client.GetGameAsync(game.IgdbId);

            if (details != null)
            {
                details.InLibrary |= game.InLibrary;
                details.LibraryId ??= game.LibraryId;
                if (details.Platforms.Count == 0) details.Platforms = game.Platforms;
                if (string.IsNullOrEmpty(details.CoverUrl)) details.CoverUrl = game.CoverUrl;
                detailsById[game.IgdbId] = details;
                Remember(new[] { details });
            }

            return details;
        }
        catch (GameRequestsException)
        {
            return null;
        }
    }

    // ---- Discover ---------------------------------------------------------------------------

    private async void LoadDiscover()
    {
        int ticket = ++discoverLoad;
        discoverRows.Clear();

        if (Client == null)
        {
            discoverRows.ShowMessage("Set up game requests in Settings > Game Requests first.");
            return;
        }

        discoverRows.ShowMessage("Loading...");

        Task<List<GameRequestRecord>> requests = LoadMyRequestsAsync();
        Task<List<RequestableGame>> popular = Client.PopularAsync(RowLength);
        Task<List<RequestableGame>> newReleases = Client.NewReleasesAsync(RowLength);
        Task<List<RequestableGame>> recentlyAdded = Client.RecentlyAddedAsync(RowLength);
        string problem = null;

        try
        {
            await Task.WhenAll(requests, popular, newReleases, recentlyAdded);
        }
        catch (Exception exception)
        {
            problem = exception is GameRequestsException ? exception.Message : "The request server sent something RomBox couldn't read.";
        }

        if (ticket != discoverLoad || !IsInstanceValid(this)) return;

        discoverRows.Clear();
        List<GameRequestRecord> records = Succeeded(requests);
        List<RequestableGame> popularGames = Succeeded(popular) ?? new List<RequestableGame>();
        List<RequestableGame> newGames = Succeeded(newReleases) ?? new List<RequestableGame>();
        List<RequestableGame> addedGames = Succeeded(recentlyAdded) ?? new List<RequestableGame>();
        Remember(popularGames.Concat(newGames).Concat(addedGames));

        if (records != null && records.Count > 0)
        {
            discoverRows.Add(new CardRow("Your Requests", records.Take(RowLength).Select(RequestCardFor), OnCardPressed));
        }

        discoverRows.Add(new CardRow("Popular", popularGames.Select(GameCardFor), OnCardPressed));
        discoverRows.Add(new CardRow("New Releases", newGames.Select(GameCardFor), OnCardPressed));
        discoverRows.Add(new CardRow("Recently Added to the Library", addedGames.Select(GameCardFor), OnCardPressed));

        foreach (CardRow row in discoverRows.Rows)
        {
            foreach (Card card in row.Cards) card.LoadImage();
        }

        if (discoverRows.Rows.Count == 0)
        {
            discoverRows.ShowMessage(problem ?? "Nothing to show here yet. Search for a game by name.");
        }
        else
        {
            discoverRows.Finish();
        }

        Control focused = GetViewport().GuiGetFocusOwner();
        if (State != PanelState.Closed && page == Page.Discover && (focused == null || focused == searchBar || !IsAncestorOf(focused)))
        {
            lastFocus.Remove(Page.Discover);
            FocusPage();
        }
    }

    private static T Succeeded<T>(Task<T> task) where T : class
    {
        return task.Status == TaskStatus.RanToCompletion ? task.Result : null;
    }

    private Card GameCardFor(RequestableGame game)
    {
        var card = new RequestPosterCard(game, RowCoverWidth, StateOf(game));
        if (card.State == RequestState.InLibrary) card.MarkInLibrary(DescribeInLibrary(game));
        card.SetCoverSource(() => Art.GetCoverAsync(game, RowCoverWidth * 2));
        if (!CanPlay(game)) card.MarkUnplayable(CanBeRequested(game));
        return card;
    }

    private Card RequestCardFor(GameRequestRecord record)
    {
        var game = new RequestableGame { Title = record.Title, Platforms = record.Platforms };
        var card = new RequestPosterCard(game, RowCoverWidth, StateOf(record)) { Payload = record };
        card.SetCoverSource(async () =>
        {
            RequestableGame found = await FindGameAsync(record);
            return found == null ? null : await Art.GetCoverAsync(found, RowCoverWidth * 2);
        });
        return card;
    }

    private void OnCardPressed(Card card)
    {
        if (card.Payload is GameRequestRecord record) OpenRequest(record);
        else if (card.Payload is RequestableGame game) OpenDetail(game);
    }

    // Opens the page for a request's game. Moving to another page, or picking another request,
    // before the game is found leaves the player where they are.
    public async void OpenRequest(GameRequestRecord record)
    {
        int ticket = ++requestOpening;
        Page from = page;
        RequestableGame game = await FindGameAsync(record);
        if (ticket != requestOpening || !IsInstanceValid(this) || State == PanelState.Closed || State == PanelState.Closing || page != from) return;
        OpenDetail(game ?? new RequestableGame { Title = record.Title, Platforms = record.Platforms, HasDetails = true });
    }

    private void OpenDetail(RequestableGame game)
    {
        if (detailsById.TryGetValue(game.IgdbId ?? "", out RequestableGame details)) game = details;
        Push(Page.Detail);
        detailPage.Show(game);
        detailPage.FocusDefault();
    }

    // ---- Search -----------------------------------------------------------------------------

    private void OpenSearch(bool push)
    {
        if (push && page != Page.Search) Push(Page.Search);
        else SwitchTo(Page.Search);
        keys[0].GrabFocus();
    }

    private void ShowQuery()
    {
        searchField.Text = query.Length == 0 ? "Type a game's name" : query + "_";
        searchField.AddThemeColorOverride("font_color", query.Length == 0 ? Appearance.CaptionText : Appearance.Text);

        if (query.Trim().Length < 2 && searchResults.Cards.Count == 0)
        {
            searchHeading.Text = "Search Results";
            searchStatus.Text = query.Length == 0 ? "Covers show here as you type." : "Type at least two letters.";
        }
    }

    private void Type(string text)
    {
        query = (query + text).TrimStart();
        if (query.Length > MaximumQueryLength) query = query.Substring(0, MaximumQueryLength);
        QueryChanged();
    }

    private void DeleteLastCharacter()
    {
        if (query.Length == 0) return;
        query = query.Substring(0, query.Length - 1);
        QueryChanged();
    }

    private void ClearQuery()
    {
        query = "";
        searchResults.Clear();
        searchedQuery = null;
        QueryChanged();
    }

    private void QueryChanged()
    {
        // An answer still on its way belongs to the old text.
        searchLoad++;
        ShowQuery();
        typingTimer.Stop();
        string text = query.Trim();

        if (text.Length < 2)
        {
            searchResults.Clear();
            searchedQuery = null;
            ShowQuery();
        }
        else if (text == searchedQuery)
        {
            searchStatus.Text = DescribeCount(searchResults.Cards.Count);
        }
        else
        {
            typingTimer.Start();
        }
    }

    private async void Search(bool focusResults)
    {
        string text = query.Trim();

        if (Client == null)
        {
            searchStatus.Text = "Set up game requests in Settings > Game Requests first.";
            return;
        }

        if (text.Length < 2 || text == searchedQuery) return;

        int ticket = ++searchLoad;
        searchStatus.Text = $"Searching for \"{text}\"...";
        List<RequestableGame> results;

        try
        {
            results = await Client.SearchAsync(text);
        }
        catch (GameRequestsException exception)
        {
            if (ticket == searchLoad) searchStatus.Text = exception.Message;
            return;
        }

        if (ticket != searchLoad || !IsInstanceValid(this)) return;

        searchedQuery = text;
        results = GameSearchRanking.Order(text, results, CanPlay, CanBeRequested).Take(MaximumResults).ToList();
        Remember(results);
        bool resultsHadFocus = searchResults.Cards.Any(card => card.HasFocus());
        searchResults.Clear();

        foreach (RequestableGame game in results)
        {
            var card = new RequestPosterCard(game, GridCoverWidth, StateOf(game));
            if (card.State == RequestState.InLibrary) card.MarkInLibrary(DescribeInLibrary(game));
            card.SetCoverSource(() => Art.GetCoverAsync(game, GridCoverWidth * 2));
            if (!CanPlay(game)) card.MarkUnplayable(CanBeRequested(game));
            searchResults.Add(card, OnCardPressed);
        }

        searchHeading.Text = $"Search Results for \"{text}\"";
        searchStatus.Text = DescribeCount(results.Count);

        if ((focusResults || resultsHadFocus) && searchResults.Cards.Count > 0) searchResults.Focus();
        else if (resultsHadFocus) keys[0].GrabFocus();
    }

    private static string DescribeCount(int found)
    {
        return found == 0 ? "Nothing found. Try fewer words, or the game's original name." : $"{found} found";
    }

    // ---- Requesting -------------------------------------------------------------------------

    public void OpenPlatformDialog(RequestableGame game)
    {
        if (game == null || Client == null || ConsolesToRequest(game).Count == 0) return;
        platformDialog.Open(game);
    }

    public void OnPlatformDialogClosed()
    {
        if (page == Page.Detail) detailPage.FocusDefault();
    }

    public async Task<GameRequestResult> SendRequestAsync(RequestableGame game, string platform)
    {
        try
        {
            return await Client.RequestAsync(game, platform);
        }
        catch (GameRequestsException exception)
        {
            return new GameRequestResult { Sent = false, Message = exception.Message };
        }
    }

    // After a request goes through: reads the requests again so every badge shows the new status.
    public async void OnRequestFinished(RequestableGame game, GameRequestResult result)
    {
        Remember(new[] { game });
        detailPage.ShowMessage(result.Message);

        try
        {
            await LoadMyRequestsAsync(true);
        }
        catch (GameRequestsException)
        {
        }

        if (!IsInstanceValid(this)) return;

        if (page == Page.Detail && detailPage.Game == game)
        {
            detailPage.Refresh();
            detailPage.FocusDefault();
        }

        RefreshCardStates();
        LoadDiscover();
    }

    private void RefreshCardStates()
    {
        foreach (Card card in searchResults.Cards)
        {
            if (card is RequestPosterCard poster && poster.Payload is RequestableGame game) poster.State = StateOf(game);
        }
    }

    private async void LoadMyRequestsPage()
    {
        if (Client == null)
        {
            myRequestsPage.ShowError("Set up game requests in Settings > Game Requests first.");
            return;
        }

        // Requests already read show at once, then the list is read again in case anything changed.
        List<GameRequestRecord> shown = myRequests;

        if (shown != null)
        {
            myRequestsPage.SetRecords(shown);
            myRequestsPage.FocusDefault();
        }
        else
        {
            myRequestsPage.ShowLoading();
        }

        try
        {
            List<GameRequestRecord> records = await LoadMyRequestsAsync(shown != null);
            if (!IsInstanceValid(this) || page != Page.MyRequests || SameRequests(shown, records)) return;
            myRequestsPage.SetRecords(records);
            myRequestsPage.FocusDefault();
        }
        catch (GameRequestsException exception)
        {
            if (shown == null) myRequestsPage.ShowError(exception.Message);
        }
    }

    private static bool SameRequests(List<GameRequestRecord> before, List<GameRequestRecord> after)
    {
        if (before == null || after == null || before.Count != after.Count) return false;
        return before.Zip(after).All(pair => pair.First.Id == pair.Second.Id && pair.First.Status == pair.Second.Status);
    }

    // ---- Input ------------------------------------------------------------------------------

    public override bool HandleInput(InputEvent inputEvent)
    {
        if (State == PanelState.Closing) return true;

        if (inputEvent is InputEventKey { Pressed: true } key && !platformDialog.IsShowing && HandleTyping(key))
        {
            return true;
        }

        if (inputEvent.IsActionPressed("Back") || inputEvent.IsActionPressed("ui_cancel"))
        {
            GoBack();
            return true;
        }

        if (inputEvent.IsActionPressed("Select") || inputEvent.IsActionPressed("ui_accept"))
        {
            if (GetViewport().GuiGetFocusOwner() is BaseButton focusedButton && IsAncestorOf(focusedButton) && !focusedButton.Disabled && focusedButton.IsVisibleInTree())
            {
                focusedButton.EmitSignal(BaseButton.SignalName.Pressed);
            }

            return true;
        }

        if (platformDialog.IsShowing)
        {
            MoveFromInput(inputEvent);
            return true;
        }

        // LB and RB step through the sidebar's pages.
        if (inputEvent.IsActionPressed("CycleSystemDown") || inputEvent.IsActionPressed("CylceSystemUp"))
        {
            StepPage(inputEvent.IsActionPressed("CylceSystemUp") ? 1 : -1);
            return true;
        }

        // Y clears the search, or opens it from another page.
        if (IsPrompt(inputEvent, JoyButton.Y, SearchAction))
        {
            SearchOrClear();
            return true;
        }

        // X deletes the last letter while searching.
        if (IsPrompt(inputEvent, JoyButton.X, DeleteAction) && page == Page.Search)
        {
            DeleteLastCharacter();
            return true;
        }

        MoveFromInput(inputEvent);
        return true;
    }

    private bool HandleTyping(InputEventKey key)
    {
        if (page != Page.Discover && page != Page.Search) return false;

        if (key.Keycode == Key.V && (key.CtrlPressed || key.MetaPressed))
        {
            if (page != Page.Search) OpenSearch(true);
            Type((DisplayServer.ClipboardGet() ?? "").Replace('\n', ' ').Trim());
            return true;
        }

        if (page == Page.Search && key.Keycode == Key.Backspace)
        {
            DeleteLastCharacter();
            return true;
        }

        if (page == Page.Search && (key.Keycode == Key.Enter || key.Keycode == Key.KpEnter) && !(GetViewport().GuiGetFocusOwner() is Card))
        {
            typingTimer.Stop();
            searchedQuery = null;
            Search(true);
            return true;
        }

        // A letter starts a search from Discover. A space only types once searching.
        if ((key.Unicode > 32 || (key.Unicode == 32 && page == Page.Search)) && !key.CtrlPressed && !key.AltPressed && !key.MetaPressed)
        {
            if (page != Page.Search) OpenSearch(true);
            Type(((char)key.Unicode).ToString());
            return true;
        }

        return false;
    }

    // The controller's button, or a click on its prompt. A key bound to the same action stays free for typing.
    private static bool IsPrompt(InputEvent inputEvent, JoyButton button, string action)
    {
        return inputEvent is InputEventJoypadButton { Pressed: true } pad && pad.ButtonIndex == button
            || inputEvent is InputEventAction { Pressed: true } click && click.Action == action;
    }

    private void SearchOrClear()
    {
        if (page == Page.Search) ClearQuery();
        else OpenSearch(page == Page.Discover);
    }

    private void StepPage(int direction)
    {
        Page[] order = { Page.Discover, Page.Search, Page.MyRequests };
        Page section = page == Page.Detail ? history.LastOrDefault(entry => entry != Page.Detail) : page;
        int index = Array.IndexOf(order, section);
        SwitchTo(order[(index + direction + order.Length) % order.Length]);
    }

    private void MoveFromInput(InputEvent inputEvent)
    {
        if (inputEvent.IsActionPressed("ui_up", true) || inputEvent.IsActionPressed("MoveUp")) Move(Side.Top);
        else if (inputEvent.IsActionPressed("ui_down", true) || inputEvent.IsActionPressed("MoveDown")) Move(Side.Bottom);
        else if (inputEvent.IsActionPressed("ui_left", true)) Move(Side.Left);
        else if (inputEvent.IsActionPressed("ui_right", true)) Move(Side.Right);
    }

    private bool InSidebar(Control control) => control == discoverNav || control == searchNav || control == myRequestsNav;

    private void Move(Side side)
    {
        Control focused = GetViewport().GuiGetFocusOwner();
        bool dialog = platformDialog.IsShowing;

        if (focused == null || !IsAncestorOf(focused) || (dialog && !platformDialog.Owns(focused)))
        {
            if (dialog) platformDialog.FocusDefault();
            else FocusPage();
            return;
        }

        if (!dialog && MoveSpecial(focused, side)) return;

        Control next = Neighbor(focused, side, dialog ? platformDialog : this);

        if (next != null && next != focused && IsAncestorOf(next) && next.IsVisibleInTree() && (!dialog || platformDialog.Owns(next)))
        {
            // Only Left leaves a page for the sidebar, and it lands on the page's own entry.
            if (!dialog && InSidebar(next) && !InSidebar(focused))
            {
                if (side != Side.Left) return;
                next = NavFor(page);
            }

            next.GrabFocus();
            return;
        }

        if (!dialog && side == Side.Left && !InSidebar(focused))
        {
            NavFor(page).GrabFocus();
        }
    }

    // The control focus goes to from here: a neighbour set on the control, or else the nearest
    // focusable control on that side within the scope.
    private static Control Neighbor(Control from, Side side, Control scope)
    {
        NodePath path = side switch
        {
            Side.Left => from.FocusNeighborLeft,
            Side.Right => from.FocusNeighborRight,
            Side.Top => from.FocusNeighborTop,
            _ => from.FocusNeighborBottom
        };

        if (path != null && !path.IsEmpty)
        {
            return from.GetNodeOrNull<Control>(path);
        }

        Vector2 direction = side switch
        {
            Side.Left => Vector2.Left,
            Side.Right => Vector2.Right,
            Side.Top => Vector2.Up,
            _ => Vector2.Down
        };

        Rect2 origin = from.GetGlobalRect();
        Control best = null;
        float bestScore = float.MaxValue;

        foreach (Control candidate in Focusable(scope))
        {
            if (candidate == from) continue;
            Rect2 rect = candidate.GetGlobalRect();
            Vector2 delta = rect.GetCenter() - origin.GetCenter();
            float along = delta.Dot(direction);

            // Only controls past this one's edge on that side count.
            float edgeGap = side switch
            {
                Side.Left => origin.Position.X - rect.End.X,
                Side.Right => rect.Position.X - origin.End.X,
                Side.Top => origin.Position.Y - rect.End.Y,
                _ => rect.Position.Y - origin.End.Y
            };

            if (along <= 0 || edgeGap < -4) continue;

            float across = Mathf.Abs(delta.X * direction.Y - delta.Y * direction.X);
            float score = along + across * 2.5f;

            if (score < bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    private static IEnumerable<Control> Focusable(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is not CanvasItem item || !item.Visible) continue;

            if (child is Control control && control.FocusMode == FocusModeEnum.All && !(control is BaseButton { Disabled: true }))
            {
                yield return control;
            }

            foreach (Control inner in Focusable(child))
            {
                yield return inner;
            }
        }
    }

    // Moves the generic search can't get right: along rows and grids whose cards are scrolled out
    // of view, between the search bar and the rows, and back out of the sidebar.
    private bool MoveSpecial(Control focused, Side side)
    {
        if (InSidebar(focused) && side == Side.Right)
        {
            FocusPage();
            return true;
        }

        if (focused is Card card && card.GetParent() is HBoxContainer row)
        {
            if (side == Side.Left || side == Side.Right)
            {
                int index = card.GetIndex() + (side == Side.Right ? 1 : -1);
                if (index >= 0 && index < row.GetChildCount()) row.GetChild<Control>(index).GrabFocus();
                else if (index < 0) NavFor(page).GrabFocus();
                return true;
            }

            if (side == Side.Top && card.FindValidFocusNeighbor(Side.Top) == card)
            {
                searchBar.GrabFocus();
                return true;
            }
        }

        if (focused == searchBar && side == Side.Bottom)
        {
            if (discoverRows.Rows.Count > 0) discoverRows.Rows[0].Entry.GrabFocus();
            return true;
        }

        if (focused is Card gridCard && gridCard.GetParent() is HFlowContainer flow)
        {
            int columns = Math.Max(1, searchResults.Columns);
            int index = gridCard.GetIndex();

            if (side == Side.Left)
            {
                if (index % columns == 0) keys[Math.Min(index / columns, KeyRows.Length - 1) * KeyRows[0].Length + KeyRows[0].Length - 1].GrabFocus();
                else flow.GetChild<Control>(index - 1).GrabFocus();
                return true;
            }

            if (side == Side.Right)
            {
                if ((index + 1) % columns != 0 && index + 1 < flow.GetChildCount()) flow.GetChild<Control>(index + 1).GrabFocus();
                return true;
            }
        }

        int keyIndex = keys.IndexOf(focused as Button);
        int width = KeyRows[0].Length;

        if (keyIndex >= 0 && keyIndex < width * KeyRows.Length)
        {
            if (side == Side.Right && keyIndex % width == width - 1)
            {
                if (searchResults.Cards.Count > 0)
                {
                    int columns = Math.Max(1, searchResults.Columns);
                    searchResults.Focus(Math.Min(keyIndex / width * columns, searchResults.Cards.Count - 1));
                }
                return true;
            }

            if (side == Side.Left && keyIndex % width == 0)
            {
                searchNav.GrabFocus();
                return true;
            }

            if (side == Side.Bottom && keyIndex >= width * (KeyRows.Length - 1))
            {
                keys[width * KeyRows.Length + Math.Min((keyIndex % width) / 2, 2)].GrabFocus();
                return true;
            }
        }
        else if (keyIndex >= width * KeyRows.Length)
        {
            int action = keyIndex - width * KeyRows.Length;

            if (side == Side.Top)
            {
                keys[width * (KeyRows.Length - 1) + action * 2].GrabFocus();
                return true;
            }

            if (side == Side.Left && action == 0)
            {
                searchNav.GrabFocus();
                return true;
            }

            if (side == Side.Right && action == 2)
            {
                if (searchResults.Cards.Count > 0) searchResults.Focus(searchResults.Cards.Count - 1 - (searchResults.Cards.Count - 1) % Math.Max(1, searchResults.Columns));
                return true;
            }

            if (side == Side.Bottom) return true;
        }

        if (page == Page.MyRequests && myRequestsPage.IsFilter(focused) && side == Side.Top) return true;

        return false;
    }

    // ---- Screenshots ------------------------------------------------------------------------

    // For --ui-capture: types a search and waits for the results.
    public async Task CaptureSearchAsync(string text)
    {
        OpenSearch(true);
        query = text ?? "";
        ShowQuery();
        searchedQuery = null;
        Search(false);

        for (int frame = 0; frame < 600 && searchedQuery == null; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        foreach (RequestableGame game in searchResults.Cards.Select(card => card.Payload).OfType<RequestableGame>())
        {
            GD.Print($"[Requests] {game.Title} ({game.Year}, id {game.IgdbId}, rated by {game.Popularity:0}; {string.Join(", ", game.Platforms)}): {(StateOf(game) == RequestState.InLibrary ? DescribeInLibrary(game) : StateOf(game).ToString())}");
        }
    }

    // For --ui-capture: opens the first search result's page, and the console question with it.
    public async Task CaptureDetailAsync(string text, bool askForConsole)
    {
        await CaptureSearchAsync(text);

        if (searchResults.Cards.Count == 0) return;

        if (searchResults.Cards[0].Payload is RequestableGame game)
        {
            OpenDetail(game);
            for (int frame = 0; frame < 240 && (detailPage.Game == null || !detailPage.Game.HasDetails); frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (askForConsole) OpenPlatformDialog(detailPage.Game);
        }
    }
}
