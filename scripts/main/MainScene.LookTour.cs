using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

// For testing: --ui-capture-looks=<file> goes through the looks in a text file while the app runs, one
// "style|background|theme" a line, and saves a picture of each next to --ui-capture's picture. The line's
// number is the picture's name. It prints how long the graphics card and GillCube took for each frame.
public partial class MainScene
{
    private const double LookSettleSeconds = 1.2;
    private const int LookMeasuredFrames = 45;

    private async Task CaptureLookTour()
    {
        if (CaptureArgument("--ui-capture-looks=") is not string listPath)
        {
            return;
        }

        string folder = Path.GetDirectoryName(CaptureArgument(LayoutCaptureArgumentPrefix));
        Rid viewport = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        int number = 0;

        foreach (string line in File.ReadAllLines(listPath))
        {
            if (line.Split('|') is not { Length: 3 } look)
            {
                continue;
            }

            previewStyleName = look[0].Trim();
            PreviewAppearance(look[2].Trim(), look[1].Trim());
            await ToSignal(GetTree().CreateTimer(LookSettleSeconds), SceneTreeTimer.SignalName.Timeout);

            double cardTime = 0;
            double appTime = 0;

            for (int frame = 0; frame < LookMeasuredFrames; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                cardTime += RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
                appTime += RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport);
            }

            QueueRedraw();
            await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, $"look{number:000}.png"));
            GD.Print(FormattableString.Invariant($"[Look] {number:000} {line}: card {cardTime / LookMeasuredFrames:0.00} ms, app {appTime / LookMeasuredFrames:0.00} ms"));
            number++;
        }
    }
}
