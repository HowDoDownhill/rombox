using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FishUI;

// Friends: tells the server what this player is doing, reads what the others are doing, and shows the Friends page.
public partial class MainSceneFriendsHandler
{
    private const double TickSeconds = 5;
    private static readonly TimeSpan ReadEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReadEveryWhileOpen = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan WaitAfterProblem = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LongestGoodbye = TimeSpan.FromSeconds(1.5);

    private readonly MainScene mainScene;
    private readonly AppInstance appInstance;
    private readonly Button menuButton;
    private readonly bool isUsable;

    private List<Friend> friends = new();
    private readonly HashSet<string> knownHosts = new(StringComparer.OrdinalIgnoreCase);
    private FriendsOverlay page;
    private int statusGameId;
    private int ownNoteId;
    private bool isBusy;
    private bool hasRead;
    private bool readFailed;
    private OwnStatus lastSaid;
    private DateTime lastSaidAt = DateTime.MinValue;
    private DateTime lastReadAt = DateTime.MinValue;
    private DateTime notBefore = DateTime.MinValue;

    // Runs that only take pictures or check the library leave the server alone. --friends turns it on for tests.
    public static bool IsOffered
    {
        get
        {
            string[] arguments = OS.GetCmdlineUserArgs();
            return arguments.Contains("--friends")
                || !arguments.Any(argument => argument.StartsWith("--ui-capture") || argument.StartsWith("--library-sync"));
        }
    }

    public MainSceneFriendsHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;

        isUsable = appInstance?.rommApi != null && IsOffered;

        if (mainScene.startMenuPanel?.joinNetplayButton == null)
        {
            return;
        }

        menuButton = new Button { Text = "Friends", ThemeTypeVariation = "ListButton", Alignment = HorizontalAlignment.Left, Visible = false };
        mainScene.startMenuPanel.joinNetplayButton.AddSibling(menuButton);
        menuButton.Pressed += OpenPage;
        mainScene.startMenuPanel.AboutToOpen += UpdateMenuButton;

        if (!isUsable)
        {
            return;
        }

        var timer = new Godot.Timer { WaitTime = TickSeconds, Autostart = true };
        timer.Timeout += Tick;
        mainScene.AddChild(timer);
        Tick();
    }

    // The server is only there with a RomM library that this player is signed in to.
    private bool HasServer => isUsable && !string.IsNullOrEmpty(appInstance.rommApi.ApiHost) && !string.IsNullOrEmpty(appInstance.configManager?.RomMUsername)
        && appInstance.Library is RomMBackend;

    private string OwnTitle => FriendStatus.TitleFor(appInstance.configManager.FriendsDeviceKey);

    private void UpdateMenuButton()
    {
        if (menuButton == null)
        {
            return;
        }

        int online = friends.Count(friend => friend.State != FriendState.Offline);
        menuButton.Visible = HasServer;
        menuButton.Text = online > 0 ? $"Friends ({online} online)" : "Friends";
    }

    // What this player is doing right now.
    private OwnStatus Describe()
    {
        NetplayLobby lobby = appInstance.netplayLobby;

        if (lobby is { IsHosting: true, IsInLobby: true } && !string.IsNullOrEmpty(mainScene.NetplayHandler?.ActiveJoinCode))
        {
            string game = lobby.SelectedRomId > 0 ? lobby.SelectedGameName : null;
            return CanLetIn
                ? new OwnStatus(FriendState.Hosting, game, lobby.Members.Count, lobbyKey.PublicKey, null, answers)
                : new OwnStatus(FriendState.Hosting, game, lobby.Members.Count);
        }

        Game playing = appInstance.emulatorManager?.ActiveGame;
        return playing != null ? new OwnStatus(FriendState.Playing, playing.Name) : new OwnStatus(FriendState.Online, Ask: ownAsk?.Ask);
    }

    private async void Tick()
    {
        KeepLobbyKey();
        CheckOwnAsk();

        if (isBusy || !HasServer || DateTime.UtcNow < notBefore)
        {
            return;
        }

        bool isShown = appInstance.configManager.ShowsStatusToFriends;
        OwnStatus status = isShown ? Describe() : null;
        bool mustSay = isShown && (status != lastSaid || DateTime.UtcNow - lastSaidAt >= FriendStatus.RenewEvery);
        bool mustHide = !isShown && ownNoteId > 0;
        bool isPlaying = appInstance.emulatorManager?.ActiveGame != null;
        bool mustRead = !hasRead || (!isPlaying && DateTime.UtcNow - lastReadAt >= TimeBetweenReads);

        if (!mustSay && !mustHide && !mustRead)
        {
            return;
        }

        isBusy = true;

        try
        {
            if (mustRead)
            {
                await ReadFriends();

                // An answer may have come in, or a friend may have been turned down.
                status = isShown ? Describe() : null;
                mustSay = isShown && (status != lastSaid || DateTime.UtcNow - lastSaidAt >= FriendStatus.RenewEvery);
            }

            if (hasRead && statusGameId > 0 && (mustSay || !isShown))
            {
                await SayStatus(status);
            }
        }

        catch (Exception exception)
        {
            GD.Print($"[Friends] {exception.GetType().Name}: the server didn't answer as expected.");
            readFailed = true;
            notBefore = DateTime.UtcNow + (page != null || ownAsk != null || CanLetIn ? ReadEveryWhileOpen : WaitAfterProblem);
        }

        finally
        {
            isBusy = false;
        }

        if (GodotObject.IsInstanceValid(mainScene) && mainScene.IsInsideTree())
        {
            ShowFriends();
        }
    }

    private async Task ReadFriends()
    {
        if (statusGameId == 0)
        {
            statusGameId = await appInstance.rommApi.FindStatusGameAsync();
        }

        lastReadAt = DateTime.UtcNow;
        readFailed = false;

        if (statusGameId == 0)
        {
            return;
        }

        var notes = await appInstance.rommApi.GetStatusNotesAsync(statusGameId);

        if (notes == null)
        {
            ForgetGame();
            return;
        }

        string ownName = appInstance.configManager.RomMUsername;
        ownNoteId = FriendStatus.FindOwnNote(notes.Value.Json, OwnTitle, ownName);
        List<Friend> everyDevice = FriendStatus.Read(notes.Value.Json, ownName, notes.Value.ServerTime);
        friends = FriendStatus.Merge(everyDevice);
        hasRead = true;
        TellAboutNewHosts();
        AnswerAsks(everyDevice);
        TakeAnswer(everyDevice);
    }

    private async Task SayStatus(OwnStatus status)
    {
        if (status == null)
        {
            if (ownNoteId > 0)
            {
                await appInstance.rommApi.DeleteStatusNoteAsync(statusGameId, ownNoteId);
                ownNoteId = 0;
            }

            lastSaid = null;
            return;
        }

        appInstance.configManager.KeepFriendsDeviceKey();
        int noteId = await appInstance.rommApi.SaveStatusNoteAsync(statusGameId, ownNoteId, OwnTitle, FriendStatus.Write(status, DateTimeOffset.UtcNow));

        if (noteId == 0)
        {
            ForgetGame();
            return;
        }

        ownNoteId = noteId;
        lastSaid = status;
        lastSaidAt = DateTime.UtcNow;
    }

    // The game with the notes left the server, so the next turn finds the one that took its place.
    private void ForgetGame()
    {
        statusGameId = 0;
        ownNoteId = 0;
        hasRead = false;
        lastSaid = null;
    }

    private void TellAboutNewHosts()
    {
        List<Friend> hosts = friends.Where(friend => friend.State == FriendState.Hosting).ToList();

        foreach (Friend host in hosts.Where(host => !knownHosts.Contains(host.Name)))
        {
            if (page == null && appInstance.netplayLobby?.IsInLobby != true)
            {
                mainScene.feed?.Post($"{host.Name} is hosting", host.Game, key: $"friend-{host.Name}");
            }
        }

        knownHosts.Clear();
        knownHosts.UnionWith(hosts.Select(host => host.Name));
    }

    public void OpenPage()
    {
        if (page != null || mainScene.overlays == null)
        {
            return;
        }

        mainScene.startMenuPanel?.Close();
        page = new FriendsOverlay();
        page.Closed += () => page = null;
        page.AskPressed += OnAskPressed;
        ShowFriends();
        mainScene.overlays.Open(page);
        lastReadAt = DateTime.MinValue;
        notBefore = DateTime.MinValue;
        Tick();
    }

    private void ShowFriends()
    {
        UpdateMenuButton();
        page?.Show(friends, readFailed ? "The server couldn't be reached." : hasRead ? "Nobody else on this server has used GillCube yet." : "Looking for friends...", ownAsk?.HostName);
    }

    // Closing GillCube: the others see this player leave at once.
    public void SayGoodbye()
    {
        if (!HasServer || ownNoteId == 0 || statusGameId == 0 || lastSaid == null)
        {
            return;
        }

        int game = statusGameId;
        int note = ownNoteId;
        string title = OwnTitle;
        string content = FriendStatus.Write(new OwnStatus(FriendState.Offline), DateTimeOffset.UtcNow);
        ownNoteId = 0;

        try
        {
            using var timeout = new CancellationTokenSource(LongestGoodbye);
            Task.Run(() => appInstance.rommApi.SaveStatusNoteAsync(game, note, title, content, timeout.Token)).Wait(LongestGoodbye);
        }

        catch (Exception exception)
        {
            GD.Print($"[Friends] {exception.GetBaseException().GetType().Name} while signing off.");
        }
    }
}
