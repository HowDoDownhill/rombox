using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Godot;

public class RomFile
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("file_name")]
    public string FileName { get; set; }

    [JsonPropertyName("full_path")]
    public string FullPath { get; set; }

    // The folder the file sits in, in the library's own layout. A file in a folder below the
    // game's own marks a game that is a folder.
    [JsonPropertyName("file_path")]
    public string FilePath { get; set; }

    [JsonPropertyName("crc_hash")]
    public string CrcHash { get; set; }

    [JsonPropertyName("md5_hash")]
    public string Md5Hash { get; set; }

    [JsonPropertyName("sha1_hash")]
    public string Sha1Hash { get; set; }
}

public class GameSystem
{
    public int Id { get; set; }
    public string Name { get; set; }
    
    [JsonPropertyName("url_logo")]
    public string LogoUrl { get; set; }
    
    [JsonPropertyName("rom_count")]
    public int RomCount { get; set; }
    
    [JsonPropertyName("slug")]
    public string Slug { get; set; }
    
    [JsonPropertyName("igdb_slug")]
    public string IgdbSlug { get; set; }
    
    public string MappedEmulator { get; set; }

    public string PrefferedFirmware { get; set; }

    public List<Firmware> AvailableFirmwares { get; set; }

    public bool IsCollection { get; set; }

    public bool IsFavoriteCollection { get; set; }
}

public class NetplayAdvertisement
{
    [JsonPropertyName("instance_id")]
    public string InstanceId { get; set; }

    [JsonPropertyName("romm_host")]
    public string RommHost { get; set; }

    [JsonPropertyName("username")]
    public string Username { get; set; }

    [JsonPropertyName("rom_id")]
    public int RomId { get; set; }

    [JsonPropertyName("game_name")]
    public string GameName { get; set; }

    [JsonPropertyName("lobby_port")]
    public int LobbyPort { get; set; }

    [JsonPropertyName("member_count")]
    public int MemberCount { get; set; }
}

public class CollectionRomsPayload
{
    [JsonPropertyName("rom_ids")]
    public List<int> RomIds { get; set; }
}

public class Collection
{
    public int Id { get; set; }

    public string Name { get; set; }

    public string Description { get; set; }

    [JsonPropertyName("rom_ids")]
    public List<int> RomIds { get; set; }

    [JsonPropertyName("rom_count")]
    public int RomCount { get; set; }

    [JsonPropertyName("is_favorite")]
    public bool IsFavorite { get; set; }

    [JsonPropertyName("is_smart")]
    public bool IsSmart { get; set; }

    [JsonPropertyName("is_virtual")]
    public bool IsVirtual { get; set; }

    [JsonPropertyName("path_cover_small")]
    public string PathCoverSmall { get; set; }

    [JsonPropertyName("path_cover_large")]
    public string PathCoverLarge { get; set; }
}



public class Game
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string Path { get; set; }
    
    [JsonPropertyName("summary")]
    public string Description { get; set; }
    
    [JsonPropertyName("url_cover")]
    public string CoverArtUrl { get; set; }

    [JsonPropertyName("path_cover_large")]
    public string PathCoverLarge { get; set; }

    [JsonPropertyName("path_cover_small")]
    public string PathCoverSmall { get; set; }

    [JsonPropertyName("path_cover_3d")]
    public string PathCover3d { get; set; }
    
    [JsonPropertyName("platform_id")]
    public int PlatformId { get; set; }

    [JsonPropertyName("platform_slug")]
    public string PlatformSlug { get; set; }

    [JsonPropertyName("platform_display_name")]
    public string PlatformDisplayName { get; set; }

    [JsonPropertyName("files")]
    public List<RomFile> Files { get; set; }
    
    [JsonPropertyName("fs_name")]
    public string LocalFilename { get; set; }

    // The game's file, or its folder for a game of several files, in the library's own layout.
    [JsonPropertyName("full_path")]
    public string RomFullPath { get; set; }

    [JsonPropertyName("has_multiple_files")]
    public bool HasMultipleFiles { get; set; }

    [JsonPropertyName("fs_size_bytes")]
    public long FileSizeBytes { get; set; }

    [JsonPropertyName("metadatum")]
    public RomMetadatum Metadatum { get; set; }

    // The game's IGDB id, when the library matched it there. Recomps are matched to games by it.
    [JsonPropertyName("igdb_id")]
    public long? IgdbId { get; set; }

    // The game file's CRC32, when the library worked it out. Each file in Files carries its own too.
    [JsonPropertyName("crc_hash")]
    public string CrcHash { get; set; }

    // Filled in for local games once they have been identified.
    [JsonIgnore]
    public string LocalCompany { get; set; }

    [JsonIgnore]
    public string LocalYear { get; set; }

    [JsonIgnore]
    public string Company => LocalCompany ?? Metadatum?.Companies?.FirstOrDefault();

    [JsonIgnore]
    public string ReleaseYear
    {
        get
        {
            if (!string.IsNullOrEmpty(LocalYear))
            {
                return LocalYear;
            }

            long stamp = Metadatum?.FirstReleaseDate ?? 0;

            if (stamp <= 0)
            {
                return null;
            }

            // RomM stores milliseconds, and a value this small can only be seconds.
            DateTimeOffset date = stamp > 100000000000L ? DateTimeOffset.FromUnixTimeMilliseconds(stamp) : DateTimeOffset.FromUnixTimeSeconds(stamp);
            return date.UtcDateTime.Year.ToString();
        }
    }

    // Where a local library game sits on disk. RomM games leave it empty and download under RomsPath.
    [JsonPropertyName("local_path")]
    public string LocalPath { get; set; }

    [JsonIgnore]
    public GameSystem System { get; set; }

    // Installed recomps of this game, offered next to the emulator under Play With.
    [JsonIgnore]
    public List<InstalledRecomp> InstalledRecomps { get; set; }

    [JsonIgnore]
    public bool HasInstalledRecomp => InstalledRecomps != null && InstalledRecomps.Count > 0;

    // Recomps of this game in the recomp catalog that are not installed yet and accept this copy,
    // or do not say which copies they accept.
    [JsonIgnore]
    public List<CatalogRecomp> AvailableRecomps { get; set; }

    [JsonIgnore]
    public bool HasAvailableRecomp => AvailableRecomps != null && AvailableRecomps.Count > 0;
}

public class RomMetadatum
{
    [JsonPropertyName("companies")]
    public List<string> Companies { get; set; }

    [JsonPropertyName("first_release_date")]
    public long? FirstReleaseDate { get; set; }
}

public class Firmware
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("platform_id")]
    public int PlatformId { get; set; }

    [JsonPropertyName("file_name")]
    public string FileName { get; set; }

    [JsonPropertyName("file_name_no_tags")]
    public string FileNameNoTags { get; set; }

    [JsonPropertyName("file_name_no_ext")]
    public string FileNameNoExt { get; set; }

    [JsonPropertyName("file_extension")]
    public string FileExtension { get; set; }

    [JsonPropertyName("file_path")]
    public string FilePath { get; set; }

    [JsonPropertyName("file_size_bytes")]
    public long FileSizeBytes { get; set; }

    [JsonPropertyName("full_path")]
    public string FullPath { get; set; }

    [JsonPropertyName("is_verified")]
    public bool IsVerified { get; set; }

    [JsonPropertyName("crc_hash")]
    public string CrcHash { get; set; }

    [JsonPropertyName("md5_hash")]
    public string Md5Hash { get; set; }

    [JsonPropertyName("sha1_hash")]
    public string Sha1Hash { get; set; }

    [JsonPropertyName("missing_from_fs")]
    public bool MissingFromFs { get; set; }

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; set; }

    [JsonPropertyName("updated_at")]
    public DateTime UpdatedAt { get; set; }
}

public class GameResponse
{
    [JsonPropertyName("items")]
    public List<Game> Games { get; set; }

    [JsonPropertyName("total")]
    public int Total { get; set; }

    [JsonPropertyName("limit")]
    public int Limit { get; set; }

    [JsonPropertyName("offset")]
    public int Offset { get; set; }
}

public class User
{
    public string Username { get; set; }
    public string Token { get; set; }
}

public class GithubReleaseAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; }
    
    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; }
}

public class GithubReleaseInfo
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("body")]
    public string Body { get; set; }

    [JsonPropertyName("assets")]
    public List<GithubReleaseAsset> Assets { get; set; }

    [JsonPropertyName("prerelease")]
    public bool IsPrerelease { get; set; }

    [JsonPropertyName("draft")]
    public bool IsDraft { get; set; }
}
