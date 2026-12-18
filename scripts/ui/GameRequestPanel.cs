using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Request a Game: search the request server for a game, pick its console, and send the request.
// Also lists the player's own requests and where each stands.
// A keyboard types into the search directly. A controller uses the letter grid.
public partial class GameRequestPanel : UiPanel
{
    private enum View { Search, Platforms, MyRequests }

    private static readonly string[] KeyRows =
    {
        "ABCDEFGHIJ",
        "KLMNOPQRST",
        "UVWXYZ1234",
        "567890-':&"
    };

    private const int MaximumQueryLength = 60;

    private Label titleLabel;
    private Label queryLabel;
    private Label statusLabel;
    private Control keyboard;
    private ScrollContainer scrollContainer;
    private VBoxContainer listContainer;
    private Button myRequestsButton;

    private View view = View.Search;
    private string query = "";
    private bool isBusy;
    private List<RequestableGame> results = new List<RequestableGame>();
    private RequestableGame chosenGame;
    private string lastStatus = "";

    // Set by the main scene before opening.
    public Func<GameRequestsClient> ClientFactory;
    public Func<string, bool> IsInLibrary;

    private GameRequestsClient client;

    public GameRequestPanel()
    {
        BackdropDim = 0.7f;
    }

    public override void _Ready()
    {
        base._Ready();
        CloseOnOutsidePress = true;
        ZIndex = 200;

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 30);
        margin.AddThemeConstantOverride("margin_top", 25);
        margin.AddThemeConstantOverride("margin_right", 30);
        margin.AddThemeConstantOverride("margin_bottom", 25);
        ContentRoot.AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        titleLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, ThemeTypeVariation = "TitleLabel" };
        column.AddChild(titleLabel);

        queryLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(0, 36) };
        column.AddChild(queryLabel);

        statusLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            ThemeTypeVariation = "CaptionLabel",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(640, 0)
        };
        column.AddChild(statusLabel);

        keyboard = BuildKeyboard();
        column.AddChild(keyboard);

        scrollContainer = new ScrollContainer
        {
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(680, 260)
        };
        column.AddChild(scrollContainer);

        listContainer = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scrollContainer.AddChild(listContainer);

        myRequestsButton = new Button { Text = "My Requests", ThemeTypeVariation = "ListButton", CustomMinimumSize = new Vector2(0, 40) };
        myRequestsButton.Pressed += ShowMyRequests;
        column.AddChild(myRequestsButton);
    }

    private Control BuildKeyboard()
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);

        var grid = new GridContainer { Columns = KeyRows[0].Length };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 4);

        foreach (char character in string.Concat(KeyRows))
        {
            var key = new Button { Text = character.ToString(), CustomMinimumSize = new Vector2(62, 40), ThemeTypeVariation = "ListButton" };
            key.Pressed += () => Type(character.ToString());
            grid.AddChild(key);
        }

        box.AddChild(grid);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 4);
        AddKeyboardAction(actions, "Space", () => Type(" "));
        AddKeyboardAction(actions, "Delete", DeleteLastCharacter);
        AddKeyboardAction(actions, "Clear", () => { query = ""; ShowQuery(); });
        AddKeyboardAction(actions, "Search", Search);
        box.AddChild(actions);

        return box;
    }

    private static void AddKeyboardAction(HBoxContainer row, string text, Action action)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(0, 40), ThemeTypeVariation = "ListButton", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        button.Pressed += action;
        row.AddChild(button);
    }

    // Opens on the search, keeping what was typed last time.
    public void OpenForSearch()
    {
        client = ClientFactory?.Invoke();
        Open();
        ShowSearch(lastStatus.Length > 0 ? lastStatus : "Type a game's name, then Search. Results show every console it came out on.");
        FocusFirstKey();
    }

    private void ShowSearch(string status)
    {
        view = View.Search;
        titleLabel.Text = "Request a Game";
        keyboard.Visible = true;
        myRequestsButton.Visible = true;
        queryLabel.Visible = true;
        statusLabel.Text = status;
        ShowQuery();
        FillResults();
    }

    private void ShowQuery()
    {
        queryLabel.Text = "Search: " + query + "_";
    }

    private void FocusFirstKey()
    {
        if (keyboard.GetChild(0) is GridContainer grid && grid.GetChildCount() > 0)
        {
            grid.GetChild<Button>(0).GrabFocus();
        }
    }

    private void Type(string text)
    {
        if (view != View.Search) return;
        query = (query + text).TrimStart();
        if (query.Length > MaximumQueryLength) query = query.Substring(0, MaximumQueryLength);
        ShowQuery();
    }

    private void DeleteLastCharacter()
    {
        if (view != View.Search || query.Length == 0) return;
        query = query.Substring(0, query.Length - 1);
        ShowQuery();
    }

    private void ClearList()
    {
        foreach (Node child in listContainer.GetChildren())
        {
            listContainer.RemoveChild(child);
            child.QueueFree();
        }
    }

    private Button AddListButton(string text, Action pressed)
    {
        var button = new Button
        {
            Text = text,
            Alignment = HorizontalAlignment.Left,
            CustomMinimumSize = new Vector2(640, 44),
            ThemeTypeVariation = "ListButton",
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        if (pressed != null)
        {
            button.Pressed += pressed;
        }

        listContainer.AddChild(button);
        return button;
    }

    private void FillResults()
    {
        ClearList();

        foreach (RequestableGame game in results)
        {
            RequestableGame picked = game;
            string year = game.Year.HasValue ? $" ({game.Year})" : "";
            string owned = IsInLibrary?.Invoke(game.IgdbId) == true ? "   In your library" : "";
            AddListButton(game.Title + year + owned, () => ShowPlatforms(picked));
        }
    }

    private async void Search()
    {
        if (isBusy || view != View.Search) return;

        if (client == null)
        {
            statusLabel.Text = "Set up game requests in Settings > Game Requests first.";
            return;
        }

        if (query.Trim().Length < 2)
        {
            statusLabel.Text = "Type at least two letters.";
            return;
        }

        isBusy = true;
        statusLabel.Text = $"Searching for \"{query.Trim()}\"...";

        try
        {
            results = await client.SearchAsync(query.Trim());
            statusLabel.Text = results.Count == 0
                ? "Nothing found. Try fewer words, or the game's original name."
                : $"{results.Count} found. Pick one to request it.";
        }
        catch (GameRequestsException exception)
        {
            results = new List<RequestableGame>();
            statusLabel.Text = exception.Message;
        }
        finally
        {
            isBusy = false;
        }

        if (view != View.Search) return;
        FillResults();

        if (listContainer.GetChildCount() > 0)
        {
            listContainer.GetChild<Button>(0).GrabFocus();
        }
    }

    private void ShowPlatforms(RequestableGame game)
    {
        if (isBusy) return;

        chosenGame = game;
        view = View.Platforms;
        titleLabel.Text = $"Request {game.Title}";
        keyboard.Visible = false;
        myRequestsButton.Visible = false;
        queryLabel.Visible = false;
        statusLabel.Text = IsInLibrary?.Invoke(game.IgdbId) == true
            ? "It's already in your library on at least one console. Which console do you want it on?"
            : "Which console do you want it on?";
        ClearList();

        if (game.Platforms.Count == 0)
        {
            AddListButton("Any console", () => SendRequest(null));
        }

        foreach (string platform in game.Platforms)
        {
            string picked = platform;
            AddListButton(platform, () => SendRequest(picked));
        }

        listContainer.GetChild<Button>(0).GrabFocus();
    }

    private async void SendRequest(string platform)
    {
        if (isBusy || chosenGame == null || client == null) return;

        isBusy = true;
        statusLabel.Text = "Sending the request...";
        GameRequestResult result;

        try
        {
            result = await client.RequestAsync(chosenGame, platform);
        }
        catch (GameRequestsException exception)
        {
            result = new GameRequestResult { Sent = false, Message = exception.Message };
        }
        finally
        {
            isBusy = false;
        }

        lastStatus = result.Message;

        if (view == View.Platforms)
        {
            ShowSearch(result.Message);
            if (listContainer.GetChildCount() > 0) listContainer.GetChild<Button>(0).GrabFocus();
            else FocusFirstKey();
        }
    }

    public async void ShowMyRequests()
    {
        if (isBusy) return;

        if (client == null)
        {
            statusLabel.Text = "Set up game requests in Settings > Game Requests first.";
            return;
        }

        view = View.MyRequests;
        titleLabel.Text = "My Game Requests";
        keyboard.Visible = false;
        myRequestsButton.Visible = false;
        queryLabel.Visible = false;
        statusLabel.Text = "Reading your requests...";
        ClearList();
        isBusy = true;
        List<GameRequestRecord> records;

        try
        {
            records = await client.MyRequestsAsync();
        }
        catch (GameRequestsException exception)
        {
            records = null;
            statusLabel.Text = exception.Message;
        }
        finally
        {
            isBusy = false;
        }

        if (view != View.MyRequests || records == null) return;

        statusLabel.Text = records.Count == 0
            ? "You haven't requested any games yet."
            : "A game shows in your library once it's added. Refresh the library to see it.";

        foreach (GameRequestRecord record in records)
        {
            string platforms = record.Platforms.Count > 0 ? "   " + string.Join(", ", record.Platforms) : "";
            AddListButton($"{record.Title}   {GameRequestsClient.DescribeStatus(record.Status)}{platforms}", null);
        }

        if (listContainer.GetChildCount() > 0)
        {
            listContainer.GetChild<Button>(0).GrabFocus();
        }
    }

    private void GoBack()
    {
        if (view == View.Search)
        {
            Close();
            return;
        }

        ShowSearch(lastStatus.Length > 0 ? lastStatus : "Type a game's name, then Search.");
        FocusFirstKey();
    }

    // Moves focus to the nearest control on that side, across the letter grid and the list.
    private void MoveFocus(Side side)
    {
        Control focused = GetViewport().GuiGetFocusOwner();

        if (focused == null || !IsAncestorOf(focused))
        {
            if (view == View.Search) FocusFirstKey();
            else if (listContainer.GetChildCount() > 0) listContainer.GetChild<Button>(0).GrabFocus();
            return;
        }

        Control next = focused.FindValidFocusNeighbor(side);

        if (next != null && IsAncestorOf(next) && next.IsVisibleInTree())
        {
            next.GrabFocus();
        }
    }

    public override bool HandleInput(InputEvent inputEvent)
    {
        if (State == PanelState.Closing) return true;

        if (inputEvent is InputEventKey { Pressed: true } key && view == View.Search)
        {
            if (key.Keycode == Key.V && (key.CtrlPressed || key.MetaPressed))
            {
                Type((DisplayServer.ClipboardGet() ?? "").Replace('\n', ' ').Trim());
                return true;
            }

            if (key.Keycode == Key.Backspace)
            {
                DeleteLastCharacter();
                return true;
            }

            // Enter searches, unless a result has focus: then it picks that result.
            if ((key.Keycode == Key.Enter || key.Keycode == Key.KpEnter)
                && !(GetViewport().GuiGetFocusOwner() is Button focusedResult && focusedResult.GetParent() == listContainer))
            {
                Search();
                return true;
            }

            if (key.Unicode >= 32 && !key.CtrlPressed && !key.AltPressed && !key.MetaPressed)
            {
                Type(((char)key.Unicode).ToString());
                return true;
            }
        }

        if (inputEvent.IsActionPressed("Back") || inputEvent.IsActionPressed("ui_cancel"))
        {
            GoBack();
            return true;
        }

        if (inputEvent.IsActionPressed("Select") || inputEvent.IsActionPressed("ui_accept"))
        {
            if (GetViewport().GuiGetFocusOwner() is BaseButton focusedButton && IsAncestorOf(focusedButton) && !focusedButton.Disabled)
            {
                focusedButton.EmitSignal(BaseButton.SignalName.Pressed);
            }

            return true;
        }

        if (inputEvent.IsActionPressed("ui_up", true) || inputEvent.IsActionPressed("MoveUp"))
        {
            MoveFocus(Side.Top);
        }
        else if (inputEvent.IsActionPressed("ui_down", true) || inputEvent.IsActionPressed("MoveDown"))
        {
            MoveFocus(Side.Bottom);
        }
        else if (inputEvent.IsActionPressed("ui_left", true) || inputEvent.IsActionPressed("MoveLeft"))
        {
            MoveFocus(Side.Left);
        }
        else if (inputEvent.IsActionPressed("ui_right", true) || inputEvent.IsActionPressed("MoveRight"))
        {
            MoveFocus(Side.Right);
        }

        return true;
    }
}
