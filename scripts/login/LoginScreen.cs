using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

public partial class LoginScreen : Control
{
    [ExportGroup("Common Nodes")]
    [Export] private Button loginButton;
    [Export] private Label errorLabel;

    [ExportGroup("RomM Backend")]
    [Export] private LineEdit rommHostInput;
    [Export] private LineEdit rommUserInput;
    [Export] private LineEdit rommPasswordInput;
    [Export] private LineEdit rommApiKeyInput;

    [ExportGroup("Panel Shadow")]
    [Export(PropertyHint.Range, "0,120,1")] private int panelShadowSize = MicaShadow.DefaultSize;
    [Export] private Color panelShadowColor = MicaShadow.DefaultColor;
    [Export] private Vector2 panelShadowOffset = MicaShadow.DefaultOffset;

    private AppInstance appInstance; 

    // Set before coming back here from the library, so the saved accounts are offered.
    public static bool ChooseAccountNext;

    private const string AccountsCaptureArgumentPrefix = "--accounts-capture=";

    private VBoxContainer accountChooser;
    private Control signInForm;
    private ConfigManager.Account removalAsked;

    public const string SetupWizardScenePath = "res://scenes/setup/setup_wizard.tscn";
    
    public override void _Ready()
    {
        StartupTimeline.Mark("login screen");
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        
        loginButton.Pressed += OnLoginButtonPressed;

        // A new install sets up first. A local library has nothing to sign in to.
        if (!appInstance.configManager.SetupComplete || OS.GetCmdlineUserArgs().Any(argument => argument.StartsWith("--setup-capture=")))
        {
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, SetupWizardScenePath);
            return;
        }

        if (appInstance.Library.SourceId != LibrarySources.RomM)
        {
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://scenes/login/loading_screen.tscn");
            return;
        }

        SavedAppearance.Apply(appInstance.configManager);

        PageLook.Surface(this, "TextureRect/Background/PanelContainer");
        var micaMaterial = GD.Load<ShaderMaterial>("res://addons/fishui/assets/materials/mica_panel.tres");
        MicaShadow.AttachToAll(this, micaMaterial, panelShadowColor, panelShadowSize, panelShadowOffset);

        PopulateFieldsFromConfig();
        signInForm = loginButton.GetParent<Control>();

        string capturePath = OS.GetCmdlineUserArgs().FirstOrDefault(argument => argument.StartsWith(AccountsCaptureArgumentPrefix))?.Substring(AccountsCaptureArgumentPrefix.Length);
        bool chooseNow = ChooseAccountNext || capturePath != null;
        ChooseAccountNext = false;
        var config = appInstance.configManager;
        bool isTestRun = MainSceneLibraryHandler.IsReportRequested || SignsInWithKeyOnly;

        if (chooseNow || (config.Accounts.Count > 1 && config.AskWhoAtStart && !isTestRun))
        {
            ShowAccountChooser();

            if (capturePath != null)
            {
                CaptureThenQuit(capturePath);
            }
        }
        else
        {
            FocusFirstControl();
            AttemptAutoLogin();
        }

        ControllerTestKeys.RunIfRequested(this);
    }

    private async void CaptureThenQuit(string capturePath)
    {
        await ToSignal(GetTree().CreateTimer(1.5 + ControllerTestKeys.SecondsNeeded), SceneTreeTimer.SignalName.Timeout);
        GetViewport().GetTexture().GetImage().SavePng(capturePath);
        GetTree().Quit();
    }

    // "Who's playing?": one button for each saved account, and one to sign in as someone new.
    private void ShowAccountChooser()
    {
        accountChooser?.QueueFree();
        removalAsked = null;
        accountChooser = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        accountChooser.AddThemeConstantOverride("separation", 8);
        accountChooser.AddChild(new Label { Text = "Who's playing?", HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(0, 44) });

        var config = appInstance.configManager;
        Button first = null;

        foreach (ConfigManager.Account account in config.Accounts)
        {
            var button = new Button { ThemeTypeVariation = "ListButton", Text = AccountLabel(account), TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            button.SetMeta("account", config.Accounts.ToList().IndexOf(account));
            button.Pressed += () => SignInAs(account);
            button.FocusExited += () =>
            {
                if (removalAsked == account)
                {
                    removalAsked = null;
                    button.Text = AccountLabel(account);
                }
            };
            accountChooser.AddChild(button);

            if (first == null || account == config.CurrentAccount)
            {
                first = button;
            }
        }

        var addButton = new Button { ThemeTypeVariation = "ListButton", Text = "Add Account" };
        addButton.Pressed += ShowEmptySignInForm;
        accountChooser.AddChild(addButton);

        if (config.Accounts.Count > 0)
        {
            accountChooser.AddChild(new Label
            {
                ThemeTypeVariation = "MutedLabel",
                Text = "X or Delete removes an account from this device",
                HorizontalAlignment = HorizontalAlignment.Center
            });
        }

        signInForm.Visible = false;
        signInForm.GetParent().AddChild(accountChooser);
        Callable.From((first ?? addButton).GrabFocus).CallDeferred();
    }

    private static string AccountLabel(ConfigManager.Account account) => $"{account.DisplayName} · {account.DisplayHost}";

    private void HideAccountChooser()
    {
        accountChooser?.QueueFree();
        accountChooser = null;
        signInForm.Visible = true;
    }

    private void SignInAs(ConfigManager.Account account)
    {
        appInstance.configManager.ActivateAccount(account);
        PopulateFieldsFromConfig();
        HideAccountChooser();
        Callable.From(loginButton.GrabFocus).CallDeferred();
        OnLoginButtonPressed();
    }

    private void ShowEmptySignInForm()
    {
        HideAccountChooser();
        rommUserInput.Text = "";
        rommPasswordInput.Text = "";
        rommApiKeyInput.Text = "";

        if (errorLabel != null)
        {
            errorLabel.Text = "";
        }

        Callable.From((string.IsNullOrEmpty(rommHostInput.Text) ? rommHostInput : rommUserInput).GrabFocus).CallDeferred();
    }

    // The first press asks, the second removes.
    private void AskOrRemove(Button button)
    {
        var config = appInstance.configManager;
        int index = button.GetMeta("account").AsInt32();

        if (index < 0 || index >= config.Accounts.Count)
        {
            return;
        }

        ConfigManager.Account account = config.Accounts[index];

        if (removalAsked != account)
        {
            removalAsked = account;
            button.Text = $"Remove {account.DisplayName}? Press again to remove";
            return;
        }

        config.RemoveAccount(account);
        PopulateFieldsFromConfig();
        ShowAccountChooser();
    }

    // With nothing focused, a controller would have nothing to move from.
    private void FocusFirstControl()
    {
        Control first = string.IsNullOrEmpty(rommHostInput.Text) ? rommHostInput : loginButton;
        Callable.From(first.GrabFocus).CallDeferred();
    }

    public override void _Input(InputEvent inputEvent)
    {
        Viewport viewport = GetViewport();
        bool isTyping = viewport.GuiGetFocusOwner() is LineEdit typingField && typingField.IsEditing();
        bool isController = inputEvent is InputEventJoypadButton;

        if (accountChooser != null)
        {
            if (inputEvent.IsActionPressed("DeleteGame") && viewport.GuiGetFocusOwner() is Button focusedButton && focusedButton.HasMeta("account"))
            {
                AskOrRemove(focusedButton);
                viewport.SetInputAsHandled();
                return;
            }
        }
        else if (appInstance.configManager.Accounts.Count > 0 && loginButton != null && !loginButton.Disabled
            && (inputEvent.IsActionPressed("Back") || inputEvent.IsActionPressed("ui_cancel")) && (isController || !isTyping))
        {
            // B leaves the sign-in form for the saved accounts.
            ShowAccountChooser();
            viewport.SetInputAsHandled();
            return;
        }

        if (ControllerPress.IsPress(inputEvent) && viewport.GuiGetFocusOwner() is Control focused && ControllerPress.Press(focused))
        {
            viewport.SetInputAsHandled();
        }
    }

    private void PopulateFieldsFromConfig()
    {
        rommHostInput.Text = appInstance.configManager.RomMHost;
        rommUserInput.Text = appInstance.configManager.RomMUsername;
        rommPasswordInput.Text = appInstance.configManager.RomMPassword;
        rommApiKeyInput.Text = appInstance.configManager.RomMApiKey;
    }

    private async void AttemptAutoLogin()
    {
        if (!string.IsNullOrEmpty(appInstance.configManager.RomMHost) &&
            (!string.IsNullOrEmpty(appInstance.configManager.RomMUsername) || !string.IsNullOrEmpty(appInstance.configManager.RomMApiKey)))
        {
            await Task.Delay(100);
            OnLoginButtonPressed();
        }
    }

    // The BIOS update's test run signs in with the key alone, as the library check's does, so
    // that it sends nothing but GET requests.
    private static bool SignsInWithKeyOnly => OS.GetCmdlineUserArgs().Any(argument => argument.StartsWith(MainScene.BiosUpdateArgumentPrefix));

    private async void OnLoginButtonPressed()
    {
        if (errorLabel != null)
        {
            errorLabel.Text = "Authenticating...";
        }

        loginButton.Disabled = true;

        (bool isSuccess, string errorMessage) result = (false, "An unknown error occurred.");
        
        string host = rommHostInput.Text;
        string username = rommUserInput.Text;
        string password = rommPasswordInput.Text;
        string apiKey = rommApiKeyInput.Text;
        StartupTimeline.Mark("auth start");
        result = await appInstance.rommApi.AuthenticateAsync(username, password, host, apiKey, checkPassword: !MainSceneLibraryHandler.IsReportRequested && !SignsInWithKeyOnly);
        StartupTimeline.Mark("auth done");
        GD.Print($"[Login] sign-in {(result.isSuccess ? "succeeded." : "failed: " + result.errorMessage)}");

        if (result.isSuccess)
        {
            appInstance.configManager.SaveRomMCredentials(host, username, password, apiKey);
            appInstance.configManager.SaveValidLoginLastUsed(true);
        }
        

        if (result.isSuccess)
        {
            if (errorLabel != null)
            {
                errorLabel.Text = "Success!";
            }

            GetTree().ChangeSceneToFile("res://scenes/login/loading_screen.tscn");
        }
        
        else
        {
            if (errorLabel != null)
            {
                errorLabel.Text = result.errorMessage;
            }
        }

        loginButton.Disabled = false;
    }
}
