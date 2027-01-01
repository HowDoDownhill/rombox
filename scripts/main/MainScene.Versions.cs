using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

// A game the library has in several versions is one game in the list. The player picks the version
// when they first get it, and can change it from the game's menu.
public partial class MainScene
{
    private Button gameVersionButton;
    private bool isAskingForVersion;

    private void AddGameVersionButton()
    {
        gameVersionButton = new Button { Text = "Game Version", ThemeTypeVariation = "ListButton", Alignment = HorizontalAlignment.Left, Visible = false };
        startMenuPanel.getRecompButton.AddSibling(gameVersionButton);
        gameVersionButton.Pressed += async () => await AskForVersionAsync(GameListHandler.currentlySelectedGame);
        startMenuPanel.AboutToOpen += () => gameVersionButton.Visible = GameListHandler?.VersionsToChooseFrom(GameListHandler.currentlySelectedGame).Count > 1;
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
            int picked = await overlays.ChooseAsync($"Which version of {GameVersions.DetailsOf(game).Name}?", labels, selected: Math.Max(0, versions.ToList().FindIndex(version => version.Id == game.Id)));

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
