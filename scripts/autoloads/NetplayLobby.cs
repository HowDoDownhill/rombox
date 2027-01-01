using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class NetplayLobby : Node
{
    private static readonly int DefaultLobbyPort = 55440 + TestPorts.Shift;
    private const int MaximumLobbyMembers = 8;
    public const int HostPeerId = 1;

    private AppInstance appInstance;
    private ENetMultiplayerPeer lobbyPeer;

    public bool IsHosting { get; private set; }
    public bool IsInLobby => lobbyPeer != null;
    public int SelectedRomId { get; private set; }
    public string SelectedGameName { get; private set; }
    public string RequiredEmulatorName { get; private set; }
    public string RequiredEmulatorVersion { get; private set; }
    public string RequiredRomHash { get; private set; }

    // The version of the game the host plays, such as v1.9.0. Empty when nothing says which it is.
    public string SelectedGameVersion { get; private set; }

    private const double IdentityTimeoutSeconds = 10.0;

    private readonly Dictionary<long, LobbyMember> membersByPeerId = new Dictionary<long, LobbyMember>();
    private readonly Dictionary<long, double> secondsAwaitingIdentityByPeerId = new Dictionary<long, double>();

    public class LobbyMember
    {
        public long PeerId;
        public string Username;
        public string RommHost;
        // The member's GillCube version, such as 1.6.49. Empty for 1.6.48 and earlier, which never sent one.
        public string AppVersion;
        public bool HasGame;
        public bool IsReady;
        public string Status;
        public string EmulatorVersion;
        public string RemoteAddress;
        // How many controllers the member has plugged in. The host plugs in that many for them.
        public int ControllerCount;
    }

    public string ResolveFirstRemoteMemberAddress()
    {
        if (!IsHosting)
        {
            return null;
        }

        foreach (var member in membersByPeerId.Values)
        {
            if (member.PeerId != HostPeerId && !string.IsNullOrEmpty(member.RemoteAddress))
            {
                return member.RemoteAddress;
            }
        }

        return null;
    }

    private string ResolveConnectedPeerAddress(long peerId)
    {
        if (lobbyPeer == null || peerId == HostPeerId)
        {
            return null;
        }

        var connectedPeer = lobbyPeer.GetPeer((int)peerId);
        return connectedPeer?.GetRemoteAddress();
    }

    [Signal]
    public delegate void MembersChangedEventHandler();

    [Signal]
    public delegate void GameSelectionChangedEventHandler(int romId);

    [Signal]
    public delegate void HostBrowsingGameChangedEventHandler(int romId);

    [Signal]
    public delegate void StartRequestedEventHandler(string hostAddress, int port);

    [Signal]
    public delegate void LobbyClosedEventHandler(string reason);

    [Signal]
    public delegate void RequiredRomHashChangedEventHandler();

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        appInstance.netplayLobby = this;

        Multiplayer.PeerConnected += OnPeerConnected;
        Multiplayer.PeerDisconnected += OnPeerDisconnected;
        Multiplayer.ConnectedToServer += OnConnectedToServer;
        Multiplayer.ConnectionFailed += OnConnectionFailed;
        Multiplayer.ServerDisconnected += OnServerDisconnected;
    }

    // This copy's id in the lobby, which is also the id it joins the host's stream with.
    public long LocalPeerId => lobbyPeer != null ? Multiplayer.GetUniqueId() : 0;

    [Signal]
    public delegate void StopRequestedEventHandler();

    public IReadOnlyList<LobbyMember> Members => membersByPeerId.Values.OrderBy(member => member.PeerId).ToList();

    public bool AllMembersReady => membersByPeerId.Count > 1 && membersByPeerId.Values.All(member => member.IsReady && !NeedsUpdate(member));

    // Everyone in a lobby plays on the same version, which is the newest one among them.
    public System.Version NewestVersion => membersByPeerId.Values.Select(member => ParseVersion(member.AppVersion)).Append(OwnVersion).Max();

    public bool NeedsUpdate(LobbyMember member) => !NewestVersion.Equals(ParseVersion(member.AppVersion));

    public bool NeedsOwnUpdate => IsInLobby && !NewestVersion.Equals(OwnVersion);

    public bool HostNeedsUpdate => membersByPeerId.TryGetValue(HostPeerId, out LobbyMember host) && NeedsUpdate(host);

    private static readonly System.Version OwnVersion = ParseVersion(AppUpdater.CurrentVersion);

    private static System.Version ParseVersion(string version) => System.Version.TryParse(version?.TrimStart('v', 'V'), out System.Version parsed) ? parsed : null;

    // The version travels behind the server's address. A message of its own, or one more value in an
    // existing message, would keep 1.6.48 and earlier from understanding the lobby at all, and then
    // nobody could tell those players to update.
    private const char VersionSeparator = '\n';

    private static string PackServerAndVersion(LobbyMember member) => $"{member.RommHost}{VersionSeparator}{member.AppVersion}";

    private static (string RommHost, string AppVersion) UnpackServerAndVersion(string packed)
    {
        string[] parts = (packed ?? "").Split(VersionSeparator, 2);
        return (parts[0], parts.Length > 1 ? parts[1] : "");
    }

    public int ResolveLobbyPort() => DefaultLobbyPort;

    public bool HostLobby()
    {
        LeaveLobby();

        var createdPeer = new ENetMultiplayerPeer();

        if (TestPorts.IsLocalOnly)
        {
            createdPeer.SetBindIP(TestPorts.LocalAddress);
        }

        Error createResult = createdPeer.CreateServer(DefaultLobbyPort, MaximumLobbyMembers);

        if (createResult != Error.Ok)
        {
            GD.PrintErr($"Could not host netplay lobby on port {DefaultLobbyPort}: {createResult}");
            return false;
        }

        lobbyPeer = createdPeer;
        Multiplayer.MultiplayerPeer = lobbyPeer;
        IsHosting = true;

        membersByPeerId.Clear();
        membersByPeerId[HostPeerId] = BuildLocalMember(HostPeerId);

        EmitSignal(SignalName.MembersChanged);
        return true;
    }

    public bool JoinLobby(string hostAddress, int port)
    {
        LeaveLobby();

        var createdPeer = new ENetMultiplayerPeer();
        int ownPort = 0;

        if (TestPorts.IsLocalOnly)
        {
            // The address only counts together with a port.
            createdPeer.SetBindIP(TestPorts.LocalAddress);
            ownPort = TestPorts.FreeLocalPort();
        }

        Error createResult = createdPeer.CreateClient(hostAddress, port > 0 ? port : DefaultLobbyPort, localPort: ownPort);

        if (createResult != Error.Ok)
        {
            GD.PrintErr($"Could not join netplay lobby at {hostAddress}:{port}: {createResult}");
            return false;
        }

        lobbyPeer = createdPeer;
        Multiplayer.MultiplayerPeer = lobbyPeer;
        IsHosting = false;

        membersByPeerId.Clear();
        return true;
    }

    public void LeaveLobby()
    {
        if (lobbyPeer == null)
        {
            return;
        }

        if (IsHosting)
        {
            Rpc(MethodName.ReceiveHostLeaving);
        }

        lobbyPeer.Close();
        Multiplayer.MultiplayerPeer = null;
        lobbyPeer = null;
        IsHosting = false;
        SelectedRomId = 0;
        SelectedGameName = null;
        RequiredEmulatorName = null;
        RequiredEmulatorVersion = null;
        RequiredRomHash = null;
        SelectedGameVersion = null;
        membersByPeerId.Clear();
        secondsAwaitingIdentityByPeerId.Clear();

        EmitSignal(SignalName.MembersChanged);
    }

    private LobbyMember BuildLocalMember(long peerId)
    {
        return new LobbyMember
        {
            PeerId = peerId,
            Username = appInstance?.netplayManager?.ResolvePlayerName() ?? "Player",
            RommHost = appInstance?.rommApi?.ApiHost ?? "",
            AppVersion = OwnVersion.ToString(),
            HasGame = false,
            IsReady = false,
            Status = "",
            EmulatorVersion = ""
        };
    }

    public override void _Process(double delta)
    {
        if (!IsHosting || secondsAwaitingIdentityByPeerId.Count == 0)
        {
            return;
        }

        foreach (long peerId in secondsAwaitingIdentityByPeerId.Keys.ToList())
        {
            secondsAwaitingIdentityByPeerId[peerId] += delta;

            if (secondsAwaitingIdentityByPeerId[peerId] < IdentityTimeoutSeconds)
            {
                continue;
            }

            GD.PrintErr($"[Lobby] peer {peerId} never identified itself; disconnecting.");
            secondsAwaitingIdentityByPeerId.Remove(peerId);
            lobbyPeer?.DisconnectPeer((int)peerId);
        }
    }

    private void OnPeerConnected(long peerId)
    {
        if (!IsHosting)
        {
            return;
        }

        secondsAwaitingIdentityByPeerId[peerId] = 0.0;

        BroadcastMembers();
    }

    private void SendGameSelectionTo(long peerId)
    {
        if (SelectedRomId <= 0)
        {
            return;
        }

        GD.Print($"[Lobby] sending selection {SelectedRomId} ({SelectedGameName}) to peer {peerId}.");
        RpcId(peerId, MethodName.ReceiveGameSelection, SelectedRomId, SelectedGameName ?? "", RequiredEmulatorName ?? "", RequiredEmulatorVersion ?? "", RequiredRomHash ?? "", SelectedGameVersion ?? "");
    }

    private void OnPeerDisconnected(long peerId)
    {
        secondsAwaitingIdentityByPeerId.Remove(peerId);

        if (!membersByPeerId.Remove(peerId))
        {
            return;
        }

        if (IsHosting)
        {
            BroadcastMembers();
        }

        EmitSignal(SignalName.MembersChanged);
    }

    private void OnConnectedToServer()
    {
        var localMember = BuildLocalMember(Multiplayer.GetUniqueId());
        GD.Print($"[Lobby] connected as peer {Multiplayer.GetUniqueId()}, sending identity user={localMember.Username} host={localMember.RommHost}");
        RpcId(HostPeerId, MethodName.ReceiveMemberIdentity, localMember.Username, PackServerAndVersion(localMember));
    }

    private void OnConnectionFailed()
    {
        LeaveLobby();
        EmitSignal(SignalName.LobbyClosed, "Could not connect to the lobby.");
    }

    private void OnServerDisconnected()
    {
        LeaveLobby();
        EmitSignal(SignalName.LobbyClosed, "The host left the lobby.");
        CloseGameOfSession();
    }

    // A game this player runs on their own PC stays open: it can have something to save.
    private void CloseGameOfSession()
    {
        if (appInstance?.emulatorManager != null && appInstance.emulatorManager.LanSession == null)
        {
            appInstance.emulatorManager.CloseEmulator();
        }
    }

    private void PruneDisconnectedMembers()
    {
        var connectedPeerIds = Multiplayer.GetPeers().Select(peerId => (long)peerId).ToHashSet();

        var stalePeerIds = membersByPeerId.Keys
            .Where(peerId => peerId != HostPeerId && !connectedPeerIds.Contains(peerId))
            .ToList();

        foreach (long stalePeerId in stalePeerIds)
        {
            GD.Print($"[Lobby] dropping member {stalePeerId}: no longer a connected peer.");
            membersByPeerId.Remove(stalePeerId);
            secondsAwaitingIdentityByPeerId.Remove(stalePeerId);
        }
    }

    private void BroadcastMembers()
    {
        if (!IsHosting)
        {
            return;
        }

        PruneDisconnectedMembers();

        var orderedMembers = Members;
        var peerIds = orderedMembers.Select(member => (int)member.PeerId).ToArray();
        var usernames = orderedMembers.Select(member => member.Username ?? "").ToArray();
        var rommHosts = orderedMembers.Select(PackServerAndVersion).ToArray();
        var hasGameFlags = orderedMembers.Select(member => member.HasGame ? 1 : 0).ToArray();
        var readyFlags = orderedMembers.Select(member => member.IsReady ? 1 : 0).ToArray();
        var statuses = orderedMembers.Select(member => member.Status ?? "").ToArray();
        var emulatorVersions = orderedMembers.Select(member => member.EmulatorVersion ?? "").ToArray();
        var controllerCounts = orderedMembers.Select(member => member.ControllerCount).ToArray();

        Rpc(MethodName.ReceiveMemberRoster, peerIds, usernames, rommHosts, hasGameFlags, readyFlags, statuses, emulatorVersions, controllerCounts);
        EmitSignal(SignalName.MembersChanged);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveMemberIdentity(string username, string packedRommHost)
    {
        if (!IsHosting)
        {
            return;
        }

        long senderPeerId = Multiplayer.GetRemoteSenderId();
        secondsAwaitingIdentityByPeerId.Remove(senderPeerId);
        (string rommHost, string appVersion) = UnpackServerAndVersion(packedRommHost);

        GD.Print($"[Lobby] identity from peer {senderPeerId}: user={username} version=\"{appVersion}\" host=\"{rommHost}\" localHost=\"{appInstance?.rommApi?.ApiHost}\"");

        // Guests watch the host's stream, so they need neither the host's server nor its games.
        membersByPeerId[senderPeerId] = new LobbyMember
        {
            PeerId = senderPeerId,
            Username = username,
            RommHost = rommHost,
            AppVersion = appVersion,
            HasGame = false,
            IsReady = false,
            Status = "",
            EmulatorVersion = "",
            RemoteAddress = ResolveConnectedPeerAddress(senderPeerId)
        };

        BroadcastMembers();
        SendGameSelectionTo(senderPeerId);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveMemberRoster(int[] peerIds, string[] usernames, string[] rommHosts, int[] hasGameFlags, int[] readyFlags, string[] statuses, string[] emulatorVersions, int[] controllerCounts)
    {
        membersByPeerId.Clear();

        for (int memberIndex = 0; memberIndex < peerIds.Length; memberIndex++)
        {
            (string rommHost, string appVersion) = UnpackServerAndVersion(rommHosts[memberIndex]);

            membersByPeerId[peerIds[memberIndex]] = new LobbyMember
            {
                PeerId = peerIds[memberIndex],
                Username = usernames[memberIndex],
                RommHost = rommHost,
                AppVersion = appVersion,
                HasGame = hasGameFlags[memberIndex] != 0,
                IsReady = readyFlags[memberIndex] != 0,
                Status = memberIndex < statuses.Length ? statuses[memberIndex] : "",
                EmulatorVersion = memberIndex < emulatorVersions.Length ? emulatorVersions[memberIndex] : "",
                ControllerCount = memberIndex < controllerCounts.Length ? controllerCounts[memberIndex] : 0
            };
        }

        EmitSignal(SignalName.MembersChanged);
    }

    // The game the host has highlighted while they choose one, or 0 when they went back.
    public void BroadcastBrowsingGame(int romId)
    {
        if (!IsHosting || romId < 0 || membersByPeerId.Count < 2)
        {
            return;
        }

        Rpc(MethodName.ReceiveHostBrowsingGame, romId);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveHostBrowsingGame(int romId)
    {
        EmitSignal(SignalName.HostBrowsingGameChanged, romId);
    }

    public void SelectGame(int romId, string gameName, string emulatorName, string emulatorVersion, string romHash, string gameVersion = null)
    {
        if (!IsHosting)
        {
            return;
        }

        SelectedRomId = romId;
        SelectedGameName = gameName;
        RequiredEmulatorName = emulatorName;
        RequiredEmulatorVersion = emulatorVersion;
        RequiredRomHash = romHash;
        SelectedGameVersion = gameVersion;

        foreach (var member in membersByPeerId.Values)
        {
            member.HasGame = false;
            member.IsReady = false;
        }

        Rpc(MethodName.ReceiveGameSelection, romId, gameName ?? "", emulatorName ?? "", emulatorVersion ?? "", romHash ?? "", gameVersion ?? "");
        BroadcastMembers();
        EmitSignal(SignalName.GameSelectionChanged, romId);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveGameSelection(int romId, string gameName, string emulatorName, string emulatorVersion, string romHash, string gameVersion)
    {
        SelectedRomId = romId;
        SelectedGameName = gameName;
        RequiredEmulatorName = emulatorName;
        RequiredEmulatorVersion = emulatorVersion;
        RequiredRomHash = romHash;
        SelectedGameVersion = gameVersion;
        EmitSignal(SignalName.GameSelectionChanged, romId);
    }

    public void PublishRomHash(int romId, string romHash)
    {
        if (!IsHosting || romId != SelectedRomId || string.IsNullOrEmpty(romHash))
        {
            return;
        }

        RequiredRomHash = romHash;
        Rpc(MethodName.ReceiveRomHash, romId, romHash);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveRomHash(int romId, string romHash)
    {
        if (romId != SelectedRomId)
        {
            return;
        }

        RequiredRomHash = romHash;
        EmitSignal(SignalName.RequiredRomHashChanged);
    }

    public void ReportLocalReadiness(bool hasGame, bool isReady, string status, string emulatorVersion, int controllerCount)
    {
        if (IsHosting)
        {
            if (membersByPeerId.TryGetValue(HostPeerId, out LobbyMember hostMember))
            {
                hostMember.HasGame = hasGame;
                hostMember.IsReady = isReady;
                hostMember.Status = status;
                hostMember.EmulatorVersion = emulatorVersion ?? "";
                hostMember.ControllerCount = controllerCount;
                BroadcastMembers();
            }

            return;
        }

        RpcId(HostPeerId, MethodName.ReceiveMemberReadiness, hasGame, isReady, status ?? "", emulatorVersion ?? "", controllerCount);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveMemberReadiness(bool hasGame, bool isReady, string status, string emulatorVersion, int controllerCount)
    {
        if (!IsHosting)
        {
            return;
        }

        long senderPeerId = Multiplayer.GetRemoteSenderId();

        if (!membersByPeerId.TryGetValue(senderPeerId, out LobbyMember member))
        {
            return;
        }

        member.HasGame = hasGame;
        member.IsReady = isReady;
        member.Status = status;
        member.EmulatorVersion = emulatorVersion;
        member.ControllerCount = System.Math.Clamp(controllerCount, 0, StreamProtocol.MaxPadsPerGuest);

        BroadcastMembers();
    }

    // Tells every guest to open the host's stream at this address and UDP port.
    public void ReleaseMembersToStart(string hostAddress, int netplayPort)
    {
        if (!IsHosting)
        {
            return;
        }

        Rpc(MethodName.ReceiveStartRequest, hostAddress ?? "", netplayPort);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveStartRequest(string hostAddress, int netplayPort)
    {
        EmitSignal(SignalName.StartRequested, hostAddress, netplayPort);
    }

    public void ClearMemberReadiness()
    {
        if (!IsHosting)
        {
            return;
        }

        foreach (var member in membersByPeerId.Values)
        {
            member.IsReady = false;
        }

        GD.Print("[Lobby] session over; clearing everyone's readiness.");
        BroadcastMembers();
    }

    public void ReleaseMembersToStop()
    {
        if (!IsHosting)
        {
            return;
        }

        GD.Print("[Lobby] host ended the game, telling members to close.");
        Rpc(MethodName.ReceiveStopRequest);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveStopRequest()
    {
        GD.Print("[Lobby] host ended the game, closing the stream.");
        EmitSignal(SignalName.StopRequested);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveHostLeaving()
    {
        CloseGameOfSession();
        EmitSignal(SignalName.LobbyClosed, "The host ended the session.");
    }
}
