using Godot;
using System.Collections.Generic;

public partial class ReleasePickerPopup : UiPanel
{
    private Label titleLabel;
    private Label statusLabel;
    private VBoxContainer releaseListContainer;
    private ScrollContainer scrollContainer;


    public string EmulatorName { get; private set; }
    public List<ReleaseOption> Releases { get; private set; } = new List<ReleaseOption>();

    [Signal]
    public delegate void ReleaseChosenEventHandler(int index);

    public ReleasePickerPopup()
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

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 10);
        margin.AddChild(vbox);

        titleLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        titleLabel.ThemeTypeVariation = "TitleLabel";
        vbox.AddChild(titleLabel);

        statusLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        statusLabel.ThemeTypeVariation = "CaptionLabel";
        vbox.AddChild(statusLabel);

        scrollContainer = new ScrollContainer
        {
            FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(ListWidth, 0)
        };
        scrollContainer.SizeFlagsVertical = SizeFlags.ExpandFill;
        // The list reaches past its place on every side by the room its raised selection needs, so its
        // entries stay in line with the texts above.
        MarginContainer scrollFrame = Ui.Pad(scrollContainer, -Ui.SelectionRoom, -Ui.SelectionRoom, -Ui.SelectionRoom, -Ui.SelectionRoom);
        scrollFrame.SizeFlagsVertical = SizeFlags.ExpandFill;
        vbox.AddChild(scrollFrame);

        releaseListContainer = new VBoxContainer();
        releaseListContainer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scrollContainer.AddChild(Ui.Pad(releaseListContainer, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom));

        optionCheck = new CheckBox { Visible = false, CustomMinimumSize = new Vector2(400, 40) };
        vbox.AddChild(optionCheck);
    }

    public void ShowLoading(string emulatorDisplayName)
    {
        EmulatorName = emulatorDisplayName;
        Releases = new List<ReleaseOption>();
        titleLabel.Text = $"Install {emulatorDisplayName}";
        statusLabel.Text = "Fetching available versions...";
        statusLabel.Visible = true;
        ClearReleaseList();
        UpdateScrollHeight(0);
    }

    public void ShowError(string message)
    {
        statusLabel.Text = message;
        statusLabel.Visible = true;
        ClearReleaseList();
        UpdateScrollHeight(0);
    }

    public void Populate(string emulatorDisplayName, List<ReleaseOption> releases, string installedVersion = null)
    {
        EmulatorName = emulatorDisplayName;
        Releases = releases;
        titleLabel.Text = $"Install {emulatorDisplayName}";
        statusLabel.Text = string.IsNullOrEmpty(installedVersion)
            ? "Select a version"
            : $"Select a version — {installedVersion} is installed";
        ClearReleaseList();

        for (int i = 0; i < releases.Count; i++)
        {
            var release = releases[i];
            int index = i;

            var entryBtn = new Button
            {
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(400, 44)
            };
            entryBtn.Text = BuildEntryText(release, installedVersion);
            entryBtn.ThemeTypeVariation = EmulatorVersions.IsDowngrade(release.VersionLabel, installedVersion) ? "WarningListButton" : "ListButton";

            entryBtn.Pressed += () =>
            {
                EmitSignal(SignalName.ReleaseChosen, index);
            };

            releaseListContainer.AddChild(entryBtn);
        }

        UpdateScrollHeight(releases.Count);

        if (releaseListContainer.GetChildCount() > 0)
        {
            releaseListContainer.GetChild<Button>(0).GrabFocus();
        }
    }

    // A plain list to pick one of. ReleaseChosen carries the picked entry's position.
    private CheckBox optionCheck;

    // Whether the tick box under the list is ticked.
    public bool OptionChecked => optionCheck != null && optionCheck.Visible && optionCheck.ButtonPressed;

    // optionLabel adds a tick box under the list, reached with Down from the last entry.
    public void PopulateChoices(string title, string status, IReadOnlyList<string> choices, string optionLabel = null, bool optionChecked = false, int selected = 0)
    {
        optionCheck.Visible = !string.IsNullOrEmpty(optionLabel);
        optionCheck.Text = optionLabel ?? "";
        optionCheck.ButtonPressed = optionChecked;
        Releases = new List<ReleaseOption>();
        titleLabel.Text = title;
        statusLabel.Text = status;
        statusLabel.Visible = !string.IsNullOrEmpty(status);
        ClearReleaseList();

        for (int i = 0; i < choices.Count; i++)
        {
            int index = i;

            var entryButton = new Button
            {
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(400, 44),
                Text = choices[i],
                ThemeTypeVariation = "ListButton"
            };

            entryButton.Pressed += () => EmitSignal(SignalName.ReleaseChosen, index);
            releaseListContainer.AddChild(entryButton);
        }

        UpdateScrollHeight(choices.Count);

        if (releaseListContainer.GetChildCount() > 0)
        {
            releaseListContainer.GetChild<Button>(Mathf.Clamp(selected, 0, releaseListContainer.GetChildCount() - 1)).GrabFocus();
        }
    }

    private static string BuildEntryText(ReleaseOption release, string installedVersion)
    {
        string entryText = string.IsNullOrEmpty(release.PublishedDate)
            ? release.VersionLabel
            : $"{release.VersionLabel}    ({release.PublishedDate})";

        if (EmulatorVersions.AreSame(release.VersionLabel, installedVersion))
        {
            return $"{entryText}    — installed";
        }

        if (EmulatorVersions.IsDowngrade(release.VersionLabel, installedVersion))
        {
            return $"{entryText}    — downgrade";
        }

        return entryText;
    }

    private void ClearReleaseList()
    {
        foreach (Node child in releaseListContainer.GetChildren())
        {
            releaseListContainer.RemoveChild(child);
            child.QueueFree();
        }
    }

    private const float ListWidth = 420 + 2 * Ui.SelectionRoom;

    private void UpdateScrollHeight(int entryCount)
    {
        float height = Mathf.Clamp(entryCount * 48, 0, 480);
        scrollContainer.CustomMinimumSize = new Vector2(ListWidth, entryCount == 0 ? 0 : height + 2 * Ui.SelectionRoom);
    }

    public override bool HandleInput(InputEvent @event)
    {
        if (State == PanelState.Closing) return true;

        if (@event.IsActionPressed("Back") || @event.IsActionPressed("ui_cancel"))
        {
            Close();
            return true;
        }

        if (optionCheck.Visible && optionCheck.HasFocus())
        {
            if (@event.IsActionPressed("Select") || @event.IsActionPressed("ui_accept"))
            {
                optionCheck.ButtonPressed = !optionCheck.ButtonPressed;
            }

            else if ((@event.IsActionPressed("MoveUp", true) || @event.IsActionPressed("ui_up", true)) && releaseListContainer.GetChildCount() > 0)
            {
                releaseListContainer.GetChild<Button>(releaseListContainer.GetChildCount() - 1).GrabFocus();
            }

            return true;
        }

        if (@event.IsActionPressed("Select") || @event.IsActionPressed("ui_accept"))
        {
            int idx = GetFocusedIndex();

            if (idx >= 0)
            {
                EmitSignal(SignalName.ReleaseChosen, idx);
            }
            else if (releaseListContainer.GetChildCount() > 0)
            {
                releaseListContainer.GetChild<Button>(0).GrabFocus();
            }

            return true;
        }

        int current = GetFocusedIndex();
        int count = releaseListContainer.GetChildCount();

        if (count == 0) return true;

        if (current < 0)
        {
            releaseListContainer.GetChild<Button>(0).GrabFocus();
            return true;
        }

        int target = current;

        if (@event.IsActionPressed("MoveUp", true) || @event.IsActionPressed("ui_up", true))
        {
            if (current > 0) target = current - 1;
        }
        else if (@event.IsActionPressed("MoveDown", true) || @event.IsActionPressed("ui_down", true))
        {
            if (current + 1 < count) target = current + 1;
            else if (optionCheck.Visible)
            {
                optionCheck.GrabFocus();
                return true;
            }
        }

        if (target != current)
        {
            releaseListContainer.GetChild<Button>(target).GrabFocus();
        }

        return true;
    }

    private int GetFocusedIndex()
    {
        var focused = GetViewport().GuiGetFocusOwner();
        if (focused == null) return -1;
        for (int i = 0; i < releaseListContainer.GetChildCount(); i++)
        {
            if (releaseListContainer.GetChild(i) == focused) return i;
        }
        return -1;
    }
}
