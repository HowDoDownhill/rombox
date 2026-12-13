using Godot;

[GlobalClass]
public partial class ProgressPanel : UiPanel
{
    [Export] public Label statusLabel;
    [Export] public ProgressBar progressBar;

    // The panel's size in the scene, which fits one line of text.
    private Vector2 oneLineMinimumSize;

    public override void _Ready()
    {
        base._Ready();
        oneLineMinimumSize = CustomMinimumSize;

        if (statusLabel != null)
        {
            statusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }
    }

    public void ShowStatus(string status, float percent = 0f)
    {
        SetStatus(status);
        SetProgress(percent);
        Open();
    }

    // A long message wraps onto more lines, and the panel grows taller to keep them inside it.
    public void SetStatus(string status)
    {
        if (statusLabel == null)
        {
            return;
        }

        statusLabel.Text = status;
        int extraLines = Mathf.Max(0, statusLabel.GetLineCount() - 1);
        CustomMinimumSize = new Vector2(oneLineMinimumSize.X, oneLineMinimumSize.Y + extraLines * statusLabel.GetLineHeight());
    }

    public void SetProgress(float percent)
    {
        if (progressBar != null) progressBar.Value = percent;
    }
}
