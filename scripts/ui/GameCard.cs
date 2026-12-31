using Godot;

public partial class GameCard : Control, ICarouselItem, IGameListItem
{
    // The cover fills the card edge to edge.
    private const float CardPadding = 0.0f;

    // Every card casts a shadow. The selected card grows a little and its shadow grows with it, so it
    // reads as lifted off the row.
    public const float LiftScale = 1.06f;
    private const float LiftDuration = 0.12f;
    private const float RevealDuration = 0.18f;

    private static readonly ShaderMaterial MicaMaterial =
        GD.Load<ShaderMaterial>("res://addons/fishui/assets/materials/mica_panel.tres");

    private Control body;
    private PanelContainer cardPanel;
    private TextureRect coverRect;
    private Label titleLabel;
    private TextureRect installedIcon;
    private Panel focusPanel;

    private Control Body => body ??= GetNode<Control>("Body");
    private PanelContainer CardPanel => cardPanel ??= GetNode<PanelContainer>("Body/CardPanel");
    private TextureRect CoverRect => coverRect ??= GetNode<TextureRect>("Body/CardPanel/Content/Stack/CoverClip/Cover");
    private Label TitleLabel => titleLabel ??= GetNode<Label>("Body/TitleLabel");
    private TextureRect InstalledIcon => installedIcon ??= GetNode<TextureRect>("Body/InstalledIcon");
    private Panel FocusPanel => focusPanel ??= GetNode<Panel>("Body/FocusPanel");

    public Texture2D Cover => CoverRect.Texture;

    public bool HasRealCover { get; private set; }

    public bool ShowsCover => true;

    // The carousel marks its selected card on the card itself. The grid draws a selection indicator
    // around the card instead, so its cards keep only the shadow.
    public bool RingWhenSelected { get; set; } = true;

    public float FrameCoverAspect { get; set; }

    public float TextureAspect
    {
        get
        {
            Texture2D texture = CoverRect.Texture;
            return texture != null && texture.GetSize().X > 0 ? texture.GetSize().Y / texture.GetSize().X : 0.0f;
        }
    }

    public void SetCover(Texture2D texture, bool isPlaceholder)
    {
        HasRealCover = !isPlaceholder && texture != null;
        CoverRect.Texture = texture;

        TitleLabel.Visible = !HasRealCover;
        ShowBacking();
    }

    public void Reveal()
    {
        if (revealed)
        {
            return;
        }
        revealed = true;

        if (!IsInsideTree())
        {
            SetBodyAlpha(1.0f);
            return;
        }

        SetBodyAlpha(0.0f);
        revealTween = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        revealTween.TweenProperty(Body, "modulate:a", 1.0f, RevealDuration);
    }

    private void SetBodyAlpha(float alpha)
    {
        if (revealTween != null && revealTween.IsValid())
        {
            revealTween.Kill();
        }
        revealTween = null;

        Color modulate = Body.Modulate;
        modulate.A = alpha;
        Body.Modulate = modulate;
    }

    public void ResetReveal()
    {
        revealed = false;
        SetBodyAlpha(0.0f);
    }

    private bool revealed;
    private Tween revealTween;

    public string Title
    {
        set
        {
            TitleLabel.Text = value;
        }
    }

    private const float BadgeInset = 8.0f;
    private GameBadge badge;

    public string Badge
    {
        set
        {
            if (badge == null)
            {
                if (string.IsNullOrEmpty(value))
                {
                    return;
                }

                badge = new GameBadge { Position = new Vector2(CardPadding + BadgeInset, CardPadding + BadgeInset) };
                Body.AddChild(badge);
            }

            // A card is narrow, so what follows the dot goes on a line of its own.
            badge.Text = value?.Replace(" · ", "\n");
            badge.ResetSize();
            badgeLines = value?.Contains(" · ") == true ? 2 : 1;
            PlaceSecondBadge();
        }
    }

    // A game with one recomp installed and others on offer carries two tags, one below the other.
    private const float SecondBadgeDrop = 26.0f;
    private const float BadgeLineHeight = 18.0f;
    private GameBadge secondBadge;
    private int badgeLines = 1;

    private void PlaceSecondBadge()
    {
        if (secondBadge != null)
        {
            secondBadge.Position = new Vector2(CardPadding + BadgeInset, CardPadding + BadgeInset + SecondBadgeDrop + (badgeLines - 1) * BadgeLineHeight);
        }
    }

    public string SecondBadge
    {
        set
        {
            if (secondBadge == null)
            {
                if (string.IsNullOrEmpty(value))
                {
                    return;
                }

                secondBadge = new GameBadge();
                Body.AddChild(secondBadge);
                PlaceSecondBadge();
            }

            secondBadge.Text = value?.Replace(" · ", "\n");
            secondBadge.ResetSize();
        }
    }

    private bool selected;

    public bool Selected
    {
        get => selected;
        set
        {
            bool changed = selected != value;
            selected = value;
            ShowBacking();

            if (shine != null)
            {
                shine.Selected = value;
            }

            if (changed || !value)
            {
                Lift(value);
            }

            if (value && !focusStyleChosen)
            {
                focusStyleChosen = true;
                EnsureSharedStyles();
            }
        }
    }

    private bool focusStyleChosen;
    private CardShine shine;

    // The backing shows behind a card with no cover, where the game's name stands in for the art.
    private void ShowBacking()
    {
        CardPanel.SelfModulate = HasRealCover ? new Color(1, 1, 1, 0) : Colors.White;
        CardPanel.Material = selected && !HasRealCover ? MicaMaterial : null;
    }

    private Tween liftTween;

    private void Lift(bool up)
    {
        if (liftTween != null && liftTween.IsValid())
        {
            liftTween.Kill();
        }
        liftTween = null;

        Vector2 target = up ? new Vector2(LiftScale, LiftScale) : Vector2.One;
        Body.PivotOffset = Body.Size * 0.5f;
        ZIndex = up ? 1 : 0;

        if (!IsInsideTree() || !Visible || Body.Scale.IsEqualApprox(target))
        {
            Body.Scale = target;
            return;
        }

        liftTween = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        liftTween.TweenProperty(Body, "scale", target, LiftDuration);
    }

    // The scene's styles are shared by every card, so recolouring them once recolours all cards.
    private static StyleBoxFlat cardStyle;
    private static StyleBoxFlat shadowFocusStyle;

    private void EnsureSharedStyles()
    {
        if (cardStyle != null)
        {
            return;
        }

        cardStyle = CardPanel.GetThemeStylebox("panel") as StyleBoxFlat;
        shadowFocusStyle = FocusPanel.GetThemeStylebox("panel") as StyleBoxFlat;

        foreach (StyleBoxFlat style in new[] { cardStyle, shadowFocusStyle, CoverRect.GetParent<Control>().GetThemeStylebox("panel") as StyleBoxFlat })
        {
            if (style != null)
            {
                Ui.Follow(style, box => box.SetCornerRadiusAll(Ui.CardRadius));
            }
        }

        Appearance.Changed += RestyleSharedStyles;
        RestyleSharedStyles();
    }

    public override void _Ready()
    {
        EnsureSharedStyles();
        shine = CardShine.Attach(this, CoverRect.GetParent<Control>());
        shine.Selected = selected;
    }

    // The selected card is marked by its lift and the shine moving on it.
    private static void RestyleSharedStyles()
    {
        if (cardStyle != null)
        {
            // Solid enough to keep the name readable over the cards stacked behind it.
            cardStyle.BgColor = Appearance.IsLight ? new Color(1, 1, 1, 0.85f) : new Color(0.04f, 0.05f, 0.08f, 0.85f);
        }

        Color shadow = new Color(0, 0, 0, Appearance.IsLight ? 0.2f : 0.45f);

        if (shadowFocusStyle != null)
        {
            shadowFocusStyle.ShadowColor = shadow;
        }
    }

    public void SetInstalledIcon(Texture2D icon)
    {
        InstalledIcon.Texture = icon;
        InstalledIcon.Visible = icon != null;
    }

    public float CoverAspectRatio
    {
        get
        {
            float coverAspect = FrameCoverAspect > 0.0f ? FrameCoverAspect : TextureAspect;

            if (coverAspect <= 0.0f)
            {
                return 0.0f;
            }

            float cardWidth = CustomMinimumSize.X;

            if (cardWidth <= 0.0f)
            {
                return coverAspect;
            }

            float innerWidth = Mathf.Max(cardWidth - (2.0f * CardPadding), 1.0f);
            float cardHeight = (innerWidth * coverAspect) + (2.0f * CardPadding);

            return cardHeight / cardWidth;
        }
    }
}
