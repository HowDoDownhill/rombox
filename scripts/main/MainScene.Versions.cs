using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

// A game the library has in several versions is one game in the list. The player picks the version
// when they first get it, and can change it from the game's menu.
public partial class MainScene
{
    private const double LookUpDelaySeconds = 1.0;

    private Button gameVersionButton;
    private Button newFilesButton;
    private bool isAskingForVersion;

    private void AddGameVersionButton()
    {
        gameVersionButton = new Button { Text = "Game Version", ThemeTypeVariation = "ListButton", Alignment = HorizontalAlignment.Left, Visible = false };
        // Among the library's entries, above Jump to Random Game.
        startMenuPanel.randomGameButton.AddSibling(gameVersionButton);
        startMenuPanel.randomGameButton.GetParent().MoveChild(gameVersionButton, startMenuPanel.randomGameButton.GetIndex());
        gameVersionButton.Pressed += async () => await AskForVersionAsync(GameListHandler.currentlySelectedGame);

        newFilesButton = new Button { ThemeTypeVariation = "ListButton", Alignment = HorizontalAlignment.Left, Visible = false };
        gameVersionButton.AddSibling(newFilesButton);
        newFilesButton.Pressed += () => _ = DownloadHandler.DownloadNewFilesAsync(GameListHandler.currentlySelectedGame);

        startMenuPanel.AboutToOpen += () =>
        {
            Game game = GameListHandler?.currentlySelectedGame;
            gameVersionButton.Visible = game != null && GameListHandler.VersionsToChooseFrom(game).Count > 1;
            List<RomFile> missing = game == null ? new List<RomFile>() : DownloadHandler.MissingFilesOf(game);
            newFilesButton.Visible = missing.Count > 0 && !appInstance.downloadManager.IsDownloadingGame(game.Id.ToString());
            newFilesButton.Text = $"Download {MainSceneDownloadHandler.DescribeFiles(game, missing)}";
        };
    }

    // The newest version in the library, when this one is on this device and that one isn't.
    public Game NewerVersionOf(Game game)
    {
        Game newest = GameListHandler.VersionsToChooseFrom(game).FirstOrDefault();
        return newest == null || newest.Id == game.Id || GameListHandler.CheckIfGameIsDownloaded(newest) ? null : newest;
    }

    // The version for the game's facts. All of them while the player has neither picked nor downloaded one.
    public string DescribeVersion(Game game)
    {
        IReadOnlyList<Game> versions = GameListHandler.VersionsToChooseFrom(game);

        if (versions.Count < 2)
        {
            return null;
        }

        if (GameListHandler.CheckIfGameIsDownloaded(game))
        {
            return GameVersions.ShownLabelOf(game) + (NewerVersionOf(game) is Game newer ? $" ({GameVersions.ShownLabelOf(newer)} available)" : "");
        }

        return HasChosenVersion(game) ? GameVersions.ShownLabelOf(game) : string.Join(", ", versions.Select(GameVersions.ShownLabelOf));
    }

    private bool HasChosenVersion(Game game) => appInstance.configManager.ChosenGameVersion(GameVersions.KeyOf(game)) == game.LocalFilename;

    // Once the player stays on a downloaded game, its files are compared with the server's.
    public async void LookUpSelectedGame()
    {
        Game game = GameListHandler.currentlySelectedGame;
        await ToSignal(GetTree().CreateTimer(LookUpDelaySeconds), SceneTreeTimer.SignalName.Timeout);

        if (IsInsideTree() && GameListHandler.currentlySelectedGame == game && await DownloadHandler.LookUpFilesAsync(game)
            && IsInsideTree() && GameListHandler.currentlySelectedGame == game)
        {
            GameListHandler.UpdateDetailsPanelButtons(game);
        }
    }

    // Asks about a newer version of the game, or files it got on the server since it was downloaded.
    // True when the game can start. Each is offered once.
    private async Task<bool> AskAboutGameUpdateAsync(Game game)
    {
        ConfigManager config = appInstance.configManager;
        string name = GameVersions.DetailsOf(game).Name;
        string versionKey = GameVersions.KeyOf(game);

        if (GameListHandler.CheckIfGameIsDownloaded(game) && NewerVersionOf(game) is Game newer && config.MayAskAboutGameUpdate(versionKey, newer.LocalFilename))
        {
            string label = GameVersions.ShownLabelOf(newer);
            int answer = await overlays.ChooseAsync($"Get {label} of {name}?", new List<string> { $"Get {label}", "Play Without Updating" }, $"You have {GameVersions.ShownLabelOf(game)}.");

            if (answer == 0)
            {
                GameListHandler.ChooseVersion(newer);
                DownloadHandler.DownloadGame(newer);
            }

            if (answer != 1)
            {
                return false;
            }

            config.SkipGameUpdate(versionKey, newer.LocalFilename);
        }

        List<RomFile> missing = DownloadHandler.MissingFilesOf(game);
        string filesKey = $"files/{versionKey}/{game.LocalFilename}";
        string offered = string.Join(",", missing.Select(file => file.Id).OrderBy(id => id));

        if (missing.Count > 0 && config.MayAskAboutGameUpdate(filesKey, offered))
        {
            string what = MainSceneDownloadHandler.DescribeFiles(game, missing);
            int answer = await overlays.ChooseAsync($"Download the {(what == "New Files" ? "new files" : what == "DLC" ? what : what.Replace("Update", "update"))} for {name}?", new List<string> { "Download", "Play Without Downloading" });

            if (answer == 0)
            {
                _ = DownloadHandler.DownloadNewFilesAsync(game);
            }

            if (answer != 1)
            {
                return false;
            }

            config.SkipGameUpdate(filesKey, offered);
        }

        return true;
    }

    // True when the pressed button would get the game, and the player hasn't said which version.
    private bool NeedsVersionChoice(Game game, GameActionState action)
    {
        if (action.Kind == GameActionKind.Unavailable || GameListHandler.VersionsToChooseFrom(game).Count < 2
            || appInstance.configManager.ChosenGameVersion(GameVersions.KeyOf(game)) != null
            || GameVersions.Of(game).Any(GameListHandler.CheckIfGameIsDownloaded))
        {
            return false;
        }

        if (action.Kind != GameActionKind.LaunchGame)
        {
            return true;
        }

        // A port that was built already plays without the game's file.
        RecompInstallRecord record = action.RecompId == null ? null : RecompInstaller.ReadRecord(appInstance.configManager, action.RecompId);
        return record != null && record.PreparedStamp == null && record.BuiltFrom == null;
    }

    private async void PlayAfterVersionQuestion(Game game)
    {
        if (await AskForVersionAsync(game) && IsInsideTree() && GameVersions.AreVersionsOfOneGame(GameListHandler.currentlySelectedGame, game))
        {
            OnPlayDownloadButtonPressed();
        }
    }

    // False when the player closed the question.
    private async Task<bool> AskForVersionAsync(Game game)
    {
        IReadOnlyList<Game> versions = GameListHandler.VersionsToChooseFrom(game);

        if (versions.Count < 2 || isAskingForVersion)
        {
            return false;
        }

        isAskingForVersion = true;

        try
        {
            List<string> labels = versions.Select(version => GameVersions.ShownLabelOf(version) + (GameListHandler.CheckIfGameIsDownloaded(version) ? " · Installed" : "")).ToList();
            bool isInUse = HasChosenVersion(game) || GameListHandler.CheckIfGameIsDownloaded(game);
            int selected = isInUse ? Math.Max(0, versions.ToList().FindIndex(version => version.Id == game.Id)) : 0;
            int picked = await overlays.ChooseAsync($"Which version of {GameVersions.DetailsOf(game).Name}?", labels, selected: selected);

            if (picked < 0 || !IsInsideTree())
            {
                return false;
            }

            GameListHandler.ChooseVersion(versions[picked]);
            return true;
        }

        finally
        {
            isAskingForVersion = false;
        }
    }
}
