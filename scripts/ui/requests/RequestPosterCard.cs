using Godot;

// A game's cover on the request screens: a round status badge in the top corner, and the year,
// title and status over the bottom of the cover while it has focus.
public partial class RequestPosterCard : Card
{
    // FishUI's Card pads its artwork by this much on every side.
    private const int CardPadding = 12;

    private static GradientTexture2D shade;

    private Control caption;
    private Label statusLabel;
    private RequestStatusDot dot;
    private Control unplayableShade;
    private Vector2 imageSize;

    public RequestableGame Game { get; private set; }

    public RequestPosterCard()
    {
    }

    public RequestPosterCard(RequestableGame game, int width, RequestState state)
    {
        Game = game;
        Payload = game;
        Build(game.Title, game.Year?.ToString() ?? "", CardShape.Poster, width, showText: false);

        imageSize = ImageSize(CardShape.Poster, width);
        Control body = GetChild<Control>(0);

        caption = new Control
        {
            Position = new Vector2(CardPadding, CardPadding),
            Size = imageSize,
            MouseFilter = MouseFilterEnum.Ignore,
            ClipContents = true
        };
        body.AddChild(caption);

        var gradient = new TextureRect
        {
            Texture = Shade(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(0, imageSize.Y * 0.35f),
            Size = new Vector2(imageSize.X, imageSize.Y * 0.65f)
        };
        caption.AddChild(gradient);

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.End };
        column.AddThemeConstantOverride("separation", 0);
        column.Position = new Vector2(12, 0);
        column.Size = new Vector2(imageSize.X - 24, imageSize.Y - 12);
        caption.AddChild(column);

        if (game.Year.HasValue)
        {
            column.AddChild(TextLine(game.Year.ToString(), 17, new Color(1, 1, 1, 0.75f), false));
        }

        column.AddChild(TextLine(game.Title, 21, Colors.White, true));
        statusLabel = TextLine("", 16, Colors.White, false);
        column.AddChild(statusLabel);

        dot = new RequestStatusDot(30) { Position = new Vector2(CardPadding + imageSize.X - 30 - 8, CardPadding + 8) };
        body.AddChild(dot);

        State = state;
        FocusEntered += UpdateCaption;
        FocusExited += UpdateCaption;
        UpdateCaption();
    }

    public RequestState State
    {
        get => dot?.State ?? RequestState.None;
        set
        {
            if (dot == null) return;
            dot.State = value;
            statusLabel.Text = RequestStatus.Describe(value);
            statusLabel.AddThemeColorOverride("font_color", value == RequestState.None ? Colors.White : RequestStatus.ColorOf(value).Lightened(0.35f));
            statusLabel.Visible = value != RequestState.None;
        }
    }

    // Puts a green tag on the cover of a game that is already in the library, in place of the small
    // round badge, and says which consoles it is there on while the card has focus.
    public void MarkInLibrary(string description)
    {
        if (dot == null) return;
        dot.Visible = false;
        statusLabel.Text = description;
        statusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        statusLabel.ClipText = false;
        statusLabel.MaxLinesVisible = 3;

        PanelContainer tag = RequestStatus.Pill(RequestState.InLibrary, 17, solid: true);
        tag.Position = new Vector2(CardPadding + 8, CardPadding + 8);
        GetChild<Control>(0).AddChild(tag);
    }

    // Tags the cover of a game RomBox has no emulator for. One the server can't fetch either is
    // dimmed as well.
    public void MarkUnplayable(bool canBeRequested = true)
    {
        if (unplayableShade != null || dot == null) return;
        Control body = GetChild<Control>(0);

        unplayableShade = new Panel
        {
            Position = new Vector2(CardPadding, CardPadding),
            Size = imageSize,
            MouseFilter = MouseFilterEnum.Ignore
        };
        unplayableShade.AddThemeStyleboxOverride("panel", Ui.Box(new Color(0.05f, 0.05f, 0.07f, canBeRequested ? 0f : 0.62f), 6));
        body.AddChild(unplayableShade);
        body.MoveChild(unplayableShade, caption.GetIndex());

        var tag = new Label { Text = canBeRequested ? "Can't play yet" : "Can't request yet", MouseFilter = MouseFilterEnum.Ignore };
        tag.AddThemeFontSizeOverride("font_size", 15);
        tag.AddThemeColorOverride("font_color", Colors.White);
        tag.AddThemeStyleboxOverride("normal", Ui.Box(new Color(0.1f, 0.1f, 0.12f, 0.9f), 10, padX: 10, padY: 3));
        tag.Position = new Vector2(10, 10);
        unplayableShade.AddChild(tag);

        if (State == RequestState.None)
        {
            statusLabel.Text = canBeRequested ? "RomBox can't play it yet" : "The server can't fetch it yet";
            statusLabel.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.75f));
            statusLabel.Visible = true;
        }
    }

    // The caption shows while the card has focus, and always on a card still without its cover.
    public void UpdateCaption()
    {
        if (caption != null && IsInstanceValid(caption))
        {
            caption.Visible = HasFocus() || Image == null;
        }
    }

    // Where the cover comes from. The caption hides once the cover arrives, unless the card has focus.
    public void SetCoverSource(System.Func<System.Threading.Tasks.Task<Texture2D>> source)
    {
        ImageSource = async () =>
        {
            Texture2D texture = await source();
            Callable.From(() =>
            {
                if (IsInstanceValid(this)) UpdateCaption();
            }).CallDeferred();
            return texture;
        };
    }

    private static Label TextLine(string text, int size, Color color, bool wrap)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, ClipText = !wrap };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.6f));
        label.AddThemeConstantOverride("shadow_offset_y", 1);

        if (wrap)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.MaxLinesVisible = 2;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }
        else
        {
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }

        return label;
    }

    private static GradientTexture2D Shade()
    {
        if (shade != null)
        {
            return shade;
        }

        var gradient = new Gradient();
        gradient.SetColor(0, new Color(0, 0, 0, 0));
        gradient.SetColor(1, new Color(0, 0, 0, 0.92f));
        shade = new GradientTexture2D { Gradient = gradient, FillFrom = new Vector2(0, 0), FillTo = new Vector2(0, 1), Width = 4, Height = 64 };
        return shade;
    }
}
