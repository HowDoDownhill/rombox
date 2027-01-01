using Godot;

public partial class MainScene
{
    // Asks to build an installed port for a lobby and puts it in line. Unlike Play, it doesn't start the
    // game afterwards: the host does that for everyone.
    public async System.Threading.Tasks.Task BuildRecompForLobby(Game game, string recompId)
    {
        RecompInstallRecord record = RecompInstaller.ReadRecord(appInstance.configManager, recompId);
        CatalogRecomp entry = RecompLibrary.FindCatalogEntry(recompId);
        string failure = null;
        RecompLaunchPlan plan = record == null ? null : RecompSetup.Plan(appInstance.configManager, record, entry, game, out failure);

        if (failure == RecompSetup.NeedsFileMessage && !isAskingBeforeRecompStart && await ChoosePortFilesAsync(entry, game))
        {
            plan = RecompSetup.Plan(appInstance.configManager, record, entry, game, out _);
        }

        if (plan?.Prepare == null || isAskingBeforeRecompStart)
        {
            return;
        }

        isAskingBeforeRecompStart = true;

        try
        {
            if ((plan.PrepareConfirm != null || plan.GameChange != null) && await AskToBuildAsync(record.Id, record.ProjectName, plan, record.PreparedStamp == null, "Not Now") != true)
            {
                return;
            }
        }

        finally
        {
            isAskingBeforeRecompStart = false;
        }

        appInstance.emulatorManager.QueueRecompBuild(game, record.Id, record.ProjectName);
    }
}
