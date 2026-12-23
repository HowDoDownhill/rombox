using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// Looks up in the background whether an installed emulator has a newer version, so that Play can
// ask about it at once. Play never waits for the answer.
public class EmulatorUpdates
{
    private static readonly TimeSpan CheckAgainAfter = TimeSpan.FromHours(6);
    private static readonly Regex NumberedVersion = new Regex(@"^[A-Za-z\-_]*\d+([._\-]\d+)*([\-_.+ ].*)?$");

    private readonly EmulatorManager emulatorManager;
    private readonly Dictionary<string, (DateTime CheckedAt, List<ReleaseOption> Releases)> checks = new Dictionary<string, (DateTime, List<ReleaseOption>)>();

    public EmulatorUpdates(EmulatorManager emulatorManager)
    {
        this.emulatorManager = emulatorManager;
    }

    public async void CheckInBackground(string emulatorName)
    {
        if (string.IsNullOrEmpty(emulatorName) || AndroidApps.IsAvailable
            || (checks.TryGetValue(emulatorName, out var last) && DateTime.UtcNow - last.CheckedAt < CheckAgainAfter)
            || !emulatorManager.IsEmulatorInstalled(emulatorName) || string.IsNullOrEmpty(emulatorManager.GetInstalledVersion(emulatorName)))
        {
            return;
        }

        // Noted before the answer, so moving through the list asks the server once.
        checks[emulatorName] = (DateTime.UtcNow, null);

        try
        {
            checks[emulatorName] = (DateTime.UtcNow, await emulatorManager.GetAvailableReleases(emulatorName));
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Updates] {emulatorName}: {exception.Message}");
        }
    }

    // The newer version found for an installed emulator. Null when there is none, and while nothing
    // is known yet.
    public ReleaseOption NewerRelease(string emulatorName)
    {
        if (string.IsNullOrEmpty(emulatorName) || !checks.TryGetValue(emulatorName, out var check) || check.Releases == null)
        {
            return null;
        }

        ReleaseOption newest = check.Releases.FirstOrDefault();
        return newest != null && IsNewer(newest.VersionLabel, emulatorManager.GetInstalledVersion(emulatorName)) ? newest : null;
    }

    // Numbered versions are compared by number. A version named after a commit has no order of its
    // own, and there the newest release counts as newer when it is another one.
    public static bool IsNewer(string newest, string installed)
    {
        if (string.IsNullOrEmpty(newest) || string.IsNullOrEmpty(installed) || EmulatorVersions.AreSame(newest, installed))
        {
            return false;
        }

        bool comparable = IsNumbered(newest) && IsNumbered(installed);
        return comparable ? EmulatorVersions.Compare(installed, newest) < 0 : IsNumbered(newest) == IsNumbered(installed);
    }

    private static bool IsNumbered(string version)
    {
        return NumberedVersion.IsMatch(version) && !Regex.IsMatch(version, "^[0-9a-f]{7,40}$", RegexOptions.IgnoreCase);
    }
}
