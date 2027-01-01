using FishUI;
using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;

// GillCube's menu over a running game. Holding in both sticks (L3 + R3) for a second opens it, and a
// short hint says so when a game starts. The menu sits in its own see-through window above the
// game's window. The hint never takes focus. The menu does, so an emulator that ignores the
// controller in the background stops seeing the menu's presses, and one set to pause when it loses
// focus pauses itself; the game gets its focus back when the menu closes. --overlay-freeze also
// freezes the game's processes while the menu is open, for comparison.
public partial class GameOverlay : Node
{
    private const double ChordHoldSeconds = 1.0;
    private const double HintSeconds = 4.0;
    private const double HintLeaveSeconds = 0.4;
    private const float HintLeaveDistance = 200.0f;
    private const double WindowSearchSeconds = 20.0;
    private const double WindowSearchInterval = 0.5;
    private const double WindowSettleSeconds = 1.0;
    private const double ScreenshotSettleSeconds = 0.25;
    private const double ReleaseWaitSeconds = 1.0;
    private const float StickDown = 0.6f;
    private const int MenuWidth = 560;

    // As dark as FishUI's own pop-ups make the page behind them.
    private static readonly Color MenuShade = new Color(0, 0, 0, 0.45f);

    // Godot's own transparent colour is white underneath, and this window would show the white.
    private static readonly Color NoShade = new Color(0, 0, 0, 0);

    // The picture behind the glass is blurred, so a quarter of the game's size is plenty.
    private const int PictureShrink = 4;

    // For the close hold: holding Back must not close a frozen game while the menu is open.
    public static bool MenuIsOpen { get; private set; }

    public static bool IsSupportedHere => OperatingSystem.IsWindows();

    private AppInstance appInstance;
    private Window window;
    private Control hint;
    private Control menu;
    private Control quitting;
    private bool isQuitting;
    private Label gameNameLabel;
    private Label sessionLabel;
    private Label statusLabel;
    private VBoxContainer itemsColumn;
    private bool isBusy;
    private readonly List<Button> items = new List<Button>();
    private readonly List<Action> itemActions = new List<Action>();
    private int selectedItem;
    private Button hintPrompt;
    private TextureRect gamePicture;
    private ColorRect shade;
    private Tween hintTween;

    private readonly ProcessFreezer freezer = new ProcessFreezer();
    private bool gameWasRunning;
    private double secondsSinceGameStarted;
    private double nextWindowSearchAt;
    private bool hintShownThisGame;
    private Rect2I? lastSeenBounds;
    private double lastSeenBoundsSince;
    private double chordHeldSeconds;
    private bool chordUsedThisHold;
    private Action afterButtonsReleased;
    private double releaseWaitSeconds;
    private readonly HashSet<JoyButton> buttonsDownLastFrame = new HashSet<JoyButton>();

    // Each controller by itself: a racing wheel's pedals rest at the end of an axis, which reads as a
    // stick held up or down for as long as the wheel is plugged in.
    private readonly Dictionary<int, int> stickDirectionLastFrame = new Dictionary<int, int>();

    // --overlay-test opens the menu a few seconds into a game, so it can be checked without a controller.
    private bool openMenuForTest;
    private double resumeForTestAt;
    private double reopenForTestAt;
    private bool freezeWhileMenuIsOpen;

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        openMenuForTest = Array.IndexOf(OS.GetCmdlineUserArgs(), "--overlay-test") >= 0;
        freezeWhileMenuIsOpen = Array.IndexOf(OS.GetCmdlineUserArgs(), "--overlay-freeze") >= 0;

        if (IsSupportedHere)
        {
            BuildWindow();
        }
    }

    public override void _Process(double delta)
    {
        EmulatorManager emulatorManager = appInstance?.emulatorManager;
        bool gameIsRunning = emulatorManager != null && emulatorManager.IsEmulatorRunning;

        if (gameIsRunning && !gameWasRunning)
        {
            OnGameStarted();
        }

        else if (!gameIsRunning && gameWasRunning)
        {
            OnGameEnded();
        }

        gameWasRunning = gameIsRunning;

        if (!gameIsRunning || window == null)
        {
            return;
        }

        secondsSinceGameStarted += delta;
        ShowHintOnceTheGameWindowIsUp(emulatorManager.ActiveEmulatorProcess);

        if (openMenuForTest && hintShownThisGame && !MenuIsOpen && secondsSinceGameStarted > 8.0)
        {
            openMenuForTest = false;
            resumeForTestAt = secondsSinceGameStarted + 4.0;
            GD.Print("[Overlay] --overlay-test: opening the menu.");
            OpenMenu();
        }

        // The test goes back to the game, then opens the menu once more, so putting the window away
        // and bringing it back are both seen.
        if (resumeForTestAt > 0.0 && secondsSinceGameStarted > resumeForTestAt && MenuIsOpen && afterButtonsReleased == null)
        {
            bool secondTime = reopenForTestAt < 0.0;
            resumeForTestAt = 0.0;
            reopenForTestAt = secondTime ? 0.0 : secondsSinceGameStarted + 4.0;
            GD.Print("[Overlay] --overlay-test: back to the game.");
            Resume();
        }

        if (reopenForTestAt > 0.0 && secondsSinceGameStarted > reopenForTestAt && !MenuIsOpen)
        {
            reopenForTestAt = -1.0;
            resumeForTestAt = secondsSinceGameStarted + 4.0;
            GD.Print($"[Overlay] --overlay-test: opening the menu again (window hidden in between: {!window.Visible}).");
            OpenMenu();
        }

        if (afterButtonsReleased != null)
        {
            WaitForButtonsReleased(delta);
            return;
        }

        UpdateChord(delta);

        if (MenuIsOpen)
        {
            if (focusTries > 0 && focusTries < FocusTriesLimit)
            {
                TakeFocus();
            }

            UpdateMenu();
        }

        RememberButtons();
    }

    public override void _Notification(int what)
    {
        // A game left frozen would look like it hung, so every way out of GillCube thaws it.
        if (what == NotificationWMCloseRequest || what == NotificationPredelete || what == NotificationExitTree)
        {
            freezer.Thaw();
            MenuIsOpen = false;
        }
    }

    private void OnGameStarted()
    {
        secondsSinceGameStarted = 0.0;
        nextWindowSearchAt = 0.0;
        hintShownThisGame = false;
        lastSeenBounds = null;
        lastSeenBoundsSince = 0.0;
        chordHeldSeconds = 0.0;
        chordUsedThisHold = false;
        afterButtonsReleased = null;
    }

    private void OnGameEnded()
    {
        freezer.Thaw();
        MenuIsOpen = false;
        afterButtonsReleased = null;
        hintTween?.Kill();

        if (window != null)
        {
            HideMenu();
            hint.Visible = false;
            quitting.Visible = false;
            isQuitting = false;
            window.Unfocusable = true;
            Conceal(immediately: true);
            window.Visible = false;
        }
    }

    private IntPtr gameWindowHandle;

    // Windows can turn down the first request for the focus, and Godot applies the window's change
    // to focusable a frame late, so the menu keeps asking for a moment until it is in front.
    private const int FocusTriesLimit = 30;
    private int focusTries;

    private void TakeFocus()
    {
        long overlay = OverlayHandle();
        GameWindowBounds.BringToFront(overlay, takeFocus: true);
        focusTries++;

        if (GameWindowBounds.HasFocus(new IntPtr(overlay)))
        {
            GD.Print($"[Overlay] the menu is in front after {focusTries} tr{(focusTries == 1 ? "y" : "ies")}.");
            focusTries = FocusTriesLimit;
            FreezeIfAsked();
        }

        else if (focusTries >= FocusTriesLimit)
        {
            GD.Print($"[Overlay] Windows didn't give the menu the focus after {focusTries} tries; it stays on top without it.");
            FreezeIfAsked();
        }
    }

    // Freezing comes after the focus moves: a frozen game can't answer the messages Windows sends
    // it when it loses the focus.
    private void FreezeIfAsked()
    {
        if (freezeWhileMenuIsOpen)
        {
            freezer.Freeze(appInstance.emulatorManager.ActiveEmulatorProcess);
        }
    }

    private long OverlayHandle()
    {
        return DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, window.GetWindowId());
    }

    // The overlay window is never put on screen before GillCube has drawn into it, or it shows as a
    // black frame for a moment. It opens off-screen, is drawn there, then moves over the game. After
    // each use it is drawn empty and hidden.
    private static readonly Vector2I OffScreen = new Vector2I(-32000, -32000);
    private bool isOnScreen;
    private int revealCount;

    private async void Reveal(Rect2I? bounds, bool takeFocus)
    {
        int reveal = ++revealCount;
        Rect2I target = KeepOffExactScreenSize(bounds ?? ScreenOfGillCube());
        appInstance.emulatorManager?.SetOverlayShowing(true);

        if (!isOnScreen)
        {
            window.Position = OffScreen;
            window.Size = target.Size;
            window.Visible = true;

            for (int frame = 0; frame < 2; frame++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }

            if (reveal != revealCount || !gameWasRunning)
            {
                return;
            }
        }

        window.Size = target.Size;
        window.Position = target.Position;
        isOnScreen = true;

        if (takeFocus)
        {
            focusTries = 0;
            TakeFocus();
        }

        else
        {
            GameWindowBounds.BringToFront(OverlayHandle(), takeFocus: false);
        }
    }

    // GillCube stops drawing once the overlay is put away, so whatever the window showed last stays in
    // it, and on some systems that stayed on the screen. The window is drawn empty first, then moved away.
    private async void Conceal(bool immediately = false)
    {
        int conceal = ++revealCount;

        if (!immediately && isOnScreen && window.Visible)
        {
            for (int frame = 0; frame < 2; frame++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }

            // The overlay was asked for again, or the game ended, while the empty frames were drawn.
            if (conceal != revealCount || hint.Visible || menu.Visible || quitting.Visible)
            {
                return;
            }
        }

        isOnScreen = false;

        // Hidden, the window is gone from the screen for certain. Moved away, it came back on some
        // systems and sat over the game as a still picture of the menu.
        if (window.Visible)
        {
            window.Position = OffScreen;
            window.Visible = false;
        }

        appInstance.emulatorManager?.SetOverlayShowing(false);

        if (!immediately)
        {
            KeepTheGameInFront(conceal);
        }
    }

    // Hiding the overlay window can make Windows put GillCube's main window in front of the game.
    // For a moment after the overlay is put away, the game gets the front back whenever GillCube
    // holds it. Another program in front is left alone.
    private const int FramesToWatchTheFront = 30;

    private async void KeepTheGameInFront(int conceal)
    {
        for (int frame = 0; frame < FramesToWatchTheFront; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            if (conceal != revealCount || !gameWasRunning || MenuIsOpen || isQuitting)
            {
                return;
            }

            if (!GameWindowBounds.GillCubeIsInFront())
            {
                continue;
            }

            IntPtr gameWindow = GameWindowBounds.Find(appInstance.emulatorManager?.ActiveEmulatorProcess)?.Handle ?? gameWindowHandle;

            if (gameWindow != IntPtr.Zero)
            {
                GameWindowBounds.GiveFocusTo(gameWindow);
                GD.Print($"[Overlay] GillCube came to the front after the overlay was put away; the game has it back (in front now: {GameWindowBounds.HasFocus(gameWindow)}).");
            }
        }
    }

    // A see-through window that covers a screen exactly is taken for a fullscreen program by some
    // graphics drivers (seen on AMD Radeon RX 9070 XT and RX 9060). They show it straight to the
    // screen, skipping the step that blends it with the game, and the screen goes black. One row
    // short of the screen keeps the window an ordinary one. Godot's own fullscreen mode does the same.
    private static Rect2I KeepOffExactScreenSize(Rect2I bounds)
    {
        for (int screen = 0; screen < DisplayServer.GetScreenCount(); screen++)
        {
            if (bounds.Size == DisplayServer.ScreenGetSize(screen))
            {
                return new Rect2I(bounds.Position, new Vector2I(bounds.Size.X, bounds.Size.Y - 1));
            }
        }

        return bounds;
    }

    private static Rect2I ScreenOfGillCube()
    {
        int screen = DisplayServer.WindowGetCurrentScreen();
        return new Rect2I(DisplayServer.ScreenGetPosition(screen), DisplayServer.ScreenGetSize(screen));
    }

    // ---- The hint ----

    private void ShowHintOnceTheGameWindowIsUp(Process game)
    {
        if (secondsSinceGameStarted < nextWindowSearchAt)
        {
            return;
        }

        if (hintShownThisGame)
        {
            FollowTheGameWindowWhileTheHintShows(game);
            return;
        }

        nextWindowSearchAt = secondsSinceGameStarted + WindowSearchInterval;
        Rect2I? bounds = GameWindowBounds.Find(game)?.Bounds;

        // A game's first window is often a splash, or its window before it goes fullscreen. The hint
        // waits until the window has kept its place for a second.
        bool settled = bounds != null && bounds == lastSeenBounds && secondsSinceGameStarted - lastSeenBoundsSince >= WindowSettleSeconds;

        if (bounds != lastSeenBounds)
        {
            lastSeenBounds = bounds;
            lastSeenBoundsSince = secondsSinceGameStarted;
        }

        if (!settled && secondsSinceGameStarted < WindowSearchSeconds)
        {
            return;
        }

        hintShownThisGame = true;
        PictureTheGame(bounds);
        shade.Color = NoShade;

        // The glyphs only show while a controller was used last.
        hintPrompt.Text = hintPrompt.Icon != null ? "Hold for GillCube Menu" : "Hold L3 + R3 for GillCube Menu";
        hint.Visible = true;
        hint.Position = Vector2.Zero;
        Reveal(bounds, takeFocus: false);
        GD.Print($"[Overlay] showing the hint over {(bounds != null ? $"the game's window at {bounds.Value}" : "GillCube's screen; the game's window wasn't found")}.");

        hintTween?.Kill();
        hintTween = hint.CreateTween();
        hintTween.TweenInterval(HintSeconds);

        // Glass can't fade, so the hint slides off the top.
        hintTween.TweenProperty(hint, "position:y", -HintLeaveDistance, HintLeaveSeconds).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.In);
        hintTween.TweenCallback(Callable.From(() =>
        {
            hint.Visible = false;

            if (!MenuIsOpen && !isQuitting)
            {
                Conceal();
            }
        }));
    }

    // Leaves the window see-through: the picture behind the glass and the shade go with the menu.
    private void HideMenu()
    {
        menu.Visible = false;
        gamePicture.Visible = false;
        shade.Color = NoShade;
    }

    // Some emulators keep a small window for a while before going fullscreen; the hint moves with it.
    private void FollowTheGameWindowWhileTheHintShows(Process game)
    {
        if (!hint.Visible || MenuIsOpen)
        {
            return;
        }

        nextWindowSearchAt = secondsSinceGameStarted + WindowSearchInterval;
        Rect2I? bounds = GameWindowBounds.Find(game)?.Bounds;

        if (bounds != null && bounds != lastSeenBounds && isOnScreen)
        {
            lastSeenBounds = bounds;
            Rect2I target = KeepOffExactScreenSize(bounds.Value);
            window.Size = target.Size;
            window.Position = target.Position;
            GameWindowBounds.BringToFront(OverlayHandle(), takeFocus: false);
            GD.Print($"[Overlay] the game's window moved to {bounds.Value}; the hint follows it.");
        }
    }

    // ---- Opening and closing the menu ----

    private void UpdateChord(double delta)
    {
        if (isQuitting)
        {
            return;
        }

        bool held = false;

        foreach (int device in Input.GetConnectedJoypads())
        {
            if (Input.IsJoyButtonPressed(device, JoyButton.LeftStick) && Input.IsJoyButtonPressed(device, JoyButton.RightStick))
            {
                held = true;
                break;
            }
        }

        if (!held)
        {
            chordHeldSeconds = 0.0;
            chordUsedThisHold = false;
            return;
        }

        chordHeldSeconds += delta;

        if (chordUsedThisHold || chordHeldSeconds < ChordHoldSeconds)
        {
            return;
        }

        chordUsedThisHold = true;

        if (MenuIsOpen)
        {
            Resume();
        }

        else
        {
            OpenMenu();
        }
    }

    private void OpenMenu()
    {
        EmulatorManager emulatorManager = appInstance.emulatorManager;
        Process game = emulatorManager.ActiveEmulatorProcess;

        if (game == null)
        {
            return;
        }

        MenuIsOpen = true;
        hintTween?.Kill();
        hint.Visible = false;

        gameNameLabel.Text = string.IsNullOrEmpty(emulatorManager.ActiveGame?.Name) ? "GillCube" : emulatorManager.ActiveGame.Name;
        GameWindow? gameWindow = GameWindowBounds.Find(game);
        gameWindowHandle = gameWindow?.Handle ?? IntPtr.Zero;
        BuildItems(emulatorManager.ActiveSaveGame);
        DescribeSession();
        ShowStatus("");
        PictureTheGame(gameWindow?.Bounds);
        shade.Color = MenuShade;
        menu.Visible = true;
        Select(0);
        window.Unfocusable = false;

        // The menu takes the focus once it is drawn and in place.
        focusTries = FocusTriesLimit;
        Reveal(gameWindow?.Bounds, takeFocus: true);
        GD.Print("[Overlay] menu opened.");
    }

    private void Resume()
    {
        CloseMenu(() =>
        {
            freezer.Thaw();

            // The emulator may have made a new window while the menu was open.
            IntPtr gameWindow = GameWindowBounds.Find(appInstance.emulatorManager.ActiveEmulatorProcess)?.Handle ?? gameWindowHandle;
            GameWindowBounds.GiveFocusTo(gameWindow);
            GD.Print($"[Overlay] back to the game (focus given back: {GameWindowBounds.HasFocus(gameWindow)}).");
        });
    }

    private void QuitGame()
    {
        ShowQuitting();
        afterButtonsReleased = () =>
        {
            freezer.Thaw();
            GD.Print("[Overlay] quitting the game from the menu.");
            appInstance.emulatorManager.CloseEmulator();
        };
        releaseWaitSeconds = 0.0;
    }

    // "Quitting..." stays over the game until it has closed, however the quit was asked for.
    public void ShowQuitting()
    {
        if (window == null || isQuitting || !gameWasRunning)
        {
            return;
        }

        isQuitting = true;
        hintTween?.Kill();
        hint.Visible = false;
        menu.Visible = false;
        quitting.Visible = true;
        shade.Color = NoShade;

        // Over the menu or the hint, the picture taken for those is still behind the glass.
        if (!isOnScreen)
        {
            Rect2I? bounds = GameWindowBounds.Find(appInstance.emulatorManager.ActiveEmulatorProcess)?.Bounds;
            PictureTheGame(bounds);
            Reveal(bounds, takeFocus: false);
        }
    }

    // The menu goes away at once. The game thaws only when the buttons are let go, so the press
    // that chose Resume doesn't reach the game as well.
    private void CloseMenu(Action then)
    {
        HideMenu();
        afterButtonsReleased = () =>
        {
            then();
            window.Unfocusable = true;

            if (!hint.Visible)
            {
                Conceal();
            }
        };
        releaseWaitSeconds = 0.0;
    }

    private void WaitForButtonsReleased(double delta)
    {
        releaseWaitSeconds += delta;

        if (AnyButtonDown() && releaseWaitSeconds < ReleaseWaitSeconds)
        {
            return;
        }

        Action then = afterButtonsReleased;
        afterButtonsReleased = null;
        MenuIsOpen = false;
        chordUsedThisHold = true;
        then();
        RememberButtons();
    }

    // ---- Moving through the menu ----

    private void UpdateMenu()
    {
        if (isBusy && !menu.Visible)
        {
            return;
        }

        int stickDirection = NewStickDirection();

        if (Pressed(JoyButton.DpadUp) || stickDirection < 0)
        {
            Select((selectedItem + items.Count - 1) % items.Count);
        }

        else if (Pressed(JoyButton.DpadDown) || stickDirection > 0)
        {
            Select((selectedItem + 1) % items.Count);
        }

        else if (Pressed(JoyButton.A))
        {
            itemActions[selectedItem]();
        }

        else if (Pressed(JoyButton.B) || Pressed(JoyButton.Start))
        {
            Resume();
        }
    }

    private void Select(int index)
    {
        if (selectedItem < items.Count)
        {
            SelectionHighlighter.Set(items[selectedItem], items[selectedItem], false);
        }

        selectedItem = index;
        SelectionHighlighter.Set(items[index], items[index], true);
    }

    // Up (-1) or down (1) when a controller's stick went there since the last frame, else 0.
    private int NewStickDirection()
    {
        foreach (int device in Input.GetConnectedJoypads())
        {
            int direction = StickDirection(device);

            if (direction != 0 && direction != stickDirectionLastFrame.GetValueOrDefault(device))
            {
                return direction;
            }
        }

        return 0;
    }

    private static int StickDirection(int device)
    {
        float vertical = Input.GetJoyAxis(device, JoyAxis.LeftY);
        return vertical <= -StickDown ? -1 : vertical >= StickDown ? 1 : 0;
    }

    private bool Pressed(JoyButton button)
    {
        return IsDown(button) && !buttonsDownLastFrame.Contains(button);
    }

    private static bool IsDown(JoyButton button)
    {
        foreach (int device in Input.GetConnectedJoypads())
        {
            if (Input.IsJoyButtonPressed(device, button))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyButtonDown()
    {
        for (int button = 0; button < (int)JoyButton.SdlMax; button++)
        {
            if (IsDown((JoyButton)button))
            {
                return true;
            }
        }

        return false;
    }

    private void RememberButtons()
    {
        buttonsDownLastFrame.Clear();

        for (int button = 0; button < (int)JoyButton.SdlMax; button++)
        {
            if (IsDown((JoyButton)button))
            {
                buttonsDownLastFrame.Add((JoyButton)button);
            }
        }

        stickDirectionLastFrame.Clear();

        foreach (int device in Input.GetConnectedJoypads())
        {
            stickDirectionLastFrame[device] = StickDirection(device);
        }
    }

    // ---- Building the window ----

    private void BuildWindow()
    {
        window = new Window
        {
            Title = "GillCube",
            Visible = false,
            Borderless = true,
            Transparent = true,
            TransparentBg = true,
            AlwaysOnTop = true,
            Unfocusable = true,
            Unresizable = true,
            ForceNative = true,
            MousePassthrough = true,
            ContentScaleSize = new Vector2I(1920, 1080),
            ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems,
            ContentScaleAspect = Window.ContentScaleAspectEnum.Expand
        };

        AddChild(window);

        var root = new Control();
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        window.AddChild(root);

        BuildBackdrop(root);

        hint = BuildHint();
        root.AddChild(hint);

        menu = BuildMenu();
        root.AddChild(menu);

        quitting = BuildQuitting();
        root.AddChild(quitting);
    }

    // Glass has to have something to frost. This window is see-through and Godot can't read what lies
    // under it, so a picture of the game is drawn first and copied for the panels. The shade then
    // replaces the picture, and the game itself shows through again everywhere but behind the panels.
    private void BuildBackdrop(Control root)
    {
        gamePicture = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        root.AddChild(gamePicture);
        Ui.Fill(gamePicture);

        root.AddChild(new BackBufferCopy { CopyMode = BackBufferCopy.CopyModeEnum.Viewport });

        var replace = new Shader { Code = "shader_type canvas_item;\nrender_mode blend_disabled;" };
        shade = new ColorRect { Color = NoShade, Material = new ShaderMaterial { Shader = replace }, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(shade);
        Ui.Fill(shade);
    }

    // The Simple style draws its panels flat and needs no picture.
    private void PictureTheGame(Rect2I? bounds)
    {
        Image picture = Appearance.IsSimple ? null : GameScreenshot.Capture(bounds ?? ScreenOfGillCube(), PictureShrink);
        gamePicture.Texture = picture != null ? ImageTexture.CreateFromImage(picture) : null;
        gamePicture.Visible = picture != null;
    }

    private static PanelContainer BuildPanel(Control content, int padX, int padY)
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        Ui.Raise(panel);
        // The clearer styles make a panel over other content more solid, so the game does not show through its text.
        panel.SetInstanceShaderParameter("floating", 1.0f);
        panel.AddChild(Ui.Pad(content, padX, padY, padX, padY));
        return panel;
    }

    private Control BuildQuitting()
    {
        var center = new CenterContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        center.AddChild(BuildPanel(Ui.Label("Quitting...", variation: "TitleLabel"), 32, 24));
        return center;
    }

    private Control BuildHint()
    {
        hintPrompt = Ui.ChordHint("", null, PadInput.L3, PadInput.R3);
        PanelContainer panel = BuildPanel(hintPrompt, 24, 14);
        panel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        panel.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;

        MarginContainer corner = Ui.Pad(panel, 48, 48, 48, 48);
        corner.Visible = false;
        corner.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        return corner;
    }

    // Lines the text up with the buttons' labels.
    private const int TextInset = 18 + Ui.SelectionRoom;

    private Control BuildMenu()
    {
        var center = new CenterContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(MenuWidth, 0) };
        column.AddThemeConstantOverride("separation", 8);
        center.AddChild(BuildPanel(column, 14 - Ui.SelectionRoom, 16));

        gameNameLabel = Ui.Label("", variation: "TitleLabel");
        sessionLabel = Ui.Label("", 22);
        statusLabel = Ui.Label("", 22);

        itemsColumn = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        itemsColumn.AddThemeConstantOverride("separation", 5);

        var prompts = new HBoxContainer();
        prompts.AddThemeConstantOverride("separation", 28);
        prompts.AddChild(Ui.Hint("Select", "Select", 22));
        prompts.AddChild(Ui.Hint("Back", "Back", 22));

        AddText(column, gameNameLabel);
        AddText(column, sessionLabel);
        column.AddChild(Ui.Pad(itemsColumn, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom));
        AddText(column, statusLabel);
        column.AddChild(Ui.Pad(prompts, TextInset, 6, TextInset, 0));
        return center;
    }

    private static void AddText(Container column, Label label)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        column.AddChild(Ui.Pad(label, TextInset, 0, TextInset, 0));
    }

    private void AddItem(string text, Action action)
    {
        Button button = Ui.Button(text);
        button.Alignment = HorizontalAlignment.Left;
        button.FocusMode = Control.FocusModeEnum.None;
        itemsColumn.AddChild(button);
        items.Add(button);
        itemActions.Add(action);
    }

    // What the menu offers depends on the game and on whether this player is hosting, so it is
    // put together each time it opens.
    private void BuildItems(Game game)
    {
        foreach (Node child in itemsColumn.GetChildren())
        {
            itemsColumn.RemoveChild(child);
            child.QueueFree();
        }

        items.Clear();
        itemActions.Clear();

        AddItem("Back to the Game", Resume);

        if (appInstance.saveSyncManager != null && appInstance.saveSyncManager.CanSyncSavesFor(game))
        {
            AddItem("Upload Saves Now", UploadSavesNow);
        }

        if (GameScreenshot.IsSupportedHere)
        {
            AddItem("Take a Screenshot", TakeScreenshot);
        }

        MainSceneNetplayHandler netplay = NetplayHandler();

        if (netplay != null && netplay.IsHostingRunningGame)
        {
            if (!string.IsNullOrEmpty(netplay.ActiveJoinCode))
            {
                AddItem("Copy Join Code", () =>
                {
                    netplay.CopyJoinCode();
                    ShowStatus("The join code is copied. Paste it to your friends.");
                });
            }

            if (netplay.HasBrowserLink)
            {
                AddItem("Copy Browser Link", () =>
                {
                    netplay.CopyBrowserLink();
                    ShowStatus("The browser link is copied. Paste it to your friends.");
                });
            }
        }

        AddItem("Quit Game", QuitGame);
    }

    private MainSceneNetplayHandler NetplayHandler()
    {
        return (GetParent() as MainScene)?.NetplayHandler;
    }

    private void DescribeSession()
    {
        MainSceneNetplayHandler netplay = NetplayHandler();

        if (netplay == null || !netplay.IsHostingRunningGame)
        {
            sessionLabel.Visible = false;
            return;
        }

        List<string> guests = netplay.GuestNames();
        string code = string.IsNullOrEmpty(netplay.ActiveJoinCode) ? "" : $" Join code: {netplay.ActiveJoinCode}.";
        string who = guests.Count == 0 ? "Nobody has joined yet." : $"Playing with {string.Join(", ", guests)}.";
        sessionLabel.Text = $"You're hosting.{code}\n{who}";
        sessionLabel.Visible = true;
    }

    private void ShowStatus(string text)
    {
        statusLabel.Text = text;
        statusLabel.Visible = !string.IsNullOrEmpty(text);
    }

    // ---- Menu actions ----

    private async void UploadSavesNow()
    {
        Game game = appInstance.emulatorManager.ActiveSaveGame;

        if (isBusy || game == null)
        {
            return;
        }

        isBusy = true;
        ShowStatus("Uploading your saves...");
        SaveSyncManager.UploadDuringPlayOutcome outcome = await appInstance.saveSyncManager.UploadDuringPlay(game, appInstance.emulatorManager.ActiveSessionStart);
        GD.Print($"[Overlay] Upload Saves Now: {outcome}.");
        ShowStatus(outcome switch
        {
            SaveSyncManager.UploadDuringPlayOutcome.Uploaded => "Your saves are on RomM.",
            SaveSyncManager.UploadDuringPlayOutcome.NothingNew => "There's nothing new to upload. Save in the game first.",
            SaveSyncManager.UploadDuringPlayOutcome.StillSaving => "The game is still saving. Try again in a moment.",
            SaveSyncManager.UploadDuringPlayOutcome.NotSynced => "This game's saves don't sync with RomM.",
            _ => "The upload didn't finish. GillCube tries again when you quit."
        });
        isBusy = false;
    }

    private async void TakeScreenshot()
    {
        Process game = appInstance.emulatorManager.ActiveEmulatorProcess;
        GameWindow? gameWindow = GameWindowBounds.Find(game);

        if (isBusy)
        {
            return;
        }

        if (gameWindow == null)
        {
            ShowStatus("The game's window wasn't found, so there's no screenshot.");
            return;
        }

        // The menu steps aside while the picture is taken.
        isBusy = true;
        HideMenu();
        Conceal();
        await ToSignal(GetTree().CreateTimer(ScreenshotSettleSeconds), SceneTreeTimer.SignalName.Timeout);

        Image picture = GameScreenshot.Capture(gameWindow.Value.Bounds);
        string savedTo = picture == null ? null : GameScreenshot.Save(picture, appInstance.configManager.ApplicationRootDirectory, appInstance.emulatorManager.ActiveGame);
        GD.Print(savedTo != null ? $"[Overlay] screenshot saved to {savedTo}." : "[Overlay] the screenshot didn't work.");
        isBusy = false;

        if (!MenuIsOpen || isQuitting || !gameWasRunning)
        {
            return;
        }

        PictureTheGame(gameWindow.Value.Bounds);
        shade.Color = MenuShade;
        menu.Visible = true;
        Reveal(gameWindow.Value.Bounds, takeFocus: true);
        ShowStatus(savedTo != null ? "Screenshot saved in GillCube's screenshots folder." : "The screenshot didn't work.");
    }
}
