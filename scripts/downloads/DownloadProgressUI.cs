using Godot;
using System.Collections.Generic;

public partial class DownloadProgressUI : Panel
{
    [Export] private VBoxContainer downloadsVBox;
    [Export] private PackedScene downloadEntryScene;
    [Export] private Button cancelDownloadButton;
    
    private Dictionary<string, DownloadEntryUI> downloadEntries = new Dictionary<string, DownloadEntryUI>();
    private string currentlySelectedFile;
    private AppInstance appInstance;

    public void CycleSelection(int direction)
    {
        var children = downloadsVBox.GetChildren();

        if (children.Count == 0)
        {
            return;
        }

        var entries = new List<DownloadEntryUI>();

        foreach (var child in children)
        {
            if (child is DownloadEntryUI entry)
            {
                entries.Add(entry);
            }
            else if (child is MarginContainer mc && mc.GetChildCount() > 0 && mc.GetChild(0) is DownloadEntryUI mcEntry)
            {
                entries.Add(mcEntry);
            }
        }

        if (entries.Count == 0)
        {
            return;
        }

        DownloadEntryUI current = null;

        if (!string.IsNullOrEmpty(currentlySelectedFile) && downloadEntries.TryGetValue(currentlySelectedFile, out var e))
        {
            current = e;
        }

        int index = -1;

        if (current != null)
        {
            index = entries.IndexOf(current);
        }

        if (index == -1)
        {
            entries[0].GrabFocus();
            return;
        }

        index += direction;

        if (index < 0)
        {
            index = entries.Count - 1;
        }

        if (index >= entries.Count)
        {
            index = 0;
        }

        entries[index].GrabFocus();
    }

    public void CancelSelectedDownload()
    {
        OnCancelDownloadButtonPressed();
    }

    // The item under the selection, by the name it shows. Null with an empty list.
    public string SelectedEntryName => currentlySelectedFile;

    // Raised when the selection moves, so the footer can offer what fits the selected item.
    public event System.Action SelectionChanged;

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        
        appInstance.downloadManager.DownloadProgressUpdated += OnDownloadProgressUpdated;
        appInstance.downloadManager.DownloadCompleted += OnDownloadCompleted;
        appInstance.downloadManager.DownloadStageChanged += OnDownloadStageChanged;
        appInstance.downloadManager.QueueChanged += OnOrderChanged;
        appInstance.emulatorManager.BuildQueueChanged += OnOrderChanged;

        if (cancelDownloadButton != null)
        {
            cancelDownloadButton.Pressed += OnCancelDownloadButtonPressed;
        }
    }

    public override void _ExitTree()
    {
        if (appInstance?.downloadManager == null)
        {
            return;
        }

        appInstance.downloadManager.DownloadProgressUpdated -= OnDownloadProgressUpdated;
        appInstance.downloadManager.DownloadCompleted -= OnDownloadCompleted;
        appInstance.downloadManager.DownloadStageChanged -= OnDownloadStageChanged;
        appInstance.downloadManager.QueueChanged -= OnOrderChanged;
        appInstance.emulatorManager.BuildQueueChanged -= OnOrderChanged;
    }

    // Downloads and builds each have a line of their own. -1 is one place sooner, 1 one place later.
    public bool CanMoveSelected(int direction)
    {
        return !string.IsNullOrEmpty(currentlySelectedFile)
            && (appInstance.downloadManager.CanMoveInQueue(currentlySelectedFile, direction) || appInstance.emulatorManager.CanMoveBuild(currentlySelectedFile, direction));
    }

    public void MoveSelected(int direction)
    {
        if (!CanMoveSelected(direction))
        {
            return;
        }

        if (appInstance.downloadManager.CanMoveInQueue(currentlySelectedFile, direction))
        {
            appInstance.downloadManager.MoveInQueue(currentlySelectedFile, direction);
        }

        else
        {
            appInstance.emulatorManager.MoveBuild(currentlySelectedFile, direction);
        }
    }

    private void OnOrderChanged()
    {
        SortEntries();
        SelectionChanged?.Invoke();
    }

    // What runs outside the lines comes first, then the downloads and the builds in their order.
    private void SortEntries()
    {
        List<string> order = appInstance.downloadManager.QueuedNames;
        order.AddRange(appInstance.emulatorManager.WaitingBuildNames);
        int place = downloadsVBox.GetChildCount() - 1;

        for (int index = order.Count - 1; index >= 0; index--)
        {
            if (downloadEntries.TryGetValue(order[index], out DownloadEntryUI entry) && entry.GetParent() is MarginContainer wrapper && !wrapper.IsQueuedForDeletion())
            {
                downloadsVBox.MoveChild(wrapper, place--);
            }
        }
    }

    private void OnDownloadProgressUpdated(string fileName, long current, long total, string gameId)
    {
        if (!downloadEntries.ContainsKey(fileName))
        {
            if (downloadEntryScene == null)
            {
                GD.PrintErr("DownloadProgressUI: DownloadEntryScene is not assigned!");
                return;
            }

            var entryUi = downloadEntryScene.Instantiate<DownloadEntryUI>();
            var entryWrapper = new MarginContainer();
            entryWrapper.AddThemeConstantOverride("margin_left", 5);
            entryWrapper.AddThemeConstantOverride("margin_right", 5);
            entryWrapper.AddThemeConstantOverride("margin_top", 5);
            entryWrapper.AddThemeConstantOverride("margin_bottom", 5);
            entryWrapper.AddChild(entryUi);
            downloadsVBox.AddChild(entryWrapper);
            
            entryUi.SetFileName(fileName, gameId);
            entryUi.EntrySelected += OnEntrySelected;
            
            downloadEntries[fileName] = entryUi;
            SortEntries();
            
            if (string.IsNullOrEmpty(currentlySelectedFile))
            {
                OnEntrySelected(fileName);
            }
        }

        var entry = downloadEntries[fileName];
        entry.UpdateProgress(current, total);
    }

    private void OnEntrySelected(string selectedFile)
    {
        if (!string.IsNullOrEmpty(currentlySelectedFile) && downloadEntries.TryGetValue(currentlySelectedFile, out var oldEntry))
        {
            oldEntry.Unhighlight();
        }

        currentlySelectedFile = selectedFile;

        if (downloadEntries.TryGetValue(currentlySelectedFile, out var newEntry))
        {
            newEntry.Highlight();
        }

        SelectionChanged?.Invoke();
    }

    private void OnDownloadStageChanged(string fileName, string stageDescription)
    {
        if (downloadEntries.TryGetValue(fileName, out var entry))
        {
            entry.SetStage(stageDescription);
        }
    }

    private void OnDownloadCompleted(string fileName, bool success)
    {
        if (downloadEntries.TryGetValue(fileName, out var entry))
        {
            var wrapper = entry.GetParent();
            if (wrapper != null && wrapper is MarginContainer)
            {
                wrapper.QueueFree();
            }
            else
            {
                entry.QueueFree();
            }
            downloadEntries.Remove(fileName);
            
            if (currentlySelectedFile == fileName)
            {
                currentlySelectedFile = null;
                SelectionChanged?.Invoke();
            }
        }
    }

    private void OnCancelDownloadButtonPressed()
    {
        if (string.IsNullOrEmpty(currentlySelectedFile))
        {
            return;
        }

        // A recomp's setup is in the list too. Cancel stops its setup program.
        if (currentlySelectedFile == appInstance.emulatorManager.RecompSetupEntryName)
        {
            appInstance.emulatorManager.StopRecompSetup();
            return;
        }

        if (appInstance.emulatorManager.CancelWaitingBuild(currentlySelectedFile))
        {
            return;
        }

        appInstance.downloadManager.CancelDownload(currentlySelectedFile);
    }
}
