using Godot;

public partial class ConfigManager : Node
{
    public string ApplicationRootDirectory;
    private string configurationFilePath;
    private ConfigFile configurationFile;

    public string RomsPath { get; private set; }
    public string BiosPath { get; private set; }
    public string EmulatorsPath { get; private set; }
    public string SavesPath { get; private set; }
    public string DownloadsPath { get; private set; }
    public string InstallScriptsPath { get; private set; }
    public string ToolsPath { get; private set; }
    private string sharedAssetsPath;

    // Artwork is keyed by game id, and ids only mean something within one source, so a local
    // library keeps its artwork apart from RomM's.
    public string AssetsPath => LibrarySource == LibrarySources.Local ? sharedAssetsPath + "/local" : sharedAssetsPath;

    // Covers and screenshots for the Request a Game screens.
    public string RequestArtPath => sharedAssetsPath + "/requests";

    // Which library the app shows: LibrarySources.RomM or LibrarySources.Local.
    public string LibrarySource { get; private set; } = LibrarySources.RomM;

    // The root folder of a local library, holding one subfolder per system.
    public string LocalLibraryPath { get; private set; } = "";

    // Whether a library with no artwork of its own looks up art online.
    public bool ScrapeArtwork { get; private set; } = true;

    // Whether a local library sends a selected game's file hash to Hasheous to identify it.
    public bool ScrapeGameInfo { get; private set; } = true;

    // False until the first-run setup finishes. Installs that already signed in to RomM count as set up.
    public bool SetupComplete { get; private set; }

    public string RomMHost { get; private set; }
    public string RomMUsername { get; private set; }
    public string RomMPassword { get; private set; }
    public string RomMApiKey { get; private set; }

    // A game request server (GG Requestz) and the player's own account on it. Empty when off.
    public string GameRequestsHost { get; private set; } = "";
    public string GameRequestsUsername { get; private set; } = "";
    public string GameRequestsPassword { get; private set; } = "";

    public string RomMDeviceId { get; private set; }

    public void SaveDeviceId(string deviceId)
    {
        RomMDeviceId = deviceId;
        RememberCurrentAccount();
        SaveConfig();
    }

    // One saved sign-in. The device id and the request account belong to the RomM user, so they
    // are kept with it.
    public class Account
    {
        public string Host { get; set; } = "";
        public string Username { get; set; } = "";
        public string Password { get; set; } = "";
        public string ApiKey { get; set; } = "";
        public string DeviceId { get; set; } = "";
        public string RequestsHost { get; set; } = "";
        public string RequestsUsername { get; set; } = "";
        public string RequestsPassword { get; set; } = "";

        public string DisplayName => string.IsNullOrWhiteSpace(Username) ? "API key" : Username.Trim();

        public string DisplayHost
        {
            get
            {
                string host = (Host ?? "").Trim().TrimEnd('/');
                int schemeEnd = host.IndexOf("://", System.StringComparison.Ordinal);
                return schemeEnd >= 0 ? host.Substring(schemeEnd + 3) : host;
            }
        }

        public bool Is(string host, string username, string apiKey)
        {
            if (!string.Equals(NormalizeHost(Host), NormalizeHost(host), System.StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            bool namedHere = !string.IsNullOrWhiteSpace(Username);
            bool namedThere = !string.IsNullOrWhiteSpace(username);

            return namedHere || namedThere
                ? string.Equals((Username ?? "").Trim(), (username ?? "").Trim(), System.StringComparison.OrdinalIgnoreCase)
                : (ApiKey ?? "") == (apiKey ?? "");
        }

        private static string NormalizeHost(string host) => (host ?? "").Trim().TrimEnd('/');
    }

    private readonly System.Collections.Generic.List<Account> accounts = new System.Collections.Generic.List<Account>();
    public System.Collections.Generic.IReadOnlyList<Account> Accounts => accounts;

    // With several accounts saved, the app asks who is playing each time it starts.
    public bool AskWhoAtStart { get; private set; } = true;

    // Steam's on-screen keyboard opens when a controller starts typing in a text field.
    public bool SteamKeyboard { get; private set; } = true;

    public Account CurrentAccount => accounts.Find(account => account.Is(RomMHost, RomMUsername, RomMApiKey));

    public void SaveAskWhoAtStart(bool ask)
    {
        AskWhoAtStart = ask;
        SaveConfig();
    }

    public void SaveSteamKeyboard(bool enabled)
    {
        SteamKeyboard = enabled;
        FishUI.DeviceKeyboard.Preferred = enabled;
        SaveConfig();
    }

    // Writes the sign-in in use into the saved accounts, adding it when it is new.
    private void RememberCurrentAccount()
    {
        if (string.IsNullOrWhiteSpace(RomMHost) || (string.IsNullOrWhiteSpace(RomMUsername) && string.IsNullOrEmpty(RomMApiKey)))
        {
            return;
        }

        Account account = CurrentAccount;

        if (account == null)
        {
            account = new Account();
            accounts.Add(account);
        }

        account.Host = RomMHost ?? "";
        account.Username = RomMUsername ?? "";
        account.Password = RomMPassword ?? "";
        account.ApiKey = RomMApiKey ?? "";
        account.DeviceId = RomMDeviceId ?? "";
        account.RequestsHost = GameRequestsHost ?? "";
        account.RequestsUsername = GameRequestsUsername ?? "";
        account.RequestsPassword = GameRequestsPassword ?? "";
    }

    // Makes a saved account the one the app signs in with.
    public void ActivateAccount(Account account)
    {
        RememberCurrentAccount();
        RomMHost = account.Host;
        RomMUsername = account.Username;
        RomMPassword = account.Password;
        RomMApiKey = account.ApiKey;
        RomMDeviceId = account.DeviceId;
        GameRequestsHost = account.RequestsHost;
        GameRequestsUsername = account.RequestsUsername;
        GameRequestsPassword = account.RequestsPassword;
        SaveConfig();
    }

    // Forgets a saved account. Removing the one in use leaves the app signed out.
    public void RemoveAccount(Account account)
    {
        bool wasCurrent = account == CurrentAccount;
        accounts.Remove(account);

        if (wasCurrent)
        {
            RomMUsername = "";
            RomMPassword = "";
            RomMApiKey = "";
            RomMDeviceId = "";
            GameRequestsUsername = "";
            GameRequestsPassword = "";
            RomMValidLoginLastUsed = false;
        }

        SaveConfig();
    }

    private void LoadAccounts()
    {
        accounts.Clear();
        string saved = (string)configurationFile.GetValue("Accounts", "List", "");

        if (!string.IsNullOrWhiteSpace(saved))
        {
            try
            {
                var read = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.List<Account>>(saved);

                if (read != null)
                {
                    accounts.AddRange(read.FindAll(account => account != null && !string.IsNullOrWhiteSpace(account.Host)));
                }
            }
            catch (System.Text.Json.JsonException)
            {
                GD.PrintErr("[Config] The saved accounts could not be read.");
            }
        }

        // An install from before accounts were saved keeps its one sign-in.
        if (RomMValidLoginLastUsed)
        {
            RememberCurrentAccount();
        }
    }
    public bool RomMValidLoginLastUsed { get; private set; }
    public bool HideGamesWithoutBoxArt { get; private set; }
    public bool ShowAllSystems { get; private set; }
    public bool ShowExperimentalRecomps { get; private set; }
    public bool PreferDiscreteGpu { get; private set; }
    public string AppTheme { get; private set; }
    public string AppBackground { get; private set; }
    // The picture file behind the Wallpaper background. Empty until the player picks one.
    public string AppWallpaper { get; private set; } = "";
    public string AppStyle { get; private set; } = Appearance.GlassStyle;
    // FishUI plays the sounds, so the setting lives there.
    public bool UiSoundsEnabled { get => UiSounds.Enabled; private set => UiSounds.Enabled = value; }

    public string InterfaceSize { get; private set; }
    public string GameListView { get; private set; }
    public string DetailsLayout { get; private set; } = GameDetailsLayout.Hero;

    public static readonly string[] GameListViews = { "Carousel", "Grid", "List" };

    public const string DefaultGameListView = "Grid";

    public static readonly string[] InterfaceSizes = { "Auto", "85%", "100%", "115%", "130%", "150%" };

    public static readonly (string Name, string ShaderPath)[] BackgroundStyles = new (string, string)[]
    {
        ("Flow", "res://addons/fishui/assets/shaders/backgrounds/bg_flow.gdshader"),
        ("Mesh", "res://addons/fishui/assets/shaders/backgrounds/bg_mesh.gdshader"),
        ("Silk", "res://addons/fishui/assets/shaders/backgrounds/bg_silk.gdshader"),
        ("Horizon", "res://addons/fishui/assets/shaders/backgrounds/bg_horizon.gdshader"),
        ("Blobs", "res://addons/fishui/assets/shaders/backgrounds/bg_blobs.gdshader"),
        ("Waves", "res://addons/fishui/assets/shaders/backgrounds/bg_waves.gdshader"),
        ("Aurora", "res://addons/fishui/assets/shaders/backgrounds/bg_aurora.gdshader"),
        ("Bokeh", "res://addons/fishui/assets/shaders/backgrounds/bg_bokeh.gdshader"),
        ("Grid", "res://addons/fishui/assets/shaders/backgrounds/bg_grid.gdshader"),
        ("Gradient", "res://addons/fishui/assets/shaders/backgrounds/bg_gradient.gdshader"),
        ("Solid", "res://addons/fishui/assets/shaders/backgrounds/bg_solid.gdshader"),
        // The selected game's fan art.
        (Palettes.Artwork, "res://addons/fishui/assets/shaders/backgrounds/bg_artwork.gdshader"),
        // One picture the player picks, kept in AppWallpaper.
        (Palettes.Wallpaper, "res://addons/fishui/assets/shaders/backgrounds/bg_artwork.gdshader")
    };

    public static string BackgroundShaderPath(string styleName)
    {
        foreach (var style in BackgroundStyles)
        {
            if (style.Name == styleName) return style.ShaderPath;
        }
        return BackgroundStyles[0].ShaderPath;
    }

    public static readonly System.Collections.Generic.Dictionary<string, (Color Bg, Color Primary, Color Secondary, Color Panel)> Themes = new System.Collections.Generic.Dictionary<string, (Color Bg, Color Primary, Color Secondary, Color Panel)>();

    public const string ThemesFileName = "themes.json";

    public const string SystemThemeName = "Match System";

    // The theme a new install starts with, and the fallback when Match System has no palette for a system.
    public const string DefaultThemeName = "Dark";

    public static bool IsSystemTheme(string themeName) => themeName == SystemThemeName;

    private static readonly System.Collections.Generic.Dictionary<string, (Color Bg, Color Primary, Color Secondary, Color Panel)> BuiltInThemes = new System.Collections.Generic.Dictionary<string, (Color Bg, Color Primary, Color Secondary, Color Panel)>
    {
        { "Default", (new Color("#0a0713"), new Color("#341052"), new Color("#123a63"), new Color("#100c1a8c")) },
        { "Light", (new Color("#ebecf0"), new Color("#cfd8ea"), new Color("#2f6fd6"), new Color("#ffffffb3")) },
        { "Dark", (new Color("#2b2c30"), new Color("#3b3d44"), new Color("#2f6fd6"), new Color("#34363c8c")) },
        { "Midnight", (new Color("#04060d"), new Color("#13215a"), new Color("#0a4a6e"), new Color("#080c1a8c")) },
        { "Obsidian", (new Color("#0a0908"), new Color("#523312"), new Color("#7a5f22"), new Color("#13110e8c")) },
        { "Amethyst", (new Color("#0b0612"), new Color("#3a1a66"), new Color("#6e1c52"), new Color("#140c1f8c")) },
        { "Glacier", (new Color("#070c12"), new Color("#1d4159"), new Color("#4a7186"), new Color("#0d151d8c")) },
        { "Bordeaux", (new Color("#0d0508"), new Color("#4c0e22"), new Color("#7c3f23"), new Color("#170b0f8c")) },
        { "Jade", (new Color("#040c0a"), new Color("#0b3d32"), new Color("#3f6230"), new Color("#0a16138c")) },
        { "Graphite", (new Color("#0b0c0f"), new Color("#22262e"), new Color("#3a5577"), new Color("#14161b8c")) },
        { "Rose-pine", (new Color("#16141f"), new Color("#4a3663"), new Color("#8a3f59"), new Color("#1f1d2e8c")) },
        { "Gruvbox", (new Color("#1d2021"), new Color("#7a2f24"), new Color("#2f5f57"), new Color("#2828288c")) },
        { "catppuccin", (new Color("#181825"), new Color("#4c3a6b"), new Color("#33517f"), new Color("#1e1e2e8c")) },
        { "Solarized Dark", (new Color("#00212b"), new Color("#6b3410"), new Color("#10537f"), new Color("#0736428c")) },
        { "Solarized Light", (new Color("#3b3630"), new Color("#6e3a55"), new Color("#2f7a70"), new Color("#4a443a8c")) },
        { "monokai", (new Color("#1e1f1c"), new Color("#7a1436"), new Color("#1f6b7a"), new Color("#2728228c")) },
        { "Nord", (new Color("#232833"), new Color("#35506e"), new Color("#4a7a70"), new Color("#2e34408c")) },
        { "Dracula", (new Color("#21222c"), new Color("#4a3a7d"), new Color("#8a3f6e"), new Color("#282a368c")) },
        { "Tokyo Night", (new Color("#16161e"), new Color("#2f3b6b"), new Color("#5c3a7a"), new Color("#1a1b268c")) },
        { "Synthwave", (new Color("#0d0620"), new Color("#6b1050"), new Color("#0e6b8a"), new Color("#140a2b8c")) },
        { "Ember", (new Color("#140c08"), new Color("#7a2c0c"), new Color("#8a6b14"), new Color("#1c110b8c")) },
        { "Abyss", (new Color("#030d14"), new Color("#0b3a4d"), new Color("#1a2f6b"), new Color("#06141e8c")) },
        { "Verdant", (new Color("#0a120c"), new Color("#1d4a2b"), new Color("#5c7014"), new Color("#0e1a118c")) },
        { "Noir", (new Color("#0f0f11"), new Color("#2b2b30"), new Color("#5a5a66"), new Color("#17171a8c")) }
    };

    public string ThemesFilePath => System.IO.Path.Combine(ApplicationRootDirectory, ThemesFileName);

    private void LoadThemes()
    {
        Themes.Clear();
        foreach (var builtIn in BuiltInThemes)
        {
            Themes[builtIn.Key] = builtIn.Value;
        }

        string path = ThemesFilePath;
        if (!FileAccess.FileExists(path))
        {
            WriteThemesFile();
            return;
        }

        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null)
        {
            GD.PushWarning($"Could not read {ThemesFileName}: {FileAccess.GetOpenError()}. Using built-in themes.");
            return;
        }

        var parsed = Json.ParseString(file.GetAsText());
        if (parsed.VariantType != Variant.Type.Dictionary)
        {
            GD.PushWarning($"{ThemesFileName} is not a JSON object. Using built-in themes.");
            return;
        }

        foreach (var entry in (Godot.Collections.Dictionary)parsed)
        {
            string themeName = entry.Key.AsString();
            if (entry.Value.VariantType != Variant.Type.Dictionary)
            {
                GD.PushWarning($"{ThemesFileName}: theme \"{themeName}\" is not an object, skipping.");
                continue;
            }

            var fields = (Godot.Collections.Dictionary)entry.Value;
            if (TryParseColor(fields, "bg", themeName, out Color bg)
                && TryParseColor(fields, "primary", themeName, out Color primary)
                && TryParseColor(fields, "secondary", themeName, out Color secondary)
                && TryParseColor(fields, "panel", themeName, out Color panel))
            {
                Themes[themeName] = (bg, primary, secondary, panel);
            }
        }
    }

    private static bool TryParseColor(Godot.Collections.Dictionary fields, string key, string themeName, out Color color)
    {
        color = default;
        if (!fields.ContainsKey(key))
        {
            GD.PushWarning($"{ThemesFileName}: theme \"{themeName}\" is missing \"{key}\", skipping.");
            return false;
        }

        string raw = fields[key].AsString();
        if (!Color.HtmlIsValid(raw))
        {
            GD.PushWarning($"{ThemesFileName}: theme \"{themeName}\" has invalid color \"{raw}\" for \"{key}\", skipping.");
            return false;
        }

        color = new Color(raw);
        return true;
    }

    private void WriteThemesFile()
    {
        var document = new Godot.Collections.Dictionary();
        foreach (var theme in Themes)
        {
            document[theme.Key] = new Godot.Collections.Dictionary
            {
                { "bg", "#" + theme.Value.Bg.ToHtml(false) },
                { "primary", "#" + theme.Value.Primary.ToHtml(false) },
                { "secondary", "#" + theme.Value.Secondary.ToHtml(false) },
                { "panel", "#" + theme.Value.Panel.ToHtml(true) }
            };
        }

        using var file = FileAccess.Open(ThemesFilePath, FileAccess.ModeFlags.Write);
        if (file == null)
        {
            GD.PushWarning($"Could not write {ThemesFileName}: {FileAccess.GetOpenError()}");
            return;
        }
        file.StoreString(Json.Stringify(document, "    "));
    }

    public const int DefaultEmulatorCloseHotkeyCount = 1;
    public const float DefaultEmulatorCloseHoldSeconds = 2.0f;

    public static Godot.Collections.Array BuildDefaultEmulatorCloseHotkeys()
    {
        return new Godot.Collections.Array { (int)JoyButton.Back };
    }

    public const string ControllerMappingConsentUnasked = "unasked";
    private const string RetiredControllerMappingConsentVirtualPads = "accepted";
    public const string ControllerMappingConsentDeclined = "declined";
    public const string ControllerMappingConsentSteamInput = "steam_input";

    public int EmulatorCloseHotkeyCount { get; private set; }
    public float EmulatorCloseHoldSeconds { get; private set; }

    // How much data a host sends guests each second for the picture, in kbit/s. 10,000 suits
    // 1080p at 60 fps and fits most home upload speeds; a host on a slow connection lowers it.
    public const int DefaultStreamBitrateKbps = 10000;
    public const int LowestStreamBitrateKbps = 1000;
    public const int HighestStreamBitrateKbps = 50000;
    public int StreamBitrateKbps { get; private set; } = DefaultStreamBitrateKbps;

    // The largest picture a host sends, by height: 720, 1080, 1440 or 2160 (4K). Width follows at 16:9.
    public const int DefaultStreamPictureHeight = 1080;
    public static readonly int[] StreamPictureHeights = { 720, 1080, 1440, 2160 };
    public int StreamPictureHeight { get; private set; } = DefaultStreamPictureHeight;

    // A game window wider than 16:9 is sent as its middle 16:9 when this is on.
    public bool StreamSendsMiddleOfWideGames { get; private set; } = true;

    // Guest: hold picture for a few milliseconds when the connection delivers frames unevenly.
    public bool StreamSmoothsArrival { get; private set; } = true;

    // Host: a game that can play over a LAN runs on every player's PC. Other games are streamed.
    public bool LobbyGamesRunOnEveryPc { get; private set; }

    // Other players on the same server see when this player is online and what they play.
    public bool ShowsStatusToFriends { get; private set; } = true;

    // Tells this RomBox's status apart from the same player's other PCs. Says nothing about the PC.
    public string FriendsDeviceKey { get; private set; } = NewFriendsDeviceKey();

    private bool isFriendsDeviceKeySaved;

    // Called before the key is first used, so the next start finds the same note again.
    public void KeepFriendsDeviceKey()
    {
        if (!isFriendsDeviceKeySaved)
        {
            SaveConfig();
        }
    }

    private static string NewFriendsDeviceKey() => System.Guid.NewGuid().ToString("N")[..8];

    // Guest: show frame rate, ping and delay at the top of the stream.
    public bool StreamShowsDetails { get; private set; } = true;
    public string ControllerMappingConsent { get; private set; }

    // False once the user picks Don't Ask Again on the offer to start RomBox through Steam.
    public bool OfferSteamLaunch { get; private set; } = true;
    public Godot.Collections.Array EmulatorCloseHotkeys { get; private set; }

    public System.Collections.Generic.Dictionary<string, string> PreferredEmulators { get; private set; } = new System.Collections.Generic.Dictionary<string, string>();

    public System.Collections.Generic.Dictionary<string, string> PreferredCores { get; private set; } = new System.Collections.Generic.Dictionary<string, string>();

    public System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<string, string>>> PlatformInputMappings { get; private set; } = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<string, string>>>();

    private AppInstance appInstance;

    private static readonly string[] requiredSubdirectories = new string[]
    {
        "roms",
        "bios",
        "emulators",
        "saves",
        "downloads",
        "install_scripts",
        "tools",
        "assets",
        "assets/covers_3d",
        "assets/covers_2d",
        "assets/marquees",
        "assets/covers_fallback",
        "assets/screenshots",
        "assets/fanart",
        "assets/local",
        "assets/requests"
    };

    private static readonly string[] subdirectoriesHoldingNonProjectFiles = new string[]
    {
        "roms",
        "bios",
        "emulators",
        "saves",
        "downloads",
        "install_scripts",
        "tools",
        "assets/covers_3d",
        "assets/covers_2d",
        "assets/marquees",
        "assets/covers_fallback",
        "assets/screenshots",
        "assets/fanart",
        "assets/local",
        "assets/requests"
    };

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        appInstance.configManager = this;

        DetermineApplicationRootDirectory();
        ControllerMappings.Load(ApplicationRootDirectory);
        EnsureRequiredDirectoriesExist();
        LoadThemes();
        LoadConfiguration();
        CopyBundledInstallScripts();
        InterfaceScale.Apply(GetTree().Root, InterfaceSize);
    }

    public void DetermineApplicationRootDirectory()
    {
        if (OS.HasFeature("editor"))
        {
            ApplicationRootDirectory = ProjectSettings.GlobalizePath("res://");
            ApplicationRootDirectory = ApplicationRootDirectory.Remove(ApplicationRootDirectory.Length - 1);
        }

        else if (OS.HasFeature("android"))
        {
            ApplicationRootDirectory = OS.GetUserDataDir();
        }

        else if (OS.HasFeature("macos"))
        {
            ApplicationRootDirectory = OS.GetDataDir() + "/" + MacOSDataFolderName;
            MoveLegacyMacOSDataFolder();
            DirAccess.MakeDirRecursiveAbsolute(ApplicationRootDirectory);
        }

        else
        {
            ApplicationRootDirectory = OS.GetExecutablePath().GetBaseDir();
        }

        configurationFilePath = ApplicationRootDirectory + "/config.cfg";
        configurationFile = new ConfigFile();
    }

    private const string BundledInstallScriptsDirectory = "res://install_scripts";

    public const string MacOSDataFolderName = AppIdentity.DisplayName;

    // Mac test builds before the rename kept their data under the old app name.
    private void MoveLegacyMacOSDataFolder()
    {
        string legacyDirectory = OS.GetDataDir() + "/" + AppIdentity.LegacyDisplayName;

        if (!DirAccess.DirExistsAbsolute(legacyDirectory) || DirAccess.DirExistsAbsolute(ApplicationRootDirectory))
        {
            return;
        }

        Error moveResult = DirAccess.RenameAbsolute(legacyDirectory, ApplicationRootDirectory);
        GD.Print($"[macOS] moving {legacyDirectory} to {ApplicationRootDirectory}: {moveResult}");
    }

    private static bool InstallScriptsShipInsideThePackage => OS.HasFeature("android") || OS.HasFeature("macos");

    private void CopyBundledInstallScripts()
    {
        if (OS.HasFeature("editor") || !InstallScriptsShipInsideThePackage)
        {
            return;
        }

        string destinationDirectory = ApplicationRootDirectory + "/install_scripts";
        int copiedFileCount;

        if (FileAccess.FileExists(BundledInstallScriptsArchive))
        {
            copiedFileCount = ExtractBundledArchive(BundledInstallScriptsArchive, destinationDirectory);
        }

        else if (DirAccess.DirExistsAbsolute(BundledInstallScriptsDirectory))
        {
            copiedFileCount = CopyBundledDirectory(BundledInstallScriptsDirectory, destinationDirectory);
        }

        else
        {
            GD.PrintErr($"[{OS.GetName()}] this build carries no install scripts.");
            return;
        }

        GD.Print($"[{OS.GetName()}] copied {copiedFileCount} bundled install script files");
    }

    private const string BundledInstallScriptsArchive = "res://bundled/install_scripts.zip";

    private static int ExtractBundledArchive(string archivePath, string destinationDirectory)
    {
        byte[] archiveBytes = FileAccess.GetFileAsBytes(archivePath);
        string destinationRoot = System.IO.Path.GetFullPath(destinationDirectory);
        int extractedFileCount = 0;

        using var archive = new System.IO.Compression.ZipArchive(new System.IO.MemoryStream(archiveBytes), System.IO.Compression.ZipArchiveMode.Read);

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            string destinationPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(destinationRoot, entry.FullName.Replace('\\', '/')));

            if (!destinationPath.StartsWith(destinationRoot + System.IO.Path.DirectorySeparatorChar, System.StringComparison.Ordinal))
            {
                continue;
            }

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destinationPath));
            System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, destinationPath, true);
            extractedFileCount++;
        }

        return extractedFileCount;
    }

    private static int CopyBundledDirectory(string sourceDirectory, string destinationDirectory)
    {
        DirAccess.MakeDirRecursiveAbsolute(destinationDirectory);
        int copiedFileCount = 0;

        foreach (string fileName in DirAccess.GetFilesAt(sourceDirectory))
        {
            byte[] contents = FileAccess.GetFileAsBytes(sourceDirectory + "/" + fileName);
            using var destinationFile = FileAccess.Open(destinationDirectory + "/" + fileName, FileAccess.ModeFlags.Write);

            if (destinationFile != null)
            {
                destinationFile.StoreBuffer(contents);
                copiedFileCount++;
            }
        }

        foreach (string subdirectoryName in DirAccess.GetDirectoriesAt(sourceDirectory))
        {
            copiedFileCount += CopyBundledDirectory(sourceDirectory + "/" + subdirectoryName, destinationDirectory + "/" + subdirectoryName);
        }

        return copiedFileCount;
    }

    private void EnsureRequiredDirectoriesExist()
    {
        foreach (string subdirectoryRelativePath in requiredSubdirectories)
        {
            string fullDirectoryPath = ApplicationRootDirectory + "/" + subdirectoryRelativePath + "/";

            if (!DirAccess.DirExistsAbsolute(fullDirectoryPath))
            {
                DirAccess.MakeDirAbsolute(fullDirectoryPath);
            }
        }

        foreach (string subdirectoryRelativePath in subdirectoriesHoldingNonProjectFiles)
        {
            string godotIgnoreFilePath = ApplicationRootDirectory + "/" + subdirectoryRelativePath + "/.gdignore";

            if (!FileAccess.FileExists(godotIgnoreFilePath))
            {
                using var godotIgnoreFile = FileAccess.Open(godotIgnoreFilePath, FileAccess.ModeFlags.Write);
            }
        }
    }

    private string DeriveDefaultPath(string subdirectory) => $"{ApplicationRootDirectory}/{subdirectory}/";

    private static readonly string[] SharedStorageSubdirectoriesOnAndroid = { "roms", "bios" };

    private string ResolveRelocatablePath(string key, string subdirectory)
    {
        string derivedDefault = DeriveDefaultPath(subdirectory);

        if (OS.HasFeature("android") && System.Array.IndexOf(SharedStorageSubdirectoriesOnAndroid, subdirectory) >= 0)
        {
            derivedDefault = AndroidStorage.GamesRoot + "/" + subdirectory + "/";
            DirAccess.MakeDirRecursiveAbsolute(derivedDefault);
        }

        if (configurationFile.HasSectionKey("Paths", key))
        {
            string storedPath = (string)configurationFile.GetValue("Paths", key, derivedDefault);
            bool storedInPrivateStorage = OS.HasFeature("android") && storedPath.StartsWith(ApplicationRootDirectory, System.StringComparison.Ordinal);
            if (!string.IsNullOrWhiteSpace(storedPath) && !storedInPrivateStorage && DirAccess.DirExistsAbsolute(storedPath))
            {
                return storedPath;
            }
        }
        return derivedDefault;
    }

    private void ResolveAllPaths()
    {
        DownloadsPath = DeriveDefaultPath("downloads");
        InstallScriptsPath = DeriveDefaultPath("install_scripts");
        ToolsPath = DeriveDefaultPath("tools");
        sharedAssetsPath = DeriveDefaultPath("assets");

        RomsPath = ResolveRelocatablePath("RomsPath", "roms");
        BiosPath = ResolveRelocatablePath("BiosPath", "bios");
        EmulatorsPath = ResolveRelocatablePath("EmulatorsPath", "emulators");
        SavesPath = ResolveRelocatablePath("SavesPath", "saves");
    }

    private void WriteRelocatablePathValue(string key, string currentValue, string subdirectory)
    {
        if (currentValue != DeriveDefaultPath(subdirectory))
        {
            configurationFile.SetValue("Paths", key, currentValue);
        }
        else if (configurationFile.HasSectionKey("Paths", key))
        {
            configurationFile.EraseSectionKey("Paths", key);
        }
    }

    private void LoadConfiguration()
    {
        Error loadError = configurationFile.Load(configurationFilePath);

        if (loadError != Error.Ok)
        {
            SetDefaultConfiguration();
            return;
        }

        ResolveAllPaths();
        RomMHost = (string)configurationFile.GetValue("RomM", "Host", "");
        RomMUsername = (string)configurationFile.GetValue("RomM", "Username", "");
        RomMPassword = (string)configurationFile.GetValue("RomM", "Password", "");
        RomMApiKey = (string)configurationFile.GetValue("RomM", "ApiKey", "");
        GameRequestsHost = (string)configurationFile.GetValue("Requests", "Host", "");
        GameRequestsUsername = (string)configurationFile.GetValue("Requests", "Username", "");
        GameRequestsPassword = (string)configurationFile.GetValue("Requests", "Password", "");
        RomMValidLoginLastUsed = (bool)configurationFile.GetValue("RomM", "ValidLoginLastUsed", "");
        RomMDeviceId = (string)configurationFile.GetValue("RomM", "DeviceId", "");
        AskWhoAtStart = (bool)configurationFile.GetValue("Accounts", "AskWhoAtStart", true);
        SteamKeyboard = (bool)configurationFile.GetValue("Input", "SteamKeyboard", true);
        FishUI.DeviceKeyboard.Preferred = SteamKeyboard;
        LoadAccounts();
        PreferDiscreteGpu = (bool)configurationFile.GetValue("Graphics", "PreferDiscreteGpu", true);
        HideGamesWithoutBoxArt = (bool)configurationFile.GetValue("UI", "HideGamesWithoutBoxArt", false);
        ShowAllSystems = (bool)configurationFile.GetValue("UI", "ShowAllSystems", false);
        ShowExperimentalRecomps = (bool)configurationFile.GetValue("UI", "ShowExperimentalRecomps", false);
        AppTheme = (string)configurationFile.GetValue("UI", "AppTheme", DefaultThemeName);
        AppBackground = (string)configurationFile.GetValue("UI", "AppBackground", "Flow");
        AppWallpaper = (string)configurationFile.GetValue("UI", "AppWallpaper", "");
        AppStyle = (string)configurationFile.GetValue("UI", "AppStyle", Appearance.GlassStyle);
        UiSoundsEnabled = (bool)configurationFile.GetValue("UI", "UiSounds", true);
        InterfaceSize = (string)configurationFile.GetValue("UI", "InterfaceSize", "Auto");
        GameListView = (string)configurationFile.GetValue("UI", "GameListView", DefaultGameListView);
        DetailsLayout = (string)configurationFile.GetValue("UI", "DetailsLayout", GameDetailsLayout.Hero);

        EmulatorCloseHotkeyCount = (int)configurationFile.GetValue("Input", "EmulatorCloseHotkeyCount", DefaultEmulatorCloseHotkeyCount);
        var defaultHotkeyButtons = BuildDefaultEmulatorCloseHotkeys();
        EmulatorCloseHotkeys = (Godot.Collections.Array)configurationFile.GetValue("Input", "EmulatorCloseHotkeys", defaultHotkeyButtons);
        EmulatorCloseHoldSeconds = (float)configurationFile.GetValue("Input", "EmulatorCloseHoldSeconds", DefaultEmulatorCloseHoldSeconds);
        StreamBitrateKbps = System.Math.Clamp((int)configurationFile.GetValue("Streaming", "BitrateKbps", DefaultStreamBitrateKbps), LowestStreamBitrateKbps, HighestStreamBitrateKbps);
        int savedPictureHeight = (int)configurationFile.GetValue("Streaming", "PictureHeight", DefaultStreamPictureHeight);
        StreamPictureHeight = System.Array.IndexOf(StreamPictureHeights, savedPictureHeight) >= 0 ? savedPictureHeight : DefaultStreamPictureHeight;
        StreamSendsMiddleOfWideGames = (bool)configurationFile.GetValue("Streaming", "SendsMiddleOfWideGames", true);
        StreamSmoothsArrival = (bool)configurationFile.GetValue("Streaming", "SmoothsArrival", true);
        StreamShowsDetails = (bool)configurationFile.GetValue("Streaming", "ShowsDetails", true);
        LobbyGamesRunOnEveryPc = (bool)configurationFile.GetValue("Streaming", "GamesRunOnEveryPc", false);
        ShowsStatusToFriends = (bool)configurationFile.GetValue("Friends", "ShowsStatus", true);
        isFriendsDeviceKeySaved = configurationFile.HasSectionKey("Friends", "DeviceKey");
        FriendsDeviceKey = (string)configurationFile.GetValue("Friends", "DeviceKey", FriendsDeviceKey);
        ControllerMappingConsent = (string)configurationFile.GetValue("Input", "ControllerMappingConsent", ControllerMappingConsentUnasked);
        OfferSteamLaunch = (bool)configurationFile.GetValue("Steam", "OfferSteamLaunch", true);
        LibrarySource = (string)configurationFile.GetValue("Library", "Source", LibrarySources.RomM);
        LocalLibraryPath = (string)configurationFile.GetValue("Library", "LocalPath", "");
        ScrapeArtwork = (bool)configurationFile.GetValue("Library", "ScrapeArtwork", true);
        ScrapeGameInfo = (bool)configurationFile.GetValue("Library", "ScrapeGameInfo", true);
        SetupComplete = configurationFile.HasSectionKey("Setup", "Complete")
            ? (bool)configurationFile.GetValue("Setup", "Complete", false)
            : !string.IsNullOrEmpty(RomMHost) || RomMValidLoginLastUsed;

        if (System.Array.IndexOf(LibrarySources.All, LibrarySource) < 0)
        {
            LibrarySource = LibrarySources.RomM;
        }

        if (ControllerMappingConsent == RetiredControllerMappingConsentVirtualPads)
        {
            ControllerMappingConsent = ControllerMappingConsentUnasked;
        }
        androidCoresSetUp = new System.Collections.Generic.HashSet<string>(((string)configurationFile.GetValue("Android", "CoresSetUp", "")).Split(',', System.StringSplitOptions.RemoveEmptyEntries));
        androidExitHintsShown = new System.Collections.Generic.HashSet<string>(((string)configurationFile.GetValue("Android", "ExitHintsShown", "")).Split(',', System.StringSplitOptions.RemoveEmptyEntries));
        chosenPortFiles = ReadChosenPortFiles((string)configurationFile.GetValue("Ports", "ChosenFiles", ""));
        refusedBiosFiles = ReadChosenPortFiles((string)configurationFile.GetValue("Ports", "RefusedBiosFiles", ""));
        playWithChoices.Clear();

        if (configurationFile.HasSection("PlayWith"))
        {
            foreach (string gameKey in configurationFile.GetSectionKeys("PlayWith"))
            {
                playWithChoices[gameKey] = (string)configurationFile.GetValue("PlayWith", gameKey, "");
            }
        }

        updatesPutOff.Clear();

        if (configurationFile.HasSection(UpdatesPutOffSection))
        {
            foreach (string key in configurationFile.GetSectionKeys(UpdatesPutOffSection))
            {
                updatesPutOff[key] = (double)configurationFile.GetValue(UpdatesPutOffSection, key);
            }
        }

        if (configurationFile.HasSection("PreferredEmulators"))
        {
            foreach (string key in configurationFile.GetSectionKeys("PreferredEmulators"))
            {
                PreferredEmulators[key] = (string)configurationFile.GetValue("PreferredEmulators", key);
            }
        }

        if (configurationFile.HasSection("PreferredCores"))
        {
            foreach (string key in configurationFile.GetSectionKeys("PreferredCores"))
            {
                PreferredCores[key] = (string)configurationFile.GetValue("PreferredCores", key);
            }
        }

        if (configurationFile.HasSection("PlatformInputMappings"))
        {
            foreach (string systemSlug in configurationFile.GetSectionKeys("PlatformInputMappings"))
            {
                var mappingsForSystem = (Godot.Collections.Dictionary)configurationFile.GetValue("PlatformInputMappings", systemSlug);
                var dict = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<string, string>>();
                foreach (var playerKey in mappingsForSystem.Keys)
                {
                    if (int.TryParse(playerKey.ToString(), out int playerIndex))
                    {
                        var playerMappings = (Godot.Collections.Dictionary)mappingsForSystem[playerKey];
                        var playerDict = new System.Collections.Generic.Dictionary<string, string>();
                        foreach (var key in playerMappings.Keys)
                        {
                            playerDict[key.ToString()] = playerMappings[key].ToString();
                        }
                        dict[playerIndex] = playerDict;
                    }
                }
                PlatformInputMappings[systemSlug] = dict;
            }
        }

        ApplyInputMap();
    }

    private void SetDefaultConfiguration()
    {
        ResolveAllPaths();
        RomMHost = "";
        RomMUsername = "";
        RomMPassword = "";
        RomMApiKey = "";
        RomMValidLoginLastUsed = false;
        HideGamesWithoutBoxArt = false;
        ShowAllSystems = false;
        ShowExperimentalRecomps = false;
        AppTheme = DefaultThemeName;
        AppBackground = "Flow";
        AppWallpaper = "";
        AppStyle = Appearance.GlassStyle;
        UiSoundsEnabled = true;
        InterfaceSize = "Auto";
        GameListView = DefaultGameListView;
        DetailsLayout = GameDetailsLayout.Hero;

        EmulatorCloseHotkeyCount = DefaultEmulatorCloseHotkeyCount;
        EmulatorCloseHotkeys = BuildDefaultEmulatorCloseHotkeys();
        EmulatorCloseHoldSeconds = DefaultEmulatorCloseHoldSeconds;
        StreamBitrateKbps = DefaultStreamBitrateKbps;
        StreamPictureHeight = DefaultStreamPictureHeight;
        StreamSendsMiddleOfWideGames = true;
        StreamSmoothsArrival = true;
        StreamShowsDetails = true;
        LobbyGamesRunOnEveryPc = false;
        ShowsStatusToFriends = true;
        ControllerMappingConsent = ControllerMappingConsentUnasked;
        OfferSteamLaunch = true;
        LibrarySource = LibrarySources.RomM;
        LocalLibraryPath = "";
        ScrapeArtwork = true;
        ScrapeGameInfo = true;
        SetupComplete = false;

        WriteAllConfigurationValues();
        configurationFile.Save(configurationFilePath);
        ApplyInputMap();
    }

    private void WriteAllConfigurationValues()
    {
        WriteRelocatablePathValue("RomsPath", RomsPath, "roms");
        WriteRelocatablePathValue("BiosPath", BiosPath, "bios");
        WriteRelocatablePathValue("EmulatorsPath", EmulatorsPath, "emulators");
        WriteRelocatablePathValue("SavesPath", SavesPath, "saves");
        foreach (string deprecatedPathKey in new[] { "DownloadsPath", "InstallScriptsPath", "ToolsPath", "AssetsPath" })
        {
            if (configurationFile.HasSectionKey("Paths", deprecatedPathKey))
            {
                configurationFile.EraseSectionKey("Paths", deprecatedPathKey);
            }
        }
        configurationFile.SetValue("RomM", "Host", RomMHost);
        configurationFile.SetValue("RomM", "Username", RomMUsername);
        configurationFile.SetValue("RomM", "Password", RomMPassword);
        configurationFile.SetValue("RomM", "ApiKey", RomMApiKey);
        configurationFile.SetValue("Requests", "Host", GameRequestsHost ?? "");
        configurationFile.SetValue("Requests", "Username", GameRequestsUsername ?? "");
        configurationFile.SetValue("Requests", "Password", GameRequestsPassword ?? "");
        configurationFile.SetValue("RomM", "ValidLoginLastUsed", RomMValidLoginLastUsed);
        configurationFile.SetValue("RomM", "DeviceId", RomMDeviceId ?? "");
        configurationFile.SetValue("Accounts", "List", System.Text.Json.JsonSerializer.Serialize(accounts));
        configurationFile.SetValue("Accounts", "AskWhoAtStart", AskWhoAtStart);
        configurationFile.SetValue("Input", "SteamKeyboard", SteamKeyboard);
        configurationFile.SetValue("Graphics", "PreferDiscreteGpu", PreferDiscreteGpu);
        configurationFile.SetValue("UI", "HideGamesWithoutBoxArt", HideGamesWithoutBoxArt);
        configurationFile.SetValue("UI", "ShowAllSystems", ShowAllSystems);
        configurationFile.SetValue("UI", "ShowExperimentalRecomps", ShowExperimentalRecomps);
        configurationFile.SetValue("UI", "AppTheme", AppTheme);
        configurationFile.SetValue("UI", "AppBackground", AppBackground);
        configurationFile.SetValue("UI", "AppWallpaper", AppWallpaper);
        configurationFile.SetValue("UI", "AppStyle", AppStyle);
        configurationFile.SetValue("UI", "UiSounds", UiSoundsEnabled);
        // RomBox had a test builds switch until 1.5.0. Every update is a full release now.
        if (configurationFile.HasSection("Updates"))
        {
            configurationFile.EraseSection("Updates");
        }
        configurationFile.SetValue("UI", "InterfaceSize", InterfaceSize);
        configurationFile.SetValue("UI", "GameListView", GameListView);
        configurationFile.SetValue("UI", "DetailsLayout", DetailsLayout);
        configurationFile.SetValue("Android", "CoresSetUp", string.Join(",", androidCoresSetUp));
        configurationFile.SetValue("Ports", "ChosenFiles", System.Text.Json.JsonSerializer.Serialize(chosenPortFiles));
        configurationFile.SetValue("Ports", "RefusedBiosFiles", System.Text.Json.JsonSerializer.Serialize(refusedBiosFiles));
        configurationFile.SetValue("Android", "ExitHintsShown", string.Join(",", androidExitHintsShown));

        if (configurationFile.HasSection("PlayWith"))
        {
            configurationFile.EraseSection("PlayWith");
        }

        foreach (var playWithChoice in playWithChoices)
        {
            configurationFile.SetValue("PlayWith", playWithChoice.Key, playWithChoice.Value);
        }

        configurationFile.SetValue("Input", "EmulatorCloseHotkeyCount", EmulatorCloseHotkeyCount);
        configurationFile.SetValue("Input", "EmulatorCloseHotkeys", EmulatorCloseHotkeys);
        configurationFile.SetValue("Input", "EmulatorCloseHoldSeconds", EmulatorCloseHoldSeconds);
        configurationFile.SetValue("Streaming", "BitrateKbps", StreamBitrateKbps);
        configurationFile.SetValue("Streaming", "PictureHeight", StreamPictureHeight);
        configurationFile.SetValue("Streaming", "SendsMiddleOfWideGames", StreamSendsMiddleOfWideGames);
        configurationFile.SetValue("Streaming", "SmoothsArrival", StreamSmoothsArrival);
        configurationFile.SetValue("Streaming", "ShowsDetails", StreamShowsDetails);
        configurationFile.SetValue("Streaming", "GamesRunOnEveryPc", LobbyGamesRunOnEveryPc);
        configurationFile.SetValue("Friends", "ShowsStatus", ShowsStatusToFriends);
        configurationFile.SetValue("Friends", "DeviceKey", FriendsDeviceKey);
        isFriendsDeviceKeySaved = true;
        configurationFile.SetValue("Input", "ControllerMappingConsent", ControllerMappingConsent ?? ControllerMappingConsentUnasked);
        configurationFile.SetValue("Steam", "OfferSteamLaunch", OfferSteamLaunch);
        configurationFile.SetValue("Library", "Source", LibrarySource);
        configurationFile.SetValue("Library", "LocalPath", LocalLibraryPath ?? "");
        configurationFile.SetValue("Library", "ScrapeArtwork", ScrapeArtwork);
        configurationFile.SetValue("Library", "ScrapeGameInfo", ScrapeGameInfo);
        configurationFile.SetValue("Setup", "Complete", SetupComplete);

        foreach (var putOff in updatesPutOff)
        {
            configurationFile.SetValue(UpdatesPutOffSection, putOff.Key, putOff.Value);
        }

        if (PreferredEmulators != null)
        {
            foreach (var kvp in PreferredEmulators)
            {
                configurationFile.SetValue("PreferredEmulators", kvp.Key, kvp.Value);
            }
        }

        if (PreferredCores != null)
        {
            foreach (var kvp in PreferredCores)
            {
                configurationFile.SetValue("PreferredCores", kvp.Key, kvp.Value);
            }
        }

        if (PlatformInputMappings != null)
        {
            foreach (var kvp in PlatformInputMappings)
            {
                var godotDict = new Godot.Collections.Dictionary();
                foreach (var playerMapping in kvp.Value)
                {
                    var playerGodotDict = new Godot.Collections.Dictionary();
                    foreach (var mapping in playerMapping.Value)
                    {
                        playerGodotDict[mapping.Key] = mapping.Value;
                    }
                    godotDict[playerMapping.Key] = playerGodotDict;
                }
                configurationFile.SetValue("PlatformInputMappings", kvp.Key, godotDict);
            }
        }
    }

    public void SaveConfig()
    {
        WriteAllConfigurationValues();
        configurationFile.Save(configurationFilePath);
        ApplyInputMap();
    }

    public void SaveValidLoginLastUsed(bool isValidLogin)
    {
        RomMValidLoginLastUsed = isValidLogin;
        SaveConfig();
    }

    public void SaveRomMCredentials(string host, string username, string password, string apiKey)
    {
        // Another user's device id and request account stay with that user.
        var inUse = new Account { Host = RomMHost, Username = RomMUsername, ApiKey = RomMApiKey };

        if (!inUse.Is(host, username, apiKey))
        {
            RememberCurrentAccount();
            Account known = accounts.Find(account => account.Is(host, username, apiKey));
            RomMDeviceId = known?.DeviceId ?? "";
            GameRequestsHost = known?.RequestsHost ?? GameRequestsHost;
            GameRequestsUsername = known?.RequestsUsername ?? "";
            GameRequestsPassword = known?.RequestsPassword ?? "";
        }

        RomMHost = host;
        RomMUsername = username;
        RomMPassword = password;
        RomMApiKey = apiKey;
        RomMValidLoginLastUsed = true;
        RememberCurrentAccount();
        SaveConfig();
    }

    public void SaveGameRequestsAccount(string host, string username, string password)
    {
        GameRequestsHost = host?.Trim() ?? "";
        GameRequestsUsername = username?.Trim() ?? "";
        GameRequestsPassword = password ?? "";
        RememberCurrentAccount();
        SaveConfig();
    }

    public void SaveGameListSettings(bool shouldHideGamesWithoutBoxArt, bool showAllSystems)
    {
        HideGamesWithoutBoxArt = shouldHideGamesWithoutBoxArt;
        ShowAllSystems = showAllSystems;
        SaveConfig();
    }

    public void SaveShowExperimentalRecomps(bool showExperimentalRecomps)
    {
        ShowExperimentalRecomps = showExperimentalRecomps;
        SaveConfig();
    }

    public void SavePreferDiscreteGpu(bool shouldPreferDiscreteGpu)
    {
        PreferDiscreteGpu = shouldPreferDiscreteGpu;
        SaveConfig();
    }

    public void SaveAppTheme(string themeName)
    {
        AppTheme = themeName;
        SaveConfig();
    }

    public void SaveAppBackground(string backgroundStyle)
    {
        AppBackground = backgroundStyle;
        SaveConfig();
    }

    public void SaveAppWallpaper(string picturePath)
    {
        AppWallpaper = picturePath;
        SaveConfig();
    }

    public void SaveAppStyle(string style)
    {
        AppStyle = style;
        SaveConfig();
    }

    public void SaveUiSoundsEnabled(bool enabled)
    {
        UiSoundsEnabled = enabled;
        SaveConfig();
    }

    public void SaveStreamBitrateKbps(int kbps)
    {
        StreamBitrateKbps = System.Math.Clamp(kbps, LowestStreamBitrateKbps, HighestStreamBitrateKbps);
        SaveConfig();
    }

    public void SaveStreamPictureHeight(int height)
    {
        StreamPictureHeight = height;
        SaveConfig();
    }

    public void SaveStreamSendsMiddleOfWideGames(bool enabled)
    {
        StreamSendsMiddleOfWideGames = enabled;
        SaveConfig();
    }

    public void SaveStreamSmoothsArrival(bool enabled)
    {
        StreamSmoothsArrival = enabled;
        SaveConfig();
    }

    public void SaveLobbyGamesRunOnEveryPc(bool enabled)
    {
        LobbyGamesRunOnEveryPc = enabled;
        SaveConfig();
    }

    public void SaveShowsStatusToFriends(bool enabled)
    {
        ShowsStatusToFriends = enabled;
        SaveConfig();
    }

    public void SaveStreamShowsDetails(bool enabled)
    {
        StreamShowsDetails = enabled;
        SaveConfig();
    }

    // What a host sends, as chosen in Session Settings.
    public StreamEncoderSettings BuildStreamEncoderSettings()
    {
        return new StreamEncoderSettings
        {
            BitrateKbps = StreamBitrateKbps,
            MaximumHeight = StreamPictureHeight,
            MaximumWidth = StreamPictureHeight * 16 / 9,
            WidestAspect = StreamSendsMiddleOfWideGames ? 16.0 / 9.0 : 0
        };
    }

    private System.Collections.Generic.HashSet<string> androidCoresSetUp = new System.Collections.Generic.HashSet<string>();

    public bool IsAndroidCoreSetUp(string coreName)
    {
        return androidCoresSetUp.Contains(coreName);
    }

    public void ClearAndroidCoresSetUp()
    {
        if (androidCoresSetUp.Count > 0)
        {
            androidCoresSetUp.Clear();
            SaveConfig();
        }
    }

    public void SaveAndroidCoreSetUp(string coreName)
    {
        if (androidCoresSetUp.Add(coreName))
        {
            SaveConfig();
        }
    }

    public void ForgetAndroidCoreSetUp(string coreName)
    {
        if (androidCoresSetUp.Remove(coreName))
        {
            SaveConfig();
        }
    }

    // What Play starts for a game that has a recomp installed: "emulator", or "recomp:" and the
    // recomp's id. Kept per game id.
    private readonly System.Collections.Generic.Dictionary<string, string> playWithChoices = new System.Collections.Generic.Dictionary<string, string>();

    public const string PlayWithEmulator = "emulator";
    public const string PlayWithRecompPrefix = "recomp:";

    private const string UpdatesPutOffSection = "UpdatesPutOff";
    private const double UpdateQuestionPauseDays = 7;
    private readonly System.Collections.Generic.Dictionary<string, double> updatesPutOff = new System.Collections.Generic.Dictionary<string, double>();

    // Play asks about an update of the same emulator or recomp once a week at most. Some emulators
    // have a new build every day.
    public bool MayAskAboutUpdate(string name)
    {
        return !updatesPutOff.TryGetValue(name, out double putOffAt) || Time.GetUnixTimeFromSystem() - putOffAt > UpdateQuestionPauseDays * 86400 || putOffAt > Time.GetUnixTimeFromSystem();
    }

    public void PutOffUpdate(string name)
    {
        updatesPutOff[name] = Time.GetUnixTimeFromSystem();
        SaveConfig();
    }

    public string GetPlayWithChoice(int gameId)
    {
        return playWithChoices.TryGetValue(gameId.ToString(), out string choice) && !string.IsNullOrEmpty(choice) ? choice : null;
    }

    public void SavePlayWithChoice(int gameId, string choice)
    {
        string gameKey = gameId.ToString();

        if (string.IsNullOrEmpty(choice))
        {
            if (playWithChoices.Remove(gameKey))
            {
                SaveConfig();
            }

            return;
        }

        if (!playWithChoices.TryGetValue(gameKey, out string current) || current != choice)
        {
            playWithChoices[gameKey] = choice;
            SaveConfig();
        }
    }

    // Files of the player's own that ports asked for, by port and input. Only where they are is kept.
    // Replaced as a whole on every change, because a setup's output is read on other threads.
    private System.Collections.Generic.Dictionary<string, string> chosenPortFiles = new System.Collections.Generic.Dictionary<string, string>();

    private static System.Collections.Generic.Dictionary<string, string> ReadChosenPortFiles(string text)
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, string>>(text) ?? new System.Collections.Generic.Dictionary<string, string>();
        }

        catch (System.Text.Json.JsonException)
        {
            return new System.Collections.Generic.Dictionary<string, string>();
        }
    }

    // The file the player chose for this port, or null when there is none or it is gone.
    public string ChosenPortFile(string portId, string inputId)
    {
        return chosenPortFiles.TryGetValue($"{portId}/{inputId}", out string path) && System.IO.File.Exists(path) ? path : null;
    }

    // Null forgets the file.
    public void SaveChosenPortFile(string portId, string inputId, string path)
    {
        var changed = new System.Collections.Generic.Dictionary<string, string>(chosenPortFiles);

        if (path == null)
        {
            changed.Remove($"{portId}/{inputId}");
        }

        else
        {
            changed[$"{portId}/{inputId}"] = path;
        }

        chosenPortFiles = changed;
        SaveConfig();
    }

    // Files in the BIOS folder that a port's setup refused, by port and input, as they were then. A
    // file the player has replaced since gets another try.
    private System.Collections.Generic.Dictionary<string, string> refusedBiosFiles = new System.Collections.Generic.Dictionary<string, string>();

    // BIOS folder files given to ports in this run, for keeping them out of the logs.
    private System.Collections.Generic.HashSet<string> usedBiosFiles = new System.Collections.Generic.HashSet<string>();

    // The full path of a file inside the BIOS folder, there or not. Null for a place outside it.
    public string PathInBiosFolder(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return null;
        }

        string folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(BiosPath)) + System.IO.Path.DirectorySeparatorChar;
        string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, relativePath));
        return path.StartsWith(folder, System.StringComparison.Ordinal) ? path : null;
    }

    // The file a port uses for one of its inputs: the one the player chose for it, or the one in the
    // BIOS folder. Null when the player has to be asked.
    public string PortFile(string portId, string inputId, string biosFile)
    {
        if (ChosenPortFile(portId, inputId) is string chosen)
        {
            return chosen;
        }

        string path = PathInBiosFolder(biosFile);

        if (path == null || !System.IO.File.Exists(path) || (refusedBiosFiles.TryGetValue($"{portId}/{inputId}", out string refused) && refused == StampOf(path)))
        {
            return null;
        }

        if (!usedBiosFiles.Contains(path))
        {
            usedBiosFiles = new System.Collections.Generic.HashSet<string>(usedBiosFiles) { path };
        }

        return path;
    }

    // The port's setup had no use for the file, so the next Play asks for another.
    public void RefusePortFile(string portId, string inputId, string biosFile)
    {
        if (ChosenPortFile(portId, inputId) == null && PortFile(portId, inputId, biosFile) is string path)
        {
            refusedBiosFiles = new System.Collections.Generic.Dictionary<string, string>(refusedBiosFiles) { [$"{portId}/{inputId}"] = StampOf(path) };
        }

        SaveChosenPortFile(portId, inputId, null);
    }

    private static string StampOf(string path)
    {
        var file = new System.IO.FileInfo(path);
        return $"{file.Length} {file.LastWriteTimeUtc.Ticks}";
    }

    // Takes the places of the chosen files out of a text for a log or report.
    public string WithoutChosenPortFiles(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        foreach (string path in System.Linq.Enumerable.Concat(chosenPortFiles.Values, usedBiosFiles))
        {
            string windowsPath = System.OperatingSystem.IsWindows() ? path.Replace('/', '\\') : ProtonRunner.ToWindowsPath(path);

            foreach (string form in new[] { path, windowsPath, windowsPath.Replace("\\", "\\\\"), windowsPath.Replace('\\', '/') })
            {
                text = text.Replace(form, "<chosen file>", System.StringComparison.OrdinalIgnoreCase);
            }
        }

        return text;
    }

    private System.Collections.Generic.HashSet<string> androidExitHintsShown = new System.Collections.Generic.HashSet<string>();

    public bool HasShownAndroidExitHint(string emulatorName)
    {
        return androidExitHintsShown.Contains(emulatorName);
    }

    public void SaveAndroidExitHintShown(string emulatorName)
    {
        if (androidExitHintsShown.Add(emulatorName))
        {
            SaveConfig();
        }
    }

    public void SaveDetailsLayout(string detailsLayout)
    {
        DetailsLayout = detailsLayout;
        SaveConfig();
    }

    public void SaveGameListView(string gameListView)
    {
        GameListView = gameListView;
        SaveConfig();
    }

    public void SaveInterfaceSize(string interfaceSize)
    {
        InterfaceSize = interfaceSize;
        SaveConfig();
    }

    public void SaveInputSettings(int hotkeyCount, Godot.Collections.Array hotkeyButtons)
    {
        EmulatorCloseHotkeyCount = hotkeyCount;
        EmulatorCloseHotkeys = hotkeyButtons;
        SaveConfig();
    }

    public void SaveEmulatorCloseHoldSeconds(float holdSeconds)
    {
        EmulatorCloseHoldSeconds = holdSeconds;
        SaveConfig();
    }

    public void SaveControllerMappingConsent(string consent)
    {
        ControllerMappingConsent = consent;
        SaveConfig();
    }

    public void SaveOfferSteamLaunch(bool offer)
    {
        OfferSteamLaunch = offer;
        SaveConfig();
    }

    public void SaveLibrarySource(string source, string localPath)
    {
        LibrarySource = source;
        LocalLibraryPath = localPath ?? "";
        SaveConfig();
    }

    public void SaveScrapeArtwork(bool enabled)
    {
        ScrapeArtwork = enabled;
        SaveConfig();
    }

    public void SaveScrapeGameInfo(bool enabled)
    {
        ScrapeGameInfo = enabled;
        SaveConfig();
    }

    public void SaveSetupComplete(bool complete)
    {
        SetupComplete = complete;
        SaveConfig();
    }


    public void ApplyInputMap()
    {
        for (int actionIndex = 1; actionIndex <= 10; actionIndex++)
        {
            if (InputMap.HasAction($"CloseKey{actionIndex}"))
            {
                InputMap.EraseAction($"CloseKey{actionIndex}");
            }
        }

        for (int hotkeyIndex = 0; hotkeyIndex < EmulatorCloseHotkeyCount; hotkeyIndex++)
        {
            string inputActionName = $"CloseKey{hotkeyIndex + 1}";
            InputMap.AddAction(inputActionName);
            var joypadButtonEvent = new InputEventJoypadButton();

            if (hotkeyIndex < EmulatorCloseHotkeys.Count)
            {
                joypadButtonEvent.ButtonIndex = (JoyButton)EmulatorCloseHotkeys[hotkeyIndex].AsInt32();
            }

            else
            {
                joypadButtonEvent.ButtonIndex = JoyButton.Invalid;
            }

            InputMap.ActionAddEvent(inputActionName, joypadButtonEvent);
        }
    }

    public void SavePreferredEmulator(string systemSlug, string emulatorSlug)
    {
        PreferredEmulators[systemSlug] = emulatorSlug;
        SaveConfig();
    }

    public void SavePreferredCore(string systemSlug, string coreName)
    {
        PreferredCores[systemSlug] = coreName;
        SaveConfig();
    }

    public void SavePlatformInputMapping(string systemSlug, int playerIndex, string platformButton, string standardSdlInput)
    {
        if (!PlatformInputMappings.ContainsKey(systemSlug))
        {
            PlatformInputMappings[systemSlug] = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<string, string>>();
        }
        if (!PlatformInputMappings[systemSlug].ContainsKey(playerIndex))
        {
            PlatformInputMappings[systemSlug][playerIndex] = new System.Collections.Generic.Dictionary<string, string>();
        }
        PlatformInputMappings[systemSlug][playerIndex][platformButton] = standardSdlInput;
        SaveConfig();
    }
}
