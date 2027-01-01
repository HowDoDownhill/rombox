using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Net;

// Lobbies where every player runs their own copy of the game and the copies play over the game's
// LAN mode, which a LanTunnel carries between the players. Only for ports whose recipe has a "lan"
// block, and for games that start in an emulator whose meta.json has one. Every other game is
// streamed from the host as always.
//
// The lobby's messages keep their shape, so a GillCube without this still joins streamed games:
// the game selection names the port as its emulator ("lan:<port id>") with the recipe's match
// value as the version, and the start message carries the key and the players' numbers in place of
// the host's address. An emulator is announced as "lan:emulator:<name>".
public partial class MainSceneNetplayHandler
{
    private const string LanSelectionPrefix = "lan:";
    private const string LanEmulatorPrefix = LanSelectionPrefix + "emulator:";
    private const string NeedsGame = "Needs game";
    private const string NeedsBuild = "Needs to build";
    private const string LanStartPrefix = "lan|";

    // --lan-subnet=2 gives this copy addresses of its own, for a test with two copies on one PC.
    private const string LanSubnetArgument = "--lan-subnet=";
    private static readonly int LanSubnet = OS.GetCmdlineUserArgs().FirstOrDefault(argument => argument.StartsWith(LanSubnetArgument)) is string given && byte.TryParse(given[LanSubnetArgument.Length..], out byte subnet) ? subnet : 0;

    private LanTunnel lanTunnel;
    private KaiEngine lanKai;
    private LanStreams lanStreams;
    private bool hasLanGameStarted;

    private string LanPortId
    {
        get
        {
            string selection = appInstance.netplayLobby?.RequiredEmulatorName;

            if (selection == null || !selection.StartsWith(LanSelectionPrefix) || LanEmulatorName != null)
            {
                return null;
            }

            // The host can have the port for another system, which has an id of its own.
            string hostId = selection[LanSelectionPrefix.Length..];
            return RecompInstaller.ReadInstalled(appInstance.configManager).FirstOrDefault(record => IsSamePort(record.Id, hostId))?.Id ?? hostId;
        }
    }

    // The emulator everyone plays the lobby's game with over the LAN. Null for a port.
    private string LanEmulatorName => appInstance.netplayLobby?.RequiredEmulatorName is string selection && selection.StartsWith(LanEmulatorPrefix) ? selection[LanEmulatorPrefix.Length..] : null;

    private EmulatorLan ReadEmulatorLan(string emulatorName)
    {
        // The name can come from the host, and it is part of a file path.
        if (AndroidApps.IsAvailable || string.IsNullOrEmpty(emulatorName) || emulatorName.IndexOfAny(new[] { '/', '\\', ':', '.' }) >= 0)
        {
            return null;
        }

        EmulatorLan lan = appInstance.emulatorManager.LoadEmulatorMetadataFromDisk(emulatorName)?.Lan;
        return lan?.Args != null && (lan.Port is > 0 and < 60000 || lan.ServerPorts?.Count > 0) ? lan : null;
    }

    // How the lobby's game reaches the other players, for a port and an emulator alike.
    private record LanPlay(IReadOnlyList<int> Ports, string Match, string Menu, int MaxPlayers, bool FindsGame, bool UsesKai, IReadOnlyList<int> ServerPorts, byte[] AddressRange = null, bool IsPort = false);

    private LanPlay ResolveLanPlay()
    {
        if (LanEmulatorName is string emulatorName)
        {
            return ReadEmulatorLan(emulatorName) is EmulatorLan emulator
                ? new LanPlay(emulator.Port > 0 ? new[] { emulator.Port } : System.Array.Empty<int>(), emulator.Match ?? "", emulator.Menu, System.Math.Clamp(emulator.MaxPlayers, 2, LanTunnel.MaxPlayers), true, emulator.UsesKai, emulator.ServerPorts)
                : null;
        }

        return RecompSetup.LanOf(RecompLibrary.FindCatalogEntry(LanPortId)) is RecompLan port
            ? new LanPlay(port.Ports, port.Match, port.Menu, port.MaxPlayers, port.SharedPort > 0, false, port.HostPorts, port.AddressRange, true)
            : null;
    }

    private const string LinuxPortSuffix = "-linux";

    // A port's Windows and Linux builds are listed apart, as "name" and "name-linux".
    private static bool IsSamePort(string one, string other)
    {
        static string Shared(string id) => id.EndsWith(LinuxPortSuffix, System.StringComparison.OrdinalIgnoreCase) ? id[..^LinuxPortSuffix.Length] : id;
        return string.Equals(Shared(one), Shared(other), System.StringComparison.OrdinalIgnoreCase);
    }

    private bool IsLanSelection => appInstance.netplayLobby?.RequiredEmulatorName?.StartsWith(LanSelectionPrefix) == true;

    // The way to play as the lobby shows it. Before a game is picked it is the host's own choice.
    private bool IsLanMode => appInstance.netplayLobby?.SelectedRomId > 0
        ? IsLanSelection
        : appInstance.netplayLobby?.IsHosting == true && appInstance.configManager.LobbyGamesRunOnEveryPc;

    // What plays the game over a LAN when the host chose that. A game without anything is announced without
    // a name, so everyone sees that it can't be played this way.
    private (string Selection, string Match) ResolveLanSelection(Game game)
    {
        return appInstance.configManager.LobbyGamesRunOnEveryPc ? FindLanSelection(game) : (null, null);
    }

    // An installed port comes first, then the game's emulator, then a port the host still has to install.
    private (string Selection, string Match) FindLanSelection(Game game)
    {
        IEnumerable<string> installed = game?.InstalledRecomps?.Where(port => port.InstalledByGillCube).Select(port => port.Id) ?? Enumerable.Empty<string>();
        IEnumerable<string> available = game?.AvailableRecomps?.Select(port => port.Id) ?? Enumerable.Empty<string>();

        if (FindLanPort(installed) is (string, string) installedPort)
        {
            return installedPort;
        }

        string emulatorName = PcGames.IsPcGame(game) ? null : appInstance.emulatorManager.GetMappedEmulator(SystemSlugOf(game));

        if (ReadEmulatorLan(emulatorName) is EmulatorLan emulator && emulator.Has(game))
        {
            return (LanEmulatorPrefix + emulatorName, emulator.Match ?? "");
        }

        return FindLanPort(available) ?? (LanSelectionPrefix, "");
    }

    private static string SystemSlugOf(Game game) => game?.System?.Slug ?? game?.PlatformSlug;

    private static (string Selection, string Match)? FindLanPort(IEnumerable<string> portIds)
    {
        foreach (string portId in portIds)
        {
            if (RecompSetup.LanOf(RecompLibrary.FindCatalogEntry(portId)) is RecompLan lan)
            {
                return (LanSelectionPrefix + portId, lan.Match);
            }
        }

        return null;
    }

    // A port was installed or removed, which can change what this player is ready for.
    public void OnPortsChanged() => ReportPreparednessIfInLobby();

    // The host switches between the two ways to play. Guests see which one it is.
    private void RefreshLobbyMode()
    {
        bool isHosting = appInstance.netplayLobby.IsHosting;

        if (!isHosting && appInstance.netplayLobby.SelectedRomId <= 0)
        {
            lobbyView.Mode.Hide();
            return;
        }

        bool canSwitch = isHosting && !hasHostedGameRunning;
        lobbyView.Mode.Show(IsLanMode ? "LAN" : "Stream", canSwitch, dimmed: isHosting && !canSwitch);
    }

    private void SwitchLobbyMode()
    {
        if (!appInstance.netplayLobby.IsHosting || hasHostedGameRunning)
        {
            return;
        }

        if (IsLanMode && !mainScene.PopupHandler.CheckCanStream())
        {
            return;
        }

        appInstance.configManager.SaveLobbyGamesRunOnEveryPc(!IsLanMode);
        ReportPreparednessIfInLobby();
        lobbyView.Mode.GrabFocus();
    }

    // What to pick in the game once it runs, for everyone in the lobby.
    private string DescribeLanMenu()
    {
        string menu = IsLanSelection ? ResolveLanPlay()?.Menu : null;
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

        string selection = ResolveLanSelection(selected).Selection;

        if (selection == current && (selection == null || (PlayedVersion(selected, selection) ?? "") == (appInstance.netplayLobby.SelectedGameVersion ?? "")))
        {
            return false;
        }

        lastPushedRomId = 0;
        PushHostGameSelection(selected);
        return true;
    }

    // The version of the game this player has for the lobby's port or emulator.
    private string PlayedVersion(Game game, string selection)
    {
        string portId = selection.StartsWith(LanEmulatorPrefix) ? null : selection[LanSelectionPrefix.Length..];
        RecompInstallRecord record = string.IsNullOrEmpty(portId) ? null : RecompInstaller.ReadRecord(appInstance.configManager, portId);
        RecompLaunchPlan plan = record == null ? null : RecompSetup.Plan(appInstance.configManager, record, RecompLibrary.FindCatalogEntry(portId), game, out _);
        return RecompSetup.PlayedVersion(plan, game);
    }

    private const string HostHasAnother = " of the game, the host has ";

    // What to say when this player's version of the game isn't the host's. Null when they match, or
    // when one of them isn't known.
    private string DescribeOtherGameVersion(string version)
    {
        string wanted = appInstance.netplayLobby.SelectedGameVersion;

        return appInstance.netplayLobby.IsHosting || string.IsNullOrEmpty(wanted) || version == null || GameVersions.CompareLabels(wanted, version) == 0
            ? null
            : $"Has {version}{HostHasAnother}{wanted}";
    }

    // Of the versions this player's library has, the one the host plays. Otherwise the one they chose.
    private Game LikeTheHosts(Game game) =>
        game == null ? null : GameVersions.Of(game).FirstOrDefault(version => GameVersions.CompareLabels(GameVersions.LabelOf(version), appInstance.netplayLobby.SelectedGameVersion) == 0)
            ?? mainScene.GameListHandler.ShownVersion(game);

    // This player's own copy of the game. A guest on another server has it under another id.
    private Game ResolveLanGame()
    {
        if (LanEmulatorName is string emulatorName)
        {
            string gameName = appInstance.netplayLobby.SelectedGameName;
            bool IsSameGame(Game game) => string.Equals(GameVersions.DetailsOf(game)?.Name, gameName, System.StringComparison.OrdinalIgnoreCase) && appInstance.emulatorManager.GetSupportedEmulators(SystemSlugOf(game)).Contains(emulatorName);
            Game hosted = ResolveSelectedLobbyGame();

            return IsSameGame(hosted)
                ? hosted
                : appInstance.dataBus.gameCache.Where(cached => cached.Key >= 0 && cached.Value != null).SelectMany(cached => cached.Value).Where(IsSameGame).Select(LikeTheHosts).FirstOrDefault();
        }

        string portId = LanPortId;
        bool HasPort(Game game) => game?.InstalledRecomps?.Any(installed => string.Equals(installed.Id, portId, System.StringComparison.OrdinalIgnoreCase)) == true;
        Game selected = ResolveSelectedLobbyGame();

        return HasPort(selected)
            ? selected
            : appInstance.dataBus.gameCache.Where(cached => cached.Key >= 0 && cached.Value != null).SelectMany(cached => cached.Value).Where(HasPort).Select(LikeTheHosts).FirstOrDefault();
    }

    // What keeps this player from starting the lobby's port, or null when nothing does.
    private string DescribeLanProblem()
    {
        if (LanEmulatorName is string emulatorName)
        {
            return DescribeLanEmulatorProblem(emulatorName);
        }

        string portId = LanPortId;

        if (string.IsNullOrEmpty(portId))
        {
            return "No LAN play for this game";
        }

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
            return NeedsGame;
        }

        return DescribeOtherGameVersion(RecompSetup.PlayedVersion(plan, game)) ?? (plan.Prepare != null ? $"{NeedsBuild} {name}" : null);
    }

    private string DescribeLanEmulatorProblem(string emulatorName)
    {
        EmulatorManager emulators = appInstance.emulatorManager;
        string name = ResolveEmulatorDisplayName(emulatorName);
        Game game = ResolveLanGame();

        if (ReadEmulatorLan(emulatorName) is not EmulatorLan lan || (lan.Match ?? "") != appInstance.netplayLobby.RequiredEmulatorVersion)
        {
            return "Has another version of GillCube";
        }

        if (game == null)
        {
            return $"Needs {appInstance.netplayLobby.SelectedGameName}";
        }

        if (emulators.GetMappedEmulator(SystemSlugOf(game)) != emulatorName)
        {
            return $"Needs to use {name} for {game.System?.Name ?? "this system"}";
        }

        if (!emulators.IsEmulatorInstalled(emulatorName))
        {
            return emulators.IsEmulatorInstalling(emulatorName) ? $"Installing {name}" : $"Needs {name}";
        }

        // Without a known version it gets the benefit of the doubt.
        if (EmulatorUpdates.IsNewer(lan.MinVersion, emulators.GetInstalledVersion(emulatorName)))
        {
            return $"Needs {name} {lan.MinVersion} or newer";
        }

        return DescribeOtherGameVersion(GameVersions.LabelOf(game)) ?? (appInstance.Library.Has(LibraryFeatures.Downloads) && !mainScene.GameListHandler.CheckIfGameIsDownloaded(game) ? NeedsGame : null);
    }

    private async void StartHostedLanGame()
    {
        NetplayLobby lobby = appInstance.netplayLobby;
        Game game = ResolveLanGame();
        LanPlay lan = ResolveLanPlay();

        if (hasHostedGameRunning || game == null || lan == null || appInstance.emulatorManager.IsEmulatorRunning || appInstance.emulatorManager.IsEmulatorLaunching)
        {
            return;
        }

        CloseLanTunnel();
        byte[] key = LanTunnel.CreateKey();
        var numbers = new Dictionary<long, int> { [lobby.LocalPeerId] = LanTunnel.HostNumber };

        foreach (NetplayLobby.LobbyMember member in lobby.Members.Where(member => member.PeerId != lobby.LocalPeerId).Take(lan.MaxPlayers - 1))
        {
            numbers[member.PeerId] = numbers.Count + 1;
        }

        try
        {
            lanTunnel = LanTunnel.Host(LanTunnel.DefaultPort, key, numbers.Values, lan.Ports, LogLan, LanSubnet, lan.FindsGame, lan.AddressRange);
            OpenLanHelpers(lan);
        }
        catch (System.Exception exception)
        {
            GD.PrintErr($"[Lan] the tunnel could not open: {exception.Message}");
            CloseLanTunnel();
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

        GD.Print($"[Lan] starting {LanEmulatorName ?? LanPortId} for {numbers.Count} players on port {lanTunnel.Port}.");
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
            LanPlay lan = ResolveLanPlay();
            string problem = DescribeLanProblem();

            bool hasNumber = numbers.TryGetValue(appInstance.netplayLobby.LocalPeerId, out int localNumber);

            if (!hasNumber && lan != null)
            {
                mainScene.feed.Post("Multiplayer", $"This game is full. It takes {lan.MaxPlayers} players.");
            }

            if (!hasNumber || game == null || lan == null || problem != null)
            {
                GD.PrintErr($"[Lan] not joining the game: {problem ?? "this player has no number in it"}.");
                return true;
            }

            IPAddress address = IPAddress.TryParse(lobbyHostAddress, out IPAddress given)
                ? given
                : Dns.GetHostAddresses(lobbyHostAddress).First(found => found.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);

            CloseLanTunnel();
            lanTunnel = LanTunnel.Join(new IPEndPoint(address, port), key, localNumber, numbers.Values, lan.Ports, LogLan, LanSubnet, lan.FindsGame, lan.AddressRange);
            OpenLanHelpers(lan);
            GD.Print($"[Lan] joining {LanEmulatorName ?? LanPortId} as player {localNumber} of {numbers.Count}.");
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

    // What an emulator needs on top of the tunnel.
    private void OpenLanHelpers(LanPlay lan)
    {
        lanKai = lan.UsesKai ? new KaiEngine(lanTunnel, lan.Ports[0], LogLan) : null;
        lanStreams = lan.ServerPorts?.Count > 0 ? new LanStreams(lanTunnel, lan.ServerPorts, LogLan, lan.IsPort) : null;
    }

    private static void LogLan(string line) => GD.Print($"[Lan] {line}");

    private void LaunchLanGame(Game game)
    {
        hasLanGameStarted = true;
        appInstance.emulatorManager.LanSession = lanTunnel;

        if (LanEmulatorName != null)
        {
            appInstance.emulatorManager.LaunchEmulatorWithGame(game);
        }
        else
        {
            mainScene.StartRecompForLobby(game, LanPortId);
        }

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
        lanKai?.Dispose();
        lanKai = null;
        lanStreams?.Dispose();
        lanStreams = null;
        lanTunnel.Dispose();
        lanTunnel = null;
        hasLanGameStarted = false;
    }
}
