using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

// Downloads files with progress. The player's games and ports wait their turn in one queue and come
// one at a time, in an order the player can change. Everything else, such as an emulator a game is
// waiting for, starts at once.
public partial class DownloadManager : Node
{
    [Signal]
    public delegate void DownloadProgressUpdatedEventHandler(string fileName, long currentBytes, long totalBytes, string gameId);

    [Signal]
    public delegate void DownloadCompletedEventHandler(string fileName, bool wasSuccessful);

    // A game download that stopped by itself. One the player cancelled doesn't count.
    [Signal]
    public delegate void DownloadFailedEventHandler(string fileName);

    [Signal]
    public delegate void DownloadStageChangedEventHandler(string fileName, string stageDescription);

    private const int TransferBufferSizeBytes = 1024 * 1024;
    private const double DiagnosticsLogIntervalSeconds = 2.0;

    private static readonly System.Net.Http.HttpClient transferClient = new System.Net.Http.HttpClient(HttpHandlers.Create()) { Timeout = Timeout.InfiniteTimeSpan };

    private AppInstance appInstance;

    public override void _Ready()
    {
        appInstance = GetNode<AppInstance>("/root/AppInstance");
        appInstance.downloadManager = this;
    }

    private class ActiveDownloadEntry
    {
        public string fileName;
        public string destinationPath;
        public System.Action<string> completionCallback;
        public string gameId;
        public CancellationTokenSource cancellationSource;
        public ulong startedAtMilliseconds;
        public long bytesDownloaded;
        public long totalBytes;
        public bool hasFinished;
        public bool wasSuccessful;
        public string failureReason;
        public double secondsSinceDiagnosticsLog;
        public long bytesAtLastDiagnosticsLog;
        public bool callerClosesEntry;
        public List<DownloadPart> parts;
        public string stagingFolder;
        public string[] requestHeaders;

        // Set by the main thread. The transfer reads them when its token is cancelled.
        public volatile bool isCancelled;
        public volatile bool isPausing;

        // The transfer that runs now or ran last. Null for a download that hasn't started.
        public Task transferTask;

        public bool IsTransferring => transferTask is { IsCompleted: false };
    }

    // One place in the queue: a game's files, or the download of a port.
    private class QueuePlace
    {
        public string name;
        public ActiveDownloadEntry entry;
        public ExternalTransfer transfer;
        public TaskCompletionSource<bool> turn;
        public string publishedStage;
        public bool IsTransferring => entry != null ? entry.IsTransferring : turn.Task.IsCompleted;
    }

    private readonly object queueGate = new object();
    private readonly List<QueuePlace> queue = new List<QueuePlace>();

    // The queue's names, first in line first.
    public List<string> QueuedNames
    {
        get
        {
            lock (queueGate)
            {
                return queue.Select(place => place.name).ToList();
            }
        }
    }

    // Raised on the main thread when a download joined, left or moved.
    public event System.Action QueueChanged;
    private volatile bool queueHasChanged;

    // One file of a download: where it comes from and where it is written.
    public class DownloadPart
    {
        public string Url;
        public string DestinationPath;

        // How much of the file is on the drive, so that a paused download carries on from there.
        internal long bytesWritten;
        internal string etag;
        internal bool isDone;
    }

    private List<ActiveDownloadEntry> activeDownloadEntries = new List<ActiveDownloadEntry>();

    private readonly Dictionary<string, string> gameIdsAwaitingCallerClose = new Dictionary<string, string>();

    public class ExternalTransfer
    {
        public string displayName;
        public string gameId = "";
        public long bytesTransferred;
        public long totalBytes;
        public string stageDescription;
        public string publishedStageDescription;
        public bool hasFinished;
        public bool wasSuccessful;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<ExternalTransfer, byte> externalTransfers = new System.Collections.Concurrent.ConcurrentDictionary<ExternalTransfer, byte>();

    // With a game id, the game's details panel shows the transfer's progress too.
    public ExternalTransfer BeginExternalTransfer(string displayName, string gameId = "")
    {
        var externalTransfer = new ExternalTransfer { displayName = displayName, gameId = gameId ?? "" };
        externalTransfers.TryAdd(externalTransfer, 0);
        return externalTransfer;
    }

    public void ReportExternalTransferProgress(ExternalTransfer externalTransfer, long bytesTransferred, long totalBytes)
    {
        if (externalTransfer == null)
        {
            return;
        }

        Interlocked.Exchange(ref externalTransfer.bytesTransferred, bytesTransferred);
        Interlocked.Exchange(ref externalTransfer.totalBytes, totalBytes);
    }

    public void ReportExternalTransferStage(ExternalTransfer externalTransfer, string stageDescription)
    {
        if (externalTransfer == null)
        {
            return;
        }

        Volatile.Write(ref externalTransfer.stageDescription, stageDescription);
    }

    public void CompleteExternalTransfer(ExternalTransfer externalTransfer, bool wasSuccessful)
    {
        if (externalTransfer == null)
        {
            return;
        }

        Volatile.Write(ref externalTransfer.wasSuccessful, wasSuccessful);
        Volatile.Write(ref externalTransfer.hasFinished, true);
    }

    private void ProcessExternalTransfers()
    {
        foreach (var externalTransfer in externalTransfers.Keys)
        {
            long bytesTransferred = Interlocked.Read(ref externalTransfer.bytesTransferred);
            long totalBytes = Interlocked.Read(ref externalTransfer.totalBytes);

            if (Volatile.Read(ref externalTransfer.hasFinished))
            {
                externalTransfers.TryRemove(externalTransfer, out _);
                EmitSignal(SignalName.DownloadCompleted, externalTransfer.displayName, Volatile.Read(ref externalTransfer.wasSuccessful));
                continue;
            }

            EmitSignal(SignalName.DownloadProgressUpdated, externalTransfer.displayName, bytesTransferred, totalBytes, externalTransfer.gameId);

            PublishExternalTransferStageIfChanged(externalTransfer);
        }
    }

    private void PublishExternalTransferStageIfChanged(ExternalTransfer externalTransfer)
    {
        string stageDescription = Volatile.Read(ref externalTransfer.stageDescription);

        if (stageDescription == externalTransfer.publishedStageDescription)
        {
            return;
        }

        externalTransfer.publishedStageDescription = stageDescription;

        EmitSignal(SignalName.DownloadStageChanged, externalTransfer.displayName, stageDescription ?? "");
    }

    // Puts a port's download in the queue. turn ends with true when it may start, and with false
    // when the player cancelled it while it waited. LeaveQueue ends its turn. first is for a
    // download the player is sitting and waiting for. Callable from any thread.
    public ExternalTransfer BeginQueuedTransfer(string displayName, bool first, out Task<bool> turn)
    {
        var place = new QueuePlace
        {
            name = displayName,
            transfer = new ExternalTransfer { displayName = displayName, stageDescription = DownloadProgressDisplay.WaitingStage },
            turn = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)
        };

        lock (queueGate)
        {
            queue.Insert(first ? 0 : queue.Count, place);
        }

        externalTransfers.TryAdd(place.transfer, 0);
        queueHasChanged = true;
        turn = place.turn.Task;
        return place.transfer;
    }

    public void LeaveQueue(ExternalTransfer externalTransfer)
    {
        lock (queueGate)
        {
            queue.RemoveAll(place => place.transfer == externalTransfer);
        }

        queueHasChanged = true;
    }

    private void JoinQueue(ActiveDownloadEntry downloadEntry)
    {
        lock (queueGate)
        {
            queue.Add(new QueuePlace { name = downloadEntry.fileName, entry = downloadEntry });
        }

        queueHasChanged = true;
    }

    private void LeaveQueue(ActiveDownloadEntry downloadEntry)
    {
        lock (queueGate)
        {
            queue.RemoveAll(place => place.entry == downloadEntry);
        }

        queueHasChanged = true;
    }

    public bool CanMoveInQueue(string name, int direction)
    {
        lock (queueGate)
        {
            int index = queue.FindIndex(place => place.name == name);
            return index >= 0 && index + direction >= 0 && index + direction < queue.Count;
        }
    }

    // direction is -1 for one place sooner and 1 for one place later.
    public void MoveInQueue(string name, int direction)
    {
        lock (queueGate)
        {
            int index = queue.FindIndex(place => place.name == name);

            if (index < 0 || index + direction < 0 || index + direction >= queue.Count)
            {
                return;
            }

            (queue[index], queue[index + direction]) = (queue[index + direction], queue[index]);
        }

        queueHasChanged = true;
    }

    // The first in line downloads. A game that is overtaken pauses and keeps what it has. A port that
    // already started is small and finishes first.
    private void ServeQueue()
    {
        QueuePlace next = null;

        lock (queueGate)
        {
            QueuePlace running = queue.FirstOrDefault(place => place.IsTransferring);

            if (running == null)
            {
                next = queue.FirstOrDefault(place => place.entry == null || !place.entry.hasFinished);
            }

            else if (running != queue[0] && running.entry != null && !running.entry.isPausing && !running.entry.hasFinished)
            {
                GD.Print($"[Download] pausing file={running.name}; {queue[0].name} goes first.");
                running.entry.isPausing = true;
                running.entry.cancellationSource.Cancel();
            }
        }

        queueHasChanged |= next != null;

        if (next?.entry != null)
        {
            StartTransfer(next.entry);
        }

        else if (next != null)
        {
            ReportExternalTransferStage(next.transfer, "");
            next.turn.TrySetResult(true);
        }

        if (queueHasChanged)
        {
            queueHasChanged = false;
            QueueChanged?.Invoke();
        }
    }

    private void StartTransfer(ActiveDownloadEntry downloadEntry)
    {
        downloadEntry.isPausing = false;
        downloadEntry.cancellationSource?.Dispose();
        downloadEntry.cancellationSource = new CancellationTokenSource();
        downloadEntry.startedAtMilliseconds = Time.GetTicksMsec();
        downloadEntry.bytesAtLastDiagnosticsLog = Interlocked.Read(ref downloadEntry.bytesDownloaded);

        if (downloadEntry.transferTask != null)
        {
            GD.Print($"[Download] resuming file={downloadEntry.fileName} at={downloadEntry.bytesAtLastDiagnosticsLog}");
        }

        downloadEntry.transferTask = TransferToDestinationAsync(downloadEntry);
    }

    private void PublishWaiting()
    {
        List<QueuePlace> places;

        lock (queueGate)
        {
            places = queue.Where(place => place.entry != null).ToList();
        }

        foreach (QueuePlace place in places)
        {
            string stage = place.IsTransferring && !place.entry.isPausing || place.entry.hasFinished ? "" : DownloadProgressDisplay.WaitingStage;

            if (stage != (place.publishedStage ?? ""))
            {
                place.publishedStage = stage;
                EmitSignal(SignalName.DownloadStageChanged, place.name, stage);
            }
        }
    }

    // Whether the game's download is in line and hasn't its turn.
    public bool IsGameWaiting(string gameId)
    {
        ActiveDownloadEntry waiting = string.IsNullOrEmpty(gameId) ? null : activeDownloadEntries.FirstOrDefault(entry => entry.gameId == gameId);
        return waiting != null && !waiting.hasFinished && (!waiting.IsTransferring || waiting.isPausing);
    }

    public bool IsWaiting(string name)
    {
        lock (queueGate)
        {
            return queue.FirstOrDefault(place => place.name == name) is QueuePlace place
                && (place.entry == null ? !place.IsTransferring : !place.entry.hasFinished && (!place.IsTransferring || place.entry.isPausing));
        }
    }

    // What the downloads in line will still write to the drive.
    public long BytesStillToCome => activeDownloadEntries.Sum(entry => System.Math.Max(0, Interlocked.Read(ref entry.totalBytes) - Interlocked.Read(ref entry.bytesDownloaded)));

    public void DownloadFile(string downloadUrl, string destinationFilePath, string[] requestHeaders, System.Action<string> onDownloadComplete, string gameId = null, long expectedTotalBytes = 0, bool callerClosesEntry = false)
    {
        var downloadEntry = new ActiveDownloadEntry
        {
            fileName = destinationFilePath.GetFile(),
            destinationPath = destinationFilePath,
            completionCallback = onDownloadComplete,
            gameId = gameId,
            requestHeaders = requestHeaders,
            totalBytes = expectedTotalBytes,
            callerClosesEntry = callerClosesEntry
        };

        activeDownloadEntries.Add(downloadEntry);

        GD.Print($"[Download] starting file={downloadEntry.fileName} url={downloadUrl} expectedTotalBytes={expectedTotalBytes}");

        downloadEntry.parts = new List<DownloadPart> { new DownloadPart { Url = downloadUrl, DestinationPath = ProjectSettings.GlobalizePath(destinationFilePath) } };

        StartTransfer(downloadEntry);
    }

    // Downloads several files as one entry with one progress bar. The files are written below
    // stagingFolder, which is handed to the callback when all of them are there and is removed
    // when the download fails or is cancelled. The caller closes the entry with CloseDeferredDownload.
    // It waits in the queue for its turn.
    public void DownloadFiles(string entryName, List<DownloadPart> parts, string stagingFolder, string[] requestHeaders, System.Action<string> onDownloadComplete, string gameId, long expectedTotalBytes)
    {
        var downloadEntry = new ActiveDownloadEntry
        {
            fileName = entryName,
            destinationPath = stagingFolder,
            stagingFolder = stagingFolder,
            parts = parts,
            completionCallback = onDownloadComplete,
            gameId = gameId,
            requestHeaders = requestHeaders,
            totalBytes = expectedTotalBytes,
            callerClosesEntry = true
        };

        activeDownloadEntries.Add(downloadEntry);

        GD.Print($"[Download] in line file={entryName} files={parts.Count} expectedTotalBytes={expectedTotalBytes}");

        JoinQueue(downloadEntry);
    }

    private async Task TransferToDestinationAsync(ActiveDownloadEntry downloadEntry)
    {
        var cancellationToken = downloadEntry.cancellationSource.Token;

        try
        {
            string failureReason = null;

            foreach (var part in downloadEntry.parts.Where(part => !part.isDone))
            {
                failureReason = await TransferPartAsync(downloadEntry, part, downloadEntry.requestHeaders, cancellationToken).ConfigureAwait(false);

                if (failureReason != null)
                {
                    break;
                }

                part.isDone = true;
            }

            if (failureReason != null)
            {
                DeleteIncompleteDownload(downloadEntry);
            }

            // Every file is closed by now, so whoever is told can open it.
            MarkDownloadFinished(downloadEntry, failureReason == null, failureReason);
        }
        catch (System.OperationCanceledException) when (downloadEntry.isPausing && !downloadEntry.isCancelled)
        {
            // What has arrived stays for the next turn.
        }
        catch (System.OperationCanceledException)
        {
            DeleteIncompleteDownload(downloadEntry);
            MarkDownloadFinished(downloadEntry, false, "cancelled");
        }
        catch (System.Exception transferException)
        {
            DeleteIncompleteDownload(downloadEntry);
            MarkDownloadFinished(downloadEntry, false, transferException.Message);
        }
    }

    // Writes one file and closes it. Returns why it failed, or null when the whole file arrived.
    private static async Task<string> TransferPartAsync(ActiveDownloadEntry downloadEntry, DownloadPart part, string[] requestHeaders, CancellationToken cancellationToken)
    {
        using var requestMessage = new HttpRequestMessage(HttpMethod.Get, part.Url);

        ApplyRequestHeaders(requestMessage, requestHeaders);

        long alreadyWritten = part.bytesWritten;

        if (alreadyWritten > 0)
        {
            requestMessage.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(alreadyWritten, null);

            // A file that changed in the meantime comes whole.
            if (part.etag != null)
            {
                requestMessage.Headers.TryAddWithoutValidation("If-Range", part.etag);
            }
        }

        using var responseMessage = await transferClient
            .SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!responseMessage.IsSuccessStatusCode)
        {
            return $"HTTP {(int)responseMessage.StatusCode} {responseMessage.ReasonPhrase}";
        }

        // A server that can't carry on in the middle sends the file from its start.
        if (alreadyWritten > 0 && (responseMessage.StatusCode != System.Net.HttpStatusCode.PartialContent || responseMessage.Content.Headers.ContentRange?.From != alreadyWritten))
        {
            if (responseMessage.StatusCode == System.Net.HttpStatusCode.PartialContent)
            {
                return "the server sent a different part of the file";
            }

            Interlocked.Add(ref downloadEntry.bytesDownloaded, -alreadyWritten);
            alreadyWritten = 0;
            part.bytesWritten = 0;
        }

        part.etag = responseMessage.Headers.ETag is { IsWeak: false } etag ? etag.ToString() : null;
        long declaredContentLength = responseMessage.Content.Headers.ContentLength is long length && length > 0 ? length + alreadyWritten : 0;
        bool isOnlyPart = downloadEntry.parts.Count == 1;

        if (declaredContentLength > 0 && isOnlyPart)
        {
            Interlocked.Exchange(ref downloadEntry.totalBytes, declaredContentLength);
        }

        GD.Print($"[Download] responseReceived file={System.IO.Path.GetFileName(part.DestinationPath)} status={(int)responseMessage.StatusCode} contentLength={declaredContentLength} contentEncoding={string.Join(",", responseMessage.Content.Headers.ContentEncoding)}");

        using var responseStream = await responseMessage.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var destinationStream = new System.IO.FileStream(part.DestinationPath, alreadyWritten > 0 ? System.IO.FileMode.Open : System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.Read, TransferBufferSizeBytes, true);

        if (alreadyWritten > 0)
        {
            destinationStream.SetLength(alreadyWritten);
            destinationStream.Seek(0, System.IO.SeekOrigin.End);
        }

        var transferBuffer = new byte[TransferBufferSizeBytes];
        long bytesWritten = alreadyWritten;

        while (true)
        {
            int bytesRead = await responseStream.ReadAsync(transferBuffer, cancellationToken).ConfigureAwait(false);

            if (bytesRead == 0)
            {
                break;
            }

            await destinationStream.WriteAsync(transferBuffer, 0, bytesRead, cancellationToken).ConfigureAwait(false);

            bytesWritten += bytesRead;
            part.bytesWritten = bytesWritten;
            Interlocked.Add(ref downloadEntry.bytesDownloaded, bytesRead);
        }

        await destinationStream.FlushAsync(cancellationToken).ConfigureAwait(false);

        long expectedBytes = declaredContentLength > 0 || !isOnlyPart ? declaredContentLength : Interlocked.Read(ref downloadEntry.totalBytes);

        return expectedBytes <= 0 || bytesWritten == expectedBytes ? null : $"expected {expectedBytes} bytes but received {bytesWritten}";
    }

    private static void DeleteIncompleteDownload(ActiveDownloadEntry downloadEntry)
    {
        foreach (var part in downloadEntry.parts)
        {
            DeleteIncompleteFile(part.DestinationPath);
        }

        try
        {
            if (downloadEntry.stagingFolder != null && System.IO.Directory.Exists(downloadEntry.stagingFolder))
            {
                System.IO.Directory.Delete(downloadEntry.stagingFolder, true);
            }
        }
        catch (System.Exception deleteException)
        {
            GD.PrintErr($"Could not remove incomplete download {downloadEntry.stagingFolder}: {deleteException.Message}");
        }
    }

    private static void ApplyRequestHeaders(HttpRequestMessage requestMessage, string[] requestHeaders)
    {
        foreach (var requestHeader in requestHeaders ?? new string[0])
        {
            int separatorIndex = requestHeader.IndexOf(':');

            if (separatorIndex <= 0)
            {
                continue;
            }

            string headerName = requestHeader.Substring(0, separatorIndex).Trim();
            string headerValue = requestHeader.Substring(separatorIndex + 1).Trim();

            requestMessage.Headers.TryAddWithoutValidation(headerName, headerValue);
        }
    }

    private static void MarkDownloadFinished(ActiveDownloadEntry downloadEntry, bool wasSuccessful, string failureReason)
    {
        downloadEntry.failureReason = failureReason;
        downloadEntry.wasSuccessful = wasSuccessful;
        Volatile.Write(ref downloadEntry.hasFinished, true);
    }

    private static void DeleteIncompleteFile(string globalFilePath)
    {
        try
        {
            if (System.IO.File.Exists(globalFilePath))
            {
                System.IO.File.Delete(globalFilePath);
            }
        }
        catch (System.Exception deleteException)
        {
            GD.PrintErr($"Could not remove incomplete download {globalFilePath}: {deleteException.Message}");
        }
    }

    public override void _Process(double deltaTime)
    {
        ServeQueue();

        foreach (var downloadEntry in activeDownloadEntries.ToList())
        {
            long bytesDownloaded = Interlocked.Read(ref downloadEntry.bytesDownloaded);
            long totalBytes = Interlocked.Read(ref downloadEntry.totalBytes);

            if (Volatile.Read(ref downloadEntry.hasFinished))
            {
                HandleDownloadFinished(downloadEntry, bytesDownloaded, totalBytes);
                continue;
            }

            EmitSignal(SignalName.DownloadProgressUpdated, downloadEntry.fileName, bytesDownloaded, totalBytes, downloadEntry.gameId);

            if (downloadEntry.IsTransferring)
            {
                LogDownloadProgress(downloadEntry, bytesDownloaded, totalBytes, deltaTime);
            }
        }

        PublishWaiting();
        ProcessExternalTransfers();
    }

    private void LogDownloadProgress(ActiveDownloadEntry downloadEntry, long bytesDownloaded, long totalBytes, double deltaTime)
    {
        downloadEntry.secondsSinceDiagnosticsLog += deltaTime;

        if (downloadEntry.secondsSinceDiagnosticsLog < DiagnosticsLogIntervalSeconds)
        {
            return;
        }

        double megabytesPerSecond = (bytesDownloaded - downloadEntry.bytesAtLastDiagnosticsLog) / downloadEntry.secondsSinceDiagnosticsLog / (1024.0 * 1024.0);
        double elapsedSeconds = (Time.GetTicksMsec() - downloadEntry.startedAtMilliseconds) / 1000.0;

        GD.Print($"[Download] progress file={downloadEntry.fileName} downloaded={bytesDownloaded} total={totalBytes} rate={megabytesPerSecond:F2}MB/s elapsed={elapsedSeconds:F0}s");

        downloadEntry.bytesAtLastDiagnosticsLog = bytesDownloaded;
        downloadEntry.secondsSinceDiagnosticsLog = 0.0;
    }

    private void HandleDownloadFinished(ActiveDownloadEntry downloadEntry, long bytesDownloaded, long totalBytes)
    {
        activeDownloadEntries.Remove(downloadEntry);
        LeaveQueue(downloadEntry);
        downloadEntry.cancellationSource?.Dispose();

        double elapsedSeconds = (Time.GetTicksMsec() - downloadEntry.startedAtMilliseconds) / 1000.0;

        if (!downloadEntry.wasSuccessful)
        {
            GD.PrintErr($"Download failed: {downloadEntry.fileName} ({downloadEntry.failureReason}) after {elapsedSeconds:F1}s");
            EmitSignal(SignalName.DownloadCompleted, downloadEntry.fileName, false);

            if (!string.IsNullOrEmpty(downloadEntry.gameId))
            {
                EmitSignal(SignalName.DownloadFailed, downloadEntry.fileName);
            }

            return;
        }

        GD.Print($"[Download] finished file={downloadEntry.fileName} downloaded={bytesDownloaded} total={totalBytes} elapsed={elapsedSeconds:F1}s");

        if (downloadEntry.callerClosesEntry)
        {
            gameIdsAwaitingCallerClose[downloadEntry.fileName] = downloadEntry.gameId;
            downloadEntry.completionCallback?.Invoke(downloadEntry.destinationPath);
            return;
        }

        downloadEntry.completionCallback?.Invoke(downloadEntry.destinationPath);

        EmitSignal(SignalName.DownloadCompleted, downloadEntry.fileName, true);
    }

    public void ReportDownloadStage(string fileName, string stageDescription)
    {
        EmitSignal(SignalName.DownloadStageChanged, fileName, stageDescription ?? "");
    }

    public void CloseDeferredDownload(string fileName, bool wasSuccessful)
    {
        if (!gameIdsAwaitingCallerClose.Remove(fileName))
        {
            return;
        }

        EmitSignal(SignalName.DownloadCompleted, fileName, wasSuccessful);
    }

    public bool HasUnfinishedTransfers => activeDownloadEntries.Any(entry => !entry.hasFinished) || externalTransfers.Keys.Any(transfer => !transfer.hasFinished);

    public bool IsDownloading(string fileName)
    {
        return activeDownloadEntries.Any(entry => entry.fileName == fileName);
    }

    // The game a download belongs to, by the download's name. Null when it is gone or has no game.
    public string GameIdOf(string name) => activeDownloadEntries.FirstOrDefault(entry => entry.fileName == name)?.gameId;

    public bool IsDownloadingGame(string gameId)
    {
        if (string.IsNullOrEmpty(gameId))
        {
            return false;
        }

        return activeDownloadEntries.Any(entry => entry.gameId == gameId)
            || gameIdsAwaitingCallerClose.ContainsValue(gameId);
    }

    public void CancelDownload(string fileName)
    {
        var downloadEntryToCancel = activeDownloadEntries.FirstOrDefault(entry => entry.fileName == fileName);

        if (downloadEntryToCancel == null)
        {
            CancelWaitingTransfer(fileName);
            return;
        }

        activeDownloadEntries.Remove(downloadEntryToCancel);
        LeaveQueue(downloadEntryToCancel);
        downloadEntryToCancel.isCancelled = true;

        // One that waits, or is just pausing, has nobody else to clear its files away.
        if (downloadEntryToCancel.IsTransferring)
        {
            Task transfer = downloadEntryToCancel.transferTask;
            downloadEntryToCancel.cancellationSource.Cancel();
            transfer.ContinueWith(_ => DeleteIncompleteDownload(downloadEntryToCancel), TaskScheduler.Default);
        }

        else
        {
            DeleteIncompleteDownload(downloadEntryToCancel);
        }

        EmitSignal(SignalName.DownloadCompleted, downloadEntryToCancel.fileName, false);
    }

    // A port whose download hasn't started. One that runs finishes.
    private void CancelWaitingTransfer(string name)
    {
        QueuePlace waiting;

        lock (queueGate)
        {
            waiting = queue.FirstOrDefault(place => place.name == name && place.transfer != null && !place.IsTransferring);

            if (waiting == null || !waiting.turn.TrySetResult(false))
            {
                return;
            }

            queue.Remove(waiting);
        }

        queueHasChanged = true;
    }
}
