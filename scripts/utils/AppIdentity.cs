using Godot;
using System;
using System.IO;

// The app's name in every form it takes on disk and on screen, plus the name it shipped under
// up to 1.6.48. Installs from that time keep the old file names until LegacyNameMigration moves them.
public static class AppIdentity
{
    public const string DisplayName = "GillCube";
    public const string FileBaseName = "gillcube";

    public const string LegacyDisplayName = "RomBox";
    public const string LegacyFileBaseName = "rombox";

    public static string ReleasePlatformName =>
        OS.HasFeature("windows") ? "windows"
        : OS.HasFeature("macos") ? "macos"
        : "linux";

    public static string ReleaseZipName => $"{FileBaseName}-{ReleasePlatformName}.zip";
    public static string LegacyReleaseZipName => $"{LegacyFileBaseName}-{ReleasePlatformName}.zip";

    // Godot loads the .pck that shares the executable's base name, so the two always move together.
    public static string ExecutableExtension => OS.HasFeature("windows") ? ".exe" : ".x86_64";

    // Port recipes name the app in the texts players read, and older copies read the same recipes. Only
    // for text on screen: paths, commands and anything compared keep what the recipe says.
    public static string InShownText(string text) => text?.Replace(LegacyDisplayName, DisplayName);

    public static bool IsRunningUnderLegacyName()
    {
        string executableName = Path.GetFileNameWithoutExtension(OS.GetExecutablePath());
        return string.Equals(executableName, LegacyFileBaseName, StringComparison.OrdinalIgnoreCase);
    }

    public static string ExecutablePathInDirectory(string directory) => Path.Combine(directory, FileBaseName + ExecutableExtension);
}
