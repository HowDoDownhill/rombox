using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using FishUI;

// The Friends page: everyone else on the server who uses GillCube, with what they are doing.
public partial class FriendsOverlay : Overlay
{
    private const int RowHeight = 76;
    private const int RowsShown = 7;
    private const int PageWidth = 820;
    private const int Inset = 18;


    public event Action Closed;

    // The player asked to join this friend, or took that back.
    public event Action<Friend> AskPressed;

    private readonly Dictionary<string, Button> rowsByName = new();
    private VBoxContainer list;
    private ScrollContainer scroll;
    private Label empty;
    private Button askHint;
    private string askedName;

    // The page opens with the last list it had. When the new one comes, the top row stays selected.
    private bool isFirstList = true;
    private IReadOnlyList<Friend> friends = Array.Empty<Friend>();
    private string emptyText = "";

    protected override void Build(PanelContainer panel)
    {
        var page = new VBoxContainer { CustomMinimumSize = new Vector2(PageWidth, 0) };
        page.AddThemeConstantOverride("separation", 10);
        panel.AddChild(Ui.Pad(page, 18, 20, 18, 16));
        page.AddChild(Ui.Pad(Ui.Label("Friends", variation: "TitleLabel"), Inset, 0, Inset, 0));

        empty = Ui.Label("", 26);
        empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        empty.CustomMinimumSize = new Vector2(0, RowHeight);
        page.AddChild(Ui.Pad(empty, Inset, 0, Inset, 0));

        list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever };
        MarginContainer content = Ui.Pad(list, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom, Ui.SelectionRoom);
        scroll.AddChild(content);
        FocusScroller.KeepVisible(scroll, content, RowHeight / 2f, vertical: true);
        page.AddChild(scroll);

        var hints = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        hints.AddThemeConstantOverride("separation", 20);
        askHint = Ui.Hint(Actions.Accept, AskText, 22);
        askHint.Visible = false;
        hints.AddChild(askHint);
        hints.AddChild(Ui.Hint(Actions.Back, "Close", 22));
        page.AddChild(Ui.Pad(hints, Inset, 4, Inset, 0));
        Fill();
    }

    private const string AskText = "Request to Join";
    private const string TakeBackText = "Cancel Request";

    // Shows the newest list and keeps the selected player selected. asked is the friend who hasn't answered yet.
    public void Show(IReadOnlyList<Friend> newest, string whenEmpty, string asked = null)
    {
        askedName = asked;
        friends = newest;
        emptyText = whenEmpty;

        if (list != null)
        {
            Fill();
            isFirstList = false;
        }
    }

    private void Fill()
    {
        string selected = rowsByName.FirstOrDefault(row => row.Value.HasFocus()).Key;
        bool hadFocus = selected != null || Host?.Top == this;

        if (isFirstList && selected != null && list.GetChild(0) == rowsByName[selected])
        {
            selected = null;
        }

        foreach (Node row in list.GetChildren())
        {
            list.RemoveChild(row);
            row.QueueFree();
        }

        rowsByName.Clear();
        askHint.Visible = false;

        foreach (Friend friend in friends)
        {
            Button row = BuildRow(friend);
            list.AddChild(row);
            rowsByName[friend.Name] = row;
        }

        Ui.ConfineVertical(rowsByName.Values.ToList<Control>());
        empty.Text = emptyText;
        empty.GetParent<Control>().Visible = friends.Count == 0;
        scroll.Visible = friends.Count > 0;
        
        // Half of the next row shows when there are more than fit.
        float rows = friends.Count > RowsShown ? RowsShown + 0.5f : friends.Count;
        scroll.CustomMinimumSize = new Vector2(0, rows * (RowHeight + 6) - 6 + 2 * Ui.SelectionRoom);

        if (hadFocus && IsInsideTree())
        {
            (selected != null && rowsByName.TryGetValue(selected, out Button same) ? same : rowsByName.Values.FirstOrDefault())?.GrabFocus();
        }
    }

    private Button BuildRow(Friend friend)
    {
        Button row = Ui.Button("");
        row.CustomMinimumSize = new Vector2(0, RowHeight);
        row.Name = "Friend";

        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 16);
        MarginContainer inset = Ui.Pad(line, Inset, 0, Inset, 0);
        inset.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(inset);
        Ui.Fill(inset);

        var dot = new Panel { CustomMinimumSize = new Vector2(14, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        dot.AddThemeStyleboxOverride("panel", Ui.LiveBox(() => Ui.Box(DotColour(friend.State), Ui.Rounded(7))));
        // The hosting dot has the accent colour, which a selected row can be filled with.
        if (friend.State != FriendState.Hosting)
        {
            Ui.KeepColors(dot);
        }

        line.AddChild(dot);

        Label name = Ui.Label(friend.Name, 28, variation: BoldText.Label);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.SizeFlagsStretchRatio = 1f;
        name.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        line.AddChild(name);

        bool isAsked = friend.Name == askedName;
        string doingLook = friend.State == FriendState.Hosting ? "AccentLabel" : "CaptionLabel";
        Label doing = Ui.Label(isAsked ? "Request sent" : Describe(friend, DateTimeOffset.UtcNow), 24, variation: doingLook);
        doing.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        doing.SizeFlagsStretchRatio = 1.6f;
        doing.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        doing.HorizontalAlignment = HorizontalAlignment.Right;
        doing.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        line.AddChild(doing);

        bool canAsk = isAsked || friend.LobbyKey != null;
        row.FocusEntered += () =>
        {
            askHint.Text = isAsked ? TakeBackText : AskText;
            askHint.Visible = canAsk;
            // Some styles fill the selected row with the accent colour, which hides accent text.
            doing.ThemeTypeVariation = "";
        };
        row.FocusExited += () => doing.ThemeTypeVariation = doingLook;
        row.Pressed += () =>
        {
            if (canAsk)
            {
                AskPressed?.Invoke(friend);
            }
        };
        return row;
    }

    private static Color DotColour(FriendState state) => state switch
    {
        FriendState.Offline => Appearance.Overlay(0.25f, 0.2f),
        FriendState.Hosting => Appearance.Accent,
        _ => new Color(Appearance.IsLight ? "2e9e55" : "58c77a")
    };

    public static string Describe(Friend friend, DateTimeOffset now) => friend.State switch
    {
        FriendState.Hosting => string.IsNullOrEmpty(friend.Game) ? "Hosting" : $"Hosting {friend.Game}",
        FriendState.Playing => string.IsNullOrEmpty(friend.Game) ? "Playing" : $"Playing {friend.Game}",
        FriendState.Online => "Online",
        _ => $"Last online {Ago(now - friend.LastSeen)}"
    };

    private static string Ago(TimeSpan time)
    {
        if (time.TotalMinutes < 60)
        {
            return Count(Math.Max(1, (int)time.TotalMinutes), "minute");
        }

        return time.TotalHours < 24 ? Count((int)time.TotalHours, "hour") : Count((int)time.TotalDays, "day");
    }

    private static string Count(int amount, string unit) => amount == 1 ? $"1 {unit} ago" : $"{amount} {unit}s ago";

    public override void FocusDefault() => rowsByName.Values.FirstOrDefault()?.GrabFocus();

    public override void OnDismissed() => Closed?.Invoke();

    public void Leave() => Dismiss();
}
