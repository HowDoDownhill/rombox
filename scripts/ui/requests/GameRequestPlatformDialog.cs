using Godot;
using System;
using System.Collections.Generic;

// The request step: a window over the game's page that asks which console to request it for,
// then sends the request. The game's name and cover sit at the top.
public partial class GameRequestPlatformDialog : Control
{
    private const int DialogWidth = 860;
    private const int RowHeight = 58;
    private const int VisibleRows = 6;

    private readonly GameRequestPanel panel;

    private TextureRect cover;
    private Label titleLabel;
    private Label promptLabel;
    private VBoxContainer platformList;
    private ScrollContainer platformScroll;
    private Label messageLabel;
    private Button cancelButton;
    private Button sendButton;

    private readonly List<(Button Row, RadioMark Mark, string Platform)> rows = new List<(Button, RadioMark, string)>();
    private string chosenPlatform;
    private bool sending;

    public RequestableGame Game { get; private set; }

    public bool IsShowing => Visible;

    public GameRequestPlatformDialog()
    {
    }

    public GameRequestPlatformDialog(GameRequestPanel panel)
    {
        this.panel = panel;
        Build();
    }

    private void Build()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.7f), MouseFilter = MouseFilterEnum.Stop };
        dim.GuiInput += inputEvent =>
        {
            if (inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Close();
        };
        AddChild(dim);
        Ui.Fill(dim);

        var centre = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(centre);
        Ui.Fill(centre);

        var window = new PanelContainer { CustomMinimumSize = new Vector2(DialogWidth, 0) };
        Ui.Raise(window);
        FreshBackdrop.Attach(window);
        centre.AddChild(window);

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 14);
        window.AddChild(Ui.Pad(body, 32, 30, 32, 26));

        var headerRow = new HBoxContainer();
        headerRow.AddThemeConstantOverride("separation", 24);
        body.AddChild(headerRow);

        var titles = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        titles.AddThemeConstantOverride("separation", 2);
        titles.AddChild(RequestUi.Text("Request Game", 22, "CaptionLabel"));
        titleLabel = RequestUi.Bold("", 38);
        titles.AddChild(titleLabel);
        headerRow.AddChild(titles);

        Panel coverFrame = RequestUi.CoverFrame(new Vector2(84, 126), () => Ui.Rounded(8), out cover);
        headerRow.AddChild(coverFrame);

        promptLabel = RequestUi.Text("Which console do you want it on?", 24, null, true);
        body.AddChild(promptLabel);

        platformScroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto
        };
        platformList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        platformList.AddThemeConstantOverride("separation", 4);
        var listPad = Ui.Pad(platformList, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom);
        platformScroll.AddChild(listPad);
        FocusScroller.KeepVisible(platformScroll, listPad, 12, vertical: true);
        body.AddChild(platformScroll);

        messageLabel = RequestUi.Text("", 22, "WarningLabel", true);
        messageLabel.Visible = false;
        body.AddChild(messageLabel);

        var footer = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        footer.AddThemeConstantOverride("separation", 16);
        cancelButton = RequestUi.Action("Cancel", Close);
        footer.AddChild(cancelButton);
        sendButton = RequestUi.Action("Request", Send);
        footer.AddChild(sendButton);
        body.AddChild(footer);
    }

    public void Open(RequestableGame game)
    {
        Game = game;
        sending = false;
        chosenPlatform = null;
        titleLabel.Text = game.Title;
        messageLabel.Visible = false;
        cover.Texture = null;
        sendButton.Text = "Request";
        sendButton.Disabled = false;
        cancelButton.Disabled = false;

        foreach (Node child in platformList.GetChildren())
        {
            platformList.RemoveChild(child);
            child.QueueFree();
        }

        rows.Clear();
        // Consoles GillCube can play come first. Each is sent under the name the server files it by.
        // Consoles the library already has the game on are left out.
        List<RequestConsoles.Console> consoles = panel.ConsolesToRequest(game);
        bool inLibrary = panel.StateOf(game) == RequestState.InLibrary;
        promptLabel.Text = (inLibrary ? panel.DescribeInLibrary(game) + ". " : "")
            + (consoles.Count > 1 ? "Which console do you want it on?" : inLibrary ? "You can request it for one more console." : "It came out on one console.");

        foreach (RequestConsoles.Console console in consoles)
        {
            AddRow(panel.IsPlayable(console) ? console.Name : console.Name + " (no emulator yet)", console.SendAs);
        }

        platformScroll.CustomMinimumSize = new Vector2(0, Math.Min(rows.Count, VisibleRows) * (RowHeight + 4) + 2 * Ui.SelectionRoom);
        Visible = true;
        LoadArt(game);

        if (rows.Count == 1)
        {
            Choose(0, false);
            sendButton.GrabFocus();
        }
        else
        {
            rows[0].Row.GrabFocus();
        }
    }

    private async void LoadArt(RequestableGame game)
    {
        Texture2D coverTexture = await panel.Art.GetCoverAsync(game, 200);
        if (Game != game || !IsInstanceValid(this)) return;
        cover.Texture = coverTexture;
    }

    private void AddRow(string text, string platform)
    {
        var row = Ui.Button(text);
        row.Alignment = HorizontalAlignment.Left;
        row.CustomMinimumSize = new Vector2(0, RowHeight);
        row.AddThemeFontSizeOverride("font_size", 24);
        row.AddThemeStyleboxOverride("normal", Ui.Box(new Color(1, 1, 1, 0), padX: 64, padY: 6));
        row.AddThemeStyleboxOverride("hover", Ui.Box(Ui.SurfaceHi, padX: 64, padY: 6));
        row.AddThemeStyleboxOverride("focus", Ui.Box(new Color(1, 1, 1, 0), padX: 64, padY: 6));

        var mark = new RadioMark { Position = new Vector2(20, (RowHeight - 26) / 2.0f) };
        row.AddChild(mark);

        int index = rows.Count;
        row.Pressed += () => Choose(index, true);
        platformList.AddChild(row);
        rows.Add((row, mark, platform));
    }

    private void Choose(int index, bool moveToSend)
    {
        if (sending) return;

        for (int i = 0; i < rows.Count; i++)
        {
            rows[i].Mark.Chosen = i == index;
        }

        chosenPlatform = rows[index].Platform;
        sendButton.Disabled = false;

        if (moveToSend)
        {
            sendButton.GrabFocus();
        }
    }

    private async void Send()
    {
        if (sending || Game == null) return;

        if (chosenPlatform == null)
        {
            ShowMessage("Pick a console first.");
            rows[0].Row.GrabFocus();
            return;
        }

        sending = true;
        sendButton.Text = "Sending...";
        sendButton.Disabled = true;
        cancelButton.Disabled = true;
        messageLabel.Visible = false;

        GameRequestResult result = await panel.SendRequestAsync(Game, chosenPlatform);

        if (!IsInstanceValid(this)) return;

        sending = false;
        sendButton.Text = "Request";
        sendButton.Disabled = false;
        cancelButton.Disabled = false;

        if (result.Sent || result.Status == "duplicate")
        {
            Close();
            panel.OnRequestFinished(Game, result);
            return;
        }

        ShowMessage(result.Message);
        sendButton.GrabFocus();
    }

    private void ShowMessage(string text)
    {
        messageLabel.Text = text;
        messageLabel.Visible = !string.IsNullOrEmpty(text);
    }

    public void Close()
    {
        if (sending || !Visible) return;
        Visible = false;
        panel.OnPlatformDialogClosed();
    }

    public bool Owns(Control control) => control != null && IsAncestorOf(control);

    public void RefreshLook()
    {
        RequestUi.StyleHover(sendButton);
        RequestUi.StyleHover(cancelButton);
    }

    public void FocusDefault()
    {
        if (chosenPlatform != null || rows.Count == 1) sendButton.GrabFocus();
        else if (rows.Count > 0) rows[0].Row.GrabFocus();
    }

    // The round mark at the start of each console's row, filled for the chosen one.
    private partial class RadioMark : Control
    {
        private bool chosen;

        public RadioMark()
        {
            CustomMinimumSize = new Vector2(26, 26);
            Size = CustomMinimumSize;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public bool Chosen
        {
            get => chosen;
            set
            {
                chosen = value;
                QueueRedraw();
            }
        }

        public override void _Draw()
        {
            Vector2 centre = Size / 2.0f;
            Color ring = chosen ? Appearance.Accent : new Color(Appearance.Text, 0.6f);
            DrawArc(centre, 11, 0, Mathf.Tau, 32, ring, 2.5f, true);

            if (chosen)
            {
                DrawCircle(centre, 6.5f, Appearance.Accent, true, -1, true);
            }
        }
    }
}
