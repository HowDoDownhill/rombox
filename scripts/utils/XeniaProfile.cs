using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Xenia Canary keeps each Xbox 360 profile as a folder named by its XUID under content/, and a game's
// saves under content/<XUID>/<title id>/. With no profile it asks for one before a game starts. This
// makes one when none exists and signs it in through the config, using the same layout and account
// file Xenia writes itself (xenia-canary src/xenia/kernel/xam/profile_manager.cc).
public static class XeniaProfile
{
    public const string SignedInProfileMacro = "{xenia_profile}";

    private const string ContentFolderName = "content";
    private const string ConfigFileName = "xenia-canary.config.toml";
    private const string ProfilesSection = "Profiles";
    private const string SignedInSlotKey = "logged_profile_slot_0_xuid";
    private const string DashboardTitleId = "FFFE07D1";
    private const string ProfileContentType = "00010000";
    private const string AccountFileName = "Account";
    private const string NoProfileXuid = "0000000000000000";

    // An offline XUID in the range Xenia generates (0xE03 << 52, low 31 bits free). Every copy of
    // GillCube makes the same one, so save headers name the same profile on each machine.
    private const ulong GillCubeXuid = 0xE030000052424F58;

    private const string DefaultGamertag = "GillCube";
    private const int MaxGamertagLength = 15;
    private static readonly Regex ValidGamertag = new Regex("^[A-Za-z][A-Za-z0-9]*( [A-Za-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly Regex XuidFolderName = new Regex("^[0-9A-F]{16}$", RegexOptions.Compiled);
    private static readonly Regex SignedInSlotLine = new Regex("^\\s*" + SignedInSlotKey + "\\s*=\\s*\"([0-9A-Fa-f]*)\"", RegexOptions.Compiled | RegexOptions.Multiline);

    // Retail XeKeys key 0x19, which Xenia encrypts account files with.
    private static readonly byte[] AccountKey = { 0xE1, 0xBC, 0x15, 0x9C, 0x73, 0xB1, 0xEA, 0xE9, 0xAB, 0x31, 0x70, 0xF3, 0xAD, 0x47, 0xEB, 0xF3 };
    private const int AccountInfoSize = 0x17C;
    private const int ConfounderSize = 8;
    private const int HashSize = 0x10;
    private const int GamertagOffset = 0x08;

    // A save's header file names the profile that made it, as a big-endian XUID at this offset
    // (0x344 bytes of XContentHeader, then 0x2D into XContentMetadata).
    private const int HeaderProfileIdOffset = 0x371;
    private static readonly uint[] HeaderMagics = { 0x434F4E20, 0x4C495645, 0x50495253 };

    // Signs a profile in for the next start, making one if none exists. Returns its XUID, or null
    // when that failed and Xenia will ask for a profile itself.
    public static string EnsureSignedIn(string emulatorDirectory, string preferredGamertag)
    {
        try
        {
            string contentDirectory = Path.Combine(emulatorDirectory, ContentFolderName);
            string configPath = Path.Combine(emulatorDirectory, ConfigFileName);
            string signedInXuid = ReadSignedInSlot(configPath);

            if (signedInXuid != null && ProfileExists(contentDirectory, signedInXuid))
            {
                return signedInXuid;
            }

            List<string> profiles = FindProfiles(contentDirectory);
            string chosenXuid = profiles.Contains(GillCubeXuid.ToString("X16")) ? GillCubeXuid.ToString("X16") : profiles.FirstOrDefault();

            if (chosenXuid == null)
            {
                chosenXuid = GillCubeXuid.ToString("X16");
                string gamertag = GamertagFrom(preferredGamertag);
                CreateProfile(contentDirectory, chosenXuid, gamertag);
                GD.Print($"[Xenia] made the profile {gamertag} ({chosenXuid}).");
            }

            WriteSignedInSlot(configPath, chosenXuid);
            GD.Print($"[Xenia] signing in profile {chosenXuid}.");
            return chosenXuid;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Xenia] could not set up a profile, so Xenia asks for one: {exception.Message}");
            return null;
        }
    }

    // The XUID Xenia signs in at its next start, when that profile exists.
    public static string SignedInXuid(string emulatorDirectory)
    {
        try
        {
            string xuid = ReadSignedInSlot(Path.Combine(emulatorDirectory, ConfigFileName));
            return xuid != null && ProfileExists(Path.Combine(emulatorDirectory, ContentFolderName), xuid) ? xuid : null;
        }

        catch (Exception exception)
        {
            GD.PrintErr($"[Xenia] could not read the signed-in profile: {exception.Message}");
            return null;
        }
    }

    // Saves from RomM may come from a profile with another XUID. Their header files are pointed at
    // this profile, the way Xenia does when it installs a save, so games list them as this player's.
    // Write times are kept, so the change does not count as new progress to upload.
    public static void ClaimSaveHeaders(string emulatorDirectory)
    {
        string xuid = SignedInXuid(emulatorDirectory);

        if (xuid == null)
        {
            return;
        }

        ulong profileId = Convert.ToUInt64(xuid, 16);
        string profileDirectory = Path.Combine(emulatorDirectory, ContentFolderName, xuid);

        foreach (string titleDirectory in Directory.GetDirectories(profileDirectory))
        {
            string headersDirectory = Path.Combine(titleDirectory, "Headers");

            if (Path.GetFileName(titleDirectory) == DashboardTitleId || !Directory.Exists(headersDirectory))
            {
                continue;
            }

            foreach (string headerPath in Directory.GetFiles(headersDirectory, "*.header", SearchOption.AllDirectories))
            {
                try
                {
                    ClaimSaveHeader(headerPath, profileId);
                }

                catch (Exception exception)
                {
                    GD.PrintErr($"[Xenia] could not update the save header {headerPath}: {exception.Message}");
                }
            }
        }
    }

    private static void ClaimSaveHeader(string headerPath, ulong profileId)
    {
        DateTime writeTime = File.GetLastWriteTimeUtc(headerPath);
        byte[] header = File.ReadAllBytes(headerPath);

        if (header.Length < HeaderProfileIdOffset + 8 || !HeaderMagics.Contains(BinaryPrimitives.ReadUInt32BigEndian(header)))
        {
            return;
        }

        ulong currentProfileId = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(HeaderProfileIdOffset));

        if (currentProfileId == 0 || currentProfileId == profileId)
        {
            return;
        }

        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(HeaderProfileIdOffset), profileId);
        File.WriteAllBytes(headerPath, header);
        File.SetLastWriteTimeUtc(headerPath, writeTime);
        GD.Print($"[Xenia] {Path.GetFileName(headerPath)} now belongs to profile {profileId:X16}.");
    }

    private static string ReadSignedInSlot(string configPath)
    {
        if (!File.Exists(configPath))
        {
            return null;
        }

        Match slotLine = SignedInSlotLine.Match(File.ReadAllText(configPath));

        if (!slotLine.Success)
        {
            return null;
        }

        string xuid = slotLine.Groups[1].Value.ToUpperInvariant();
        return xuid.Length == 16 && xuid != NoProfileXuid ? xuid : null;
    }

    private static void WriteSignedInSlot(string configPath, string xuid)
    {
        new IniConfigurationUpdater().UpdateValue(configPath, ProfilesSection, SignedInSlotKey, $"\"{xuid}\"", $"\"{xuid}\"");
    }

    // Xenia lists a profile when content/<XUID>/FFFE07D1/00010000/<XUID> exists. The names are
    // upper-case hex, and Linux compares them case-sensitively.
    private static List<string> FindProfiles(string contentDirectory)
    {
        if (!Directory.Exists(contentDirectory))
        {
            return new List<string>();
        }

        return Directory.GetDirectories(contentDirectory)
            .Select(Path.GetFileName)
            .Where(name => XuidFolderName.IsMatch(name) && name != NoProfileXuid && ProfileExists(contentDirectory, name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }

    private static bool ProfileExists(string contentDirectory, string xuid)
    {
        return File.Exists(Path.Combine(ProfilePackageDirectory(contentDirectory, xuid), AccountFileName));
    }

    private static string ProfilePackageDirectory(string contentDirectory, string xuid)
    {
        return Path.Combine(contentDirectory, xuid, DashboardTitleId, ProfileContentType, xuid);
    }

    private static void CreateProfile(string contentDirectory, string xuid, string gamertag)
    {
        string packageDirectory = ProfilePackageDirectory(contentDirectory, xuid);
        Directory.CreateDirectory(packageDirectory);
        File.WriteAllBytes(Path.Combine(packageDirectory, AccountFileName), BuildAccountFile(gamertag));
    }

    private static string GamertagFrom(string preferredGamertag)
    {
        string trimmed = (preferredGamertag ?? "").Trim();

        if (trimmed.Length > MaxGamertagLength)
        {
            trimmed = trimmed.Substring(0, MaxGamertagLength).TrimEnd();
        }

        return ValidGamertag.IsMatch(trimmed) ? trimmed : DefaultGamertag;
    }

    // The account file is an HMAC-SHA1 hash, then an RC4-encrypted confounder and X_XAMACCOUNTINFO.
    // A new Xenia profile has every field zero except the gamertag, in UTF-16 big-endian.
    public static byte[] BuildAccountFile(string gamertag)
    {
        byte[] body = new byte[ConfounderSize + AccountInfoSize];
        Array.Fill(body, (byte)0xFD, 0, ConfounderSize);

        byte[] gamertagBytes = Encoding.BigEndianUnicode.GetBytes(gamertag);
        Array.Copy(gamertagBytes, 0, body, ConfounderSize + GamertagOffset, Math.Min(gamertagBytes.Length, MaxGamertagLength * 2));

        using var hmac = new HMACSHA1(AccountKey);
        byte[] dataHash = hmac.ComputeHash(body).Take(HashSize).ToArray();
        byte[] rc4Key = hmac.ComputeHash(dataHash).Take(HashSize).ToArray();

        byte[] accountFile = new byte[HashSize + body.Length];
        Array.Copy(dataHash, accountFile, HashSize);
        Array.Copy(Rc4(rc4Key, body), 0, accountFile, HashSize, body.Length);
        return accountFile;
    }

    // Returns the gamertag in an account file, or null when the file does not decrypt.
    public static string ReadAccountGamertag(byte[] accountFile)
    {
        if (accountFile == null || accountFile.Length < HashSize + ConfounderSize + AccountInfoSize)
        {
            return null;
        }

        using var hmac = new HMACSHA1(AccountKey);
        byte[] storedHash = accountFile.Take(HashSize).ToArray();
        byte[] rc4Key = hmac.ComputeHash(storedHash).Take(HashSize).ToArray();
        byte[] body = Rc4(rc4Key, accountFile.Skip(HashSize).Take(ConfounderSize + AccountInfoSize).ToArray());

        if (!hmac.ComputeHash(body).Take(HashSize).SequenceEqual(storedHash))
        {
            return null;
        }

        string gamertag = Encoding.BigEndianUnicode.GetString(body, ConfounderSize + GamertagOffset, 0x20);
        int end = gamertag.IndexOf('\0');
        return end >= 0 ? gamertag.Substring(0, end) : gamertag;
    }

    private static byte[] Rc4(byte[] key, byte[] data)
    {
        byte[] state = Enumerable.Range(0, 256).Select(index => (byte)index).ToArray();

        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + state[i] + key[i % key.Length]) & 0xFF;
            (state[i], state[j]) = (state[j], state[i]);
        }

        byte[] output = new byte[data.Length];

        for (int index = 0, i = 0, j = 0; index < data.Length; index++)
        {
            i = (i + 1) & 0xFF;
            j = (j + state[i]) & 0xFF;
            (state[i], state[j]) = (state[j], state[i]);
            output[index] = (byte)(data[index] ^ state[(state[i] + state[j]) & 0xFF]);
        }

        return output;
    }
}
