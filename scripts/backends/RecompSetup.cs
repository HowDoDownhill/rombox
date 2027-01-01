using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// One program run: the recomp's setup step or the game itself.
public class RecompRun
{
    public string Program { get; set; }
    public List<string> Arguments { get; } = new List<string>();
    public Dictionary<string, string> Environment { get; } = new Dictionary<string, string>();
    public string WorkingDirectory { get; set; }

    // The file name of the game's own program, when the program started is a launcher that starts
    // it and exits. GillCube then tracks that one, to know when play ends and to close it.
    public string Follow { get; set; }

    // The programs that are the game, when it closes and starts itself again as a new process,
    // as a game does that changes mode from its own menus. GillCube carries on with the new process
    // as the same play session.
    public List<string> RelaunchPrograms { get; } = new List<string>();
}

// How a port plays over a LAN: the variables that switch it on, the UDP ports it uses, and a value
// that is the same on every PC whose copy can play with the others.
public class RecompLan
{
    public Dictionary<string, string> Environment { get; } = new Dictionary<string, string>();
    public List<int> Ports { get; } = new List<int>();
    // TCP ports the host's game takes connections on.
    public List<int> HostPorts { get; } = new List<int>();

    public string Match { get; set; }

    // What the game calls its LAN mode, such as "LAN Play".
    public string Menu { get; set; }

    // For a game that takes its port on every address of the PC. The other players are then at
    // this port, and the game itself uses another one, {lan:port}.
    public int SharedPort { get; set; }
    public int MaxPlayers { get; set; } = LanTunnel.MaxPlayers;

    // Added to the game's own arguments, for lobby games only.
    public List<string> Arguments { get; } = new List<string>();

    // The first three numbers of the players' addresses, when the game only takes certain ones.
    public byte[] AddressRange { get; set; }

    // Folders a game keeps apart for every player but the first, and the player's own folder each
    // one leads to instead, so a guest plays with their own saves.
    public Dictionary<string, string> GuestFolders { get; } = new Dictionary<string, string>();
}

// A part of a game that can be built on its own, such as its Zombies.
public class RecompPart
{
    public string Id { get; set; }
    public string Name { get; set; }

    // What building it takes, such as "about 10 minutes".
    public string Note { get; set; }
}

// Everything GillCube does to start one installed recomp for one game, worked out from its setup
// (family, manifest and recipe) before anything runs.
public class RecompLaunchPlan
{
    public RecompInstallRecord Record { get; set; }
    public string InstallFolder { get; set; }
    public string DataFolder { get; set; }

    // The one-time setup step, or null when it has run or the recomp has none.
    public RecompRun Prepare { get; set; }

    // What the setup step does, in the recomp's own words, for the player to read while it runs.
    public string PrepareLabel { get; set; }
    public TimeSpan PrepareTimeout { get; set; }
    public List<string> PrepareDoneFiles { get; } = new List<string>();

    // Written to the install record once the setup step has finished, so it doesn't run again.
    public string PrepareStamp { get; set; }

    // What the game's file holds, as GameVersions names it, and the file's name. Null without the game.
    public string GameFingerprint { get; set; }
    public string GameFileName { get; set; }

    // The finished build is from another version of the game than the one to play, so the setup step
    // has to run again. The player is told so in these words. Null when that isn't the reason.
    public string GameChange { get; set; }

    // Only the game's update or add-ons changed, so the old build still plays this copy.
    public bool OnlyAddOnsChanged { get; set; }

    // The game's update and add-ons the setup step reads, by input: what they hold, or empty.
    public Dictionary<string, string> AddOnFingerprints { get; } = new Dictionary<string, string>();

    // The setup step ran before, and its files are still there.
    public bool HasFinishedBuild { get; set; }

    // The library has the game in several versions.
    public bool HasOtherVersions { get; set; }

    // The build reads the game's file while it runs, so an old build can't play another version.
    public bool StartReadsGame { get; set; }

    // What the setup step's own exit codes mean, in words for the player.
    public Dictionary<int, string> PrepareExitMessages { get; } = new Dictionary<int, string>();

    // The system packages the setup step stopped for, so that the player can be asked first. Empty
    // when it needs none, and once the player said yes.
    public List<string> PackagesWanted { get; } = new List<string>();

    // For a setup step that prints the stage it is at (a build kit): what to call each stage on
    // the screen. Null for a step that prints no stages.
    public Dictionary<string, string> PrepareStageLabels { get; set; }

    // What to call each step of the build stage, by the step name on the kit's progress lines.
    public Dictionary<string, string> PrepareStepLabels { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    // What the player is told, and agrees to, before the setup step runs. Null when it just runs.
    public string PrepareConfirm { get; set; }

    // The question above that text and the button that says yes. Null for the wording of a build.
    public string PrepareConfirmTitle { get; set; }
    public string PrepareConfirmButton { get; set; }

    // The parts of the game that can be built on their own, and the ones this plan is for: null
    // for all of them. Empty for a recomp that is only built whole.
    public List<RecompPart> Parts { get; } = new List<RecompPart>();
    public List<string> ChosenParts { get; set; }
    public string AllPartsNote { get; set; }

    // The parts the finished build lacks.
    public List<RecompPart> MissingParts => ChosenParts == null ? new List<RecompPart>() : Parts.Where(part => !ChosenParts.Contains(part.Id)).ToList();

    // The game has online play the player can turn on and off.
    public bool HasOnlinePlay { get; set; }

    // The game's settings the player can change, and the folder their picks are kept in.
    public List<RecompSetting> Settings { get; } = new List<RecompSetting>();
    public string SettingsFolder { get; set; }

    // For a recomp of several games: the player's game, as its setup's result file names it, and
    // that file. The setup step has done its work once the file lists this game. Null for others.
    public string GameModeId { get; set; }
    public string ResultFilePath { get; set; }

    // False for a long setup step: once it has finished GillCube says the game is ready, and the
    // player presses Play to start it.
    public bool StartAfterPrepare { get; set; } = true;

    // Where everything the setup step printed was written, once it has run.
    public string PrepareLogPath { get; set; }

    // The ways to start the game that its build lists, such as Zombies and Campaign, and the one
    // this plan starts. Empty for a recomp with one way in.
    public List<RecompMode> Modes { get; } = new List<RecompMode>();
    public string ModeId { get; set; }

    public RecompRun Start { get; set; }

    // The port's own launcher, which the player can open instead of the game. Null when it has none,
    // and until the setup step has run.
    public RecompRun Launcher { get; set; }
    public string LauncherName { get; set; }
    public bool LauncherNeedsMouse { get; set; }

    // What a non-zero exit code means, in the recomp's words.
    public Dictionary<int, string> ExitMessages { get; } = new Dictionary<int, string>();

    // Files written before the setup step and before each start: marker files, the game's copy put
    // where the recomp looks for it, and settings files.
    internal List<Func<string>> FileSteps { get; } = new List<Func<string>>();

    // The folder that is the game's own, or null for a game that is one file.
    public string GameFolder { get; set; }

    // The files the setup asks the player for.
    public List<RecompFileInput> FileInputs { get; set; } = new List<RecompFileInput>();

    // What each update and dlc input stands for with this game, for the test command to print.
    public List<RecompResolvedInput> ResolvedInputs { get; } = new List<RecompResolvedInput>();
}

// One update or dlc input and the path it stands for with one game. Path is null when the game
// has none.
public class RecompResolvedInput
{
    public string Id { get; set; }
    public string Role { get; set; }
    public bool Optional { get; set; }
    public string Path { get; set; }
}

// A file of the player's own that a port's setup asks for, such as keys from their console.
public class RecompFileInput
{
    public string Id { get; set; }
    public string Title { get; set; }
    public string Text { get; set; }
    public string Label { get; set; }
    public bool Optional { get; set; }
    public List<string> Extensions { get; set; } = new List<string>();

    // Setup exit codes that mean the file was no good. GillCube forgets it, so the next Play asks again.
    public List<string> RejectCodes { get; set; } = new List<string>();
}

// GillCube's recipe engine. It reads a recomp's setup and turns it into a launch plan: which program
// runs, with which arguments and environment, after which one-time setup step, and which files are
// written first. It reads RecompLauncher's recomplauncher.json format plus GillCube's own additions:
//
//   files  [{ "path": "{install}/portable.txt", "text": "", "when": "missing" | "always" }]
//   place  [{ "from": "{input:game}", "to": "{install}/{rom_name}.z64", "convert": "z64" }]
//   start.cwd  the working directory, inside the install folder
//   start.follow  the game's own program name, when start runs a launcher that exits at once
//   args [..., { "args": [...], "if_missing": "{install}/x" | "if_exists": "{install}/x" }]
//   fullscreen  { "config": [...], "args": [...], "env": {...} }, or a text saying none is needed
//   inputs [{ "id": "tu", "role": "update", "name": "tu*", "sha256": [...], "sha1": [...] }]
//     the title update in the game's own folder, under update
//   inputs [{ "id": "addons", "role": "dlc" }]  the dlc folder in the game's own folder
//   inputs [{ "id": "keys", "role": "file", "title": "...", "text": "...", "label": "...",
//             "extensions": [".keys"], "reject_codes": [12] }]
//     a file the player chooses. GillCube keeps only where it is, and leaves that out of its logs
//   {game_folder}  the game's own folder
//   {tools}  the folder every build kit keeps its downloaded build tools in
//   {release}  the installed release's tag
//   prepare.requires  [texts with placeholders]: the step runs only once each can be filled
//   prepare.exit_codes  what the step's own exit codes mean
//   prepare.stages  { stage name: text }, for a step that prints ">> stage 2/6 tools: ..." lines
//   prepare.steps  { step name: text }, for its ">> progress 45 build shaders" lines
//   prepare.confirm  what the player is told and agrees to before the step runs
//   prepare.confirm_title, prepare.confirm_button  the question above that text, and its yes
//   prepare.start_after  false: say the game is ready once the step ends, and wait for Play
//   launcher  { name, program, args, cwd, env, mouse }: the port's own launcher, written as start is
//   start.manifest  the result file the setup step writes (recomp.json), which names the programs
//   games[].mode  the entry of that file's modes which is this game. It starts with no question,
//     and the setup step runs until the file lists it, so each game is set up at its first Play.
//   games[].prepare  what this game changes in prepare, such as its own confirm text
//
// Every path it writes and every program it runs must be inside the recomp's own folder.
public static class RecompSetup
{
    private const int DefaultPrepareTimeoutSeconds = 3600;

    // Where every build kit keeps the build tools it downloads, so a second kit downloads nothing
    // twice. It sits beside the recomps, outside any one of them, and goes when the last recomp
    // that uses it is removed.
    public const string SharedToolsFolderName = "_tools";

    public static string SharedToolsFolder(ConfigManager configManager)
    {
        return Path.GetFullPath(Path.Combine(RecompCatalog.RecompInstallDirectory(configManager), SharedToolsFolderName));
    }

    // True when the recomp's setup hands a program the shared build tools folder.
    public static bool UsesSharedTools(CatalogRecomp entry)
    {
        return RecompRecipes.Resolve(entry, out _).ToJsonString().Contains("{tools}");
    }

    // Ids a manifest gives the input that is the game itself.
    private static readonly HashSet<string> GameInputIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "game", "rom", "disc", "disc1", "base", "iso" };

    public const string NeedsGameFilesMessage = "It needs more of the game's files than GillCube can give it yet.";
    public const string NeedsDownloadMessage = "Download the game first. The port reads your copy each time it starts.";
    public const string NeedsUpdateMessage = "It needs the game's title update, and your library doesn't have one beside the game.";
    public const string WrongUpdateMessage = "The title update beside the game in your library is a version it can't use.";
    public const string NeedsAddOnsMessage = "It needs the game's add-on content, and your library doesn't have any beside the game.";
    public const string NeedsGameFolderMessage = "It needs the game kept in a folder of its own in your library.";

    public const string NeedsFileMessage = "It needs a file from you. Press Play to choose it.";

    // The files this recomp asks the player for and has no working one of. An optional one isn't asked for.
    public static List<RecompFileInput> MissingFiles(ConfigManager configManager, CatalogRecomp entry)
    {
        if (entry == null)
        {
            return new List<RecompFileInput>();
        }

        return ReadFileInputs(RecompRecipes.Resolve(entry, out _)).Where(input => !input.Optional && configManager.ChosenPortFile(entry.Id, input.Id) == null).ToList();
    }

    private static List<RecompFileInput> ReadFileInputs(JsonObject setup)
    {
        var files = new List<RecompFileInput>();

        foreach (JsonObject input in (setup["inputs"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            if (TextOf(input["role"]) == FileRole && TextOf(input["id"]) is string id)
            {
                files.Add(new RecompFileInput
                {
                    Id = id,
                    Title = ShownTextOf(input["title"]) ?? "Choose a File",
                    Text = ShownTextOf(input["text"]),
                    Label = ShownTextOf(input["label"]) ?? "File",
                    Optional = input["optional"] is JsonValue optional && optional.TryGetValue(out bool isOptional) && isOptional,
                    Extensions = ReadTexts(input["extensions"]).Select(extension => "." + extension.TrimStart('*', '.')).ToList(),
                    RejectCodes = (input["reject_codes"] as JsonArray ?? new JsonArray()).Select(code => code?.ToString()).ToList()
                });
            }
        }

        return files;
    }

    // ---- The program, when nothing says which one starts the game ----

    // True when neither the recomp's setup nor the player has said which program starts it, and the
    // release has several that could.
    public static bool NeedsProgramChoice(ConfigManager configManager, RecompInstallRecord record, CatalogRecomp entry)
    {
        if (record == null || record.ProgramChosen || SetupProgram(configManager, record, entry) != null || StartsFromManifest(entry))
        {
            return false;
        }

        string installFolder = RecompInstaller.InstallFolder(configManager, record.Id);

        if (!string.IsNullOrEmpty(record.Program) && File.Exists(Path.Combine(installFolder, record.Program)))
        {
            return false;
        }

        return ProgramChoices(configManager, record, out _).Count > 1;
    }

    // The programs in the release that could start the game, most likely first, and the one worth
    // using without asking, if any.
    public static List<string> ProgramChoices(ConfigManager configManager, RecompInstallRecord record, out string clearChoice)
    {
        string installFolder = RecompInstaller.InstallFolder(configManager, record.Id);
        clearChoice = null;

        if (!OperatingSystem.IsWindows() && !record.ThroughProton)
        {
            var linuxPrograms = (record.Files ?? new List<string>())
                .Where(relativePath => RecompInstaller.IsLinuxProgram(Path.Combine(installFolder, relativePath)))
                .OrderBy(relativePath => relativePath == "AppRun" ? 0 : 1)
                .ThenBy(relativePath => relativePath.Count(character => character == '/'))
                .Take(PcGames.MaximumProgramChoices)
                .ToList();
            clearChoice = linuxPrograms.Count == 1 || linuxPrograms.FirstOrDefault() == "AppRun" ? linuxPrograms.FirstOrDefault() : null;
            return linuxPrograms;
        }

        List<string> programs = PcGames.FindProgramsIn(installFolder, record.ProjectName, out clearChoice)
            .Select(relativePath => relativePath.Replace('\\', '/'))
            .Where(relativePath => !relativePath.StartsWith(RecompInstaller.DataFolderName + "/", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (clearChoice != null && !programs.Contains(clearChoice.Replace('\\', '/')))
        {
            clearChoice = null;
        }

        return programs;
    }

    public static void RememberProgram(ConfigManager configManager, RecompInstallRecord record, string relativePath)
    {
        record.Program = relativePath.Replace('\\', '/');
        record.ProgramChosen = true;
        RecompInstaller.WriteRecord(configManager, record);
    }

    // True when the setup step writes a result file that names the programs, so nobody picks one.
    private static bool StartsFromManifest(CatalogRecomp entry)
    {
        return RecompRecipes.Resolve(entry, out _)["start"] is JsonObject start && TextOf(start["manifest"]) != null;
    }

    public static void RememberMode(ConfigManager configManager, RecompInstallRecord record, string modeId)
    {
        record.Mode = modeId;
        RecompInstaller.WriteRecord(configManager, record);
    }

    public static void SetOnlinePlay(ConfigManager configManager, RecompInstallRecord record, bool on)
    {
        record.OnlineChoice = on;
        RecompInstaller.WriteRecord(configManager, record);
    }

    // True when the recipe says the recomp's setup works only on Windows itself, so it isn't
    // offered through Proton.
    public static bool NeedsWindows(CatalogRecomp entry)
    {
        return RecompRecipes.Resolve(entry, out _)["windows_only"] is JsonValue value && value.TryGetValue(out bool needsWindows) && needsWindows;
    }

    // True when this file, at the top of the release, is the program the recomp's setup step runs.
    public static bool IsSetupStepProgram(CatalogRecomp entry, string fileName)
    {
        JsonNode program = RecompRecipes.Resolve(entry, out _)["prepare"]?["program"];
        return ReadTexts(program).Any(name => string.Equals(name.Replace("{install}/", ""), fileName, StringComparison.OrdinalIgnoreCase));
    }

    // The program the setup's start block names, when it names one that is there.
    private static string SetupProgram(ConfigManager configManager, RecompInstallRecord record, CatalogRecomp entry)
    {
        JsonObject setup = RecompRecipes.Resolve(entry, out _);
        string installFolder = RecompInstaller.InstallFolder(configManager, record.Id);
        return setup["start"] is JsonObject start ? PickProgram(start["program"], installFolder, record.ThroughProton) : null;
    }

    // ---- The plan ----

    // What the player is asked before a port that isn't installed yet is built on this PC: the plan's
    // question and its parts. Null when it has no question.
    public static RecompLaunchPlan BuildQuestion(CatalogRecomp entry, Game game)
    {
        JsonObject setup = RecompRecipes.Resolve(entry, out _);
        JsonObject chosenGame = ChooseGame(setup, game, new PlaceholderContext(), out string failure);

        if (failure != null || setup["prepare"] is not JsonObject prepare)
        {
            return null;
        }

        if (chosenGame?["prepare"] is JsonObject gamePrepare)
        {
            RecompRecipes.MergeInto(prepare, gamePrepare, null);
        }

        var plan = new RecompLaunchPlan();
        ReadParts(prepare["parts"] as JsonObject, new RecompInstallRecord { Id = entry.Id }, plan);
        ReadQuestion(prepare, plan);
        return plan.PrepareConfirm == null ? null : plan;
    }

    private static void ReadQuestion(JsonObject prepare, RecompLaunchPlan plan)
    {
        plan.PrepareConfirm = ShownTextOf(prepare["confirm"]);
        plan.PrepareConfirmTitle = ShownTextOf(prepare["confirm_title"]);
        plan.PrepareConfirmButton = ShownTextOf(prepare["confirm_button"]);
    }

    // romPath stands in for the game's own copy, for testing.
    public static RecompLaunchPlan Plan(ConfigManager configManager, RecompInstallRecord record, CatalogRecomp entry, Game game, out string failure, string romPath = null)
    {
        failure = null;
        string installFolder = Path.GetFullPath(RecompInstaller.InstallFolder(configManager, record.Id));
        string dataFolder = Path.GetFullPath(RecompInstaller.DataFolder(configManager, record.Id));
        Directory.CreateDirectory(dataFolder);

        JsonObject setup = RecompRecipes.Resolve(entry, out Dictionary<string, string> vars);
        var context = new PlaceholderContext
        {
            InstallFolder = installFolder,
            DataFolder = dataFolder,
            RomPath = romPath ?? RomLocation.For(configManager, game),
            GameFolder = romPath == null ? RomLocation.GameFolder(configManager, game) : FolderOfStandIn(romPath),
            WindowsPaths = record.ThroughProton,
            ToolsFolder = SharedToolsFolder(configManager),
            ReleaseTag = record.ReleaseTag,
            Vars = vars
        };

        ReadInputs(setup, context);
        List<RecompFileInput> fileInputs = ReadFileInputs(setup);

        foreach (RecompFileInput input in fileInputs)
        {
            context.FileInputs[input.Id] = configManager.ChosenPortFile(record.Id, input.Id);
        }

        JsonObject chosenGame = ChooseGame(setup, game, context, out failure);

        if (failure != null)
        {
            return null;
        }

        var plan = new RecompLaunchPlan { Record = record, InstallFolder = installFolder, DataFolder = dataFolder, GameFolder = context.GameFolder, FileInputs = fileInputs };
        ReadExitMessages(setup["exit_codes"], plan.ExitMessages);
        ListResolvedInputs(context, plan);

        ReadGameFile(setup, context, plan, game);
        ReadAddOns($"{setup["prepare"]?.ToJsonString()} {chosenGame?["prepare"]?.ToJsonString()}", plan);
        plan.GameModeId = TextOf(chosenGame?["mode"]);

        if (plan.GameModeId != null)
        {
            plan.ResultFilePath = InsideFolder(installFolder, FillPath(TextOf(setup["start"]?["manifest"]), context));
        }

        if (setup["prepare"] is JsonObject sharedPrepare && chosenGame?["prepare"] is JsonObject gamePrepare)
        {
            RecompRecipes.MergeInto(sharedPrepare, gamePrepare, null);
        }

        if (setup["prepare"] is JsonObject prepare && (failure = PlanPrepare(prepare, context, record, plan)) != null)
        {
            return null;
        }

        // A recomp that keeps its own copy of the game after its setup step reads it from there.
        bool keepsCopy = setup["prepare"] is JsonObject preparedSetup && preparedSetup["keeps_copy"] is JsonValue keeps && keeps.TryGetValue(out bool keepsValue) && keepsValue;
        context.GameNotNeeded = keepsCopy && plan.Prepare == null;

        if ((failure = AddFileSteps(setup, context, plan)) != null)
        {
            return null;
        }

        // Every recomp starts fullscreen. The recipe says how: settings written on each start,
        // arguments or environment variables; a text value says it needs none.
        JsonObject fullscreen = setup["fullscreen"] as JsonObject;

        if (fullscreen?["config"] is JsonArray fullscreenConfigs)
        {
            foreach (JsonObject config in fullscreenConfigs.OfType<JsonObject>())
            {
                if ((failure = AddConfigStep(config, context, plan)) != null)
                {
                    return null;
                }
            }
        }

        JsonObject start = setup["start"] as JsonObject ?? new JsonObject();
        string programPath = PickProgram(start["program"], installFolder, record.ThroughProton);
        string manifestSetting = TextOf(start["manifest"]);
        RecompBuildManifest manifest = null;
        RecompMode mode = null;

        // The setup step writes a result file that names the programs. It is read once the step
        // has run; until then the start is left open.
        if (manifestSetting != null)
        {
            string manifestPath = InsideFolder(installFolder, FillPath(manifestSetting, context));

            if (manifestPath == null)
            {
                failure = "Its setup names a file outside the port's own folder.";
                return null;
            }

            if (plan.Prepare != null)
            {
                return plan;
            }

            string problem = "it is missing";
            manifest = File.Exists(manifestPath) ? RecompBuildManifest.Read(manifestPath, installFolder, out problem) : null;

            if (manifest == null)
            {
                Godot.GD.PrintErr($"[Recomps] {record.Id}: {manifestPath} can't be used: {problem}.");
                failure = $"GillCube couldn't read what {record.ProjectName}'s build made. Remove the port and install it again.";
                return null;
            }

            if (plan.GameModeId != null)
            {
                // Each mode is a game of its own, and the player has already picked the game.
                mode = manifest.ModeWithId(plan.GameModeId);

                if (mode == null)
                {
                    failure = $"{record.ProjectName} isn't set up for {game?.Name}. Remove the port and install it again.";
                    return null;
                }
            }

            else
            {
                mode = manifest.ModeFor(record.Mode);
                plan.Modes.AddRange(manifest.Modes);
            }

            programPath = mode.Program;
            plan.ModeId = mode.Id;
        }

        else if (programPath == null && !string.IsNullOrEmpty(record.Program))
        {
            string recordedProgram = InsideFolder(installFolder, Path.Combine(installFolder, record.Program));
            programPath = recordedProgram != null && File.Exists(recordedProgram) ? recordedProgram : null;
        }

        if (programPath == null && plan.Prepare != null)
        {
            // The program may be one the setup step makes. The launch plans again once it has run.
            return plan;
        }

        if (programPath == null)
        {
            failure = $"GillCube couldn't tell which program starts {record.ProjectName}.";
            return null;
        }

        var startArguments = new List<JsonNode>();
        var modeEnvironment = new Dictionary<string, string>(mode?.Environment ?? new Dictionary<string, string>());

        if (mode != null)
        {
            List<string> modeArguments = mode.Arguments.Where(argument => !record.OnlinePlay || argument != manifest.SoloArgument).ToList();
            ApplySettings(manifest, mode, modeArguments, modeEnvironment, plan);
            startArguments.AddRange(modeArguments.Select(argument => (JsonNode)JsonValue.Create(argument)));
        }

        if (start["args"] is JsonArray startArgs)
        {
            startArguments.AddRange(startArgs);
        }

        if (chosenGame?["args"] is JsonArray gameArgs)
        {
            startArguments.AddRange(gameArgs);
        }

        if (fullscreen?["args"] is JsonArray fullscreenArgs)
        {
            startArguments.AddRange(fullscreenArgs);
        }

        JsonObject startEnvironment = start["env"] as JsonObject;

        if (fullscreen?["env"] is JsonObject fullscreenEnvironment)
        {
            startEnvironment = (JsonObject)(startEnvironment?.DeepClone() ?? new JsonObject());

            foreach (var variable in fullscreenEnvironment)
            {
                startEnvironment[variable.Key] = variable.Value?.DeepClone();
            }
        }

        if (manifest != null && !record.OnlinePlay)
        {
            foreach (var variable in manifest.SoloEnvironment)
            {
                modeEnvironment[variable.Key] = variable.Value;
            }
        }

        if (modeEnvironment.Count > 0)
        {
            startEnvironment = (JsonObject)(startEnvironment?.DeepClone() ?? new JsonObject());

            foreach (var variable in modeEnvironment)
            {
                startEnvironment[variable.Key] = variable.Value;
            }
        }

        // With online play on, the variables that keep the game on this PC are left out, also
        // when the mode itself sets them for launchers that don't read the network block.
        if (manifest != null && record.OnlinePlay && startEnvironment != null && manifest.SoloEnvironment.Keys.Any(startEnvironment.ContainsKey))
        {
            startEnvironment = (JsonObject)startEnvironment.DeepClone();

            foreach (string soloKey in manifest.SoloEnvironment.Keys)
            {
                startEnvironment.Remove(soloKey);
            }
        }

        if (manifest?.SoloIniFile != null)
        {
            string section = manifest.SoloIniSections.GetValueOrDefault(mode?.Id ?? "");
            AddIniStep(plan, manifest.SoloIniFile, section == null ? manifest.SoloIniKey : $"{section}/{manifest.SoloIniKey}", record.OnlinePlay ? manifest.OnlineIniValue : manifest.SoloIniValue);
        }

        plan.HasOnlinePlay = manifest?.HasOnlinePlay == true;
        plan.Settings.AddRange(manifest?.SettingsFor(mode) ?? new List<RecompSetting>());
        plan.SettingsFolder = manifest?.Folder;
        plan.Start = BuildRun(programPath, startArguments, startEnvironment, start["cwd"], context, out failure);

        if (plan.Start != null && plan.Prepare == null && setup["launcher"] is JsonObject launcher)
        {
            PlanLauncher(launcher, manifest, context, record, plan);
        }

        if (plan.Start != null)
        {
            string follow = TextOf(start["follow"]);
            plan.Start.Follow = follow != null && follow.IndexOfAny(new[] { '/', '\\' }) < 0 ? follow : null;

            if (mode != null)
            {
                if (start["cwd"] == null)
                {
                    plan.Start.WorkingDirectory = mode.WorkingDirectory;
                }

                if (manifest.Relaunches)
                {
                    plan.Start.RelaunchPrograms.AddRange(manifest.Programs);
                }
            }
        }

        return plan.Start == null ? null : plan;
    }

    // The recipe's "lan" block, or null when it has none that can be used.
    public static RecompLan LanOf(CatalogRecomp entry)
    {
        if (entry == null || RecompRecipes.Resolve(entry, out _)["lan"] is not JsonObject block || (block["env"] is not JsonObject && block["args"] is not JsonArray))
        {
            return null;
        }

        int sharedPort = NumberOf(block["port"]);

        byte[] addressRange = AddressRangeOf(TextOf(block["addresses"]));

        if (sharedPort > HighestSharedPort || (block["addresses"] != null && addressRange == null))
        {
            return null;
        }

        var lan = new RecompLan { Match = TextOf(block["match"]) ?? "", Menu = TextOf(block["menu"]), SharedPort = sharedPort, AddressRange = addressRange };

        if (NumberOf(block["max_players"]) is > 1 and int maxPlayers)
        {
            lan.MaxPlayers = Math.Min(maxPlayers, LanTunnel.MaxPlayers);
        }

        foreach (var (name, value) in block["env"] as JsonObject ?? new JsonObject())
        {
            lan.Environment[name] = TextOf(value) ?? "";
        }

        foreach (var (folder, own) in block["guest_folders"] as JsonObject ?? new JsonObject())
        {
            lan.GuestFolders[folder] = TextOf(own) ?? "";
        }

        lan.Arguments.AddRange((block["args"] as JsonArray ?? new JsonArray()).Select(TextOf).Where(argument => argument != null));

        IEnumerable<JsonNode> ports = sharedPort > 0 ? new[] { block["port"] } : block["ports"] as JsonArray ?? Enumerable.Empty<JsonNode>();
        foreach (JsonNode port in ports)
        {
            // 5150 and "5150/udp" are UDP, "5150/tcp" is TCP.
            string[] parts = (TextOf(port) ?? "").Split('/');
            int number = parts.Length == 2 && int.TryParse(parts[0], out int written) && written is > 0 and <= 65535 ? written : NumberOf(port);

            if (number > 0 && (parts.Length != 2 || parts[1] is "udp" or "tcp"))
            {
                (parts[^1] == "tcp" ? lan.HostPorts : lan.Ports).Add(number);
            }
        }

        return lan.Ports.Count > 0 ? lan : null;
    }

    // "127.0.0" as three numbers. Only addresses of this PC are taken.
    private static byte[] AddressRangeOf(string text)
    {
        byte[] numbers = (text ?? "").Split('.').Select(part => byte.TryParse(part, out byte number) ? number : (byte?)null).OfType<byte>().ToArray();
        return numbers.Length == 3 && numbers[0] == 127 && string.Join(".", numbers) == text ? numbers : null;
    }

    // A port number or a count, or 0.
    private static int NumberOf(JsonNode node)
    {
        return node is JsonValue value && value.TryGetValue(out int number) && number is > 0 and <= 65535 ? number : 0;
    }

    // Every player's game gets ports of its own, so games in one home don't also find each other past the tunnel.
    private const int PortsPerPlayer = 16;
    private const int HighestSharedPort = 65535 - (PortsPerPlayer * 256);

    // Points the game at the other players. Its own settings for the network don't count this time.
    public static void UseLan(RecompRun run, RecompLan lan, LanTunnel tunnel, string installFolder)
    {
        int gamePort = lan?.SharedPort > 0 ? lan.SharedPort + (PortsPerPlayer * tunnel.LocalNumber) : 0;

        if (gamePort > 0)
        {
            tunnel.ExpectGameAt(gamePort);
        }

        string Filled(string text) => text
            .Replace("{lan:address}", tunnel.LocalAddress)
            .Replace("{lan:others}", string.Join(",", tunnel.OtherAddresses))
            .Replace("{lan:peers}", string.Join(",", tunnel.OtherAddresses.Select(address => $"{address}:{lan.SharedPort}")))
            .Replace("{lan:port}", gamePort.ToString())
            .Replace("{lan:number}", tunnel.LocalNumber.ToString());

        foreach (var (name, value) in lan?.Environment ?? new Dictionary<string, string>())
        {
            run.Environment[name] = Filled(value);
        }

        run.Arguments.AddRange((lan?.Arguments ?? new List<string>()).Select(Filled));

        if (!tunnel.IsHost)
        {
            foreach (var (folder, own) in lan?.GuestFolders ?? new Dictionary<string, string>())
            {
                LeadGuestFolder(installFolder, Filled(folder), own);
            }
        }
    }

    private static void LeadGuestFolder(string installFolder, string folder, string own)
    {
        string InsideInstall(string path) => InsideFolder(installFolder, path.Replace("{install}", installFolder));

        if (InsideInstall(folder) is not string link || InsideInstall(own) is not string target || !SaveStore.LinkDirectory(link, target))
        {
            Godot.GD.PrintErr($"[Lan] {folder} could not lead to {own}, so the game starts without this player's saves.");
        }
    }

    // The variables ports read to skip their own launcher.
    private static readonly string[] SkipLauncherVariables = { "RECOMPLAUNCHER", "RECOMPLAUNCHER_MODE", "RECOMPLAUNCHER_PAD" };

    // A launcher GillCube can't start is left out, and the game starts as always.
    private static void PlanLauncher(JsonObject launcher, RecompBuildManifest manifest, PlaceholderContext context, RecompInstallRecord record, RecompLaunchPlan plan)
    {
        string program = PickProgram(launcher["program"], plan.InstallFolder, record.ThroughProton);

        if (program == null)
        {
            return;
        }

        var environment = (JsonObject)(launcher["env"] as JsonObject)?.DeepClone() ?? new JsonObject();

        // With online play off, a game started from the launcher stays on this PC as well.
        if (manifest != null && !record.OnlinePlay)
        {
            foreach (var variable in manifest.SoloEnvironment)
            {
                environment[variable.Key] = variable.Value;
            }
        }

        plan.Launcher = BuildRun(program, (launcher["args"] as JsonArray)?.ToList() ?? new List<JsonNode>(), environment, launcher["cwd"], context, out string failure);

        if (plan.Launcher == null)
        {
            Godot.GD.Print($"[Recomps] {record.Id}'s own launcher is left out: {failure}");
            return;
        }

        foreach (string name in SkipLauncherVariables.Where(name => !environment.ContainsKey(name)))
        {
            plan.Launcher.Environment.Remove(name);
        }

        plan.LauncherName = TextOf(launcher["name"]) ?? $"{record.ProjectName} Launcher";
        plan.LauncherNeedsMouse = launcher["mouse"] is JsonValue mouse && mouse.TryGetValue(out bool needsMouse) && needsMouse;
    }

    // True when the setup step has nothing left to do for the player's game. For a recomp of several
    // games its result file must list that game; every other recomp is ready with its done files.
    private static bool GameIsSetUp(RecompLaunchPlan plan)
    {
        return plan.GameModeId == null
            || (plan.ResultFilePath != null && File.Exists(plan.ResultFilePath)
                && RecompBuildManifest.Read(plan.ResultFilePath, plan.InstallFolder, out _)?.ModeWithId(plan.GameModeId) != null);
    }

    // Passes on the settings the player picked, each the way the result file says.
    private static void ApplySettings(RecompBuildManifest manifest, RecompMode mode, List<string> arguments, Dictionary<string, string> environment, RecompLaunchPlan plan)
    {
        Dictionary<string, string> picks = RecompSettings.ReadPicks(manifest.Folder, mode.Id);

        foreach (RecompSetting setting in manifest.SettingsFor(mode))
        {
            if (RecompSettings.ValueToSend(setting, picks) is not string value)
            {
                continue;
            }

            string text = setting.TextFor(value);

            if (setting.Argument != null)
            {
                RecompSettings.SetArgument(arguments, setting.Argument.Replace("{value}", text));
            }

            foreach (var variable in setting.Environment)
            {
                environment[variable.Key] = variable.Value.Replace("{value}", text);
            }

            if (setting.IniFile != null)
            {
                AddIniStep(plan, setting.IniFile, setting.IniKey, text);
            }
        }
    }

    private static void AddIniStep(RecompLaunchPlan plan, string path, string key, string value)
    {
        plan.FileSteps.Add(() =>
        {
            ConfigFiles.IDocument document = ConfigFiles.Open("ini", path);
            document.Set(key, value, true);
            document.Save();
            return null;
        });
    }

    // The parts the player picked for a recomp's next build, by recomp id. They go into the
    // install record once that build has finished, so a build that fails changes nothing.
    private static readonly Dictionary<string, List<string>> partsPicked = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

    // Null picks the whole game.
    public static void PickParts(string recompId, List<string> partIds) => partsPicked[recompId] = partIds;

    public static void ForgetPickedParts(string recompId) => partsPicked.Remove(recompId);

    // Reads the parts a build can be made of and the ones wanted now, and returns the arguments
    // that ask the setup step for them. A build of every part takes no argument.
    private static List<string> ReadParts(JsonObject parts, RecompInstallRecord record, RecompLaunchPlan plan)
    {
        var arguments = new List<string>();

        if (parts?["list"] is not JsonArray list)
        {
            return arguments;
        }

        foreach (JsonNode part in list)
        {
            if (TextOf(part?["id"]) is string id && TextOf(part["name"]) is string name)
            {
                plan.Parts.Add(new RecompPart { Id = id, Name = name, Note = ShownTextOf(part["note"]) });
            }
        }

        plan.AllPartsNote = TextOf(parts["all_note"]);
        List<string> wanted = partsPicked.TryGetValue(record.Id, out List<string> picked) ? picked : record.Parts;
        List<string> chosen = plan.Parts.Where(part => wanted != null && wanted.Contains(part.Id)).Select(part => part.Id).ToList();

        if (chosen.Count == 0 || chosen.Count == plan.Parts.Count)
        {
            return arguments;
        }

        plan.ChosenParts = chosen;

        foreach (string argument in ReadTexts(parts["args"]))
        {
            arguments.Add(argument.Replace("{parts}", string.Join(",", chosen)));
        }

        return arguments;
    }

    private static void ReadGameFile(JsonObject setup, PlaceholderContext context, RecompLaunchPlan plan, Game game)
    {
        if (!context.HasGame)
        {
            return;
        }

        plan.GameFingerprint = GameVersions.FingerprintOf(context.RomPath);
        plan.GameFileName = string.IsNullOrEmpty(game?.LocalFilename) ? Path.GetFileName(context.RomPath) : game.LocalFilename;
        plan.HasOtherVersions = GameVersions.Of(game).Count > 1;

        // Everything but the setup step and the list of inputs themselves.
        string rest = string.Join("\n", setup.Where(part => part.Key != "prepare" && part.Key != "inputs" && part.Key != "game").Select(part => part.Value?.ToJsonString() ?? ""));
        plan.StartReadsGame = Placeholder.Matches(rest).Any(match => match.Groups[1].Value is "game" or "game_folder"
            || (match.Groups[1].Value == "input" && context.GameInputs.Contains(match.Groups[2].Value)));
    }

    private static void ReadAddOns(string prepareText, RecompLaunchPlan plan)
    {
        foreach (RecompResolvedInput input in plan.ResolvedInputs.Where(input => prepareText.Contains($"{{input:{input.Id}}}")))
        {
            plan.AddOnFingerprints[input.Id] = (input.Path == null ? null
                : Directory.Exists(input.Path) ? GameVersions.FolderFingerprintOf(input.Path)
                : GameVersions.FingerprintOf(input.Path)) ?? "";
        }
    }

    // Builds the player plays as they are, by port and game file, until GillCube closes.
    private static readonly HashSet<string> buildsKept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private static string KeptBuild(RecompLaunchPlan plan) => $"{plan.Record.Id}|{plan.GameFingerprint}|{string.Join("|", plan.AddOnFingerprints.Values)}";

    public static void KeepBuild(RecompLaunchPlan plan) => buildsKept.Add(KeptBuild(plan));

    // Why a finished build doesn't fit the game's file, or null when it does.
    private static string DescribeGameChange(RecompInstallRecord record, RecompLaunchPlan plan)
    {
        if (plan.GameFingerprint == null || buildsKept.Contains(KeptBuild(plan)))
        {
            return null;
        }

        if (plan.GameFingerprint == record.BuiltFrom || (record.BuiltFrom == null && !plan.HasOtherVersions))
        {
            string change = DescribeAddOnChange(record, plan);
            plan.OnlyAddOnsChanged = change != null;
            return change;
        }

        // A port from before GillCube kept this note is taken to be built from the one version there
        // is. With several, nothing tells which it was.
        if (record.BuiltFrom == null)
        {
            return "The library has several versions of this game, and GillCube doesn't know which one this port was built with.";
        }

        string now = GameVersions.LabelOf(plan.GameFileName);
        string before = GameVersions.LabelOf(record.BuiltFromName);
        return now != null && before != null && !string.Equals(now, before, StringComparison.OrdinalIgnoreCase)
            ? $"This port was built with {before} of the game, and this is {now}."
            : "This port was built with another copy of the game.";
    }

    // The version of the game the port plays: the one it was built with when it never reads the
    // game's file itself, and the file's own otherwise. Null when the file's name doesn't say.
    public static string PlayedVersion(RecompLaunchPlan plan, Game game)
    {
        bool playsBuild = plan != null && plan.HasFinishedBuild && plan.GameChange == null && !plan.StartReadsGame && plan.Record.BuiltFromName != null;
        return GameVersions.LabelOf(playsBuild ? plan.Record.BuiltFromName : game?.LocalFilename);
    }

    // An update or add-ons that came after the build. Ones that are gone don't ask for a new build.
    private static string DescribeAddOnChange(RecompInstallRecord record, RecompLaunchPlan plan)
    {
        foreach ((string id, string now) in plan.AddOnFingerprints)
        {
            if (now == "" || record.BuiltWith == null || !record.BuiltWith.TryGetValue(id, out string before) || before == now)
            {
                continue;
            }

            string what = plan.ResolvedInputs.First(input => input.Id == id).Role == AddOnRole ? "DLC" : "update";
            return before == "" ? $"This port was built without the game's {what}, which is here now." : $"The game's {what} changed since this port was built.";
        }

        return null;
    }

    // Notes the game's file for a finished build that has no such note yet.
    public static void NoteGameFile(ConfigManager configManager, RecompLaunchPlan plan)
    {
        if (!plan.HasFinishedBuild || plan.Prepare != null || plan.GameFingerprint == null)
        {
            return;
        }

        bool notesGame = plan.Record.BuiltFrom == null && !plan.HasOtherVersions;
        List<string> newAddOns = plan.AddOnFingerprints.Keys.Where(id => plan.Record.BuiltWith?.ContainsKey(id) != true).ToList();

        if (notesGame)
        {
            plan.Record.BuiltFrom = plan.GameFingerprint;
            plan.Record.BuiltFromName = plan.GameFileName;
        }

        foreach (string id in newAddOns)
        {
            plan.Record.BuiltWith ??= new Dictionary<string, string>();
            plan.Record.BuiltWith[id] = plan.AddOnFingerprints[id];
        }

        if (notesGame || newAddOns.Count > 0)
        {
            RecompInstaller.WriteRecord(configManager, plan.Record);
        }
    }

    private static string PlanPrepare(JsonObject prepare, PlaceholderContext context, RecompInstallRecord record, RecompLaunchPlan plan)
    {
        if (prepare["done"] is JsonArray done)
        {
            foreach (JsonNode doneNode in done)
            {
                string donePath = Fill(TextOf(doneNode), context, out FillOutcome outcome, out _);

                if (outcome == FillOutcome.Filled && donePath != null)
                {
                    plan.PrepareDoneFiles.Add(donePath);
                }
            }
        }

        // Without done files, the step counts as finished once it has run for this release. With a
        // version, it runs again when the version changes.
        string version = TextOf(prepare["version"]);

        if (version != null)
        {
            string filledVersion = Fill(version, context, out FillOutcome versionOutcome, out _);
            version = versionOutcome == FillOutcome.Filled ? filledVersion : version;
        }

        string wantedStamp = version ?? (plan.PrepareDoneFiles.Count == 0 ? record.ReleaseTag : null);
        bool doneFilesThere = plan.PrepareDoneFiles.All(path => File.Exists(path) || Directory.Exists(path));

        List<string> partArguments = ReadParts(prepare["parts"] as JsonObject, record, plan);

        // A build of some parts has a stamp of its own, so adding a part builds again.
        if (plan.ChosenParts != null)
        {
            wantedStamp = $"{wantedStamp ?? "done"}+{string.Join("+", plan.ChosenParts)}";
        }

        if (doneFilesThere && (wantedStamp == null || record.PreparedStamp == wantedStamp) && GameIsSetUp(plan))
        {
            plan.HasFinishedBuild = true;
            plan.GameChange = DescribeGameChange(record, plan);

            if (plan.GameChange == null)
            {
                return null;
            }
        }

        string programPath = PickProgram(prepare["program"], context.InstallFolder, record.ThroughProton);

        if (programPath == null)
        {
            return $"GillCube couldn't find the program that sets up {record.ProjectName}.";
        }

        // What the step can't run without, such as the game and its title update. Each is checked
        // here, so the player hears what is missing before a long step starts.
        if (prepare["requires"] is JsonArray requirements)
        {
            foreach (JsonNode requirement in requirements)
            {
                Fill(TextOf(requirement), context, out FillOutcome requirementOutcome, out string requirementReason);

                if (requirementOutcome == FillOutcome.Fails)
                {
                    return requirementReason;
                }
            }
        }

        var arguments = new List<JsonNode>();

        if (prepare["args"] is JsonArray prepareArgs)
        {
            arguments.AddRange(prepareArgs);
        }

        arguments.AddRange(partArguments.Select(argument => (JsonNode)JsonValue.Create(argument)));

        // The setup step's own options, as their defaults set them.
        if (prepare["options"] is JsonArray options)
        {
            string system = context.WindowsPaths ? "windows" : RecompCatalog.CurrentOperatingSystem;

            foreach (JsonNode option in options)
            {
                bool onByDefault = option?["default"] is JsonValue defaultValue && defaultValue.TryGetValue(out bool isDefault) && isDefault;
                bool forThisSystem = option?["os"] is not JsonArray systems || systems.Any(item => TextOf(item) == system);

                if (onByDefault && forThisSystem && option["args"] is JsonArray optionArgs)
                {
                    arguments.AddRange(optionArgs);
                }
            }
        }

        plan.Prepare = BuildRun(programPath, arguments, prepare["env"] as JsonObject, prepare["cwd"], context, out string failure);

        if (plan.Prepare == null)
        {
            return failure;
        }

        plan.PrepareLabel = ShownTextOf(prepare["label"]);
        ReadQuestion(prepare, plan);
        plan.StartAfterPrepare = !(prepare["start_after"] is JsonValue startAfter && startAfter.TryGetValue(out bool startsAfter) && !startsAfter);
        ReadExitMessages(prepare["exit_codes"], plan.PrepareExitMessages);

        if (prepare["steps"] is JsonObject steps)
        {
            foreach (var (stepName, stepLabel) in steps)
            {
                if (TextOf(stepLabel) != null)
                {
                    plan.PrepareStepLabels[stepName] = TextOf(stepLabel);
                }
            }
        }

        if (prepare["stages"] is JsonObject stages)
        {
            plan.PrepareStageLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (stageName, stageLabel) in stages)
            {
                if (TextOf(stageLabel) != null)
                {
                    plan.PrepareStageLabels[stageName] = TextOf(stageLabel);
                }
            }
        }
        plan.PrepareStamp = wantedStamp ?? "done";
        plan.PrepareTimeout = TimeSpan.FromSeconds(prepare["timeout"] is JsonValue timeout && timeout.TryGetValue(out int seconds) && seconds > 0 ? seconds : DefaultPrepareTimeoutSeconds);
        return null;
    }

    // An argument may be {"args": [...], "if_missing": path} or {"args": [...], "if_exists": path}:
    // those arguments count only while the path is missing, or only once it is there, such as a
    // ROM passed until the port has extracted its own game archive from it.
    private static List<JsonNode> ExpandConditionalArguments(List<JsonNode> arguments, PlaceholderContext context)
    {
        var expanded = new List<JsonNode>();

        foreach (JsonNode argument in arguments)
        {
            if (argument is not JsonObject conditional)
            {
                expanded.Add(argument);
                continue;
            }

            string missingPath = TextOf(conditional["if_missing"]);
            string path = missingPath ?? TextOf(conditional["if_exists"]);
            string filledPath = path == null ? null : InsideFolder(context.InstallFolder, FillPath(path, context));

            if (filledPath == null)
            {
                Godot.GD.Print($"[Recomps] leaving out arguments whose condition names {path ?? "no path"}: only the recomp's own folder is checked.");
                continue;
            }

            bool exists = File.Exists(filledPath) || Directory.Exists(filledPath);

            if ((missingPath != null) != exists && conditional["args"] is JsonArray conditionalArguments)
            {
                expanded.AddRange(conditionalArguments);
            }
        }

        return expanded;
    }

    private static RecompRun BuildRun(string programPath, List<JsonNode> arguments, JsonObject environment, JsonNode workingDirectory, PlaceholderContext context, out string failure)
    {
        failure = null;
        arguments = ExpandConditionalArguments(arguments, context);
        var run = new RecompRun { Program = programPath, WorkingDirectory = Path.GetDirectoryName(programPath) };

        for (int index = 0; index < arguments.Count; index++)
        {
            string text = TextOf(arguments[index]);
            string filled = Fill(text, context, out FillOutcome outcome, out string reason);

            switch (outcome)
            {
                case FillOutcome.Filled:
                    run.Arguments.Add(filled);
                    break;

                // An argument for something optional GillCube doesn't have is left out. When it is a
                // value on its own, the flag before it goes too.
                case FillOutcome.LeaveOut:
                    if (text.Trim().StartsWith("{") && run.Arguments.Count > 0)
                    {
                        string previous = run.Arguments[^1];

                        if (previous.StartsWith("-") && !previous.Contains('='))
                        {
                            run.Arguments.RemoveAt(run.Arguments.Count - 1);
                        }
                    }

                    break;

                default:
                    failure = reason;
                    return null;
            }
        }

        if (environment != null)
        {
            foreach (var (name, value) in environment)
            {
                string filled = Fill(TextOf(value), context, out FillOutcome outcome, out string reason);

                if (outcome == FillOutcome.Fails)
                {
                    failure = reason;
                    return null;
                }

                if (outcome == FillOutcome.Filled)
                {
                    run.Environment[name] = filled;
                }
            }
        }

        string cwd = TextOf(workingDirectory);

        if (cwd != null)
        {
            string filledCwd = InsideFolder(context.InstallFolder, FillPath(cwd, context));

            if (filledCwd == null)
            {
                failure = "Its setup names a folder outside the port's own.";
                return null;
            }

            Directory.CreateDirectory(filledCwd);
            run.WorkingDirectory = filledCwd;
        }

        // The variables RecompLauncher's format gives every program it starts. Recomps read them to
        // skip their own launcher window and update check, and to open in full screen. A recomp's own
        // value for one wins: Fable II's port looks for its game under RECOMPLAUNCHER_DATA, so its
        // setup empties that one.
        run.Environment.TryAdd("RECOMPLAUNCHER", "1");
        run.Environment.TryAdd("RECOMPLAUNCHER_MODE", "bigpicture");
        run.Environment.TryAdd("RECOMPLAUNCHER_PAD", "xbox");
        run.Environment.TryAdd("RECOMPLAUNCHER_DATA", context.Shown(context.DataFolder));
        return run;
    }

    // The game's own program, once the launcher GillCube started has started it: a process of the
    // followed name running from inside the install folder. Null when none appears in time, and
    // GillCube keeps tracking the launcher.
    public static System.Diagnostics.Process FindFollowedProcess(System.Diagnostics.Process launcher, string follow, string installFolder, TimeSpan timeout)
    {
        string name = Path.GetFileNameWithoutExtension(follow);
        string folder = Path.GetFullPath(installFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        while (stopwatch.Elapsed < timeout)
        {
            foreach (System.Diagnostics.Process candidate in System.Diagnostics.Process.GetProcessesByName(name))
            {
                if (candidate.Id == launcher.Id && !launcher.HasExited)
                {
                    return launcher;
                }

                try
                {
                    string candidatePath = candidate.MainModule?.FileName;

                    if (candidatePath == null || candidatePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                    {
                        return candidate;
                    }
                }

                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception || exception is InvalidOperationException)
                {
                    // A process GillCube can't read the path of, such as one running under Wine, is taken by its name.
                    return candidate;
                }
            }

            System.Threading.Thread.Sleep(500);
        }

        return null;
    }

    // A running process of one of these programs, by full path, or null. For a game that closes
    // and starts itself again: its next process.
    public static System.Diagnostics.Process FindRunningProgram(IReadOnlyCollection<string> programPaths)
    {
        foreach (string programPath in programPaths)
        {
            foreach (System.Diagnostics.Process candidate in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(programPath)))
            {
                try
                {
                    if (!candidate.HasExited && string.Equals(candidate.MainModule?.FileName, programPath, StringComparison.OrdinalIgnoreCase))
                    {
                        return candidate;
                    }
                }

                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception || exception is InvalidOperationException)
                {
                    // A process that ended meanwhile, or one GillCube can't read.
                }
            }
        }

        return null;
    }

    // The programs running from a port's folder. Through Proton the running program is Wine, which
    // names the port's program first on its command line.
    public static List<System.Diagnostics.Process> FindProgramsIn(string installFolder)
    {
        string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installFolder)) + Path.DirectorySeparatorChar;
        var found = new List<System.Diagnostics.Process>();

        foreach (System.Diagnostics.Process candidate in System.Diagnostics.Process.GetProcesses())
        {
            bool belongs = false;

            try
            {
                belongs = candidate.MainModule?.FileName?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true
                    || (OperatingSystem.IsLinux() && File.ReadAllText($"/proc/{candidate.Id}/cmdline").Split('\0')[0].Replace('\\', '/').Contains(prefix, StringComparison.Ordinal));
                belongs = belongs && !candidate.HasExited;
            }

            // Programs of other users, and ones that ended meanwhile, can't be read.
            catch (Exception) { }

            if (belongs)
            {
                found.Add(candidate);
            }

            else
            {
                candidate.Dispose();
            }
        }

        return found;
    }

    // ---- Inputs: what the player provides ----

    // The folder a stand-in copy counts as the game's own: the copy itself when it is a folder,
    // or the folder it sits in.
    private static string FolderOfStandIn(string romPath)
    {
        try
        {
            string fullPath = Path.GetFullPath(romPath);
            return Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath);
        }

        catch (Exception)
        {
            return null;
        }
    }

    private const string UpdateRole = "update";
    private const string AddOnRole = "dlc";
    private const string FileRole = "file";

    // An input with the role update: the title update in the game's own folder. Name and the
    // checksum lists narrow the choice when that folder holds several files.
    private class UpdateInput
    {
        public string Name;
        public List<string> Sha256 = new List<string>();
        public List<string> Sha1 = new List<string>();
    }

    // A checksum field holds one text or a list of them.
    private static List<string> ReadTexts(JsonNode node)
    {
        IEnumerable<string> texts = node switch
        {
            JsonArray list => list.Select(TextOf),
            JsonValue => new[] { TextOf(node) },
            _ => Array.Empty<string>()
        };

        return texts.Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => text.Trim()).ToList();
    }

    private static void ListResolvedInputs(PlaceholderContext context, RecompLaunchPlan plan)
    {
        foreach (var (id, update) in context.UpdateInputs)
        {
            plan.ResolvedInputs.Add(new RecompResolvedInput
            {
                Id = id,
                Role = UpdateRole,
                Optional = context.OptionalInputs.Contains(id),
                Path = FindGameUpdate(context.GameFolder, update.Name, update.Sha256, update.Sha1, out _)
            });
        }

        foreach (string id in context.AddOnInputs)
        {
            plan.ResolvedInputs.Add(new RecompResolvedInput
            {
                Id = id,
                Role = AddOnRole,
                Optional = context.OptionalInputs.Contains(id),
                Path = FindGameAddOnFolder(context.GameFolder)
            });
        }
    }

    // The folder of this name directly inside the game's own, whatever its letter case, or null.
    private static string GameSubfolder(string gameFolder, string name)
    {
        if (string.IsNullOrEmpty(gameFolder) || !Directory.Exists(gameFolder))
        {
            return null;
        }

        try
        {
            return Directory.GetDirectories(gameFolder)
                .Where(folder => string.Equals(Path.GetFileName(folder), name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(folder => folder, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The dlc folder in the game's own folder, or null when the game has none.
    public static string FindGameAddOnFolder(string gameFolder)
    {
        return GameSubfolder(gameFolder, LocalLibraryScanner.GameAddOnFolderName);
    }

    // The title update in the game's own folder, under update. With a name pattern or checksums,
    // it is the first file by name that fits them all. With neither, it is the one file there, or
    // the update folder itself when it holds several. Null when the game has no update, or none
    // that fits; hasOtherUpdates then says the folder holds updates that were turned down.
    public static string FindGameUpdate(string gameFolder, string namePattern, IReadOnlyCollection<string> sha256, IReadOnlyCollection<string> sha1, out bool hasOtherUpdates)
    {
        hasOtherUpdates = false;
        string updateFolder = GameSubfolder(gameFolder, LocalLibraryScanner.GameUpdateFolderName);

        if (updateFolder == null)
        {
            return null;
        }

        List<string> files;

        try
        {
            files = Directory.GetFiles(updateFolder, "*", SearchOption.AllDirectories)
                .Where(file => !Path.GetFileName(file).StartsWith("."))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return null;
        }

        if (files.Count == 0)
        {
            return null;
        }

        bool hasName = !string.IsNullOrEmpty(namePattern);
        bool hasSha256 = sha256 != null && sha256.Count > 0;
        bool hasSha1 = sha1 != null && sha1.Count > 0;

        if (!hasName && !hasSha256 && !hasSha1)
        {
            return files.Count == 1 ? files[0] : updateFolder;
        }

        IEnumerable<string> fitting = files;

        if (hasName)
        {
            var pattern = new Regex("^" + Regex.Escape(namePattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
            fitting = fitting.Where(file => pattern.IsMatch(Path.GetFileName(file)));
        }

        // A file fits the checksums when either list names it.
        if (hasSha256 || hasSha1)
        {
            fitting = fitting.Where(file =>
                (hasSha256 && sha256.Contains(FileChecksum(file, true), StringComparer.OrdinalIgnoreCase))
                || (hasSha1 && sha1.Contains(FileChecksum(file, false), StringComparer.OrdinalIgnoreCase)));
        }

        string chosen = fitting.FirstOrDefault();
        hasOtherUpdates = chosen == null;
        return chosen;
    }

    // Checksums already worked out, by file, size, date and kind, so a plan made again reads no
    // file twice.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> KnownChecksums = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();

    private static string FileChecksum(string file, bool sha256)
    {
        try
        {
            var info = new FileInfo(file);
            string key = $"{(sha256 ? "sha256" : "sha1")}|{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";

            return KnownChecksums.GetOrAdd(key, _ =>
            {
                using FileStream stream = File.OpenRead(file);
                byte[] hash = sha256 ? System.Security.Cryptography.SHA256.HashData(stream) : System.Security.Cryptography.SHA1.HashData(stream);
                return Convert.ToHexString(hash);
            });
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void ReadInputs(JsonObject setup, PlaceholderContext context)
    {
        if (setup["game"] is JsonObject gameInput)
        {
            context.GameInputs.Add("game");

            if (gameInput["update"] is JsonObject)
            {
                context.OptionalInputs.Add("update");
            }
        }

        if (setup["inputs"] is not JsonArray inputs)
        {
            return;
        }

        foreach (JsonNode input in inputs)
        {
            string id = TextOf(input?["id"]);

            if (id == null)
            {
                continue;
            }

            bool isOptional = false;
            bool saysOptional = input["optional"] is JsonValue optionalValue && optionalValue.TryGetValue(out isOptional);
            bool optional = saysOptional && isOptional;
            string role = TextOf(input["role"]);
            bool isGame = role == "game" || (role == null && GameInputIds.Contains(id));

            // Add-on content is optional unless the input says "optional": false.
            if (role == AddOnRole)
            {
                context.AddOnInputs.Add(id);
                optional = !saysOptional || isOptional;
            }

            if (role == UpdateRole)
            {
                context.UpdateInputs[id] = new UpdateInput
                {
                    Name = TextOf(input["name"]),
                    Sha256 = ReadTexts(input["sha256"]),
                    Sha1 = ReadTexts(input["sha1"])
                };
            }

            if (optional)
            {
                context.OptionalInputs.Add(id);
            }

            if (isGame)
            {
                context.GameInputs.Add(id);

                // The recomp wants the disc unpacked into its folder first. GillCube can't do that yet.
                if (input["extract"] != null || input["into"] != null)
                {
                    context.UnpackedInputs.Add(id);
                }
            }
        }

        // A manifest with inputs but none marked as the game: the first required one is the game.
        if (context.GameInputs.Count == 0)
        {
            string firstRequired = inputs.Where(input => input is JsonObject && TextOf(input["role"]) != FileRole).Select(input => TextOf(input["id"]))
                .FirstOrDefault(id => id != null && !context.OptionalInputs.Contains(id) && !context.UpdateInputs.ContainsKey(id) && !context.AddOnInputs.Contains(id));

            if (firstRequired != null)
            {
                context.GameInputs.Add(firstRequired);
            }
        }
    }

    // A recomp that plays several games has a list of them, each with its own arguments and its own
    // input. The player's game picks the entry.
    private static JsonObject ChooseGame(JsonObject setup, Game game, PlaceholderContext context, out string failure)
    {
        failure = null;

        if (setup["games"] is not JsonArray games || games.Count == 0)
        {
            return null;
        }

        var entries = games.OfType<JsonObject>().ToList();
        string wanted = RecompLibrary.BuildMatchName(game?.Name ?? "");
        JsonObject chosen = entries.FirstOrDefault(entry => RecompLibrary.BuildMatchName(TextOf(entry["name"]) ?? "") == wanted)
            ?? entries.FirstOrDefault(entry =>
            {
                string name = RecompLibrary.BuildMatchName(TextOf(entry["name"]) ?? "");
                return name.Length > 3 && wanted.Length > 3 && (name.Contains(wanted) || wanted.Contains(name));
            })
            ?? (entries.Count == 1 ? entries[0] : null);

        if (chosen == null)
        {
            failure = $"GillCube couldn't tell which of its games {game?.Name} is.";
            return null;
        }

        if (chosen["inputs"] is JsonArray chosenInputs)
        {
            context.GameInputs.Clear();

            foreach (JsonNode input in chosenInputs)
            {
                if (TextOf(input) != null)
                {
                    context.GameInputs.Add(TextOf(input));
                }
            }

            // The other games' inputs aren't needed for this one.
            foreach (JsonObject other in entries.Where(entry => entry != chosen))
            {
                if (other["inputs"] is JsonArray otherInputs)
                {
                    foreach (JsonNode input in otherInputs)
                    {
                        if (TextOf(input) != null && !context.GameInputs.Contains(TextOf(input)))
                        {
                            context.OptionalInputs.Add(TextOf(input));
                        }
                    }
                }
            }
        }

        return chosen;
    }

    private static void ReadExitMessages(JsonNode node, Dictionary<int, string> messages)
    {
        if (node is not JsonObject codes)
        {
            return;
        }

        foreach (var (code, value) in codes)
        {
            string message = ShownTextOf(value);

            if (message == null || message == "ok" || !long.TryParse(code, out long number))
            {
                continue;
            }

            messages[unchecked((int)number)] = message;
        }
    }

    // ---- Files written before running ----

    private static string AddFileSteps(JsonObject setup, PlaceholderContext context, RecompLaunchPlan plan)
    {
        if (setup["files"] is JsonArray files)
        {
            foreach (JsonNode file in files)
            {
                string path = InsideFolder(context.InstallFolder, FillPath(TextOf(file?["path"]), context));

                if (path == null)
                {
                    return "Its setup names a file outside the port's own folder.";
                }

                string text = TextOf(file["text"]) ?? "";
                bool always = TextOf(file["when"]) == "always";

                plan.FileSteps.Add(() =>
                {
                    if (always || !File.Exists(path))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.WriteAllText(path, text);
                    }

                    return null;
                });
            }
        }

        if (setup["place"] is JsonArray placements)
        {
            foreach (JsonNode placement in placements)
            {
                string from = FillLocal(TextOf(placement?["from"]), context, out FillOutcome fromOutcome, out string reason);

                if (fromOutcome == FillOutcome.LeaveOut)
                {
                    continue;
                }

                if (fromOutcome == FillOutcome.Fails)
                {
                    return reason;
                }

                string to = InsideFolder(context.InstallFolder, FillPath(TextOf(placement["to"]), context));

                if (to == null)
                {
                    return "Its setup names a file outside the port's own folder.";
                }

                string convert = TextOf(placement["convert"]);
                plan.FileSteps.Add(() => PlaceCopy(from, to, convert));
            }
        }

        if (setup["config"] is JsonArray configs)
        {
            foreach (JsonNode config in configs.OfType<JsonObject>())
            {
                string failure = AddConfigStep((JsonObject)config, context, plan);

                if (failure != null)
                {
                    return failure;
                }
            }
        }

        return null;
    }

    // Puts the player's game where the recomp looks for it, when it isn't there yet or the player's
    // copy has changed since. When the file can be used as it is, it is a hard link: the same file
    // listed in a second folder, taking no more space, and removing the link leaves the player's
    // file alone. It is copied only when it sits on another drive, or when convert "z64" has to
    // turn an N64 ROM of another byte order into the big-endian one, padded to whole 4-byte words.
    private static string PlaceCopy(string from, string to, string convert)
    {
        if (!File.Exists(from))
        {
            return NeedsDownloadMessage;
        }

        // A hard link shares its file's date, so a link to the same copy counts as up to date.
        if (File.Exists(to) && File.GetLastWriteTimeUtc(to) >= File.GetLastWriteTimeUtc(from))
        {
            return null;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(to));

        if (convert != "z64" || N64Rom.IsBigEndianAndWhole(from))
        {
            File.Delete(to);

            if (HardLinks.TryCreate(to, from))
            {
                return null;
            }

            Godot.GD.Print($"[Recomps] {to} is a copy: it can't link to {from}, which is likely on another drive.");
        }

        string temporaryPath = to + ".part";

        if (convert == "z64")
        {
            byte[] rom = File.ReadAllBytes(from);

            if (!N64Rom.ToBigEndian(ref rom))
            {
                return "This copy of the game isn't an N64 ROM the port can read.";
            }

            File.WriteAllBytes(temporaryPath, rom);
        }

        else
        {
            File.Copy(from, temporaryPath, true);
        }

        File.Move(temporaryPath, to, true);
        return null;
    }

    private static string AddConfigStep(JsonObject config, PlaceholderContext context, RecompLaunchPlan plan)
    {
        string format = TextOf(config["format"]);

        if (format != "ini" && format != "toml" && format != "json")
        {
            return null;
        }

        string path = ConfigFilePath(config["file"], context);

        if (path == null)
        {
            return null;
        }

        if (InsideFolder(context.InstallFolder, path) == null)
        {
            Godot.GD.Print($"[Recomps] leaving {path} alone: GillCube only writes inside the recomp's own folder.");
            return null;
        }

        var newValues = ReadValues(config["new"]);
        var ensureValues = ReadValues(config["ensure"]);
        var alwaysValues = ReadValues(config["always"]);
        string gamePathKey = TextOf(config["game_path"]);

        if (gamePathKey != null)
        {
            if (context.GameNotNeeded)
            {
                gamePathKey = null;
            }

            else if (!context.HasGame)
            {
                return NeedsDownloadMessage;
            }

            else
            {
                alwaysValues.Add((gamePathKey, ConfigFiles.Quote(format, context.Shown(context.RomPath))));
            }
        }

        if (newValues.Count == 0 && ensureValues.Count == 0 && alwaysValues.Count == 0)
        {
            return null;
        }

        plan.FileSteps.Add(() =>
        {
            bool isNew = !File.Exists(path);
            var document = ConfigFiles.Open(format, path);

            foreach (var (key, value) in isNew ? newValues : new List<(string, string)>())
            {
                document.Set(key, value, false);
            }

            foreach (var (key, value) in ensureValues)
            {
                document.Set(key, value, false);
            }

            foreach (var (key, value) in alwaysValues)
            {
                document.Set(key, value, true);
            }

            document.Save();
            return null;
        });

        return null;
    }

    // The settings file a config block means: the first of its paths whose condition holds.
    private static string ConfigFilePath(JsonNode fileNode, PlaceholderContext context)
    {
        if (fileNode is JsonValue)
        {
            return FillPath(TextOf(fileNode), context);
        }

        if (fileNode is not JsonArray candidates)
        {
            return null;
        }

        foreach (JsonNode candidate in candidates)
        {
            string condition = TextOf(candidate?["if"]);

            if (condition != null)
            {
                string conditionPath = FillPath(condition, context);

                if (conditionPath == null || (!File.Exists(conditionPath) && !Directory.Exists(conditionPath)))
                {
                    continue;
                }
            }

            return FillPath(TextOf(candidate?["path"]), context);
        }

        return null;
    }

    private static List<(string Key, string Value)> ReadValues(JsonNode node)
    {
        var values = new List<(string, string)>();

        if (node is JsonObject container)
        {
            foreach (var (key, value) in container)
            {
                // A text is written as the recomp's file would hold it; true, 1 or 1.5 written
                // without quotes in the recipe are kept as they are.
                string text = TextOf(value) ?? (value is JsonValue ? value.ToJsonString() : null);

                if (text != null)
                {
                    values.Add((key, text));
                }
            }
        }

        return values;
    }

    // The folders inside the recomp's own folder that hold its saves, as its setup lists them under
    // saves and folders.saves. Removing the recomp keeps them.
    public static List<string> SaveFoldersInside(ConfigManager configManager, string recompId, CatalogRecomp entry)
    {
        JsonObject setup = RecompRecipes.Resolve(entry, out Dictionary<string, string> vars);
        string installFolder = Path.GetFullPath(RecompInstaller.InstallFolder(configManager, recompId));
        var context = new PlaceholderContext { InstallFolder = installFolder, DataFolder = Path.GetFullPath(RecompInstaller.DataFolder(configManager, recompId)), Vars = vars };
        var paths = new List<string>();

        IEnumerable<JsonNode> listed = (setup["saves"] as JsonArray ?? new JsonArray())
            .Concat(setup["folders"]?["saves"] as JsonArray ?? new JsonArray())
            .Concat((setup["games"] as JsonArray ?? new JsonArray()).SelectMany(game => game?["saves"] as JsonArray ?? new JsonArray()));

        foreach (JsonNode item in listed)
        {
            string text = item is JsonObject withPath ? TextOf(withPath["path"]) : TextOf(item);
            string path = InsideFolder(installFolder, FillPath(text, context));

            if (path != null)
            {
                paths.Add(path);
            }
        }

        // A built game's result file names its save folder.
        string manifestPath = setup["start"] is JsonObject start ? InsideFolder(installFolder, FillPath(TextOf(start["manifest"]), context)) : null;

        if (manifestPath != null)
        {
            // A build that hasn't run yet, or stopped partway, has no result file. The save folder an
            // earlier build named may still hold the player's saves, so its path is kept beside them.
            string notePath = Path.Combine(context.DataFolder, SavesFolderNoteName);
            string savesFolder = File.Exists(manifestPath) ? RecompBuildManifest.Read(manifestPath, installFolder, out _)?.SavesFolder : null;

            try
            {
                if (savesFolder != null)
                {
                    Directory.CreateDirectory(context.DataFolder);
                    File.WriteAllText(notePath, Path.GetRelativePath(installFolder, savesFolder));
                }

                else if (File.Exists(notePath))
                {
                    savesFolder = InsideFolder(installFolder, Path.Combine(installFolder, File.ReadAllText(notePath).Trim()));
                }
            }

            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
            {
                Godot.GD.PrintErr($"[Recomps] {recompId}'s note of its save folder: {exception.Message}");
            }

            if (savesFolder != null)
            {
                paths.Add(savesFolder);
            }
        }

        return paths;
    }

    private const string SavesFolderNoteName = "saves-folder.txt";

    // The recipe's sync entry, with the folder it is about and what the built game's manifest leaves
    // out. Null without an entry; savesFolder is null while nothing names the folder.
    public static JsonObject ReadSyncRule(ConfigManager configManager, string recompId, CatalogRecomp entry, out string savesFolder, out List<string> manifestExcludes)
    {
        savesFolder = null;
        manifestExcludes = new List<string>();
        JsonObject setup = RecompRecipes.Resolve(entry, out Dictionary<string, string> vars);

        if (setup?["sync"] is not JsonObject rule)
        {
            return null;
        }

        string installFolder = Path.GetFullPath(RecompInstaller.InstallFolder(configManager, recompId));
        var context = new PlaceholderContext { InstallFolder = installFolder, DataFolder = Path.GetFullPath(RecompInstaller.DataFolder(configManager, recompId)), Vars = vars };
        string manifestPath = setup["start"] is JsonObject start ? InsideFolder(installFolder, FillPath(TextOf(start["manifest"]), context)) : null;
        RecompBuildManifest manifest = manifestPath != null && File.Exists(manifestPath) ? RecompBuildManifest.Read(manifestPath, installFolder, out _) : null;
        string named = TextOf(rule["folder"]);

        if (named != null)
        {
            savesFolder = InsideFolder(installFolder, FillPath(named, context));
        }

        else if (manifest != null)
        {
            savesFolder = manifest.SavesFolder;
            manifestExcludes.AddRange(manifest.SaveExcludes);
        }

        return rule;
    }

    // ---- Running ----

    // Writes the plan's files. Returns why it couldn't, in words for the player, or null.
    public static string WriteFiles(RecompLaunchPlan plan)
    {
        try
        {
            foreach (Func<string> step in plan.FileSteps)
            {
                string failure = step();

                if (failure != null)
                {
                    return failure;
                }
            }

            return null;
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Recomps] setting up {plan.Record.Id} failed: {exception.Message}");
            return $"GillCube couldn't set up {plan.Record.ProjectName}'s files.";
        }
    }

    // Runs the one-time setup step and waits for it. Returns why it failed, in words for the
    // player, or null once it has finished.
    // report is given what the step is doing each time that changes, and how far the whole run is
    // from 0 to 100 (-1 while unknown), for a step that prints its stages. It is called away from
    // the main thread.
    // Every line the step prints goes to output, for the screen, and to setup-output.log in the
    // recomp's data folder.
    // A setup step that needs packages the system lacks prints ">> packages NAME NAME" and ends with
    // this code, and GillCube asks the player. After a yes the step runs again with InstallPackagesVariable.
    private const int PackagesExitCode = 13;
    private const string AsksPackagesVariable = "ROMBOX_ASKS_PACKAGES";
    private const string InstallPackagesVariable = "ROMBOX_INSTALL_PACKAGES";
    private static readonly Regex PackagesLine = new Regex(@"^>> packages((?: [a-z0-9][a-z0-9._+-]*)+)$", RegexOptions.Compiled);
    private static readonly HashSet<string> packagesAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    // The player agreed to the packages. Counts for the recomp's next setup run alone.
    public static void AllowPackages(string recompId) => packagesAllowed.Add(recompId);

    public static async Task<string> RunPrepareAsync(ConfigManager configManager, RecompLaunchPlan plan, Action<string, int> report = null, SetupOutputBuffer output = null)
    {
        RecompRun prepare = plan.Prepare;
        CatalogRecomp entry = RecompCatalog.Entries.FirstOrDefault(candidate => string.Equals(candidate.Id, plan.Record.Id, StringComparison.OrdinalIgnoreCase));

        // Notes the save folder while the last build's result file is still there.
        SaveFoldersInside(configManager, plan.Record.Id, entry);
        ProcessStartInfo startInfo = ToStartInfo(configManager, plan.Record, prepare, true);

        if (startInfo == null)
        {
            return "Proton was not found.";
        }

        startInfo.Environment[AsksPackagesVariable] = "1";
        startInfo.Environment.Remove(InstallPackagesVariable);
        plan.PackagesWanted.Clear();

        if (packagesAllowed.Remove(plan.Record.Id))
        {
            startInfo.Environment[InstallPackagesVariable] = "1";
        }

        Godot.GD.Print(configManager.WithoutChosenPortFiles($"[Recomps] setting up {plan.Record.Id}: {startInfo.FileName} {string.Join(" ", startInfo.ArgumentList)}{startInfo.Arguments}"));
        string lastLine = null;
        RecompBuildProgress progress = plan.PrepareStageLabels != null && report != null ? new RecompBuildProgress(plan.PrepareStageLabels, plan.PrepareStepLabels) : null;

        StreamWriter logFile = null;
        var logGate = new object();

        try
        {
            plan.PrepareLogPath = Path.Combine(plan.DataFolder, SetupLogFileName);
            logFile = new StreamWriter(plan.PrepareLogPath, false, new UTF8Encoding(false)) { AutoFlush = true };
        }

        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            plan.PrepareLogPath = null;
        }

        try
        {
            using Process process = Process.Start(startInfo);

            if (process == null)
            {
                return $"{plan.Record.ProjectName}'s setup didn't start.";
            }

            runningPrepare = process;

            void Log(string line)
            {
                line = configManager.WithoutChosenPortFiles(line);

                if (line != null)
                {
                    output?.Add(line.TrimEnd());

                    lock (logGate)
                    {
                        logFile?.WriteLine(line.TrimEnd());
                    }
                }

                if (!string.IsNullOrWhiteSpace(line))
                {
                    lastLine = line.Trim();
                    Godot.GD.Print($"[Recomps] {plan.Record.Id} setup: {lastLine}");

                    Match packagesMatch = PackagesLine.Match(lastLine);

                    if (packagesMatch.Success)
                    {
                        lock (logGate)
                        {
                            plan.PackagesWanted.Clear();
                            plan.PackagesWanted.AddRange(packagesMatch.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                        }
                    }

                    if (progress?.Read(lastLine) is string doing)
                    {
                        report(doing, progress.Percent);
                    }
                }
            }

            process.OutputDataReceived += (_, line) => Log(line.Data);
            process.ErrorDataReceived += (_, line) => Log(line.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeout = new CancellationTokenSource(plan.PrepareTimeout);

            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }

            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { }
                Godot.GD.PrintErr($"[Recomps] {plan.Record.Id}'s setup ran past {plan.PrepareTimeout.TotalMinutes:0} minutes and was stopped.");
                return $"{plan.Record.ProjectName}'s setup took too long and was stopped.";
            }

            int exitCode = process.ExitCode;

            if (exitCode != PackagesExitCode)
            {
                plan.PackagesWanted.Clear();
            }

            bool doneFilesThere = plan.PrepareDoneFiles.All(path => File.Exists(path) || Directory.Exists(path));

            // A setup of several games ends with 0 when any of them is ready. Code 0's message is for
            // the player's own game being left out.
            bool gameIsSetUp = GameIsSetUp(plan);

            if (exitCode != 0 || !doneFilesThere || !gameIsSetUp)
            {
                Godot.GD.PrintErr($"[Recomps] {plan.Record.Id}'s setup ended with code {exitCode}{(doneFilesThere ? "" : " without making the files it should")}{(gameIsSetUp ? "" : $" without {plan.GameModeId} in its result")}. Last line: {lastLine}");

                foreach (RecompFileInput input in plan.FileInputs.Where(input => input.RejectCodes.Contains(exitCode.ToString())))
                {
                    configManager.SaveChosenPortFile(plan.Record.Id, input.Id, null);
                }

                return plan.PrepareExitMessages.TryGetValue(exitCode, out string message) || (exitCode != 0 && plan.ExitMessages.TryGetValue(exitCode, out message))
                    ? message
                    : $"{plan.Record.ProjectName}'s setup didn't finish.";
            }
        }

        catch (Exception exception)
        {
            Godot.GD.PrintErr($"[Recomps] {plan.Record.Id}'s setup failed: {exception.Message}");
            return $"{plan.Record.ProjectName}'s setup didn't start.";
        }

        finally
        {
            runningPrepare = null;

            // The parts stay picked for the run after the question about packages.
            if (plan.PackagesWanted.Count == 0)
            {
                ForgetPickedParts(plan.Record.Id);
            }

            lock (logGate)
            {
                logFile?.Dispose();
                logFile = null;
            }
        }

        plan.Record.PreparedStamp = plan.PrepareStamp;
        plan.Record.BuiltFrom = plan.GameFingerprint;
        plan.Record.BuiltFromName = plan.GameFileName;
        plan.Record.BuiltWith = plan.AddOnFingerprints.Count == 0 ? null : plan.AddOnFingerprints;
        plan.Record.Parts = plan.ChosenParts;
        RecompInstaller.WriteRecord(configManager, plan.Record);
        SaveFoldersInside(configManager, plan.Record.Id, entry);
        Godot.GD.Print($"[Recomps] {plan.Record.Id} is set up.");
        return null;
    }

    public const string SetupLogFileName = "setup-output.log";

    private static volatile Process runningPrepare;

    // Stops a setup step that is still running, with every program it started. GillCube does this
    // when it closes; a build kit carries on from where it stopped at the next Play.
    public static void StopRunningPrepare()
    {
        try
        {
            runningPrepare?.Kill(true);
        }

        catch (Exception exception) when (exception is InvalidOperationException || exception is System.ComponentModel.Win32Exception || exception is NotSupportedException)
        {
        }
    }

    private static bool IsCommandFile(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return OperatingSystem.IsWindows() && (extension == ".cmd" || extension == ".bat");
    }

    // Windows runs a command file through cmd, which cuts the line at a bare & and splits it at
    // = , ; and brackets. .NET puts quotes only around an argument with a space in it, so here every
    // argument with any other character than those of a plain option or path gets them.
    private static string QuoteForCommandFile(string argument)
    {
        if (argument.Length > 0 && argument.All(c => char.IsAsciiLetterOrDigit(c) || "-_./:\\".Contains(c)))
        {
            return argument;
        }

        int slashes = argument.Length - argument.TrimEnd('\\').Length;
        return "\"" + argument.Replace("\"", "\\\"") + new string('\\', slashes) + "\"";
    }

    // The process for one run: the program directly, or through Proton for a Windows build on Linux.
    public static ProcessStartInfo ToStartInfo(ConfigManager configManager, RecompInstallRecord record, RecompRun run, bool captureOutput)
    {
        ProcessStartInfo startInfo;

        if (record.ThroughProton)
        {
            string quotedArguments = string.Join(" ", run.Arguments.Select(argument => "\"" + argument.Replace("\"", "\\\"") + "\""));
            var romFolders = new List<string> { RecompInstaller.InstallFolder(configManager, record.Id) };
            startInfo = ProtonRunner.BuildStartInfo(run.Program, RecompInstaller.ProtonPrefixFolder(configManager, record.Id), quotedArguments, romFolders.Concat(new[] { configManager.RomsPath, configManager.LocalLibraryPath }).Where(folder => !string.IsNullOrEmpty(folder)).ToArray());

            if (startInfo == null)
            {
                return null;
            }

            startInfo.WorkingDirectory = run.WorkingDirectory;
        }

        else
        {
            startInfo = new ProcessStartInfo(run.Program) { WorkingDirectory = run.WorkingDirectory, UseShellExecute = false };

            if (IsCommandFile(run.Program))
            {
                startInfo.Arguments = string.Join(" ", run.Arguments.Select(QuoteForCommandFile));
            }

            else
            {
                foreach (string argument in run.Arguments)
                {
                    startInfo.ArgumentList.Add(argument);
                }
            }
        }

        if (captureOutput)
        {
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            startInfo.CreateNoWindow = true;
        }

        // GillCube may have been started with these itself.
        foreach (string name in SkipLauncherVariables)
        {
            startInfo.Environment.Remove(name);
        }

        foreach (var variable in run.Environment)
        {
            startInfo.Environment[variable.Key] = variable.Value;
        }

        return startInfo;
    }

    // ---- Placeholders ----

    private enum FillOutcome
    {
        Filled,

        // The text is for something optional GillCube doesn't have, and is left out.
        LeaveOut,

        // The text needs something the recomp can't do without.
        Fails
    }

    private class PlaceholderContext
    {
        public string InstallFolder;
        public string DataFolder;
        public string RomPath;

        // The folder that is the game's own, or null for a game that is one file.
        public string GameFolder;
        public bool WindowsPaths;

        // The folder build kits share for their downloaded tools, and the installed release's tag.
        public string ToolsFolder;
        public string ReleaseTag;
        public Dictionary<string, string> Vars;
        public Dictionary<string, UpdateInput> UpdateInputs = new Dictionary<string, UpdateInput>(StringComparer.OrdinalIgnoreCase);

        // The files the player chooses, by input. Null for one that isn't chosen or is gone.
        public Dictionary<string, string> FileInputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> AddOnInputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> GameInputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> OptionalInputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> UnpackedInputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The recomp keeps its own copy of the game after its setup step, so it starts without it.
        public bool GameNotNeeded;

        public bool HasGame => !string.IsNullOrEmpty(RomPath) && (File.Exists(RomPath) || Directory.Exists(RomPath));

        public string Shown(string path) => WindowsPaths && path != null ? ProtonRunner.ToWindowsPath(path) : path;
    }

    private static readonly Regex Placeholder = new Regex(@"\{([a-z_][a-z0-9_]*)(?::([A-Za-z0-9_.-]+))?\}", RegexOptions.Compiled);

    // A path from the setup with its placeholders filled, as this computer sees it.
    private static string FillPath(string text, PlaceholderContext context)
    {
        if (text == null)
        {
            return null;
        }

        try
        {
            string filled = FillLocal(text, context, out FillOutcome outcome, out _);
            return outcome == FillOutcome.Filled ? Path.GetFullPath(filled) : null;
        }

        catch (Exception)
        {
            return null;
        }
    }

    // Fills placeholders with paths as GillCube reads them, which under Proton differ from the ones the
    // recomp is given.
    private static string FillLocal(string text, PlaceholderContext context, out FillOutcome outcome, out string reason)
    {
        bool windowsPaths = context.WindowsPaths;
        context.WindowsPaths = false;

        try
        {
            return Fill(text, context, out outcome, out reason);
        }

        finally
        {
            context.WindowsPaths = windowsPaths;
        }
    }

    private static string Fill(string text, PlaceholderContext context, out FillOutcome outcome, out string reason)
    {
        outcome = FillOutcome.Filled;
        reason = null;

        if (text == null)
        {
            return "";
        }

        FillOutcome worst = FillOutcome.Filled;
        string firstReason = null;

        void Mark(FillOutcome found, string why)
        {
            if (found > worst)
            {
                worst = found;
                firstReason = why;
            }
        }

        string filled = Placeholder.Replace(text, match =>
        {
            string name = match.Groups[1].Value;
            string inputId = match.Groups[2].Value;

            switch (name)
            {
                case "install": return context.Shown(context.InstallFolder);
                case "data": return context.Shown(context.DataFolder);
                case "pad": return "xbox";
                case "tools" when context.ToolsFolder != null: return context.Shown(context.ToolsFolder);
                case "release" when context.ReleaseTag != null: return context.ReleaseTag;
                case "home": return context.Shown(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                case "documents": return context.Shown(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                case "local": return context.Shown(OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"));
                case "config": return context.Shown(OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"));
                case "appdata": return context.Shown(OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"));

                case "game_folder":
                    if (!context.HasGame)
                    {
                        Mark(context.GameNotNeeded ? FillOutcome.LeaveOut : FillOutcome.Fails, NeedsDownloadMessage);
                        return match.Value;
                    }

                    if (string.IsNullOrEmpty(context.GameFolder) || !Directory.Exists(context.GameFolder))
                    {
                        Mark(FillOutcome.Fails, NeedsGameFolderMessage);
                        return match.Value;
                    }

                    return context.Shown(context.GameFolder);

                case "game":
                case "input":
                    string id = name == "game" ? "game" : inputId;

                    if (name == "input" && context.FileInputs.TryGetValue(id, out string chosenFile))
                    {
                        if (chosenFile == null)
                        {
                            Mark(context.OptionalInputs.Contains(id) ? FillOutcome.LeaveOut : FillOutcome.Fails, NeedsFileMessage);
                            return match.Value;
                        }

                        return context.Shown(chosenFile);
                    }

                    // The title update and the add-on content sit in the game's own folder.
                    if (name == "input" && (context.UpdateInputs.ContainsKey(id) || context.AddOnInputs.Contains(id)))
                    {
                        bool canLeaveOut = context.OptionalInputs.Contains(id) || context.GameNotNeeded;

                        if (!context.HasGame)
                        {
                            Mark(canLeaveOut ? FillOutcome.LeaveOut : FillOutcome.Fails, NeedsDownloadMessage);
                            return match.Value;
                        }

                        bool hasOtherUpdates = false;
                        string missingMessage = NeedsAddOnsMessage;
                        string found;

                        if (context.UpdateInputs.TryGetValue(id, out UpdateInput update))
                        {
                            found = FindGameUpdate(context.GameFolder, update.Name, update.Sha256, update.Sha1, out hasOtherUpdates);
                            missingMessage = hasOtherUpdates ? WrongUpdateMessage : NeedsUpdateMessage;
                        }

                        else
                        {
                            found = FindGameAddOnFolder(context.GameFolder);
                        }

                        if (found == null)
                        {
                            Mark(canLeaveOut ? FillOutcome.LeaveOut : FillOutcome.Fails, missingMessage);
                            return match.Value;
                        }

                        return context.Shown(found);
                    }

                    if (context.GameInputs.Contains(id))
                    {
                        if (context.UnpackedInputs.Contains(id))
                        {
                            Mark(FillOutcome.Fails, "It needs the game unpacked into its folder, which GillCube can't do yet.");
                            return match.Value;
                        }

                        if (!context.HasGame)
                        {
                            Mark(context.GameNotNeeded ? FillOutcome.LeaveOut : FillOutcome.Fails, NeedsDownloadMessage);
                            return match.Value;
                        }

                        return context.Shown(context.RomPath);
                    }

                    Mark(context.OptionalInputs.Contains(id) ? FillOutcome.LeaveOut : FillOutcome.Fails, NeedsGameFilesMessage);
                    return match.Value;

                default:
                    if (context.Vars != null && context.Vars.TryGetValue(name, out string value))
                    {
                        return value;
                    }

                    Mark(FillOutcome.Fails, NeedsGameFilesMessage);
                    return match.Value;
            }
        });

        outcome = worst;
        reason = firstReason;
        return worst == FillOutcome.Filled ? filled : null;
    }

    // ---- Paths ----

    // The first program in the list made for this computer, inside the install folder: a .exe,
    // .cmd or .bat on Windows and through Proton, anything else on Linux. With none of those, the
    // first one there.
    private static string PickProgram(JsonNode programNode, string installFolder, bool throughProton)
    {
        IEnumerable<string> names = programNode switch
        {
            JsonArray list => list.Select(TextOf),
            JsonValue => new[] { TextOf(programNode) },
            _ => Array.Empty<string>()
        };

        var candidates = names
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => InsideFolder(installFolder, Path.Combine(installFolder, name.Replace("{install}/", "").Replace("{install}\\", ""))))
            .Where(path => path != null && File.Exists(path))
            .ToList();

        bool wantsWindowsProgram = OperatingSystem.IsWindows() || throughProton;
        return candidates.FirstOrDefault(candidate => IsWindowsProgram(candidate) == wantsWindowsProgram) ?? candidates.FirstOrDefault();
    }

    private static bool IsWindowsProgram(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension == ".exe" || extension == ".cmd" || extension == ".bat";
    }

    // The full path when it is the folder or inside it, or null.
    private static string InsideFolder(string folder, string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        string fullFolder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(fullPath, fullFolder, comparison) || fullPath.StartsWith(fullFolder + Path.DirectorySeparatorChar, comparison) ? fullPath : null;
    }

    private static string ShownTextOf(JsonNode node) => AppIdentity.InShownText(TextOf(node));

    private static string TextOf(JsonNode node)
    {
        return node is JsonValue value && value.TryGetValue(out string text) ? text : null;
    }
}

// Hard links: one file listed in two folders. Both names must be on the same drive.
public static class HardLinks
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkWindows(string newFileName, string existingFileName, IntPtr securityAttributes);

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int LinkUnix(string existingPath, string newPath);

    public static bool TryCreate(string linkPath, string existingPath)
    {
        try
        {
            return OperatingSystem.IsWindows()
                ? CreateHardLinkWindows(linkPath, existingPath, IntPtr.Zero)
                : LinkUnix(existingPath, linkPath) == 0;
        }

        catch (Exception exception) when (exception is DllNotFoundException || exception is EntryPointNotFoundException)
        {
            return false;
        }
    }
}

// N64 ROMs come in three byte orders. Recomps read the big-endian one (.z64).
public static class N64Rom
{
    // True when the file is already a big-endian ROM of whole 4-byte words, usable as it is.
    public static bool IsBigEndianAndWhole(string path)
    {
        using FileStream file = File.OpenRead(path);
        var header = new byte[4];
        return file.Length % 4 == 0 && file.Read(header, 0, 4) == 4
            && header[0] == 0x80 && header[1] == 0x37 && header[2] == 0x12 && header[3] == 0x40;
    }

    // Puts the ROM in big-endian order and pads it to a whole number of 4-byte words. False when
    // the first word isn't an N64 ROM header in any order.
    public static bool ToBigEndian(ref byte[] rom)
    {
        if (rom.Length < 4)
        {
            return false;
        }

        int paddedLength = (rom.Length + 3) / 4 * 4;

        if (paddedLength != rom.Length)
        {
            Array.Resize(ref rom, paddedLength);
        }

        uint firstWord = (uint)(rom[0] << 24 | rom[1] << 16 | rom[2] << 8 | rom[3]);

        switch (firstWord)
        {
            case 0x80371240:
                return true;

            // .v64: every 2 bytes swapped.
            case 0x37804012:
                for (int index = 0; index < rom.Length; index += 2)
                {
                    (rom[index], rom[index + 1]) = (rom[index + 1], rom[index]);
                }

                return true;

            // .n64: every 4 bytes reversed.
            case 0x40123780:
                for (int index = 0; index < rom.Length; index += 4)
                {
                    (rom[index], rom[index + 3]) = (rom[index + 3], rom[index]);
                    (rom[index + 1], rom[index + 2]) = (rom[index + 2], rom[index + 1]);
                }

                return true;

            default:
                return false;
        }
    }
}

// Reads and writes the settings files recomps use, one value at a time, keeping everything else
// in the file as it was. Keys are "key" or "section/key"; values are written as given, so a TOML or
// JSON string arrives already quoted.
public static class ConfigFiles
{
    public interface IDocument
    {
        // Sets the key. With overwrite false, a key that is already there keeps its value.
        void Set(string key, string value, bool overwrite);

        void Save();
    }

    public static IDocument Open(string format, string path)
    {
        return format == "json" ? new JsonDocumentFile(path) : new LineDocumentFile(path, format == "toml");
    }

    // A path written as a value: TOML and JSON need it quoted.
    public static string Quote(string format, string text)
    {
        return format == "ini" ? text : JsonSerializer.Serialize(text);
    }

    // INI and TOML: [section] headers and key = value lines.
    private class LineDocumentFile : IDocument
    {
        private readonly string path;
        private readonly bool isToml;
        private readonly List<string> lines;
        private readonly string newline;

        public LineDocumentFile(string path, bool isToml)
        {
            this.path = path;
            this.isToml = isToml;
            string text = File.Exists(path) ? File.ReadAllText(path) : "";
            newline = text.Contains("\r\n") ? "\r\n" : OperatingSystem.IsWindows() && text.Length == 0 ? "\r\n" : "\n";
            lines = text.Length == 0 ? new List<string>() : text.Replace("\r\n", "\n").Split('\n').ToList();

            if (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }
        }

        public void Set(string key, string value, bool overwrite)
        {
            int slash = key.LastIndexOf('/');
            string section = slash < 0 ? null : (isToml ? key.Substring(0, slash).Replace('/', '.') : key.Substring(0, slash));
            string name = slash < 0 ? key : key.Substring(slash + 1);
            string separator = isToml ? " = " : "=";

            // The section's lines run from its header to the next header; keys with no section sit
            // above the first header.
            int sectionStart = -1;
            int sectionEnd = lines.FindIndex(IsHeader);

            if (sectionEnd < 0)
            {
                sectionEnd = lines.Count;
            }

            if (section != null)
            {
                sectionStart = lines.FindIndex(line => IsHeader(line) && string.Equals(HeaderName(line), section, StringComparison.OrdinalIgnoreCase));

                if (sectionStart < 0)
                {
                    if (lines.Count > 0 && lines[^1].Trim().Length > 0)
                    {
                        lines.Add("");
                    }

                    lines.Add($"[{section}]");
                    lines.Add(name + separator + value);
                    return;
                }

                sectionEnd = lines.FindIndex(sectionStart + 1, IsHeader);

                if (sectionEnd < 0)
                {
                    sectionEnd = lines.Count;
                }
            }

            for (int index = sectionStart + 1; index < sectionEnd; index++)
            {
                int equals = lines[index].IndexOf('=');

                if (equals > 0 && !lines[index].TrimStart().StartsWith("#") && !lines[index].TrimStart().StartsWith(";")
                    && string.Equals(lines[index].Substring(0, equals).Trim().Trim('"'), name, StringComparison.OrdinalIgnoreCase))
                {
                    if (overwrite)
                    {
                        lines[index] = lines[index].Substring(0, equals).TrimEnd() + separator + value;
                    }

                    return;
                }
            }

            int insertAt = sectionEnd;

            while (insertAt > sectionStart + 1 && lines[insertAt - 1].Trim().Length == 0)
            {
                insertAt--;
            }

            lines.Insert(insertAt, name + separator + value);
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, string.Join(newline, lines) + newline);
        }

        private static bool IsHeader(string line)
        {
            string trimmed = line.Trim();
            return trimmed.StartsWith("[") && trimmed.EndsWith("]");
        }

        private static string HeaderName(string line)
        {
            return line.Trim().TrimStart('[').TrimEnd(']').Trim();
        }
    }

    private class JsonDocumentFile : IDocument
    {
        private readonly string path;
        private readonly JsonObject root;

        public JsonDocumentFile(string path)
        {
            this.path = path;

            try
            {
                root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null;
            }

            catch (JsonException)
            {
                root = null;
            }

            root ??= new JsonObject();
        }

        public void Set(string key, string value, bool overwrite)
        {
            string[] parts = key.Split('/');
            JsonObject parent = root;

            foreach (string part in parts.Take(parts.Length - 1))
            {
                if (parent[part] is not JsonObject child)
                {
                    child = new JsonObject();
                    parent[part] = child;
                }

                parent = child;
            }

            string name = parts[^1];

            if (!overwrite && parent.ContainsKey(name))
            {
                return;
            }

            JsonNode parsed;

            try
            {
                parsed = JsonNode.Parse(value);
            }

            catch (JsonException)
            {
                parsed = JsonValue.Create(value);
            }

            parent[name] = parsed;
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
