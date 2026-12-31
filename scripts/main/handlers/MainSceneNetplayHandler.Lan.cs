using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Net;

// Lobbies where every player runs their own copy of the game and the copies play over the game's
// LAN mode, which a LanTunnel carries between the players. Only for ports whose recipe has a "lan"
// block. Every other game is streamed from the host as always.
//
// The lobby's messages keep their shape, so a RomBox without this still joins streamed games:
// the game selection names the port as its emulator ("lan:<port id>") with the recipe's match
// value as the version, and the start message carries the key and the players' numbers in place of
// the host's address.
public partial class MainSceneNetplayHandler
{
    private const string LanSelectionPrefix = "lan:";
    private const string LanStartPrefix = "lan|";

    // --lan-subnet=2 gives this copy addresses of its own, for a test with two copies on one PC.
    private const string LanSubnetArgument = "--lan-subnet=";
    private static readonly int LanSubnet = OS.GetCmdlineUserArgs().FirstOrDefault(argument => argument.StartsWith(LanSubnetArgument)) is string given && byte.TryParse(given[LanSubnetArgument.Length..], out byte subnet) ? subnet : 0;

    private LanTunnel lanTunnel;
    private bool hasLanGameStarted;

    private string LanPortId
    {
        get
        {
            string selection = appInstance.netplayLobby?.RequiredEmulatorName;
            return selection != null && selection.StartsWith(LanSelectionPrefix) ? selection[LanSelectionPrefix.Length..] : null;
        }
    }

    private bool IsLanSelection => LanPortId != null;

    // The installed port of this game that can play over a LAN, for a host who wants that.
    private (string Selection, string Match) ResolveLanSelection(Game game)
    {
        return appInstance.configManager.LobbyGamesRunOnEveryPc ? FindLanPort(game) : (null, null);
    }

    private static (string Selection, string Match) FindLanPort(Game game)
    {
        if (game?.InstalledRecomps == null)
        {
            return (null, null);
        }

        foreach (InstalledRecomp installed in game.InstalledRecomps.Where(installed => installed.InstalledByRomBox))
        {
            RecompLan lan = RecompSetup.LanOf(RecompLibrary.FindCatalogEntry(installed.Id));

            if (lan != null)
            {
                return (LanSelectionPrefix + installed.Id, lan.Match);
            }
        }

        return (null, null);
    }

    // The host's switch between the two ways to play, below the lobby's main button.
    private Button lobbyModeButton;

    private void AddLobbyModeButton()
    {
        if (mainScene.lobbyActionButton?.GetParent() is not Control actionRow || actionRow.GetParent() == null)
        {
            return;
        }

        var modeRow = (Control)actionRow.Duplicate((int)Node.DuplicateFlags.UseInstantiation);
        actionRow.GetParent().AddChild(modeRow);
        actionRow.GetParent().MoveChild(modeRow, actionRow.GetIndex() + 1);
        lobbyModeButton = modeRow.GetChildren().OfType<Button>().First();
        lobbyModeButton.Name = "LobbyModeButton";
        lobbyModeButton.Pressed += SwitchLobbyMode;
    }

    private void RefreshLobbyModeButton()
    {
        if (lobbyModeButton == null)
        {
            return;
        }

        Game selected = ResolveSelectedLobbyGame();
        lobbyModeButton.Visible = appInstance.netplayLobby.IsHosting && selected != null;
        lobbyModeButton.Disabled = hasHostedGameRunning || FindLanPort(selected).Selection == null;
        lobbyModeButton.Text = IsLanSelection ? "Mode: LAN" : "Mode: Stream";
    }

    private void SwitchLobbyMode()
    {
        if (!appInstance.netplayLobby.IsHosting || hasHostedGameRunning)
        {
            return;
        }

        appInstance.configManager.SaveLobbyGamesRunOnEveryPc(!IsLanSelection);
        ReportPreparednessIfInLobby();
        lobbyModeButton.GrabFocus();
    }

    // What to pick in the game once it runs, for everyone in the lobby.
    private string DescribeLanMenu()
    {
        string menu = IsLanSelection ? RecompSetup.LanOf(RecompLibrary.FindCatalogEntry(LanPortId))?.Menu : null;
        return menu == null ? null : $"In the game, choose {menu}";
    }

    // The setting or the installed ports can change while the lobby is open. True when the game was
    // announced again, which also brings everyone's readiness up to date.
    private bool RenewLanSelection()
    {
        Game selected = appInstance.netplayLobby.IsHosting && !hasHostedGameRunning ? ResolveSelectedLobbyGame() : null;

        if (selected == null)
        {
            return false;
        }

        string current = IsLanSelection ? appInstance.netplayLobby.RequiredEmulatorName : null;

        if (ResolveLanSelection(selected).Selection == current)
        {
            return false;
        }

        lastPushedRomId = 0;
        PushHostGameSelection(selected);
        return true;
    }

    // This player's own copy of the game. A guest on another server has it under another id.
    private Game ResolveLanGame()
    {
        string portId = LanPortId;
        bool HasPort(Game game) => game?.InstalledRecomps?.Any(installed => string.Equals(installed.Id, portId, System.StringComparison.OrdinalIgnoreCase)) == true;
        Game selected = ResolveSelectedLobbyGame();

        return HasPort(selected)
            ? selected
            : appInstance.dataBus.gameCache.Where(cached => cached.Key >= 0 && cached.Value != null).SelectMany(cached => cached.Value).FirstOrDefault(HasPort);
    }

    // What keeps this player from starting the lobby's port, or null when nothing does.
    private string DescribeLanProblem()
    {
        string portId = LanPortId;
        CatalogRecomp entry = RecompLibrary.FindCatalogEntry(portId);
        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, portId);
        string name = record?.ProjectName ?? entry?.ProjectName ?? "the port";
        Game game = ResolveLanGame();

        if (record == null || game == null)
        {
            return $"Needs {name}";
        }

        RecompLan lan = RecompSetup.LanOf(entry);

        if (lan == null || lan.Match != appInstance.netplayLobby.RequiredEmulatorVersion)
        {
            return $"Has another version of {name}";
        }

        RecompLaunchPlan plan = RecompSetup.Plan(appInstance.configManager, record, entry, game, out _);

        if (plan == null)
        {
            return "Needs game";
        }

        return plan.Prepare != null ? $"Needs to build {name}" : null;
    }

    private async void StartHostedLanGame()
    {
        NetplayLobby lobby = appInstance.netplayLobby;
        Game game = ResolveLanGame();
        RecompLan lan = RecompSetup.LanOf(RecompLibrary.FindCatalogEntry(LanPortId));

        if (hasHostedGameRunning || game == null || lan == null || appInstance.emulatorManager.IsEmulatorRunning || appInstance.emulatorManager.IsEmulatorLaunching)
        {
            return;
        }

        CloseLanTunnel();
        byte[] key = LanTunnel.CreateKey();
        var numbers = new Dictionary<long, int> { [lobby.LocalPeerId] = LanTunnel.HostNumber };

        foreach (NetplayLobby.LobbyMember member in lobby.Members.Where(member => member.PeerId != lobby.LocalPeerId).Take(LanTunnel.MaxPlayers - 1))
        {
            numbers[member.PeerId] = numbers.Count + 1;
        }

        try
        {
            lanTunnel = LanTunnel.Host(LanTunnel.DefaultPort, key, numbers.Values, lan.Ports, LogLan, LanSubnet);
        }
        catch (System.Exception exception)
        {
            GD.PrintErr($"[Lan] the tunnel could not open: {exception.Message}");
            mainScene.feed.Post(game.Name, "The connection between the players couldn't be opened.");
            return;
        }

        hasHostedGameRunning = true;

        if (appInstance.netplayPortMapper != null)
        {
            await appInstance.netplayPortMapper.TryMapAdditionalPortAsync(LanTunnel.DefaultPort);
        }

        if (lanTunnel == null)
        {
            return;
        }

        GD.Print($"[Lan] starting {LanPortId} for {numbers.Count} players on port {lanTunnel.Port}.");
        lobby.ReleaseMembersToStart($"{LanStartPrefix}{System.Convert.ToHexString(key)}|{string.Join(",", numbers.Select(entry => $"{entry.Key}:{entry.Value}"))}", lanTunnel.Port);
        LaunchLanGame(game);
    }

    // The host's start message, when it is for a LAN game.
    private bool TryJoinLanGame(string startMessage, int port)
    {
        if (startMessage == null || !startMessage.StartsWith(LanStartPrefix))
        {
            return false;
        }

        try
        {
            string[] parts = startMessage.Split('|');
            byte[] key = System.Convert.FromHexString(parts[1]);
            Dictionary<long, int> numbers = parts[2].Split(',').Select(entry => entry.Split(':')).ToDictionary(entry => long.Parse(entry[0]), entry => int.Parse(entry[1]));
            Game game = ResolveLanGame();
            RecompLan lan = RecompSetup.LanOf(RecompLibrary.FindCatalogEntry(LanPortId));
            string problem = DescribeLanProblem();

            if (!numbers.TryGetValue(appInstance.netplayLobby.LocalPeerId, out int localNumber) || game == null || lan == null || problem != null)
            {
                GD.PrintErr($"[Lan] not joining the game: {problem ?? "this player has no number in it"}.");
                return true;
            }

            IPAddress address = IPAddress.TryParse(lobbyHostAddress, out IPAddress given)
                ? given
                : Dns.GetHostAddresses(lobbyHostAddress).First(found => found.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);

            CloseLanTunnel();
            lanTunnel = LanTunnel.Join(new IPEndPoint(address, port), key, localNumber, numbers.Values, lan.Ports, LogLan, LanSubnet);
            GD.Print($"[Lan] joining {LanPortId} as player {localNumber} of {numbers.Count}.");
            LaunchLanGame(game);
        }
        catch (System.Exception exception)
        {
            GD.PrintErr($"[Lan] could not join the game: {exception.Message}");
            CloseLanTunnel();
            mainScene.feed.Post("Multiplayer", "The connection to the host couldn't be opened.");
        }

        return true;
    }

    private static void LogLan(string line) => GD.Print($"[Lan] {line}");

    private void LaunchLanGame(Game game)
    {
        hasLanGameStarted = true;
        appInstance.emulatorManager.LanSession = lanTunnel;
        mainScene.StartRecompForLobby(game, LanPortId);

        // Something else came first, such as a question or a build in line.
        if (!appInstance.emulatorManager.IsEmulatorLaunching && !appInstance.emulatorManager.IsEmulatorRunning)
        {
            CloseLanTunnel();
            hasHostedGameRunning = false;
        }
    }

    private void CloseLanTunnel()
    {
        if (lanTunnel == null)
        {
            return;
        }

        GD.Print($"[Lan] closing; {lanTunnel.DatagramsSent} datagrams went out and {lanTunnel.DatagramsReceived} came in.");
        appInstance.emulatorManager.LanSession = null;
        lanTunnel.Dispose();
        lanTunnel = null;
        hasLanGameStarted = false;
    }
}
