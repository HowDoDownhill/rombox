using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public class MainSceneSettingsHandler
{
    private MainScene mainScene;
    private AppInstance appInstance;
    private static readonly char[] GodotReservedNodeNameCharacters = new[] { '/', ':', '@', '"', '%', '.', '$' };
    private static readonly PackedScene settingsListEntryScene = GD.Load<PackedScene>("res://scenes/settings_list/settings_list_entry.tscn");
    private static readonly PackedScene settingsSectionNavEntryScene = GD.Load<PackedScene>("res://scenes/settings_list/settings_section_nav_entry.tscn");

    public MainSceneSettingsHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
    }

    // Each settings row has a margin of 5 of its own, which is the rest of the room its raised selection needs.
    private const int RowRoom = Ui.SelectionRoom - 5;

    public Control SectionsTree => mainScene.settingsSectionsTree;

    public Control OptionsContainer => mainScene.sectionOptionsContainer;

    public void ToggleSettingsMenu()
    {
        mainScene.SectionHandler.ToggleSettings();
    }

    // The settings page to land on the next time the settings screen takes focus.
    private string sectionToFocusOnOpen;

    public void FocusFirstSettingsEntry()
    {
        string sectionName = sectionToFocusOnOpen;
        sectionToFocusOnOpen = null;

        if (sectionName != null && FocusNavEntry(sectionName))
        {
            ShowSelectedSection();
            return;
        }

        CycleFocusInContainer(mainScene.settingsSectionsTree, 0);
        ShowSelectedSection();
    }

    // The list scrolls to its selected entry before it has its size. With a large interface size it
    // then stands past the entry, so it scrolls again once everything is in place.
    private async void ShowSelectedSection()
    {
        await mainScene.ToSignal(mainScene.GetTree(), SceneTree.SignalName.ProcessFrame);
        await mainScene.ToSignal(mainScene.GetTree(), SceneTree.SignalName.ProcessFrame);

        Control selected = mainScene.GetViewport().GuiGetFocusOwner();

        if (selected != null && mainScene.settingsSectionsTree.IsAncestorOf(selected)
            && mainScene.settingsSectionsTree.GetParent()?.GetParent() is ScrollContainer scroll)
        {
            scroll.EnsureControlVisible(selected);
        }
    }

    // Opens the settings screen on one page, such as a system's.
    public void OpenSettingsSection(string sectionName)
    {
        if (mainScene.SectionHandler.CurrentSection == MainSceneSectionHandler.Section.Settings)
        {
            FocusNavEntry(sectionName);
            return;
        }

        sectionToFocusOnOpen = sectionName;
        mainScene.SectionHandler.ShowSection(MainSceneSectionHandler.Section.Settings);
    }

    // Focusing a page's entry in the list on the left also shows the page.
    private bool FocusNavEntry(string sectionName)
    {
        if (mainScene.settingsSectionsTree == null)
        {
            return false;
        }

        foreach (Node child in mainScene.settingsSectionsTree.GetChildren())
        {
            if (child is SettingsSectionNavEntry navEntry && navEntry.SectionName == sectionName)
            {
                navEntry.GrabFocus();
                return true;
            }
        }

        return false;
    }

    public void SetupSettingsTree()
    {
        if (mainScene.settingsSectionsTree == null)
        {
            return;
        }

        foreach (Node child in mainScene.settingsSectionsTree.GetChildren())
        {
            mainScene.settingsSectionsTree.RemoveChild(child);
            child.QueueFree();
        }

        if (mainScene.sectionOptionsContainer != null)
        {
            foreach (Node child in mainScene.sectionOptionsContainer.GetChildren())
            {
                mainScene.sectionOptionsContainer.RemoveChild(child);
                child.QueueFree();
            }
        }

        AddNavEntry("General Settings", GenerateGeneralSettingsForm);
        AddNavEntry("Game List Settings", GenerateGameListSettingsForm);
        AddNavEntry("Input Settings", GenerateInputSettingsForm);
        AddNavEntry(SessionSettingsSectionName, GenerateSessionSettingsForm);
        AddNavEntry(GameRequestsSectionName, GenerateGameRequestsSettingsForm);

        AddNavHeader("Platform Settings");

        if (mainScene.GameListHandler.gameSystems != null)
        {
            foreach (var system in mainScene.GameListHandler.gameSystems)
            {
                AddNavEntry(system.Name, () => GeneratePlatformSettingsForm(system));
            }
        }

        var visibleForm = GetVisibleSettingsForm();
        if (visibleForm == null && mainScene.sectionOptionsContainer?.GetChildCount() > 0)
        {
            if (mainScene.sectionOptionsContainer.GetChild(0) is Control c)
            {
                c.Visible = true;
            }
        }
    }

    private void AddNavHeader(string headerName)
    {
        var label = new Label();
        label.Text = headerName;
        label.ThemeTypeVariation = "CaptionLabel";

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_top", 20);
        margin.AddThemeConstantOverride("margin_bottom", 5);
        margin.AddThemeConstantOverride("margin_left", 5);
        margin.AddChild(label);

        mainScene.settingsSectionsTree.AddChild(margin);
    }

    private void AddNavEntry(string sectionName, Action generateFormAction)
    {
        if (generateFormAction != null) generateFormAction();

        var entry = settingsSectionNavEntryScene.Instantiate<SettingsSectionNavEntry>();
        entry.Setup(sectionName);
        entry.EntrySelected += OnSettingsTreeItemSelected;
        mainScene.settingsSectionsTree.AddChild(entry);
    }

    public Control GetVisibleSettingsForm()
    {
        if (mainScene.sectionOptionsContainer == null)
        {
            return null;
        }

        foreach (Node child in mainScene.sectionOptionsContainer.GetChildren())
        {
            if (child is Control c && c.Visible)
            {
                return c;
            }
        }

        return null;
    }

    public Control FindFirstFocusable(Node node)
    {
        return FocusCycler.FindFirstFocusable(node);
    }

    public void CycleFocusedOption(int direction)
    {
        var focusOwner = mainScene.GetViewport().GuiGetFocusOwner();

        if (focusOwner == null)
        {
            return;
        }

        if (focusOwner is OptionButton optBtn)
        {
            if (optBtn.ItemCount == 0)
            {
                return;
            }

            int newIdx = optBtn.Selected + direction;

            if (newIdx < 0)
            {
                newIdx = optBtn.ItemCount - 1;
            }

            if (newIdx >= optBtn.ItemCount)
            {
                newIdx = 0;
            }

            optBtn.Select(newIdx);
            optBtn.EmitSignal(OptionButton.SignalName.ItemSelected, newIdx);
        }
        else if (focusOwner is BaseButton btn && btn.ToggleMode)
        {
            bool toggled = !btn.ButtonPressed;

            if (direction == 1 && !btn.ButtonPressed)
            {
                toggled = true;
            }
            else if (direction == -1 && btn.ButtonPressed)
            {
                toggled = false;
            }
            else
            {
                return;
            }

            btn.ButtonPressed = toggled;
            btn.EmitSignal(BaseButton.SignalName.Toggled, btn.ButtonPressed);
        }
        else
        {
            SpinBox spinBox = focusOwner as SpinBox ?? focusOwner.GetParent() as SpinBox;
            if (spinBox != null)
            {
                double step = spinBox.Step > 0 ? spinBox.Step : 1;
                double newValue = spinBox.Value + (direction * step);

                if (newValue < spinBox.MinValue)
                {
                    newValue = spinBox.MaxValue;
                }

                if (newValue > spinBox.MaxValue)
                {
                    newValue = spinBox.MinValue;
                }

                spinBox.Value = newValue;
            }
        }
    }

    public void CycleFocusInContainer(Control container, int direction)
    {
        FocusCycler.Cycle(container, direction);
    }

    private const string GameRequestsSectionName = "Game Requests";

    // Where players ask for games the library doesn't have. Each player signs in with their own
    // account on the request server (GG Requestz). Left empty, the address comes from the RomM
    // server and the login is the RomM one. Anything typed here is used as typed.
    private async void GenerateGameRequestsSettingsForm()
    {
        if (mainScene.sectionOptionsContainer == null)
        {
            return;
        }

        string nodeName = BuildSectionNodeName(GameRequestsSectionName);

        if (mainScene.sectionOptionsContainer.HasNode(nodeName))
        {
            return;
        }

        var formContainer = new MarginContainer { Name = nodeName, Visible = false, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var scrollContainer = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };
        formContainer.AddChild(scrollContainer);
        var vbox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scrollContainer.AddChild(Ui.Pad(vbox, RowRoom, RowRoom, RowRoom, RowRoom));
        mainScene.sectionOptionsContainer.AddChild(formContainer);

        var config = appInstance.configManager;
        bool hasRomMLogin = GameRequestsClient.HasRomMLogin(config);
        LineEdit hostField = AddGameRequestsTextRow(vbox, "Request Server", config.GameRequestsHost, GameRequestsHostPlaceholder(config), false);
        LineEdit usernameField = AddGameRequestsTextRow(vbox, "Username", config.GameRequestsUsername, hasRomMLogin ? "Your RomM username" : "", false);
        LineEdit passwordField = AddGameRequestsTextRow(vbox, "Password", config.GameRequestsPassword, hasRomMLogin ? "Your RomM password" : "", true);

        var statusRow = new HBoxContainer();
        statusRow.AddThemeConstantOverride("separation", 16);
        var statusLabel = new Label
        {
            Text = GameRequestsClient.IsConfigured(config) ? "Set up. Request a Game is in the menu." : "Not set up.",
            ThemeTypeVariation = "MutedLabel",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        statusRow.AddChild(statusLabel);

        var signInButton = new Button { Text = "Save and Sign In", ThemeTypeVariation = "ListButton" };
        signInButton.Pressed += async () =>
        {
            config.SaveGameRequestsAccount(hostField.Text, usernameField.Text, passwordField.Text);
            statusLabel.Text = "Signing in...";
            await GameRequestsClient.DiscoverAsync(config, askAgain: true);

            if (!GodotObject.IsInstanceValid(statusLabel))
            {
                return;
            }

            hostField.PlaceholderText = GameRequestsHostPlaceholder(config);
            GameRequestsClient client = GameRequestsClient.FromConfig(config);

            if (client == null)
            {
                statusLabel.Text = DescribeMissingGameRequestsSetup(config);
                return;
            }

            var (signedIn, message) = await client.SignInAsync();

            if (GodotObject.IsInstanceValid(statusLabel))
            {
                statusLabel.Text = signedIn ? message + " Request a Game is in the menu." : message;
            }
        };
        statusRow.AddChild(signInButton);

        var statusEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        statusEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(statusRow);
        vbox.AddChild(statusEntry);

        // The RomM server may still be answering. The address and the status fill in when it has.
        await GameRequestsClient.DiscoverAsync(config);

        if (GodotObject.IsInstanceValid(statusLabel) && statusLabel.Text == "Not set up.")
        {
            hostField.PlaceholderText = GameRequestsHostPlaceholder(config);
            statusLabel.Text = GameRequestsClient.IsConfigured(config) ? "Set up. Request a Game is in the menu." : "Not set up.";
        }
    }

    // The empty address box shows the address GillCube uses for it.
    private static string GameRequestsHostPlaceholder(ConfigManager config)
    {
        if (config.LibrarySource != LibrarySources.RomM)
        {
            return "192.168.1.20:3000";
        }

        string discovered = GameRequestsClient.DiscoveredHostFor(config);
        return discovered.Length > 0 ? discovered : "From your RomM server";
    }

    // Says which part of the setup is still missing, in the order a player would fix it.
    private static string DescribeMissingGameRequestsSetup(ConfigManager config)
    {
        if (string.IsNullOrEmpty(GameRequestsClient.HostFor(config)))
        {
            return config.LibrarySource == LibrarySources.RomM
                ? "Your RomM server didn't give a request server address. Type one in above."
                : "Game requests are off.";
        }

        return "Type in your username and password for the request server.";
    }

    private LineEdit AddGameRequestsTextRow(VBoxContainer vbox, string labelText, string value, string placeholder, bool secret)
    {
        var row = new HBoxContainer();
        var label = new Label { Text = labelText, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(label);

        var field = new LineEdit
        {
            Text = value ?? "",
            PlaceholderText = placeholder,
            Secret = secret,
            CustomMinimumSize = new Vector2(320, 0)
        };
        row.AddChild(field);

        var entry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(row);
        vbox.AddChild(entry);
        return field;
    }

    private const int WallpaperNameWidth = 420;

    // The row that shows the wallpaper's file name and picks another picture.
    private SettingsListEntry CreateWallpaperEntry()
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = "Wallpaper", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        var pictureButton = new Button
        {
            ThemeTypeVariation = "ListButton",
            Alignment = HorizontalAlignment.Right,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(WallpaperNameWidth, 0)
        };
        row.AddChild(pictureButton);

        void ShowName()
        {
            string path = appInstance.configManager.AppWallpaper;
            pictureButton.Text = string.IsNullOrEmpty(path) ? "None" : System.IO.Path.GetFileName(path);
        }

        ShowName();

        pictureButton.Pressed += async () =>
        {
            string picked = await mainScene.overlays.PickPictureAsync("Choose a Wallpaper", appInstance.configManager.AppWallpaper);

            if (picked == null || !GodotObject.IsInstanceValid(pictureButton))
            {
                return;
            }

            appInstance.configManager.SaveAppWallpaper(picked);
            ArtBackground.WallpaperPath = picked;
            ShowName();
        };

        var entry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(row);
        return entry;
    }

    private void GenerateGeneralSettingsForm()
    {
        if (mainScene.sectionOptionsContainer == null)
        {
            return;
        }

        string nodeName = "GeneralSettings";

        if (mainScene.sectionOptionsContainer.HasNode(nodeName))
        {
            return;
        }

        MarginContainer formContainer = new MarginContainer();
        formContainer.Name = nodeName;
        formContainer.Visible = false;
        formContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;

        ScrollContainer scrollContainer = new ScrollContainer();
        scrollContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        scrollContainer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scrollContainer.FollowFocus = true;
        formContainer.AddChild(scrollContainer);

        VBoxContainer vbox = new VBoxContainer();
        vbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.AddChild(Ui.Pad(vbox, RowRoom, RowRoom, RowRoom, RowRoom));
        mainScene.sectionOptionsContainer.AddChild(formContainer);

        HBoxContainer libraryBox = new HBoxContainer();
        libraryBox.AddThemeConstantOverride("separation", 16);
        Label libraryLabel = new Label();
        libraryLabel.Text = "Library";
        libraryBox.AddChild(libraryLabel);

        var config = appInstance.configManager;
        Label libraryStatus = new Label();
        libraryStatus.ThemeTypeVariation = "MutedLabel";
        libraryStatus.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        libraryStatus.HorizontalAlignment = HorizontalAlignment.Right;
        libraryStatus.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        libraryStatus.Text = LibrarySources.DisplayName(config.LibrarySource) + ": "
            + (config.LibrarySource == LibrarySources.Local ? config.LocalLibraryPath : config.RomMHost);
        libraryBox.AddChild(libraryStatus);

        // Setup replaces this scene, which would cut off downloads and a running emulator.
        Button runSetupButton = new Button();
        runSetupButton.ThemeTypeVariation = "ListButton";
        runSetupButton.Text = "Run Setup Again";
        runSetupButton.Pressed += () =>
        {
            if (appInstance.downloadManager?.HasUnfinishedTransfers == true || appInstance.emulatorManager.IsEmulatorRunning)
            {
                libraryStatus.Text = "Finish downloads and close the emulator first.";
                return;
            }

            mainScene.GetTree().ChangeSceneToFile(LoginScreen.SetupWizardScenePath);
        };
        libraryBox.AddChild(runSetupButton);

        var libraryEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        libraryEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(libraryBox);
        vbox.AddChild(libraryEntry);

        if (config.LibrarySource == LibrarySources.RomM)
        {
            HBoxContainer accountBox = new HBoxContainer();
            accountBox.AddThemeConstantOverride("separation", 16);
            accountBox.AddChild(new Label { Text = "Account" });
            Label accountStatus = new Label
            {
                ThemeTypeVariation = "MutedLabel",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                Text = config.CurrentAccount?.DisplayName ?? config.RomMUsername
            };
            accountBox.AddChild(accountStatus);

            // Switching replaces this scene, as setup does.
            Button switchUserButton = new Button { ThemeTypeVariation = "ListButton", Text = "Switch User" };
            switchUserButton.Pressed += () =>
            {
                if (appInstance.downloadManager?.HasUnfinishedTransfers == true || appInstance.emulatorManager.IsEmulatorRunning)
                {
                    accountStatus.Text = "Finish downloads and close the emulator first.";
                    return;
                }

                LoginScreen.ChooseAccountNext = true;
                mainScene.GetTree().ChangeSceneToFile("res://scenes/login/login_screen.tscn");
            };
            accountBox.AddChild(switchUserButton);

            var accountEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
            accountEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(accountBox);
            vbox.AddChild(accountEntry);

            AddSettingsSwitch(vbox, "Ask Who's Playing", config.AskWhoAtStart, config.SaveAskWhoAtStart);
        }

        if (FishUI.DeviceKeyboard.Available)
        {
            AddSettingsSwitch(vbox, "Steam Keyboard", config.SteamKeyboard, config.SaveSteamKeyboard);
        }

        HBoxContainer styleFieldBox = new HBoxContainer();
        Label styleLabel = new Label();
        styleLabel.Text = "Style";
        styleLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        styleFieldBox.AddChild(styleLabel);

        CarouselButton styleOptionButton = new CarouselButton();
        int selectedStyleIdx = 0;

        for (int i = 0; i < Appearance.Styles.Length; i++)
        {
            styleOptionButton.AddItem(Appearance.Styles[i], i);
            if (Appearance.Styles[i] == appInstance.configManager.AppStyle)
            {
                selectedStyleIdx = i;
            }
        }

        styleOptionButton.Select(selectedStyleIdx);
        styleFieldBox.AddChild(styleOptionButton);
        var styleEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        styleEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(styleFieldBox);
        vbox.AddChild(styleEntry);

        HBoxContainer fieldBox = new HBoxContainer();
        Label label = new Label();
        label.Text = "App Theme";
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fieldBox.AddChild(label);

        CarouselButton themeOptionButton = new CarouselButton();
        int idx = 0;
        int selectedIdx = 0;
        string currentTheme = appInstance.configManager.AppTheme;

        foreach (var theme in System.Linq.Enumerable.Prepend(ConfigManager.Themes.Keys, ConfigManager.SystemThemeName))
        {
            themeOptionButton.AddItem(theme, idx);
            if (theme == currentTheme)
            {
                selectedIdx = idx;
            }
            idx++;
        }

        themeOptionButton.Select(selectedIdx);
        themeOptionButton.ItemSelected += (long index) =>
        {
            string selectedTheme = themeOptionButton.GetItemText((int)index);
            appInstance.configManager.SaveAppTheme(selectedTheme);
            mainScene.ApplyTheme();
        };

        fieldBox.AddChild(themeOptionButton);
        var entry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(fieldBox);
        vbox.AddChild(entry);

        SettingsListEntry wallpaperEntry = CreateWallpaperEntry();
        HBoxContainer backgroundFieldBox = new HBoxContainer();
        Label backgroundLabel = new Label();
        backgroundLabel.Text = "Background Style";
        backgroundLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        backgroundFieldBox.AddChild(backgroundLabel);

        CarouselButton backgroundOptionButton = new CarouselButton();
        int selectedBackgroundIdx = 0;
        string currentBackground = appInstance.configManager.AppBackground;

        for (int i = 0; i < ConfigManager.BackgroundStyles.Length; i++)
        {
            // A library without a server has no fan art to show.
            if (ConfigManager.BackgroundStyles[i] == Palettes.Artwork && !appInstance.Library.Has(LibraryFeatures.Artwork))
            {
                continue;
            }

            if (ConfigManager.BackgroundStyles[i] == currentBackground)
            {
                selectedBackgroundIdx = backgroundOptionButton.ItemCount;
            }

            backgroundOptionButton.AddItem(ConfigManager.BackgroundStyles[i], i);
        }

        backgroundOptionButton.Select(selectedBackgroundIdx);
        backgroundOptionButton.ItemSelected += (long index) =>
        {
            appInstance.configManager.SaveAppBackground(backgroundOptionButton.GetItemText((int)index));
            mainScene.ApplyTheme();
            ShowWallpaperEntry();
        };

        backgroundFieldBox.AddChild(backgroundOptionButton);
        var backgroundEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        backgroundEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(backgroundFieldBox);
        backgroundEntry.Visible = appInstance.configManager.AppStyle != Appearance.SimpleStyle;
        vbox.AddChild(backgroundEntry);

        vbox.AddChild(wallpaperEntry);

        // The picture's row shows only while a picture is the background.
        void ShowWallpaperEntry() => wallpaperEntry.Visible = appInstance.configManager.AppStyle != Appearance.SimpleStyle
            && appInstance.configManager.AppBackground == Palettes.Wallpaper;

        ShowWallpaperEntry();

        // Simple has one flat background, so the background choice is hidden there.
        styleOptionButton.ItemSelected += (long index) =>
        {
            string style = styleOptionButton.GetItemText((int)index);
            appInstance.configManager.SaveAppStyle(style);
            backgroundEntry.Visible = style != Appearance.SimpleStyle;
            ShowWallpaperEntry();
            mainScene.ApplyTheme();
        };

        HBoxContainer interfaceSizeFieldBox = new HBoxContainer();
        Label interfaceSizeLabel = new Label();
        interfaceSizeLabel.Text = "Interface Size";
        interfaceSizeLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        interfaceSizeFieldBox.AddChild(interfaceSizeLabel);

        CarouselButton interfaceSizeOptionButton = new CarouselButton();
        int selectedInterfaceSizeIdx = 0;

        for (int i = 0; i < ConfigManager.InterfaceSizes.Length; i++)
        {
            interfaceSizeOptionButton.AddItem(ConfigManager.InterfaceSizes[i], i);
            if (ConfigManager.InterfaceSizes[i] == appInstance.configManager.InterfaceSize)
            {
                selectedInterfaceSizeIdx = i;
            }
        }

        interfaceSizeOptionButton.Select(selectedInterfaceSizeIdx);
        interfaceSizeOptionButton.ItemSelected += (long index) =>
        {
            string interfaceSize = interfaceSizeOptionButton.GetItemText((int)index);
            appInstance.configManager.SaveInterfaceSize(interfaceSize);
            InterfaceScale.Apply(mainScene.GetTree().Root, interfaceSize);
        };

        interfaceSizeFieldBox.AddChild(interfaceSizeOptionButton);
        var interfaceSizeEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        interfaceSizeEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(interfaceSizeFieldBox);
        vbox.AddChild(interfaceSizeEntry);

        HBoxContainer uiSoundsFieldBox = new HBoxContainer();
        Label uiSoundsLabel = new Label();
        uiSoundsLabel.Text = "Interface Sounds";
        uiSoundsLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        uiSoundsFieldBox.AddChild(uiSoundsLabel);

        CheckButton uiSoundsCheckbox = new CheckButton();
        uiSoundsCheckbox.ButtonPressed = appInstance.configManager.UiSoundsEnabled;
        uiSoundsCheckbox.Toggled += (bool toggledOn) => appInstance.configManager.SaveUiSoundsEnabled(toggledOn);

        uiSoundsFieldBox.AddChild(uiSoundsCheckbox);
        var uiSoundsEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        uiSoundsEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(uiSoundsFieldBox);
        vbox.AddChild(uiSoundsEntry);

        HBoxContainer discreteGpuFieldBox = new HBoxContainer();
        Label discreteGpuLabel = new Label();
        discreteGpuLabel.Text = "Prefer Discrete GPU";
        discreteGpuLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        discreteGpuFieldBox.AddChild(discreteGpuLabel);

        CheckButton discreteGpuCheckbox = new CheckButton();
        discreteGpuCheckbox.ButtonPressed = appInstance.configManager.PreferDiscreteGpu;

        discreteGpuCheckbox.Toggled += (bool toggledOn) =>
        {
            appInstance.configManager.SavePreferDiscreteGpu(toggledOn);
            DiscreteGpuPreference.RegisterWindowsGpuPreference(OS.GetExecutablePath(), toggledOn);
        };

        discreteGpuFieldBox.AddChild(discreteGpuCheckbox);
        var discreteGpuEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        discreteGpuEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(discreteGpuFieldBox);
        discreteGpuEntry.Visible = OS.HasFeature("windows");
        vbox.AddChild(discreteGpuEntry);
    }

    private const string SessionSettingsSectionName = "Session Settings";

    private static readonly (string Label, int Kbps)[] StreamQualityChoices =
    {
        ("Low (5 Mbit/s)", 5000),
        ("Standard (10 Mbit/s)", 10000),
        ("High (20 Mbit/s)", 20000),
        ("Very High (30 Mbit/s)", 30000),
        ("Highest (50 Mbit/s)", 50000)
    };

    // Choices for Host Session and Join Session: what a host sends, and how a guest shows it.
    private void GenerateSessionSettingsForm()
    {
        if (mainScene.sectionOptionsContainer == null)
        {
            return;
        }

        string nodeName = BuildSectionNodeName(SessionSettingsSectionName);

        if (mainScene.sectionOptionsContainer.HasNode(nodeName))
        {
            return;
        }

        MarginContainer formContainer = new MarginContainer();
        formContainer.Name = nodeName;
        formContainer.Visible = false;
        formContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;

        ScrollContainer scrollContainer = new ScrollContainer();
        scrollContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        scrollContainer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scrollContainer.FollowFocus = true;
        formContainer.AddChild(scrollContainer);

        VBoxContainer vbox = new VBoxContainer();
        vbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.AddChild(Ui.Pad(vbox, RowRoom, RowRoom, RowRoom, RowRoom));
        mainScene.sectionOptionsContainer.AddChild(formContainer);

        ConfigManager config = appInstance.configManager;

        AddSettingsCategoryHeader(vbox, "Hosting");

        AddSettingsChoice(vbox, "Lobby Mode", new[] { "Stream", "LAN" }, config.LobbyGamesRunOnEveryPc ? 1 : 0,
            index => config.SaveLobbyGamesRunOnEveryPc(index == 1));

        // A bitrate set by hand in config.cfg shows as the nearest choice.
        int qualityIndex = 0;

        for (int index = 0; index < StreamQualityChoices.Length; index++)
        {
            if (System.Math.Abs(StreamQualityChoices[index].Kbps - config.StreamBitrateKbps) < System.Math.Abs(StreamQualityChoices[qualityIndex].Kbps - config.StreamBitrateKbps))
            {
                qualityIndex = index;
            }
        }

        AddSettingsChoice(vbox, "Picture Quality", StreamQualityChoices.Select(choice => choice.Label).ToArray(), qualityIndex,
            index => config.SaveStreamBitrateKbps(StreamQualityChoices[index].Kbps));

        AddSettingsChoice(vbox, "Picture Size", ConfigManager.StreamPictureHeights.Select(height => height == 2160 ? "2160p (4K)" : $"{height}p").ToArray(),
            System.Math.Max(System.Array.IndexOf(ConfigManager.StreamPictureHeights, config.StreamPictureHeight), 0),
            index => config.SaveStreamPictureHeight(ConfigManager.StreamPictureHeights[index]));

        AddSettingsChoice(vbox, "Games Wider Than 16:9", new[] { "Send the Middle", "Send the Whole Window" }, config.StreamSendsMiddleOfWideGames ? 0 : 1,
            index => config.SaveStreamSendsMiddleOfWideGames(index == 0));

        AddSettingsCategoryHeader(vbox, "Joining");

        AddSettingsSwitch(vbox, "Smooth Out an Uneven Connection", config.StreamSmoothsArrival, config.SaveStreamSmoothsArrival);
        AddSettingsSwitch(vbox, "Show Connection Details", config.StreamShowsDetails, config.SaveStreamShowsDetails);

        if (MainSceneFriendsHandler.IsOffered)
        {
            AddSettingsCategoryHeader(vbox, "Friends");
            AddSettingsSwitch(vbox, "Show When I'm Online", config.ShowsStatusToFriends, config.SaveShowsStatusToFriends);
        }
    }

    private void AddSettingsChoice(VBoxContainer vbox, string labelText, string[] choices, int selectedIndex, Action<int> onChosen)
    {
        HBoxContainer fieldBox = new HBoxContainer();
        Label label = new Label();
        label.Text = labelText;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fieldBox.AddChild(label);

        CarouselButton choiceButton = new CarouselButton();

        for (int index = 0; index < choices.Length; index++)
        {
            choiceButton.AddItem(choices[index], index);
        }

        choiceButton.Select(selectedIndex);
        choiceButton.ItemSelected += (long index) => onChosen((int)index);
        fieldBox.AddChild(choiceButton);

        var entry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(fieldBox);
        vbox.AddChild(entry);
    }

    private void AddSettingsSwitch(VBoxContainer vbox, string labelText, bool isOn, Action<bool> onToggled)
    {
        HBoxContainer fieldBox = new HBoxContainer();
        Label label = new Label();
        label.Text = labelText;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fieldBox.AddChild(label);

        CheckButton checkbox = new CheckButton();
        checkbox.ButtonPressed = isOn;
        checkbox.Toggled += (bool toggledOn) => onToggled(toggledOn);
        fieldBox.AddChild(checkbox);

        var entry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(fieldBox);
        vbox.AddChild(entry);
    }

    private Control experimentalPortsEntry;

    // Port settings show only to someone whose server offers ports.
    public void UpdatePortSettings()
    {
        if (GodotObject.IsInstanceValid(experimentalPortsEntry))
        {
            experimentalPortsEntry.Visible = !AndroidApps.IsAvailable && ServerRecomps.AreOffered(appInstance.configManager);
        }
    }

    private void GenerateGameListSettingsForm()
    {
        if (mainScene.sectionOptionsContainer == null)
        {
            return;
        }

        string nodeName = "GameListSettings";

        if (mainScene.sectionOptionsContainer.HasNode(nodeName))
        {
            return;
        }

        MarginContainer formContainer = new MarginContainer();
        formContainer.Name = nodeName;
        formContainer.Visible = false;
        formContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;

        ScrollContainer scrollContainer = new ScrollContainer();
        scrollContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        scrollContainer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scrollContainer.FollowFocus = true;
        formContainer.AddChild(scrollContainer);

        VBoxContainer vbox = new VBoxContainer();
        vbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.AddChild(Ui.Pad(vbox, RowRoom, RowRoom, RowRoom, RowRoom));
        mainScene.sectionOptionsContainer.AddChild(formContainer);

        HBoxContainer viewFieldBox = new HBoxContainer();
        Label viewLabel = new Label();
        viewLabel.Text = "Game View";
        viewLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        viewFieldBox.AddChild(viewLabel);

        CarouselButton viewOptionButton = new CarouselButton();

        for (int i = 0; i < ConfigManager.GameListViews.Length; i++)
        {
            viewOptionButton.AddItem(ConfigManager.GameListViews[i], i);
        }

        viewOptionButton.Select(System.Math.Max(0, System.Array.IndexOf(ConfigManager.GameListViews, appInstance.configManager.GameListView)));
        viewOptionButton.ItemSelected += (long index) =>
        {
            appInstance.configManager.SaveGameListView(ConfigManager.GameListViews[index]);
            mainScene.SetGameListView((int)index);
        };

        viewFieldBox.AddChild(viewOptionButton);
        var viewEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        viewEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(viewFieldBox);
        vbox.AddChild(viewEntry);

        HBoxContainer fieldBox = new HBoxContainer();

        Label label = new Label();
        label.Text = "Hide Games Without Box Art";
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fieldBox.AddChild(label);

        CheckButton checkbox = new CheckButton();
        checkbox.ButtonPressed = appInstance.configManager.HideGamesWithoutBoxArt;

        CheckButton showAllCheckbox = new CheckButton();
        showAllCheckbox.ButtonPressed = appInstance.configManager.ShowAllSystems;

        checkbox.Toggled += (bool toggledOn) =>
        {
            appInstance.configManager.SaveGameListSettings(toggledOn, showAllCheckbox.ButtonPressed);

            if (mainScene.GameListHandler.gameSystems != null && mainScene.GameListHandler.currentGameSystemIndex >= 0 && mainScene.GameListHandler.currentGameSystemIndex < mainScene.GameListHandler.gameSystems.Count)
            {
                mainScene.GameListHandler.SelectSystemByIndex(mainScene.GameListHandler.currentGameSystemIndex);
                mainScene.GameListHandler.OnSystemSelected(mainScene.GameListHandler.gameSystems[mainScene.GameListHandler.currentGameSystemIndex]);
            }
        };
        fieldBox.AddChild(checkbox);

        var entry1 = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry1.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(fieldBox);
        entry1.Visible = appInstance.Library.Has(LibraryFeatures.Artwork);
        vbox.AddChild(entry1);

        HBoxContainer detailsLayoutBox = new HBoxContainer();
        Label detailsLayoutLabel = new Label();
        detailsLayoutLabel.Text = "Game Details";
        detailsLayoutLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        detailsLayoutBox.AddChild(detailsLayoutLabel);

        CarouselButton detailsLayoutButton = new CarouselButton();
        int selectedDetailsLayout = 0;

        for (int i = 0; i < GameDetailsLayout.Options.Length; i++)
        {
            detailsLayoutButton.AddItem(GameDetailsLayout.Options[i].Label, i);

            if (GameDetailsLayout.Options[i].Id == appInstance.configManager.DetailsLayout)
            {
                selectedDetailsLayout = i;
            }
        }

        detailsLayoutButton.Select(selectedDetailsLayout);
        detailsLayoutButton.ItemSelected += (long index) =>
        {
            string layout = GameDetailsLayout.Options[index].Id;
            appInstance.configManager.SaveDetailsLayout(layout);
            mainScene.GameListHandler.ApplyDetailsLayout(layout);
        };
        detailsLayoutBox.AddChild(detailsLayoutButton);

        var detailsLayoutEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        detailsLayoutEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(detailsLayoutBox);
        vbox.AddChild(detailsLayoutEntry);

        HBoxContainer scrapeBox = new HBoxContainer();
        Label scrapeLabel = new Label();
        scrapeLabel.Text = "Download Box Art";
        scrapeLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrapeBox.AddChild(scrapeLabel);

        CheckButton scrapeCheckbox = new CheckButton();
        scrapeCheckbox.ButtonPressed = appInstance.configManager.ScrapeArtwork;
        scrapeCheckbox.Toggled += (bool toggledOn) => appInstance.configManager.SaveScrapeArtwork(toggledOn);
        scrapeBox.AddChild(scrapeCheckbox);

        var scrapeEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        scrapeEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(scrapeBox);
        scrapeEntry.Visible = !appInstance.Library.Has(LibraryFeatures.Artwork);
        vbox.AddChild(scrapeEntry);

        HBoxContainer gameInfoBox = new HBoxContainer();
        Label gameInfoLabel = new Label();
        gameInfoLabel.Text = "Download Game Info";
        gameInfoLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        gameInfoBox.AddChild(gameInfoLabel);

        CheckButton gameInfoCheckbox = new CheckButton();
        gameInfoCheckbox.ButtonPressed = appInstance.configManager.ScrapeGameInfo;
        gameInfoCheckbox.Toggled += (bool toggledOn) => appInstance.configManager.SaveScrapeGameInfo(toggledOn);
        gameInfoBox.AddChild(gameInfoCheckbox);

        var gameInfoEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        gameInfoEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(gameInfoBox);
        gameInfoEntry.Visible = appInstance.configManager.LibrarySource == LibrarySources.Local;
        vbox.AddChild(gameInfoEntry);

        HBoxContainer fieldBox2 = new HBoxContainer();
        Label label2 = new Label();
        label2.Text = "Show All Systems";
        label2.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fieldBox2.AddChild(label2);

        showAllCheckbox.Toggled += (bool toggledOn) =>
        {
            appInstance.configManager.SaveGameListSettings(checkbox.ButtonPressed, toggledOn);
            mainScene.GetCache();
            mainScene.GameListHandler.SelectSystemByIndex(0);

            Callable.From(() => {
                SetupSettingsTree();
                if (mainScene.settingsSectionsTree != null && mainScene.settingsSectionsTree.GetChildCount() > 1)
                {
                    if (mainScene.settingsSectionsTree.GetChild(1) is SettingsSectionNavEntry navEntry)
                    {
                        navEntry.GrabFocus();
                        OnSettingsTreeItemSelected(navEntry.SectionName);
                    }
                }
            }).CallDeferred();
        };
        fieldBox2.AddChild(showAllCheckbox);

        var entry2 = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry2.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(fieldBox2);
        vbox.AddChild(entry2);

        var experimentalBox = new HBoxContainer();
        experimentalBox.AddChild(new Label { Text = "Show Experimental Ports", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        var experimentalCheckbox = new CheckButton { ButtonPressed = appInstance.configManager.ShowExperimentalRecomps };
        experimentalCheckbox.Toggled += (bool toggledOn) =>
        {
            appInstance.configManager.SaveShowExperimentalRecomps(toggledOn);
            mainScene.RefreshRecomps();
        };
        experimentalBox.AddChild(experimentalCheckbox);

        var experimentalEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        experimentalEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(experimentalBox);
        vbox.AddChild(experimentalEntry);
        experimentalPortsEntry = experimentalEntry;
        UpdatePortSettings();
    }

    private void GenerateInputSettingsForm()
    {
        if (mainScene.sectionOptionsContainer == null)
        {
            return;
        }

        string nodeName = "InputSettings";

        if (mainScene.sectionOptionsContainer.HasNode(nodeName))
        {
            return;
        }

        MarginContainer formContainer = new MarginContainer();
        formContainer.Name = nodeName;
        formContainer.Visible = false;
        formContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;

        ScrollContainer scrollContainer = new ScrollContainer();
        scrollContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        scrollContainer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scrollContainer.FollowFocus = true;
        formContainer.AddChild(scrollContainer);

        VBoxContainer vbox = new VBoxContainer();
        vbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.AddChild(Ui.Pad(vbox, RowRoom, RowRoom, RowRoom, RowRoom));
        mainScene.sectionOptionsContainer.AddChild(formContainer);

        HBoxContainer controllerSetupBox = new HBoxContainer();
        Label controllerSetupLabel = new Label();
        controllerSetupLabel.Text = "Controller Setup";
        controllerSetupLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        controllerSetupBox.AddChild(controllerSetupLabel);

        Label controllerSetupStatus = new Label();
        controllerSetupStatus.ThemeTypeVariation = "MutedLabel";
        controllerSetupBox.AddChild(controllerSetupStatus);

        CarouselButton controllerSetupOptionButton = new CarouselButton();

        for (int methodIndex = 0; methodIndex < ControllerSetupMethod.All.Count; methodIndex++)
        {
            controllerSetupOptionButton.AddItem(ControllerSetupMethod.All[methodIndex].Title, methodIndex);
        }

        void ShowStoredSetupMethod()
        {
            ControllerSetupMethod storedSetupMethod = ControllerSetupMethod.FromConsent(appInstance.configManager.ControllerMappingConsent) ?? ControllerSetupMethod.Manual;
            controllerSetupOptionButton.Select(ControllerSetupMethod.IndexOf(storedSetupMethod));
            controllerSetupStatus.Text = DescribeInputLayerAvailability();
        }

        ShowStoredSetupMethod();

        formContainer.VisibilityChanged += () =>
        {
            if (formContainer.Visible)
            {
                ShowStoredSetupMethod();
            }
        };

        controllerSetupOptionButton.ItemSelected += (long index) =>
        {
            mainScene.InputHandler.OnControllerSetupMethodChosen(ControllerSetupMethod.All[(int)index]);
            controllerSetupStatus.Text = DescribeInputLayerAvailability();
        };

        controllerSetupBox.AddChild(controllerSetupOptionButton);
        var controllerSetupEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        controllerSetupEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(controllerSetupBox);
        controllerSetupEntry.Visible = OperatingSystem.IsWindows() && !OS.HasFeature("android");
        vbox.AddChild(controllerSetupEntry);

        HBoxContainer mapControllerBox = new HBoxContainer();
        Label mapControllerLabel = new Label();
        mapControllerLabel.Text = "Controller Buttons";
        mapControllerLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        mapControllerBox.AddChild(mapControllerLabel);

        Button mapControllerButton = new Button();
        mapControllerButton.ThemeTypeVariation = "ListButton";
        mapControllerButton.Text = "Map a Controller";
        mapControllerButton.Pressed += mainScene.OnMapControllerPressed;
        mapControllerBox.AddChild(mapControllerButton);

        var mapControllerEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        mapControllerEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(mapControllerBox);
        mapControllerEntry.Visible = !OS.HasFeature("android");
        vbox.AddChild(mapControllerEntry);

        HBoxContainer steamLibraryBox = new HBoxContainer();
        Label steamLibraryLabel = new Label();
        steamLibraryLabel.Text = "Steam Library";
        steamLibraryLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        steamLibraryBox.AddChild(steamLibraryLabel);

        Label steamLibraryStatus = new Label();
        steamLibraryStatus.ThemeTypeVariation = "MutedLabel";
        steamLibraryBox.AddChild(steamLibraryStatus);

        Button addToSteamButton = new Button();
        addToSteamButton.ThemeTypeVariation = "ListButton";
        addToSteamButton.Visible = !ControllerSetupMethod.IsLaunchedThroughSteam;
        addToSteamButton.Pressed += mainScene.SteamHandler.StartThroughSteam;
        steamLibraryBox.AddChild(addToSteamButton);

        Button fixSteamEntryButton = new Button();
        fixSteamEntryButton.ThemeTypeVariation = "ListButton";
        fixSteamEntryButton.Text = "Fix Steam Entry and Restart Steam";
        fixSteamEntryButton.Pressed += mainScene.SteamHandler.OfferToFixEntryAndRestartSteam;
        steamLibraryBox.AddChild(fixSteamEntryButton);

        void ShowSteamLibraryStatus()
        {
            steamLibraryStatus.Text = MainSceneSteamHandler.DescribeLibraryStatus();
            addToSteamButton.Text = MainSceneSteamHandler.DescribeLibraryAction();
            fixSteamEntryButton.Visible = SteamShortcuts.ContainsThisApp();
        }

        mainScene.SteamHandler.ShortcutChanged += ShowSteamLibraryStatus;
        formContainer.VisibilityChanged += () =>
        {
            if (formContainer.Visible)
            {
                ShowSteamLibraryStatus();
            }
        };

        var steamLibraryEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        steamLibraryEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(steamLibraryBox);
        steamLibraryEntry.Visible = SteamShortcuts.IsSupportedPlatform;
        vbox.AddChild(steamLibraryEntry);

        HBoxContainer countBox = new HBoxContainer();
        Label countLabel = new Label();
        countLabel.Text = "Number of Emulator Close Hotkeys";
        countLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        countBox.AddChild(countLabel);

        SpinBox countSpin = new SpinBox();
        countSpin.MinValue = 1;
        countSpin.MaxValue = 10;
        countSpin.Value = appInstance.configManager.EmulatorCloseHotkeyCount;
        countBox.AddChild(countSpin);

        var entry1 = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry1.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(countBox);
        entry1.Visible = !AndroidApps.IsAvailable;
        vbox.AddChild(entry1);

        HBoxContainer holdBox = new HBoxContainer();
        Label holdLabel = new Label();
        holdLabel.Text = "Seconds to Hold Before Closing";
        holdLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        holdBox.AddChild(holdLabel);

        SpinBox holdSpin = new SpinBox();
        holdSpin.MinValue = 0.5;
        holdSpin.MaxValue = 10.0;
        holdSpin.Step = 0.5;
        holdSpin.Value = appInstance.configManager.EmulatorCloseHoldSeconds;
        holdBox.AddChild(holdSpin);

        holdSpin.ValueChanged += (double holdSeconds) =>
        {
            appInstance.configManager.SaveEmulatorCloseHoldSeconds((float)holdSeconds);
            mainScene.InputHandler.UpdateEmulatorCloseHotkeysBtnText();
        };

        var holdEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        holdEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(holdBox);
        holdEntry.Visible = !AndroidApps.IsAvailable;
        vbox.AddChild(holdEntry);

        mainScene.emulatorCloseHotkeysBtn = new Button();
        mainScene.emulatorCloseHotkeysBtn.ThemeTypeVariation = "ListButton";
        mainScene.InputHandler.UpdateEmulatorCloseHotkeysBtnText();

        mainScene.emulatorCloseHotkeysBtn.Pressed += () =>
        {
            mainScene.InputHandler.expectedEmulatorCloseHotkeysCount = (int)countSpin.Value;
            mainScene.InputHandler.collectedEmulatorCloseHotkeys.Clear();
            mainScene.InputHandler.isListeningForEmulatorCloseHotkeys = true;
            mainScene.emulatorCloseHotkeysBtn.Text = $"Listening... (0/{mainScene.InputHandler.expectedEmulatorCloseHotkeysCount})";
        };

        var entry2 = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry2.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(mainScene.emulatorCloseHotkeysBtn);
        entry2.Visible = !AndroidApps.IsAvailable;
        vbox.AddChild(entry2);

        countSpin.ValueChanged += (double val) =>
        {
            int newCount = (int)val;
            appInstance.configManager.SaveInputSettings(newCount, appInstance.configManager.EmulatorCloseHotkeys);
            mainScene.InputHandler.UpdateEmulatorCloseHotkeysBtnText();
        };
    }

    private void GeneratePlatformSettingsForm(GameSystem system)
    {
        if (mainScene.sectionOptionsContainer == null) return;
        string nodeName = BuildSectionNodeName(system.Name);
        if (mainScene.sectionOptionsContainer.HasNode(nodeName)) return;

        MarginContainer formContainer = new MarginContainer();
        formContainer.Name = nodeName;
        formContainer.Visible = false;
        formContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;

        ScrollContainer scrollContainer = new ScrollContainer();
        scrollContainer.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        scrollContainer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scrollContainer.FollowFocus = true;
        formContainer.AddChild(scrollContainer);

        VBoxContainer vbox = new VBoxContainer();
        vbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scrollContainer.AddChild(Ui.Pad(vbox, RowRoom, RowRoom, RowRoom, RowRoom));
        mainScene.sectionOptionsContainer.AddChild(formContainer);


        // PC games run without an emulator, so there is nothing to choose or set up here.
        if (system.Slug == PcGames.SystemSlug)
        {
            return;
        }

        HBoxContainer prefEmulatorBox = new HBoxContainer();
        Label prefLabel = new Label();
        prefLabel.Text = "Preferred Emulator";
        prefLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        prefEmulatorBox.AddChild(prefLabel);

        CarouselButton emulatorOptionButton = new CarouselButton();
        prefEmulatorBox.AddChild(emulatorOptionButton);

        var entry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        entry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(prefEmulatorBox);
        vbox.AddChild(entry);

        MarginContainer emulatorSettingsContainer = new MarginContainer();
        vbox.AddChild(emulatorSettingsContainer);

        MarginContainer controllerMappingsContainer = new MarginContainer();
        vbox.AddChild(controllerMappingsContainer);

        List<string> supportedEmulators = appInstance.emulatorManager.GetSupportedEmulators(system.Slug);
        var allEmulators = appInstance.emulatorManager.GetAllAvailableEmulators();

        int idx = 0;
        int selectedIdx = 0;
        string currentPref = appInstance.emulatorManager.GetMappedEmulator(system.Slug);

        foreach (string emuSlug in supportedEmulators)
        {
            if (allEmulators.ContainsKey(emuSlug))
            {
                emulatorOptionButton.AddItem(allEmulators[emuSlug].Name, idx);
                emulatorOptionButton.SetItemMetadata(idx, emuSlug);

                if (emuSlug == currentPref || (currentPref == null && idx == 0))
                {
                    selectedIdx = idx;
                    currentPref = emuSlug;
                }
                idx++;
            }
        }

        if (idx == 0)
        {
            emulatorOptionButton.AddItem("No mapped emulator", 0);
            emulatorOptionButton.Disabled = true;
        }
        else
        {
            emulatorOptionButton.Select(selectedIdx);
            if (allEmulators.ContainsKey(currentPref))
            {
                GenerateEmulatorSettingsUI(currentPref, allEmulators[currentPref], emulatorSettingsContainer, system.Slug);
                mainScene.InputHandler.GeneratePlatformControllerMappingsUI(system.Slug, allEmulators[currentPref], controllerMappingsContainer);
            }

            emulatorOptionButton.ItemSelected += (long index) =>
            {
                string selectedSlug = emulatorOptionButton.GetItemMetadata((int)index).AsString();
                appInstance.configManager.SavePreferredEmulator(system.Slug, selectedSlug);
                if (allEmulators.ContainsKey(selectedSlug))
                {
                    GenerateEmulatorSettingsUI(selectedSlug, allEmulators[selectedSlug], emulatorSettingsContainer, system.Slug);
                    mainScene.InputHandler.GeneratePlatformControllerMappingsUI(system.Slug, allEmulators[selectedSlug], controllerMappingsContainer);
                }
            };
        }
    }

    private void GenerateEmulatorSettingsUI(string slug, EmulatorMeta meta, Control parentContainer, string systemSlug = null)
    {
        foreach (Node child in parentContainer.GetChildren())
        {
            child.QueueFree();
        }

        var selectableCores = meta.GetSelectableCores(systemSlug);
        var emulatorsHoldingSaves = systemSlug == null
            ? new List<string>()
            : appInstance.emulatorManager.GetEmulatorsHoldingSavesForSystem(systemSlug, slug);

        if (meta.SettingsFields == null && selectableCores.Count == 0 && emulatorsHoldingSaves.Count == 0) return;

        VBoxContainer vbox = new VBoxContainer();
        parentContainer.AddChild(vbox);

        if (emulatorsHoldingSaves.Count > 0)
        {
            AddSavesStayWithOtherEmulatorWarning(vbox, meta.Name, emulatorsHoldingSaves);
        }

        if (selectableCores.Count > 0)
        {
            AddCoreSelector(vbox, meta, systemSlug, selectableCores);
        }

        if (meta.SettingsFields == null) return;

        var userSettings = appInstance.emulatorManager.LoadEmulatorSettings(slug);

        string currentOperatingSystem = OS.GetName().ToLower();

        var shownFields = meta.SettingsFields.Where(field => !string.IsNullOrEmpty(field.Id) && field.Type != "hidden" && field.AppliesTo(currentOperatingSystem)).ToList();
        var categoryOrder = shownFields.Select(field => field.Category ?? "").Distinct().OrderBy(category => category == "" ? 0 : 1).ToList();
        string shownCategory = "";

        foreach (var field in shownFields.OrderBy(field => categoryOrder.IndexOf(field.Category ?? "")))
        {
            if ((field.Category ?? "") != shownCategory)
            {
                shownCategory = field.Category ?? "";
                AddSettingsCategoryHeader(vbox, shownCategory);
            }

            bool hasValue = userSettings.TryGetValue(field.Id, out System.Text.Json.JsonElement element);

            HBoxContainer fieldBox = new HBoxContainer();
            Label label = new Label();
            label.Text = field.Label;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            fieldBox.AddChild(label);

            if (field.Type == "boolean")
            {
                CheckButton checkbox = new CheckButton();
                bool val = field.DefaultValueBool;
                if (hasValue && element.ValueKind == System.Text.Json.JsonValueKind.True) val = true;
                if (hasValue && element.ValueKind == System.Text.Json.JsonValueKind.False) val = false;
                checkbox.ButtonPressed = val;
                checkbox.Toggled += (bool toggledOn) => { appInstance.emulatorManager.SaveEmulatorSetting(slug, field.Id, toggledOn); };
                fieldBox.AddChild(checkbox);
            }
            else if (field.Type == "string")
            {
                LineEdit lineEdit = new LineEdit();
                lineEdit.CustomMinimumSize = new Vector2(200, 0);
                string val = field.DefaultValueString;
                if (hasValue && element.ValueKind == System.Text.Json.JsonValueKind.String) val = element.GetString();
                lineEdit.Text = val;
                lineEdit.TextChanged += (string newText) => { appInstance.emulatorManager.SaveEmulatorSetting(slug, field.Id, newText); };
                fieldBox.AddChild(lineEdit);
            }
            else if (field.Type == "dropdown")
            {
                CarouselButton optionButton = new CarouselButton();
                string val = field.DefaultValueString;
                if (hasValue && element.ValueKind == System.Text.Json.JsonValueKind.String) val = element.GetString();
                int idx = 0; int selectedIdx = 0;
                if (field.Options != null)
                {
                    foreach (var option in field.Options)
                    {
                        optionButton.AddItem(option.Key, idx);
                        optionButton.SetItemMetadata(idx, option.Value);
                        if (option.Value == val) selectedIdx = idx;
                        idx++;
                    }
                }
                optionButton.Select(selectedIdx);
                optionButton.ItemSelected += (long index) => {
                    string selectedValue = optionButton.GetItemMetadata((int)index).AsString();
                    appInstance.emulatorManager.SaveEmulatorSetting(slug, field.Id, selectedValue);
                };
                fieldBox.AddChild(optionButton);
            }

            else if (field.Type == "usb_bluetooth_adapter")
            {
                CarouselButton adapterButton = new CarouselButton();
                string savedIdentifier = hasValue && element.ValueKind == System.Text.Json.JsonValueKind.String ? element.GetString() : "";
                var adapterChoices = new List<(string Label, string Identifier)> { ("Automatic", "") };

                foreach (UsbBluetoothAdapter adapter in UsbBluetoothAdapters.List())
                {
                    string adapterName = string.IsNullOrEmpty(adapter.Name) ? "Bluetooth Adapter" : adapter.Name;
                    adapterChoices.Add(($"{adapterName} ({adapter.Identifier})", adapter.Identifier));
                }

                if (!adapterChoices.Any(choice => choice.Identifier == savedIdentifier))
                {
                    adapterChoices.Add(($"Not Found ({savedIdentifier})", savedIdentifier));
                }

                for (int choiceIndex = 0; choiceIndex < adapterChoices.Count; choiceIndex++)
                {
                    adapterButton.AddItem(adapterChoices[choiceIndex].Label, choiceIndex);
                    adapterButton.SetItemMetadata(choiceIndex, adapterChoices[choiceIndex].Identifier);
                }

                adapterButton.Select(adapterChoices.FindIndex(choice => choice.Identifier == savedIdentifier));
                adapterButton.ItemSelected += (long index) =>
                {
                    appInstance.emulatorManager.SaveEmulatorSetting(slug, field.Id, adapterButton.GetItemMetadata((int)index).AsString());
                };
                fieldBox.AddChild(adapterButton);
            }

            var entry = settingsListEntryScene.Instantiate<SettingsListEntry>();
            entry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(fieldBox);
            vbox.AddChild(entry);
        }
    }

    private static void AddSettingsCategoryHeader(VBoxContainer vbox, string categoryName)
    {
        Label categoryLabel = new Label();
        categoryLabel.Text = categoryName;
        categoryLabel.ThemeTypeVariation = "CaptionLabel";

        MarginContainer categoryMargin = new MarginContainer();
        categoryMargin.AddThemeConstantOverride("margin_top", 16);
        categoryMargin.AddThemeConstantOverride("margin_bottom", 4);
        categoryMargin.AddThemeConstantOverride("margin_left", 5);
        categoryMargin.AddChild(categoryLabel);
        vbox.AddChild(categoryMargin);
    }

    private void AddSavesStayWithOtherEmulatorWarning(VBoxContainer vbox, string selectedEmulatorDisplayName, List<string> emulatorsHoldingSaves)
    {
        Label warningLabel = new Label();
        warningLabel.Text = $"Saves made with {string.Join(" and ", emulatorsHoldingSaves)} stay there.";
        warningLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        warningLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        warningLabel.ThemeTypeVariation = "WarningLabel";

        var warningEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        warningEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(warningLabel);
        vbox.AddChild(warningEntry);
    }

    private void AddCoreSelector(VBoxContainer vbox, EmulatorMeta meta, string systemSlug, List<string> selectableCores)
    {
        HBoxContainer coreBox = new HBoxContainer();
        Label coreLabel = new Label();
        coreLabel.Text = "Core";
        coreLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        coreBox.AddChild(coreLabel);

        CarouselButton coreOptionButton = new CarouselButton();
        string selectedCore = appInstance.emulatorManager.ResolveSelectedCore(meta, systemSlug);
        int selectedCoreIndex = 0;

        for (int coreIndex = 0; coreIndex < selectableCores.Count; coreIndex++)
        {
            coreOptionButton.AddItem(selectableCores[coreIndex], coreIndex);
            coreOptionButton.SetItemMetadata(coreIndex, selectableCores[coreIndex]);

            if (selectableCores[coreIndex] == selectedCore)
            {
                selectedCoreIndex = coreIndex;
            }
        }

        coreOptionButton.Select(selectedCoreIndex);

        string shownCore = selectedCore;
        CheckButton coreInstalledCheckbox = null;

        coreOptionButton.ItemSelected += (long index) =>
        {
            shownCore = coreOptionButton.GetItemMetadata((int)index).AsString();
            appInstance.configManager.SavePreferredCore(systemSlug, shownCore);
            coreInstalledCheckbox?.SetPressedNoSignal(appInstance.configManager.IsAndroidCoreSetUp(shownCore));
        };

        coreBox.AddChild(coreOptionButton);

        var coreEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        coreEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(coreBox);
        vbox.AddChild(coreEntry);

        if (!AndroidApps.IsAvailable || string.IsNullOrEmpty(selectedCore))
        {
            return;
        }

        HBoxContainer installedBox = new HBoxContainer();
        Label installedLabel = new Label();
        installedLabel.Text = "Installed in RetroArch";
        installedLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        installedBox.AddChild(installedLabel);

        coreInstalledCheckbox = new CheckButton();
        coreInstalledCheckbox.ButtonPressed = appInstance.configManager.IsAndroidCoreSetUp(shownCore);
        coreInstalledCheckbox.Toggled += (bool isInstalled) =>
        {
            if (isInstalled)
            {
                appInstance.configManager.SaveAndroidCoreSetUp(shownCore);
            }

            else
            {
                appInstance.configManager.ForgetAndroidCoreSetUp(shownCore);
            }
        };
        installedBox.AddChild(coreInstalledCheckbox);

        var installedEntry = settingsListEntryScene.Instantiate<SettingsListEntry>();
        installedEntry.GetNode<MarginContainer>("PanelContainer/ContentMargin").AddChild(installedBox);
        vbox.AddChild(installedEntry);
    }

    private static string BuildSectionNodeName(string sectionName)
    {
        var nodeNameBuilder = new System.Text.StringBuilder();

        foreach (char sectionNameCharacter in sectionName ?? "")
        {
            if (!char.IsWhiteSpace(sectionNameCharacter) && Array.IndexOf(GodotReservedNodeNameCharacters, sectionNameCharacter) < 0)
            {
                nodeNameBuilder.Append(sectionNameCharacter);
            }
        }

        return nodeNameBuilder.Length == 0 ? "Section" : nodeNameBuilder.ToString();
    }

    // Shows one section's options, as choosing it in the list does.
    public void ShowSettingsSection(string sectionName)
    {
        OnSettingsTreeItemSelected(sectionName);
    }

    private void OnSettingsTreeItemSelected(string sectionName)
    {
        if (mainScene.settingsSectionsTree == null || mainScene.sectionOptionsContainer == null)
        {
            return;
        }

        foreach (Node child in mainScene.sectionOptionsContainer.GetChildren())
        {
            if (child is Control control)
            {
                control.Visible = false;
            }
        }

        string nodeName = BuildSectionNodeName(sectionName);
        var activePanel = mainScene.sectionOptionsContainer.GetNodeOrNull<Control>(nodeName);

        if (activePanel != null)
        {
            activePanel.Visible = true;
        }
    }

    private string DescribeInputLayerAvailability()
    {
        if (appInstance.inputLayer == null)
        {
            return "Unavailable";
        }

        if (appInstance.inputLayer.ResolveConsent() != InputLayerConsent.SteamInput)
        {
            return "Emulators Use Their Own Controller Settings";
        }

        return ControllerSetupMethod.IsLaunchedThroughSteam ? "Steam Handles Your Controllers" : "Start the App From Steam to Use It";
    }

}
