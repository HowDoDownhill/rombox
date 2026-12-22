using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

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
    }

    // One file of a download: where it comes from and where it is written.
    public class DownloadPart
    {
        public string Url;
        public string DestinationPath;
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

    public void DownloadFile(string downloadUrl, string destinationFilePath, string[] requestHeaders, System.Action<string> onDownloadComplete, string gameId = null, long expectedTotalBytes = 0, bool callerClosesEntry = false)
    {
        var downloadEntry = new ActiveDownloadEntry
        {
            fileName = destinationFilePath.GetFile(),
            destinationPath = destinationFilePath,
            completionCallback = onDownloadComplete,
            gameId = gameId,
            cancellationSource = new CancellationTokenSource(),
            startedAtMilliseconds = Time.GetTicksMsec(),
            totalBytes = expectedTotalBytes,
            callerClosesEntry = callerClosesEntry
        };

        activeDownloadEntries.Add(downloadEntry);

        GD.Print($"[Download] starting file={downloadEntry.fileName} url={downloadUrl} expectedTotalBytes={expectedTotalBytes}");

        downloadEntry.parts = new List<DownloadPart> { new DownloadPart { Url = downloadUrl, DestinationPath = ProjectSettings.GlobalizePath(destinationFilePath) } };

        _ = TransferToDestinationAsync(downloadEntry, requestHeaders);
    }

    // Downloads several files as one entry with one progress bar. The files are written below
    // stagingFolder, which is handed to the callback when all of them are there and is removed
    // when the download fails or is cancelled. The caller closes the entry with CloseDeferredDownload.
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
            cancellationSource = new CancellationTokenSource(),
            startedAtMilliseconds = Time.GetTicksMsec(),
            totalBytes = expectedTotalBytes,
            callerClosesEntry = true
        };

        activeDownloadEntries.Add(downloadEntry);

        GD.Print($"[Download] starting file={entryName} files={parts.Count} expectedTotalBytes={expectedTotalBytes}");

        _ = TransferToDestinationAsync(downloadEntry, requestHeaders);
    }

    private async Task TransferToDestinationAsync(ActiveDownloadEntry downloadEntry, string[] requestHeaders)
    {
        var cancellationToken = downloadEntry.cancellationSource.Token;

        try
        {
            string failureReason = null;

            foreach (var part in downloadEntry.parts)
            {
                failureReason = await TransferPartAsync(downloadEntry, part, requestHeaders, cancellationToken).ConfigureAwait(false);

                if (failureReason != null)
                {
                    break;
                }
            }

            if (failureReason != null)
            {
                DeleteIncompleteDownload(downloadEntry);
            }

            // Every file is closed by now, so whoever is told can open it.
            MarkDownloadFinished(downloadEntry, failureReason == null, failureReason);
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

        using var responseMessage = await transferClient
            .SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!responseMessage.IsSuccessStatusCode)
        {
            return $"HTTP {(int)responseMessage.StatusCode} {responseMessage.ReasonPhrase}";
        }

        long declaredContentLength = responseMessage.Content.Headers.ContentLength ?? 0;
        bool isOnlyPart = downloadEntry.parts.Count == 1;

        if (declaredContentLength > 0 && isOnlyPart)
        {
            Interlocked.Exchange(ref downloadEntry.totalBytes, declaredContentLength);
        }

        GD.Print($"[Download] responseReceived file={System.IO.Path.GetFileName(part.DestinationPath)} status={(int)responseMessage.StatusCode} contentLength={declaredContentLength} contentEncoding={string.Join(",", responseMessage.Content.Headers.ContentEncoding)}");

        using var responseStream = await responseMessage.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var destinationStream = new System.IO.FileStream(part.DestinationPath, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.Read, TransferBufferSizeBytes, true);

        var transferBuffer = new byte[TransferBufferSizeBytes];
        long bytesWritten = 0;

        while (true)
        {
            int bytesRead = await responseStream.ReadAsync(transferBuffer, cancellationToken).ConfigureAwait(false);

            if (bytesRead == 0)
            {
                break;
            }

            await destinationStream.WriteAsync(transferBuffer, 0, bytesRead, cancellationToken).ConfigureAwait(false);

            bytesWritten += bytesRead;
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

            LogDownloadProgress(downloadEntry, bytesDownloaded, totalBytes, deltaTime);
        }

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
        downloadEntry.cancellationSource.Dispose();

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
            return;
        }

        activeDownloadEntries.Remove(downloadEntryToCancel);
        downloadEntryToCancel.cancellationSource.Cancel();

        EmitSignal(SignalName.DownloadCompleted, downloadEntryToCancel.fileName, false);
    }
}
