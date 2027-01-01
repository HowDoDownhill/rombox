using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

// Offers to add GillCube to Steam and start it from there, and does the work when the user agrees:
// close Steam if a shortcut has to be written, write it with artwork and Steam Input turned on,
// then start the shortcut through Steam and quit this copy.
public class MainSceneSteamHandler
{
    private const float StatusVisibleSeconds = 2.0f;

    private const int AcceptChoice = 0;
    public const int NotNowChoice = 1;
    private const int NeverChoice = 2;

    private readonly MainScene mainScene;
    private readonly AppInstance appInstance;

    public event Action ShortcutChanged;

    public MainSceneSteamHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
    }

    private const string Benefits = "Open GillCube from your Steam library and use your controllers in every game.\n";

    private const string WhatYouMiss = "If you skip this, you'll set up your controllers in each emulator yourself.";

    public static string BuildOfferBody(SteamShortcutState state)
    {
        string heading = state switch
        {
            SteamShortcutState.Current => "[b]Open GillCube from Steam?[/b]\n\nGillCube is already in your Steam library.\n",
            SteamShortcutState.Outdated => "[b]Fix GillCube's Steam shortcut?[/b]\n\nYour Steam shortcut is out of date.\n",
            _ => "[b]Add GillCube to Steam?[/b]\n\n"
        };

        string howItWorks = state == SteamShortcutState.Current
            ? "GillCube will close and reopen from Steam."
            : "If Steam is open, it will restart. GillCube will then reopen from Steam.";

        return heading + Benefits + "\n" + WhatYouMiss + "\n\n" + howItWorks;
    }

    private static IReadOnlyList<string> OfferChoices(SteamShortcutState state)
    {
        string accept = state switch
        {
            SteamShortcutState.Current => "Restart Through Steam (Recommended)",
            SteamShortcutState.Outdated => "Fix and Restart Through Steam (Recommended)",
            _ => "Add to Steam and Restart (Recommended)"
        };

        return new[] { accept, "Not Now", "Don't Ask Again" };
    }

    // Shows the offer when it can help: a desktop build started outside Steam, with Steam installed.
    // Returns whether it was shown, so the next startup prompt can wait for it.
    public bool OfferIfUseful()
    {
        if (!SteamShortcuts.IsSupportedPlatform || SteamShortcuts.IsLaunchedThroughSteam || !appInstance.configManager.OfferSteamLaunch)
        {
            return false;
        }

        if (mainScene.changelogPanel == null || mainScene.panelStack.HasOpenPanel)
        {
            return false;
        }

        SteamShortcutState state = SteamShortcuts.GetState();

        if (state == SteamShortcutState.SteamNotFound)
        {
            return false;
        }

        mainScene.changelogPanel.ShowChoices(ChangelogPanel.PromptSubject.SteamLaunchOffer, BuildOfferBody(state), OfferChoices(state), AcceptChoice);
        return true;
    }

    public void OnOfferChoiceMade(int choiceIndex)
    {
        if (choiceIndex == AcceptChoice)
        {
            StartThroughSteam();
            return;
        }

        if (choiceIndex == NeverChoice)
        {
            appInstance.configManager.SaveOfferSteamLaunch(false);
            GD.Print("[Steam] the user chose not to be asked about starting through Steam again.");
        }

        mainScene.InputHandler.OfferControllerLayerIfNotYetAsked();
    }

    // Adds or repairs the shortcut as needed, then restarts this app through Steam.
    public async void StartThroughSteam()
    {
        if (!SteamShortcuts.IsSupportedPlatform)
        {
            return;
        }

        if (appInstance.downloadManager?.HasUnfinishedTransfers == true)
        {
            ShowOutcome("Downloads are still running", "Wait for them to finish, then choose Add to Steam in Settings > Input Settings.");
            return;
        }

        SteamShortcutState state = SteamShortcuts.GetState();

        if (state == SteamShortcutState.SteamNotFound)
        {
            ShowOutcome("Steam wasn't found", "Install Steam and sign in, then choose Add to Steam in Settings > Input Settings.");
            return;
        }

        if (state == SteamShortcutState.Current)
        {
            // Artwork and Steam Input can only be written while Steam is closed.
            if (!SteamShortcuts.IsSteamRunning())
            {
                SteamShortcuts.AddOrUpdateThisApp(ShouldEnableSteamInput());
            }

            await RelaunchThroughSteam();
            return;
        }

        if (SteamShortcuts.IsSteamRunning())
        {
            mainScene.changelogPanel?.ShowPrompt(
                ChangelogPanel.PromptSubject.SteamRestart,
                "[b]Restart Steam?[/b]\n\nGillCube will close Steam, add itself, and reopen from Steam.",
                "Restart Steam",
                "Not Now");
            return;
        }

        await AddAndRelaunch();
    }

    public async void RestartSteamThenAddAndRelaunch()
    {
        ShowStatus("Closing Steam...");
        await SteamShortcuts.CloseSteam();

        if (SteamShortcuts.IsSteamRunning())
        {
            ShowOutcome("Steam didn't close", "Close Steam yourself, then choose Add to Steam in Settings > Input Settings.");
            return;
        }

        await AddAndRelaunch();
    }

    // Asks before closing GillCube and Steam to write the Steam library entry again.
    public void OfferToFixEntryAndRestartSteam()
    {
        if (!SteamShortcuts.IsSupportedPlatform)
        {
            return;
        }

        if (appInstance.downloadManager?.HasUnfinishedTransfers == true)
        {
            ShowOutcome("Downloads are still running", "Wait for them to finish, then choose Fix Steam Entry and Restart Steam in Settings > Input Settings.");
            return;
        }

        if (SteamShortcuts.GetState() == SteamShortcutState.SteamNotFound)
        {
            ShowOutcome("Steam wasn't found", "Install Steam and sign in, then choose Add to Steam in Settings > Input Settings.");
            return;
        }

        string steamInputPart = ShouldEnableSteamInput() ? ", with its artwork and Steam Input turned on" : ", with its artwork";

        mainScene.changelogPanel?.ShowPrompt(
            ChangelogPanel.PromptSubject.SteamEntryFix,
            "[b]Fix the Steam entry and restart Steam?[/b]\n\nGillCube and Steam will close. GillCube writes its Steam library entry again" + steamInputPart + ". Steam then reopens and starts GillCube.",
            "Fix and Restart Steam",
            "Cancel");
    }

    public async void FixEntryAndRestartSteam()
    {
        if (!SteamShortcuts.StartFixAndRestartSteam(ShouldEnableSteamInput()))
        {
            ShowOutcome("GillCube couldn't start the fix", "Nothing was changed. Close Steam yourself and try again.");
            return;
        }

        ShowStatus("Restarting Steam...");
        await mainScene.ToSignal(mainScene.GetTree().CreateTimer(StatusVisibleSeconds), "timeout");
        GD.Print("[Steam] quitting so the Steam entry can be fixed.");
        mainScene.GetTree().Quit();
    }

    private bool ShouldEnableSteamInput()
    {
        return appInstance.configManager.ControllerMappingConsent != ConfigManager.ControllerMappingConsentDeclined;
    }

    private async Task AddAndRelaunch()
    {
        ShowStatus("Adding GillCube to Steam...");
        SteamShortcutResult result = SteamShortcuts.AddOrUpdateThisApp(ShouldEnableSteamInput());
        ShortcutChanged?.Invoke();

        if (result == SteamShortcutResult.SteamNotFound || result == SteamShortcutResult.Failed)
        {
            if (result == SteamShortcutResult.SteamNotFound)
            {
                ShowOutcome("Steam wasn't found", "Install Steam and sign in, then choose Add to Steam in Settings > Input Settings.");
            }

            else
            {
                ShowOutcome("GillCube couldn't add itself to Steam", "In Steam, choose Games > Add a Non-Steam Game to My Library and pick GillCube. Then choose Enable Steam Input in its Properties > Controller.");
            }

            SteamShortcuts.OpenSteamLibrary();
            return;
        }

        await RelaunchThroughSteam();
    }

    private async Task RelaunchThroughSteam()
    {
        ShowStatus("Starting GillCube through Steam...");
        SteamShortcuts.LaunchThroughSteam();
        await mainScene.ToSignal(mainScene.GetTree().CreateTimer(StatusVisibleSeconds), "timeout");
        GD.Print("[Steam] quitting so Steam's copy takes over.");
        mainScene.GetTree().Quit();
    }

    private const string MessageKey = "steam";

    // What is being done right now. It stays up until the next step, the outcome or the restart.
    private void ShowStatus(string status)
    {
        mainScene.feed?.Begin(status, key: MessageKey);
    }

    private void ShowOutcome(string title, string text)
    {
        mainScene.feed?.Post(title, text, MessageKind.Problem, MessageKey);
    }

    public static string DescribeLibraryStatus()
    {
        if (SteamShortcuts.IsLaunchedThroughSteam)
        {
            return "Running Through Steam";
        }

        return SteamShortcuts.GetState() switch
        {
            SteamShortcutState.Current => "In Your Steam Library",
            SteamShortcutState.Outdated => "Steam Shortcut Out of Date",
            SteamShortcutState.SteamNotFound => "Steam Not Found",
            _ => "Not in Your Steam Library"
        };
    }

    public static string DescribeLibraryAction()
    {
        return SteamShortcuts.GetState() switch
        {
            SteamShortcutState.Current => "Restart Through Steam",
            SteamShortcutState.Outdated => "Fix Steam Shortcut",
            _ => "Add to Steam"
        };
    }
}
