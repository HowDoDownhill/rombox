using System;
using System.Collections.Generic;
using System.IO;

// Sets one key inside a top-level section of a YAML file, such as RPCS3's config.yml. The file and
// the section are created when missing. Every other line stays as the emulator wrote it.
public class YamlConfigurationUpdater : IConfigurationUpdater
{
    private const string ChildIndent = "  ";

    public bool CanHandle(string filePath)
    {
        return filePath.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
            || filePath.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);
    }

    public void UpdateValue(string configurationFilePath, string targetSection, string targetKey, string stringValue, object rawValue)
    {
        string configurationDirectory = Path.GetDirectoryName(configurationFilePath);

        if (!string.IsNullOrEmpty(configurationDirectory))
        {
            Directory.CreateDirectory(configurationDirectory);
        }

        string[] configurationLines = File.Exists(configurationFilePath) ? File.ReadAllLines(configurationFilePath) : Array.Empty<string>();
        string updatedKeyLine = $"{ChildIndent}{targetKey}: {stringValue}";
        var updatedLines = new List<string>();
        bool isInsideTargetSection = false;
        bool hasUpdatedTargetKey = false;
        int lineAfterTargetSectionHeader = -1;

        foreach (string currentLine in configurationLines)
        {
            bool opensSection = currentLine.Length > 0 && !char.IsWhiteSpace(currentLine[0]) && currentLine[0] != '#';

            if (opensSection)
            {
                isInsideTargetSection = !hasUpdatedTargetKey && ReadKey(currentLine) == targetSection;
                updatedLines.Add(currentLine);

                if (isInsideTargetSection)
                {
                    lineAfterTargetSectionHeader = updatedLines.Count;
                }

                continue;
            }

            if (isInsideTargetSection && !hasUpdatedTargetKey && IsDirectChild(currentLine) && ReadKey(currentLine) == targetKey)
            {
                updatedLines.Add(updatedKeyLine);
                hasUpdatedTargetKey = true;
                continue;
            }

            updatedLines.Add(currentLine);
        }

        if (!hasUpdatedTargetKey && lineAfterTargetSectionHeader >= 0)
        {
            updatedLines.Insert(lineAfterTargetSectionHeader, updatedKeyLine);
        }

        else if (!hasUpdatedTargetKey)
        {
            updatedLines.Add(targetSection + ":");
            updatedLines.Add(updatedKeyLine);
        }

        File.WriteAllLines(configurationFilePath, updatedLines);
    }

    private static bool IsDirectChild(string line)
    {
        return line.StartsWith(ChildIndent) && line.Length > ChildIndent.Length && !char.IsWhiteSpace(line[ChildIndent.Length]);
    }

    private static string ReadKey(string line)
    {
        int separatorIndex = line.IndexOf(':');
        return separatorIndex < 0 ? null : line.Substring(0, separatorIndex).Trim();
    }
}
