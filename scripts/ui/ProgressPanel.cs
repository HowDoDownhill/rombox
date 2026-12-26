using FishUI;
using Godot;

[GlobalClass]
public partial class ProgressPanel : UiPanel
{
    [Export] public Label statusLabel;
    [Export] public ProgressBar progressBar;

    // The panel's size in the scene, which fits one line of text.
    private Vector2 oneLineMinimumSize;

    // Takes the label's place for a message with a button's picture in it.
    private RichTextLabel pictureLabel;
    private const int PictureSize = 34;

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
        MeasureAgainOnceLaidOut(status);
    }

    // A message with a button's picture in the middle of it.
    public void ShowStatusWithButton(string before, string buttonPicturePath, string after, float percent = 0f)
    {
        if (statusLabel == null)
        {
            return;
        }

        if (pictureLabel == null)
        {
            pictureLabel = new RichTextLabel
            {
                BbcodeEnabled = true,
                FitContent = true,
                ScrollActive = false,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsVertical = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Ignore
            };
            pictureLabel.AddThemeFontSizeOverride("normal_font_size", statusLabel.GetThemeFontSize("font_size"));
            pictureLabel.AddThemeFontOverride("normal_font", statusLabel.GetThemeFont("font"));
            statusLabel.GetParent().AddChild(pictureLabel);
        }

        string text = $"{Escaped(before)} [img={PictureSize} color=#{Appearance.IconTint.ToHtml()}]{buttonPicturePath}[/img] {Escaped(after)}";
        SetProgress(percent);

        if (!pictureLabel.Visible || pictureLabel.Text != text)
        {
            statusLabel.Text = "";
            statusLabel.Visible = false;
            pictureLabel.AddThemeColorOverride("default_color", statusLabel.GetThemeColor("font_color"));
            pictureLabel.Text = text;
            pictureLabel.Visible = true;
        }

        Open();
        FitPictureLabelOnceLaidOut();
    }

    private static string Escaped(string text) => text.Replace("[", "[lb]");

    private async void FitPictureLabelOnceLaidOut()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (IsInstanceValid(this) && pictureLabel.Visible)
        {
            float extraHeight = Mathf.Max(0, pictureLabel.GetContentHeight() - statusLabel.GetLineHeight());
            CustomMinimumSize = new Vector2(oneLineMinimumSize.X, oneLineMinimumSize.Y + extraHeight);
        }
    }

    // A box that has never been shown has no width yet, so its label counts far too many lines
    // and the box comes out tall. The lines are counted again as the box gets its width, while it
    // is still fading in. A busy screen can take more than one frame to lay it out.
    private const int MeasuringFrames = 10;

    private async void MeasureAgainOnceLaidOut(string status)
    {
        for (int frame = 0; frame < MeasuringFrames; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            if (!IsInstanceValid(this) || statusLabel == null || !statusLabel.Visible || statusLabel.Text != status)
            {
                return;
            }

            SetStatus(status);
        }
    }

    // A long message wraps onto more lines, and the panel grows taller to keep them inside it.
    public void SetStatus(string status)
    {
        if (statusLabel == null)
        {
            return;
        }

        if (pictureLabel != null)
        {
            pictureLabel.Visible = false;
        }

        statusLabel.Visible = true;
        statusLabel.Text = status;
        int extraLines = Mathf.Max(0, statusLabel.GetLineCount() - 1);
        CustomMinimumSize = new Vector2(oneLineMinimumSize.X, oneLineMinimumSize.Y + extraLines * statusLabel.GetLineHeight());
    }

    public void SetProgress(float percent)
    {
        if (progressBar != null) progressBar.Value = percent;
    }
}
