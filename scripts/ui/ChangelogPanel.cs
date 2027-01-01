using Godot;
using System.Collections.Generic;

// GillCube's questions at start, before hosting and before an update. It is built like the questions in
// OverlayHost: a title, the text, then the choices as rows.
[GlobalClass]
public partial class ChangelogPanel : UiPanel
{
    private const int ContentWidth = 680;
    private const int ReleaseNotesHeight = 520;
    // Lines the text up with the labels of the choices.
    private const int TextInset = 18 + Ui.SelectionRoom;

    private Label titleLabel;
    private RichTextLabel notesLabel;
    private VBoxContainer choiceList;
    private HBoxContainer buttonRow;
    private Button acceptButton;
    private Button cancelButton;
    private Control lastFocusedChoice;

    public ChangelogPanel()
    {
        BackdropDim = 0.45f;
    }

    [Signal]
    public delegate void AcceptedEventHandler();

    [Signal]
    public delegate void DismissedEventHandler();

    public override void _Ready()
    {
        base._Ready();

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        ContentRoot.AddChild(Ui.Pad(column, 14 - Ui.SelectionRoom, 16, 14 - Ui.SelectionRoom, 16 - Ui.SelectionRoom));

        titleLabel = Ui.Label("", variation: "TitleLabel");
        titleLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        titleLabel.CustomMinimumSize = new Vector2(ContentWidth, 0);
        column.AddChild(Ui.Pad(titleLabel, TextInset, 0, TextInset, 0));

        notesLabel = new RichTextLabel { BbcodeEnabled = true };
        notesLabel.AddThemeFontSizeOverride("normal_font_size", 24);
        notesLabel.AddThemeFontSizeOverride("bold_font_size", 24);
        notesLabel.AddThemeFontOverride("bold_font", titleLabel.GetThemeFont("font"));
        column.AddChild(Ui.Pad(notesLabel, TextInset, 0, TextInset, 4));

        choiceList = new VBoxContainer();
        choiceList.AddThemeConstantOverride("separation", 5);
        column.AddChild(Ui.Pad(choiceList, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom));

        buttonRow = new HBoxContainer();
        acceptButton = AddRowButton("Select", EmitAccepted);
        cancelButton = AddRowButton("Back", EmitDismissed);
        column.AddChild(Ui.Pad(buttonRow, Ui.SelectionRoom, 0, Ui.SelectionRoom, Ui.SelectionRoom));

        GetViewport().GuiFocusChanged += OnFocusChanged;
    }

    public override void _ExitTree()
    {
        GetViewport().GuiFocusChanged -= OnFocusChanged;
    }

    private Button AddRowButton(string actionName, System.Action pressed)
    {
        var button = new Button { ThemeTypeVariation = "TitleButton", SizeFlagsHorizontal = SizeFlags.ExpandFill, ExpandIcon = true, Alignment = HorizontalAlignment.Left };
        button.Pressed += pressed;
        buttonRow.AddChild(button);
        ControllerGlyph.Apply(button, actionName);
        return button;
    }

    // The library can finish refreshing while a question is open, and the game list then takes the
    // focus. The question takes it back, unless a newer question lies on top of this one.
    private void OnFocusChanged(Control focused)
    {
        if (!IsOpen || !IsShowingChoices)
        {
            return;
        }

        if (focused.GetParent() == choiceList)
        {
            lastFocusedChoice = focused;
            return;
        }

        for (Node ancestor = focused; ancestor != null; ancestor = ancestor.GetParent())
        {
            if (ancestor is Overlay)
            {
                return;
            }
        }

        lastFocusedChoice?.CallDeferred(Control.MethodName.GrabFocus);
    }

    public enum PromptSubject
    {
        ApplicationUpdate,
        ControllerLayer,
        GameFolderAccess,
        AndroidCoreSetup,
        AndroidExitHint,
        SteamRestart,
        // Before closing GillCube and Steam to write the Steam library entry again.
        SteamEntryFix,
        SteamLaunchOffer,
        // Before hosting: guests' controllers need something this computer lacks.
        GuestControllerSetup
    }

    public PromptSubject ActiveSubject { get; private set; } = PromptSubject.ApplicationUpdate;

    public void ShowUpdate(string version, string releaseNotes)
    {
        string sanitizedNotes = EscapeMarkup(releaseNotes.Replace("\r", "").Replace("\b", ""));
        ShowText(PromptSubject.ApplicationUpdate, $"[b]A new version ({version}) of GillCube is available.[/b]\n\nRelease Notes:\n{sanitizedNotes}");
        // Release notes can be longer than the window, so they scroll in a box of a set height.
        notesLabel.FitContent = false;
        notesLabel.CustomMinimumSize = new Vector2(ContentWidth, ReleaseNotesHeight);
        acceptButton.Text = "Install";
        cancelButton.Text = "Close";
        Open();
    }

    public void ShowPrompt(PromptSubject subject, string bodyText, string acceptText, string declineText)
    {
        ShowText(subject, bodyText);
        acceptButton.Text = acceptText;
        cancelButton.Text = declineText;
        Open();
    }

    [Signal]
    public delegate void ChoiceMadeEventHandler(int choiceIndex);

    public bool IsShowingChoices => choiceList.GetChildCount() > 0;

    public void ShowChoices(PromptSubject subject, string bodyText, IReadOnlyList<string> choiceTexts, int focusedChoiceIndex)
    {
        ShowText(subject, bodyText);

        for (int choiceIndex = 0; choiceIndex < choiceTexts.Count; choiceIndex++)
        {
            int pressedChoiceIndex = choiceIndex;
            Button choiceButton = Ui.Button(choiceTexts[choiceIndex], () => EmitSignal(SignalName.ChoiceMade, pressedChoiceIndex));
            choiceButton.Alignment = HorizontalAlignment.Left;
            choiceList.AddChild(choiceButton);
        }

        choiceList.GetParent<Control>().Visible = true;
        buttonRow.GetParent<Control>().Visible = false;

        Open();

        lastFocusedChoice = choiceList.GetChild<Control>(System.Math.Clamp(focusedChoiceIndex, 0, choiceTexts.Count - 1));
        lastFocusedChoice.CallDeferred(Control.MethodName.GrabFocus);
    }

    // Puts the text in place with the two buttons under it. The first bold line, when an empty line
    // follows it, is the title.
    private void ShowText(PromptSubject subject, string text)
    {
        const string titleStart = "[b]";
        const string titleEnd = "[/b]\n\n";
        ActiveSubject = subject;
        RemoveChoices();

        int titleLength = text.StartsWith(titleStart) ? text.IndexOf(titleEnd) : -1;
        titleLabel.Text = titleLength < 0 ? "" : text.Substring(titleStart.Length, titleLength - titleStart.Length);
        titleLabel.GetParent<Control>().Visible = titleLength >= 0;
        notesLabel.Text = (titleLength < 0 ? text : text.Substring(titleLength + titleEnd.Length)).TrimEnd('\n');
        notesLabel.FitContent = true;
        notesLabel.CustomMinimumSize = new Vector2(ContentWidth, 0);
    }

    private void RemoveChoices()
    {
        lastFocusedChoice = null;

        foreach (Node choice in choiceList.GetChildren())
        {
            choiceList.RemoveChild(choice);
            choice.QueueFree();
        }

        choiceList.GetParent<Control>().Visible = false;
        buttonRow.GetParent<Control>().Visible = true;
    }

    public override bool HandleInput(InputEvent inputEvent)
    {
        if (State == PanelState.Closing) return true;

        if (IsShowingChoices)
        {
            return HandleChoiceInput(inputEvent);
        }

        if (inputEvent.IsActionPressed("ui_accept") || inputEvent.IsActionPressed("Select"))
        {
            EmitAccepted();
        }
        else if (inputEvent.IsActionPressed("ui_cancel") || inputEvent.IsActionPressed("Back"))
        {
            EmitDismissed();
        }

        return true;
    }

    private bool HandleChoiceInput(InputEvent inputEvent)
    {
        if (inputEvent.IsActionPressed("ui_up", true) || inputEvent.IsActionPressed("MoveUp"))
        {
            FocusCycler.Cycle(choiceList, -1);
        }
        else if (inputEvent.IsActionPressed("ui_down", true) || inputEvent.IsActionPressed("MoveDown"))
        {
            FocusCycler.Cycle(choiceList, 1);
        }
        else if (inputEvent.IsActionPressed("ui_accept") || inputEvent.IsActionPressed("Select"))
        {
            if (GetViewport().GuiGetFocusOwner() is Button focusedChoice && focusedChoice.GetParent() == choiceList)
            {
                EmitSignal(SignalName.ChoiceMade, focusedChoice.GetIndex());
            }
        }
        else if (inputEvent.IsActionPressed("ui_cancel") || inputEvent.IsActionPressed("Back"))
        {
            EmitDismissed();
        }

        return true;
    }

    private static string EscapeMarkup(string untrustedText)
    {
        return untrustedText.Replace("[", "[lb]");
    }

    private void EmitAccepted()
    {
        EmitSignal(SignalName.Accepted);
    }

    private void EmitDismissed()
    {
        EmitSignal(SignalName.Dismissed);
    }
}
