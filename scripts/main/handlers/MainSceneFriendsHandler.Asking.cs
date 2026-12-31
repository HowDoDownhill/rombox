using Godot;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using FishUI;

// Asking to join a friend's lobby, and the host's side of it. JoinKey says how the address stays between the two.
public partial class MainSceneFriendsHandler
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);
    private const int LongestNameInTitle = 24;

    private sealed record OwnAsk(JoinKey Key, JoinAsk Ask, string HostName, string HostKey, DateTime Until);

    // ---- The host ----

    private JoinKey lobbyKey;
    private string lobbyCode;
    private ImmutableList<JoinAnswer> answers = ImmutableList<JoinAnswer>.Empty;
    private readonly HashSet<string> askedAbout = new();
    private readonly HashSet<string> turnedDown = new(StringComparer.OrdinalIgnoreCase);
    private Overlay question;
    private string questionId;
    private bool isQuestionPointless;

    // ---- The guest ----

    private OwnAsk ownAsk;

    // The question can't be seen behind a running game, so nobody can ask then.
    private bool CanLetIn => lobbyKey != null && appInstance.configManager.ShowsStatusToFriends
        && !appInstance.emulatorManager.IsEmulatorRunning && !appInstance.emulatorManager.IsEmulatorLaunching;

    private TimeSpan TimeBetweenReads => ownAsk != null ? TimeSpan.FromSeconds(TickSeconds - 1) : page != null || CanLetIn ? ReadEveryWhileOpen : ReadEvery;

    // Every lobby has a key of its own, and what was asked about one says nothing about the next.
    private void KeepLobbyKey()
    {
        string code = appInstance.netplayLobby is { IsHosting: true, IsInLobby: true } ? mainScene.NetplayHandler?.ActiveJoinCode : null;

        if (string.IsNullOrEmpty(code))
        {
            code = null;
        }

        if (code == lobbyCode)
        {
            return;
        }

        CloseQuestion();
        lobbyKey?.Dispose();
        lobbyKey = code != null ? new JoinKey() : null;
        lobbyCode = code;
        answers = ImmutableList<JoinAnswer>.Empty;
        askedAbout.Clear();
        turnedDown.Clear();
    }

    // The lobby closed, or the friend stopped asking.
    private void CloseQuestion()
    {
        if (question != null)
        {
            isQuestionPointless = true;
            mainScene.overlays.Close(question);
        }
    }

    private void AnswerAsks(List<Friend> everyDevice)
    {
        KeepLobbyKey();

        if (!CanLetIn)
        {
            return;
        }

        string lobby = JoinKey.LobbyIdFor(lobbyKey.PublicKey);
        List<Friend> asking = everyDevice.Where(friend => friend.Ask?.Lobby == lobby).ToList();

        if (question != null && asking.All(friend => friend.Ask.Id != questionId))
        {
            CloseQuestion();
        }

        // An answer goes once the one who asked has read it.
        if (answers.Any(answer => asking.All(friend => friend.Ask.Id != answer.Id)))
        {
            answers = answers.RemoveAll(answer => asking.All(friend => friend.Ask.Id != answer.Id));
        }

        foreach (Friend friend in asking.Where(friend => !askedAbout.Contains(friend.Ask.Id)))
        {
            if (turnedDown.Contains(friend.Name))
            {
                askedAbout.Add(friend.Ask.Id);
                answers = answers.Add(new JoinAnswer(friend.Ask.Id, null));
            }

            else if (question == null && mainScene.overlays is { HasOverlay: false })
            {
                askedAbout.Add(friend.Ask.Id);
                AskHost(friend, lobbyCode);
            }
        }
    }

    private async void AskHost(Friend friend, string code)
    {
        string name = friend.Name.Length > LongestNameInTitle ? friend.Name[..LongestNameInTitle].TrimEnd() + "..." : friend.Name;
        // Decline has focus, so a button pressed as this opens lets nobody in.
        Task<int> answered = mainScene.overlays.ChooseAsync($"{name} wants to join", new[] { "Accept", "Decline" }, selected: 1);
        question = mainScene.overlays.Top;
        questionId = friend.Ask.Id;
        isQuestionPointless = false;
        int choice = await answered;
        question = null;

        if (isQuestionPointless || lobbyKey == null || code != lobbyCode)
        {
            return;
        }

        string sealedCode = null;

        if (choice == 0)
        {
            try
            {
                sealedCode = lobbyKey.Seal(code, friend.Ask.Key, JoinKey.ContextFor(friend.Ask.Id, lobbyKey.PublicKey, friend.Ask.Key));
            }

            catch (Exception exception) when (exception is FormatException or CryptographicException or ArgumentException)
            {
                GD.Print($"[Friends] {exception.GetType().Name}: a request to join can't be answered.");
            }
        }

        else
        {
            turnedDown.Add(friend.Name);
        }

        answers = answers.Add(new JoinAnswer(friend.Ask.Id, sealedCode));
        Tick();
    }

    private void OnAskPressed(Friend friend)
    {
        if (ownAsk?.HostName == friend.Name)
        {
            StopAsking(null);
            return;
        }

        string problem = !appInstance.configManager.ShowsStatusToFriends ? "Turn on Show When I'm Online first." : mainScene.PopupHandler.WhyCannotJoinFriend();

        if (problem != null)
        {
            mainScene.feed?.Post($"Can't join {friend.Name}", problem, MessageKind.Problem, AskMessage);
            return;
        }

        ownAsk?.Key.Dispose();
        var key = new JoinKey();
        ownAsk = new OwnAsk(key, new JoinAsk(JoinKey.NewRequestId(), JoinKey.LobbyIdFor(friend.LobbyKey), key.PublicKey), friend.Name, friend.LobbyKey, DateTime.UtcNow + LongestWait);
        ShowFriends();
        Tick();
    }

    private const string AskMessage = "ask-to-join";

    // text says why it ended. Nothing is shown without it.
    private void StopAsking(string text)
    {
        OwnAsk ended = ownAsk;

        if (ended == null)
        {
            return;
        }

        ownAsk = null;
        ended.Key.Dispose();

        if (text != null)
        {
            mainScene.feed?.Post($"Can't join {ended.HostName}", text, MessageKind.Problem, AskMessage);
        }

        ShowFriends();
        Tick();
    }

    private void CheckOwnAsk()
    {
        if (ownAsk == null)
        {
            return;
        }

        bool isElsewhere = appInstance.netplayLobby?.IsInLobby == true || appInstance.emulatorManager.IsEmulatorRunning
            || appInstance.emulatorManager.IsEmulatorLaunching || !appInstance.configManager.ShowsStatusToFriends;

        if (isElsewhere)
        {
            StopAsking(null);
        }

        else if (DateTime.UtcNow > ownAsk.Until)
        {
            StopAsking("They didn't answer your request.");
        }
    }

    private void TakeAnswer(List<Friend> everyDevice)
    {
        if (ownAsk == null)
        {
            return;
        }

        Friend host = everyDevice.FirstOrDefault(friend => friend.LobbyKey == ownAsk.HostKey && string.Equals(friend.Name, ownAsk.HostName, StringComparison.OrdinalIgnoreCase));

        if (host == null)
        {
            StopAsking("Their lobby closed or their game started.");
            return;
        }

        JoinAnswer answer = host.Answers?.FirstOrDefault(given => given.Id == ownAsk.Ask.Id);

        if (answer == null)
        {
            return;
        }

        if (answer.SealedCode == null)
        {
            StopAsking("They declined your request.");
            return;
        }

        string code = ownAsk.Key.Open(answer.SealedCode, ownAsk.HostKey, JoinKey.ContextFor(ownAsk.Ask.Id, ownAsk.HostKey, ownAsk.Ask.Key));
        string problem = code == null ? "The request didn't go through. Try again." : mainScene.PopupHandler.JoinFriend(code);
        StopAsking(problem);

        if (problem == null)
        {
            page?.Leave();
        }
    }
}
