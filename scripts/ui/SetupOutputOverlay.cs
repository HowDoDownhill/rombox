using System;
using System.Collections.Generic;
using FishUI;
using Godot;

// The lines a recomp's setup program has printed, newest last, for the player to read while it
// runs or after it failed. It keeps the last 2,000 lines, so a half-hour build stays light.
public class SetupOutputBuffer
{
    public const int LongestLineCount = 2000;
    private const int LongestLine = 400;

    private readonly Queue<string> lines = new Queue<string>();
    private readonly object gate = new object();
    private long version;

    public void Clear()
    {
        lock (gate)
        {
            lines.Clear();
            version++;
        }
    }

    public void Add(string line)
    {
        lock (gate)
        {
            lines.Enqueue(line.Length > LongestLine ? line.Substring(0, LongestLine) + "..." : line);

            while (lines.Count > LongestLineCount)
            {
                lines.Dequeue();
            }

            version++;
        }
    }

    // The lines as one text, when they changed since the caller's last look. Null when they didn't.
    public string TextIfChanged(ref long seenVersion)
    {
        lock (gate)
        {
            if (seenVersion == version)
            {
                return null;
            }

            seenVersion = version;
            return string.Join("\n", lines);
        }
    }
}

// The detail view of a recomp's setup step: what its program prints, in a fixed-width font, with
// the plain summary and the percentage above it. It follows the newest line until the player
// scrolls up, and follows again once they are back at the bottom. B closes it.
public partial class SetupOutputOverlay : Overlay
{
    private const double SecondsBetweenReads = 0.25;
    private const int ScrollStep = 120;

    private readonly SetupOutputBuffer output;
    private readonly Func<string> summary;
    private readonly Func<int> percent;

    private Label summaryLabel;
    private ProgressBar progressBar;
    private ScrollContainer scroll;
    private Label outputLabel;
    private Label hintLabel;
    private long seenVersion = -1;
    private double secondsSinceRead = SecondsBetweenReads;
    private bool followsNewest = true;

    public SetupOutputOverlay() { }

    // summary gives the line above the output, or null once the setup step is over.
    public SetupOutputOverlay(SetupOutputBuffer output, Func<string> summary, Func<int> percent)
    {
        this.output = output;
        this.summary = summary;
        this.percent = percent;
    }

    protected override void Build(PanelContainer panel)
    {
        Vector2 screen = GetViewportRect().Size;
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(Mathf.Max(640, screen.X * 0.82f), 0) };
        column.AddThemeConstantOverride("separation", 10);
        panel.AddChild(Ui.Pad(column, 18, 20, 18, 20));

        summaryLabel = Ui.Label("", 24);
        summaryLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(summaryLabel);

        progressBar = new ProgressBar { MinValue = 0, MaxValue = 100, ShowPercentage = true, CustomMinimumSize = new Vector2(0, 22) };
        column.AddChild(progressBar);

        scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FocusMode = FocusModeEnum.All,
            CustomMinimumSize = new Vector2(0, Mathf.Max(240, screen.Y * 0.58f))
        };
        column.AddChild(scroll);

        outputLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.Arbitrary,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Top
        };
        outputLabel.AddThemeFontOverride("font", new SystemFont { FontNames = new[] { "Cascadia Mono", "Consolas", "DejaVu Sans Mono", "Menlo", "monospace" } });
        outputLabel.AddThemeFontSizeOverride("font_size", 17);
        scroll.AddChild(outputLabel);

        hintLabel = Ui.Label("", 20, variation: "CaptionLabel");
        column.AddChild(hintLabel);
    }

    public override void _Process(double delta)
    {
        if (output == null || outputLabel == null)
        {
            return;
        }

        secondsSinceRead += delta;

        if (secondsSinceRead < SecondsBetweenReads)
        {
            return;
        }

        secondsSinceRead = 0.0;
        string running = summary?.Invoke();
        summaryLabel.Text = running ?? "The setup has ended. This is what it printed.";
        progressBar.Visible = running != null;
        progressBar.Value = percent?.Invoke() ?? 0;
        hintLabel.Text = followsNewest
            ? "Up and Down scroll.  B goes back."
            : "Up and Down scroll. Scroll to the bottom to follow the newest line again.  B goes back.";

        string text = output.TextIfChanged(ref seenVersion);

        if (text != null)
        {
            outputLabel.Text = text.Length == 0 ? "Nothing printed yet." : text;
        }

        if (followsNewest)
        {
            ScrollToNewest();
        }
    }

    private async void ScrollToNewest()
    {
        // The label has its new height one frame after its text changed.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        if (IsInstanceValid(this) && followsNewest)
        {
            scroll.ScrollVertical = (int)scroll.GetVScrollBar().MaxValue;
        }
    }

    // The output takes focus, so no button of the screen below reacts while the readout is open.
    public override void FocusDefault() => scroll?.GrabFocus();

    public override bool OnRawInput(InputEvent e)
    {
        int direction = e.IsActionPressed("ui_up", true) ? -1 : e.IsActionPressed("ui_down", true) ? 1 : 0;

        if (direction == 0)
        {
            return false;
        }

        ScrollBar bar = scroll.GetVScrollBar();
        int bottom = (int)Math.Max(0, bar.MaxValue - bar.Page);
        scroll.ScrollVertical = Math.Clamp(scroll.ScrollVertical + direction * ScrollStep, 0, bottom);
        followsNewest = scroll.ScrollVertical >= bottom;
        return true;
    }
}
