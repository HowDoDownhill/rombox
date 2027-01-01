using Godot;
using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;

public partial class AppUpdater : Node
{
    public const string CurrentVersion = "v1.6.48";
    private const string RepoOwner = "HowDoDownhill";
    private const string RepoName = "rombox";
    private const string RepoUrl = $"https://github.com/{RepoOwner}/{RepoName}";
    private const string ReleaseTagPath = "/releases/tag/";
    private const int TransferBufferSizeBytes = 1024 * 1024;

    private readonly System.Net.Http.HttpClient httpClient = new System.Net.Http.HttpClient(HttpHandlers.Create()) { Timeout = Timeout.InfiniteTimeSpan };

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(20);
    private static readonly Regex ChangelogHeading = new Regex(@" - Version \S+ Changelog\s*$", RegexOptions.Compiled);

    private AppInstance appInstance;

    // True when the newest check for updates got no usable answer.
    public bool LastCheckFailed { get; private set; }

    // True when the newest download failed because the version was never released, such as a test build
    // another player in the lobby runs.
    public bool IsVersionMissing { get; private set; }

    private long updateBytesDownloaded;
    private long updateTotalBytes;
    private bool isDownloadingUpdate;
    private float lastEmittedDownloadProgress = -1.0f;

    [Signal]
    public delegate void UpdateAvailableEventHandler(string version, string releaseNotes);

    [Signal]
    public delegate void UpdateDownloadProgressEventHandler(float progress);

    [Signal]
    public delegate void UpdateDownloadCompletedEventHandler(bool success);

    public override void _Ready()
    {
        httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GillCubeUpdater", "1.0"));

        appInstance = GetNode<AppInstance>("/root/AppInstance");

        string downloadsPath = appInstance.configManager.DownloadsPath;
        if (!DirAccess.DirExistsAbsolute(downloadsPath))
        {
            DirAccess.MakeDirRecursiveAbsolute(downloadsPath);
        }
    }

    public async Task CheckForUpdatesAsync()
    {
        // A copy run from the Godot editor is the project folder itself. Applying an update there
        // would unpack a release over the source, so it never looks for one.
        if (OS.HasFeature("editor"))
        {
            GD.Print("[Update] running from the Godot editor; not checking for updates.");
            return;
        }

        LastCheckFailed = false;

        try
        {
            string newestVersion = await FindNewestVersionAsync();
            GD.Print($"[Update] installed {CurrentVersion}; newest release is {newestVersion}.");

            if (IsNewerVersion(newestVersion, CurrentVersion))
            {
                string releaseNotes = await ReadReleaseNotesAsync(newestVersion);
                CallDeferred(MethodName.EmitSignal, SignalName.UpdateAvailable, newestVersion, releaseNotes);
            }
        }

        catch (Exception ex)
        {
            LastCheckFailed = true;
            GD.PrintErr($"[Update] the check for updates failed: {ex.Message}");
        }
    }

    // GitHub's API allows 60 requests an hour for everyone behind one internet address, so the
    // updater stays on GitHub's ordinary release links, which have no such allowance. "latest"
    // leads to the page of the newest full release, and that address ends in its tag.
    private async Task<string> FindNewestVersionAsync()
    {
        using var timeout = new CancellationTokenSource(CheckTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Head, $"{RepoUrl}/releases/latest");
        using HttpResponseMessage response = await httpClient.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();

        string pagePath = response.RequestMessage?.RequestUri?.AbsolutePath ?? "";
        int tagStart = pagePath.IndexOf(ReleaseTagPath, StringComparison.Ordinal);

        if (tagStart < 0)
        {
            throw new InvalidDataException($"GitHub answered with {pagePath}, which names no release.");
        }

        return Uri.UnescapeDataString(pagePath.Substring(tagStart + ReleaseTagPath.Length));
    }

    // The new version's own section of the changelog. An update is still offered without it.
    private async Task<string> ReadReleaseNotesAsync(string version)
    {
        try
        {
            using var timeout = new CancellationTokenSource(CheckTimeout);
            string changelog = await httpClient.GetStringAsync($"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{Uri.EscapeDataString(version)}/CHANGELOG.md", timeout.Token);
            string heading = $"Version {version.TrimStart('v', 'V')} Changelog";

            string[] section = changelog.Replace("\r", "").Split('\n')
                .SkipWhile(line => !line.EndsWith(heading, StringComparison.Ordinal))
                .Skip(1)
                .TakeWhile(line => !ChangelogHeading.IsMatch(line))
                .ToArray();

            if (section.Length > 0)
            {
                return string.Join("\n", section).Trim();
            }
        }

        catch (Exception ex)
        {
            GD.PrintErr($"[Update] the release notes could not be read: {ex.Message}");
        }

        return "The release notes couldn't be loaded.";
    }

    // Whether this GillCube is the given version or a later one. False for text that is no version.
    public static bool IsAtLeast(string version)
    {
        return Version.TryParse(version.TrimStart('v', 'V'), out Version needed)
            && Version.TryParse(CurrentVersion.TrimStart('v', 'V'), out Version installed)
            && installed >= needed;
    }

    private bool IsNewerVersion(string remoteVersion, string localVersion)
    {
       
        string cleanRemote = remoteVersion.TrimStart('v', 'V');
        string cleanLocal = localVersion.TrimStart('v', 'V');

        if (Version.TryParse(cleanRemote, out Version vRemote) && Version.TryParse(cleanLocal, out Version vLocal))
        {
            return vRemote > vLocal;
        }
        
        return cleanRemote != cleanLocal;
    }

    // Releases also carry the zip under its rombox name for installs from 1.6.48 and
    // earlier, which only look for that name. See LegacyNameMigration.
    private async Task<HttpResponseMessage> RequestReleaseZipAsync(string version)
    {
        string releaseFilesUrl = $"{RepoUrl}/releases/download/{Uri.EscapeDataString(version)}";
        HttpResponseMessage response = await httpClient.GetAsync($"{releaseFilesUrl}/{AppIdentity.ReleaseZipName}", HttpCompletionOption.ResponseHeadersRead);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            response.Dispose();
            response = await httpClient.GetAsync($"{releaseFilesUrl}/{AppIdentity.LegacyReleaseZipName}", HttpCompletionOption.ResponseHeadersRead);
        }

        return response.EnsureSuccessStatusCode();
    }

    public async Task DownloadUpdateAsync(string remoteVersion)
    {
        DownloadManager.ExternalTransfer externalTransfer = null;
        IsVersionMissing = false;

        try
        {
            string downloadsPath = appInstance.configManager.DownloadsPath;
            string downloadPath = System.IO.Path.Combine(downloadsPath, "update.zip");
            
            using (var downloadResponse = await RequestReleaseZipAsync(remoteVersion))
            {
                var totalBytes = downloadResponse.Content.Headers.ContentLength;
                
                Interlocked.Exchange(ref updateBytesDownloaded, 0);
                Interlocked.Exchange(ref updateTotalBytes, totalBytes ?? 0);
                Volatile.Write(ref isDownloadingUpdate, true);

                var downloadManager = appInstance?.downloadManager;
                externalTransfer = downloadManager?.BeginExternalTransfer($"Update {remoteVersion}");

                using (var contentStream = await downloadResponse.Content.ReadAsStreamAsync())
                using (var fileStream = new FileStream(downloadPath, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, TransferBufferSizeBytes, true))
                {
                    var totalRead = 0L;
                    var buffer = new byte[TransferBufferSizeBytes];

                    while (true)
                    {
                        var read = await contentStream.ReadAsync(buffer, 0, buffer.Length);

                        if (read == 0)
                        {
                            break;
                        }

                        await fileStream.WriteAsync(buffer, 0, read);
                        totalRead += read;
                        Interlocked.Exchange(ref updateBytesDownloaded, totalRead);
                        downloadManager?.ReportExternalTransferProgress(externalTransfer, totalRead, totalBytes ?? 0);
                    }
                }

                downloadManager?.CompleteExternalTransfer(externalTransfer, true);
                Volatile.Write(ref isDownloadingUpdate, false);
            }

            CallDeferred(MethodName.EmitSignal, SignalName.UpdateDownloadCompleted, true);
        }

        catch (Exception ex)
        {
            Volatile.Write(ref isDownloadingUpdate, false);
            appInstance?.downloadManager?.CompleteExternalTransfer(externalTransfer, false);
            IsVersionMissing = ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound };
            GD.PrintErr($"Exception downloading update: {ex.Message}");
            CallDeferred(MethodName.EmitSignal, SignalName.UpdateDownloadCompleted, false);
        }
    }

    public override void _Process(double delta)
    {
        if (!Volatile.Read(ref isDownloadingUpdate))
        {
            return;
        }

        long totalBytes = Interlocked.Read(ref updateTotalBytes);

        if (totalBytes <= 0)
        {
            return;
        }

        float downloadProgress = (float)Interlocked.Read(ref updateBytesDownloaded) / totalBytes;

        if (downloadProgress == lastEmittedDownloadProgress)
        {
            return;
        }

        lastEmittedDownloadProgress = downloadProgress;
        EmitSignal(SignalName.UpdateDownloadProgress, downloadProgress);
    }

    public void ApplyUpdateAndRestart()
    {
        string downloadsPath = appInstance.configManager.DownloadsPath;
        string downloadPath = System.IO.Path.Combine(downloadsPath, "update.zip");

        if (!File.Exists(downloadPath))
        {
            GD.PrintErr("Update zip not found.");
            return;
        }

        string appPath = OS.GetExecutablePath();
        string appDir = System.IO.Path.GetDirectoryName(appPath);
        string renamedAppPath = AppIdentity.ExecutablePathInDirectory(appDir);
        string toolsDir = appInstance.configManager.ToolsPath;
        
        if (OS.HasFeature("windows"))
        {
            string sevenZipPath = System.IO.Path.Combine(toolsDir, "7zip", "windows", "7za.exe");
            string batPath = System.IO.Path.Combine(downloadsPath, "update.bat");
            // cmd's del reads a forward slash as a switch, so the path gets backslashes.
            string downloadPathForDel = downloadPath.Replace('/', '\\');
            string batContent = $@"
@echo off
echo Waiting for application to close...
timeout /t 3 /nobreak >nul
echo Extracting update...
""{sevenZipPath}"" x ""{downloadPath}"" -o""{appDir}"" -y
echo Restarting application...
if exist ""{renamedAppPath}"" (start """" ""{renamedAppPath}"") else (start """" ""{appPath}"")
del ""{downloadPathForDel}""
del ""%~f0""
";
            File.WriteAllText(batPath, batContent);
            
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = batPath,
                UseShellExecute = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
            });
        }
        else if (OS.HasFeature("linux"))
        {
            string sevenZipPath = System.IO.Path.Combine(toolsDir, "7zip", "linux", "7zz");
            string shPath = System.IO.Path.Combine(downloadsPath, "update.sh");
            string shContent = $@"#!/bin/bash
sleep 3
chmod +x ""{sevenZipPath}""
""{sevenZipPath}"" x ""{downloadPath}"" -o""{appDir}"" -y
app='{appPath}'
if [ -f '{renamedAppPath}' ]; then app='{renamedAppPath}'; fi
chmod +x ""$app""
""$app"" &
rm ""{downloadPath}""
rm ""$0""
".Replace("\r", "");
            File.WriteAllText(shPath, shContent);
            
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "/bin/bash",
                Arguments = $"-c \"chmod +x '{shPath}' && '{shPath}' &\"",
                UseShellExecute = false
            });
        }
        else if (OS.HasFeature("macos"))
        {
            string bundlePath = ResolveRunningAppBundle(appPath);

            if (bundlePath == null)
            {
                GD.PrintErr($"[Updater] {appPath} is not inside an app bundle, so the update was not applied.");
                return;
            }

            string stagingPath = System.IO.Path.Combine(downloadsPath, "update-staging");
            string shPath = System.IO.Path.Combine(downloadsPath, "update.sh");
            string shContent = $@"#!/bin/bash
sleep 3
staging='{stagingPath}'
bundle='{bundlePath}'
rm -rf ""$staging""
mkdir -p ""$staging""
if /usr/bin/ditto -x -k '{downloadPath}' ""$staging""; then
    new_bundle=$(find ""$staging"" -maxdepth 1 -name '*.app' -print -quit)
    if [ -n ""$new_bundle"" ]; then
        rm -rf ""$bundle.previous""
        mv ""$bundle"" ""$bundle.previous""
        if /usr/bin/ditto ""$new_bundle"" ""$bundle""; then
            rm -rf ""$bundle.previous""
        else
            rm -rf ""$bundle""
            mv ""$bundle.previous"" ""$bundle""
        fi
    fi
fi
rm -rf ""$staging""
rm -f '{downloadPath}'
/usr/bin/open ""$bundle""
rm -f ""$0""
".Replace("\r", "");
            File.WriteAllText(shPath, shContent);

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "/bin/bash",
                Arguments = $"-c \"chmod +x '{shPath}' && '{shPath}' &\"",
                UseShellExecute = false
            });
        }

        GetTree().Quit();
    }

    private static string ResolveRunningAppBundle(string executablePath)
    {
        string executableDirectory = System.IO.Path.GetDirectoryName(executablePath);
        string contentsDirectory = System.IO.Path.GetDirectoryName(executableDirectory);
        string bundlePath = System.IO.Path.GetDirectoryName(contentsDirectory);

        return bundlePath != null && bundlePath.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? bundlePath : null;
    }
}
