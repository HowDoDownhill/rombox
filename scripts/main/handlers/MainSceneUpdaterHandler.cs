using Godot;
using System.Linq;
using System;

public class MainSceneUpdaterHandler
{
    private MainScene mainScene;
    private AppInstance appInstance;
    private AppUpdater appUpdater;
    private string pendingUpdateVersion;
    private FeedMessage updateMessage;
    private int shownUpdatePercent;

    public MainSceneUpdaterHandler(MainScene mainScene, AppInstance appInstance)
    {
        this.mainScene = mainScene;
        this.appInstance = appInstance;
    }

    public void InitUpdater()
    {
        appUpdater = mainScene.GetNodeOrNull<AppUpdater>("/root/AppUpdater");

        if (appUpdater != null)
        {
            appUpdater.UpdateAvailable += OnUpdateAvailable;
            appUpdater.UpdateDownloadProgress += OnUpdateDownloadProgress;
            appUpdater.UpdateDownloadCompleted += OnUpdateDownloadCompleted;

            // A question about an update would cover the picture that --ui-capture takes.
            if (!OS.GetCmdlineUserArgs().Any(argument => argument.StartsWith("--ui-capture=")))
            {
                _ = appUpdater.CheckForUpdatesAsync();
            }
        }
    }

    public void Detach()
    {
        if (appUpdater == null)
        {
            return;
        }

        appUpdater.UpdateAvailable -= OnUpdateAvailable;
        appUpdater.UpdateDownloadProgress -= OnUpdateDownloadProgress;
        appUpdater.UpdateDownloadCompleted -= OnUpdateDownloadCompleted;
    }

    private void OnUpdateAvailable(string version, string releaseNotes)
    {
        pendingUpdateVersion = version;
        mainScene.changelogPanel?.ShowUpdate(version, releaseNotes);
    }

    private void OnUpdateDownloadProgress(float progress)
    {
        int percent = (int)(progress * 100.0f);

        if (percent != shownUpdatePercent)
        {
            shownUpdatePercent = percent;
            updateMessage?.Update(UpdateTitle, $"Downloading... {percent}%");
        }
    }

    private async void OnUpdateDownloadCompleted(bool success)
    {
        if (success)
        {
            await RestartOnceIdle();
        }
        else
        {
            IsUpdating = false;
            updateMessage?.Finish(UpdateTitle, appUpdater.IsVersionMissing ? "This version can't be downloaded." : "The download didn't finish. Try again later.", MessageKind.Problem);
            mainScene.NetplayHandler?.RefreshAfterUpdateChange();
        }
    }

    private string UpdateTitle => $"GillCube {pendingUpdateVersion}";

    private const string UpdateMessageKey = "rombox update";
    private const float RestartNoticeSeconds = 3.0f;
    private const float IdleCheckSeconds = 1.0f;

    private bool IsBusy => appInstance.emulatorManager.IsEmulatorLaunching
        || appInstance.emulatorManager.IsEmulatorRunning
        || appInstance.downloadManager.HasUnfinishedTransfers
        || appInstance.netplayLobby is { IsInLobby: true, NeedsOwnUpdate: false };

    // The player can use GillCube while the update downloads, so a game or another download may be
    // running when it is done. The restart waits for both. It also waits for a lobby, except one this
    // player can only play in after the update.
    private async System.Threading.Tasks.Task RestartOnceIdle()
    {
        if (IsBusy)
        {
            updateMessage?.Finish(UpdateTitle, "Download finished. GillCube restarts once games are closed and downloads are done.");
        }

        while (true)
        {
            while (IsBusy)
            {
                if (!await WaitInScene(IdleCheckSeconds)) { return; }
            }

            mainScene.feed?.Post(UpdateTitle, "Download finished. Restarting GillCube...", MessageKind.Done, UpdateMessageKey);

            if (!await WaitInScene(RestartNoticeSeconds)) { return; }

            if (!IsBusy)
            {
                appUpdater.ApplyUpdateAndRestart();
                return;
            }
        }
    }

    // False when the main screen closed in the meantime.
    private async System.Threading.Tasks.Task<bool> WaitInScene(float seconds)
    {
        if (!GodotObject.IsInstanceValid(mainScene) || !mainScene.IsInsideTree())
        {
            return false;
        }

        await mainScene.ToSignal(mainScene.GetTree().CreateTimer(seconds), "timeout");
        return GodotObject.IsInstanceValid(mainScene) && mainScene.IsInsideTree();
    }

    public void OnAcceptUpdatePressed()
    {
        mainScene.changelogPanel?.Close();

        StartUpdate();
    }

    // True from the start of the download until the restart, or until the download fails.
    public bool IsUpdating { get; private set; }

    // A copy run from the Godot editor is the project folder itself, so it never updates.
    public static bool CanUpdate => !OS.HasFeature("editor");

    // Gets the version the other players in the lobby have, written like its release tag: 1.6.49.
    public void UpdateForLobby(string version)
    {
        if (!CanUpdate || IsUpdating)
        {
            return;
        }

        pendingUpdateVersion = version;
        StartUpdate();
        mainScene.NetplayHandler?.RefreshAfterUpdateChange();
    }

    private void StartUpdate()
    {
        if (appUpdater == null || IsUpdating || string.IsNullOrEmpty(pendingUpdateVersion))
        {
            return;
        }

        IsUpdating = true;
        shownUpdatePercent = 0;
        updateMessage = mainScene.feed?.Begin(UpdateTitle, "Downloading...", UpdateMessageKey);

        _ = appUpdater.DownloadUpdateAsync(pendingUpdateVersion);
    }

    public void OnCancelUpdatePressed()
    {
        mainScene.changelogPanel?.Close();
    }
}
