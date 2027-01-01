using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// The request server names consoles the way IGDB does ("Super Nintendo Entertainment System").
// GillCube names them by RomM slug ("snes"). This table joins the two, for every console in the
// emulator map, so the request screens know which consoles GillCube can play.
public static class RequestConsoles
{
    public sealed record Console(string Slug, string Name, string SendAs);

    // Slug, the name GillCube shows, the name sent with a request, then every IGDB name for it.
    // The sent name is one ROMarr files into the matching console's folder.
    // The emulator map also holds second slugs for consoles listed here: famicom, sfam, 3ds, gamegear,
    // sg1000, tg16, pc-fx, virtualboy, atari800, visual-memory-unit-slash-visual-memory-system, and mame,
    // mame-advmame, fbneo and fba for Arcade.
    // Each plays whenever its listed twin plays, so one row covers both.
    // IGDB lists Commodore 128 games under "Commodore C64/128/MAX", which is the c64 row.
    // IGDB lists PSP minis under "PlayStation Portable", Atari XEGS under "Atari 8-bit", PC-8001 under
    // "PC-8800 Series", and NAOMI 2 and ST-V under "Arcade", so those rows cover them.
    // IGDB has no platform for naomigd, pocket-challenge-v2, timex-sinclair-2068, pc-booter, pc-jr, creativision,
    // thomson-to, enterprise, tvc, tic-80, wasm-4, lowresnx or vircon32, so those consoles have no row.
    private static readonly (string Slug, string Name, string SendAs, string[] IgdbNames)[] Table =
    {
        ("nes", "Nintendo Entertainment System", "Nintendo Entertainment System", new[] { "Nintendo Entertainment System", "Family Computer", "NES", "Famicom" }),
        ("snes", "Super Nintendo", "Super Nintendo Entertainment System", new[] { "Super Nintendo Entertainment System", "Super Famicom", "SNES" }),
        ("n64", "Nintendo 64", "Nintendo 64", new[] { "Nintendo 64" }),
        ("gb", "Game Boy", "Game Boy", new[] { "Game Boy" }),
        ("gbc", "Game Boy Color", "Game Boy Color", new[] { "Game Boy Color" }),
        ("gba", "Game Boy Advance", "Game Boy Advance", new[] { "Game Boy Advance" }),
        ("nds", "Nintendo DS", "Nintendo DS", new[] { "Nintendo DS" }),
        ("nintendo-dsi", "Nintendo DSi", "Nintendo DSi", new[] { "Nintendo DSi" }),
        // GillCube plays every 3DS game through the New Nintendo 3DS console.
        ("new-nintendo-3ds", "Nintendo 3DS", "Nintendo 3DS", new[] { "Nintendo 3DS", "New Nintendo 3DS" }),
        ("ngc", "Nintendo GameCube", "Nintendo GameCube", new[] { "Nintendo GameCube", "GameCube" }),
        ("wii", "Wii", "Wii", new[] { "Wii", "Nintendo Wii" }),
        ("wiiu", "Wii U", "Wii U", new[] { "Wii U", "Nintendo Wii U" }),
        ("switch", "Nintendo Switch", "Nintendo Switch", new[] { "Nintendo Switch", "Switch" }),
        ("virtual-boy", "Virtual Boy", "Virtual Boy", new[] { "Virtual Boy" }),
        ("psx", "PlayStation", "PlayStation", new[] { "PlayStation", "PlayStation 1", "Sony PlayStation" }),
        ("ps2", "PlayStation 2", "PlayStation 2", new[] { "PlayStation 2" }),
        ("ps3", "PlayStation 3", "PlayStation 3", new[] { "PlayStation 3" }),
        ("ps4", "PlayStation 4", "PlayStation 4", new[] { "PlayStation 4" }),
        ("psp", "PlayStation Portable", "PlayStation Portable", new[] { "PlayStation Portable", "PSP" }),
        ("xbox", "Xbox", "Xbox", new[] { "Xbox" }),
        ("xbox360", "Xbox 360", "Xbox 360", new[] { "Xbox 360" }),
        ("genesis", "Sega Genesis", "Sega Mega Drive/Genesis", new[] { "Sega Mega Drive/Genesis", "Sega Genesis", "Sega Mega Drive" }),
        ("sms", "Sega Master System", "Sega Master System/Mark III", new[] { "Sega Master System/Mark III", "Sega Master System" }),
        ("game-gear", "Sega Game Gear", "Sega Game Gear", new[] { "Sega Game Gear", "Game Gear" }),
        ("segacd", "Sega CD", "Sega CD", new[] { "Sega CD", "Sega Mega-CD" }),
        ("sega32", "Sega 32X", "Sega 32X", new[] { "Sega 32X" }),
        ("saturn", "Sega Saturn", "Sega Saturn", new[] { "Sega Saturn" }),
        ("dc", "Dreamcast", "Dreamcast", new[] { "Dreamcast", "Sega Dreamcast" }),
        ("sg-1000", "SG-1000", "SG-1000", new[] { "SG-1000" }),
        // ROMarr knows this console as "TurboGrafx-16". IGDB's longer name reaches it as an unknown console.
        ("pce", "TurboGrafx-16", "TurboGrafx-16", new[] { "TurboGrafx-16/PC Engine", "TurboGrafx-16", "PC Engine" }),
        ("pcfx", "PC-FX", "PC-FX", new[] { "PC-FX" }),
        ("neogeoaes", "Neo Geo AES", "Neo Geo AES", new[] { "Neo Geo AES" }),
        ("neogeomvs", "Neo Geo MVS", "Neo Geo MVS", new[] { "Neo Geo MVS" }),
        ("arcade", "Arcade", "Arcade", new[] { "Arcade" }),
        ("naomi", "Sega NAOMI", "Sega NAOMI", new[] { "Sega NAOMI", "NAOMI" }),
        ("atomiswave", "Atomiswave", "Atomiswave", new[] { "Atomiswave" }),
        ("neo-geo-pocket", "Neo Geo Pocket", "Neo Geo Pocket", new[] { "Neo Geo Pocket" }),
        ("neo-geo-pocket-color", "Neo Geo Pocket Color", "Neo Geo Pocket Color", new[] { "Neo Geo Pocket Color" }),
        ("atari2600", "Atari 2600", "Atari 2600", new[] { "Atari 2600" }),
        ("atari5200", "Atari 5200", "Atari 5200", new[] { "Atari 5200" }),
        ("atari7800", "Atari 7800", "Atari 7800", new[] { "Atari 7800" }),
        ("lynx", "Atari Lynx", "Atari Lynx", new[] { "Atari Lynx" }),
        ("jaguar", "Atari Jaguar", "Atari Jaguar", new[] { "Atari Jaguar" }),
        ("wonderswan", "WonderSwan", "WonderSwan", new[] { "WonderSwan" }),
        ("wonderswan-color", "WonderSwan Color", "WonderSwan Color", new[] { "WonderSwan Color" }),
        ("3do", "3DO", "3DO Interactive Multiplayer", new[] { "3DO Interactive Multiplayer", "3DO" }),
        ("colecovision", "ColecoVision", "ColecoVision", new[] { "ColecoVision" }),
        ("intellivision", "Intellivision", "Intellivision", new[] { "Intellivision" }),
        ("msx", "MSX", "MSX", new[] { "MSX" }),
        ("msx2", "MSX2", "MSX2", new[] { "MSX2" }),
        ("c64", "Commodore 64", "Commodore C64/128/MAX", new[] { "Commodore C64/128/MAX", "Commodore 64" }),
        ("amiga", "Amiga", "Amiga", new[] { "Amiga", "Commodore Amiga" }),
        ("vectrex", "Vectrex", "Vectrex", new[] { "Vectrex" }),
        ("fds", "Famicom Disk System", "Family Computer Disk System", new[] { "Family Computer Disk System", "Famicom Disk System" }),
        ("turbografx-cd", "TurboGrafx-CD", "Turbografx-16/PC Engine CD", new[] { "Turbografx-16/PC Engine CD", "TurboGrafx-CD", "PC Engine CD" }),
        ("supergrafx", "PC Engine SuperGrafx", "PC Engine SuperGrafx", new[] { "PC Engine SuperGrafx", "SuperGrafx" }),
        ("neo-geo-cd", "Neo Geo CD", "Neo Geo CD", new[] { "Neo Geo CD" }),
        ("philips-cd-i", "Philips CD-i", "Philips CD-i", new[] { "Philips CD-i", "CD-i" }),
        ("amiga-cd32", "Amiga CD32", "Amiga CD32", new[] { "Amiga CD32" }),
        ("odyssey-2", "Odyssey 2", "Odyssey 2 / Videopac G7000", new[] { "Odyssey 2 / Videopac G7000", "Odyssey 2", "Videopac G7000" }),
        ("videopac-g7400", "Videopac G7400", "Videopac G7400", new[] { "Videopac G7400", "Philips Videopac G7400" }),
        ("dos", "MS-DOS", "DOS", new[] { "DOS", "MS-DOS" }),
        ("atari-st", "Atari ST", "Atari ST/STE", new[] { "Atari ST/STE", "Atari ST" }),
        ("atari8bit", "Atari 8-bit", "Atari 8-bit", new[] { "Atari 8-bit", "Atari 800" }),
        ("zxs", "ZX Spectrum", "ZX Spectrum", new[] { "ZX Spectrum", "Sinclair ZX Spectrum" }),
        ("zx81", "ZX81", "Sinclair ZX81", new[] { "Sinclair ZX81", "ZX81" }),
        ("acpc", "Amstrad CPC", "Amstrad CPC", new[] { "Amstrad CPC" }),
        ("vic-20", "Commodore VIC-20", "Commodore VIC-20", new[] { "Commodore VIC-20", "VIC-20" }),
        ("cpet", "Commodore PET", "Commodore PET", new[] { "Commodore PET" }),
        ("sharp-x68000", "Sharp X68000", "Sharp X68000", new[] { "Sharp X68000" }),
        ("pc-8800-series", "NEC PC-88", "PC-8800 Series", new[] { "PC-8800 Series", "NEC PC-8800 Series", "PC-88" }),
        ("pc-9800-series", "NEC PC-98", "PC-9800 Series", new[] { "PC-9800 Series", "NEC PC-9800 Series", "PC-98" }),
        ("swancrystal", "SwanCrystal", "SwanCrystal", new[] { "SwanCrystal" }),
        ("amstrad-gx4000", "Amstrad GX4000", "Amstrad GX4000", new[] { "Amstrad GX4000", "GX4000" }),
        ("c16", "Commodore 16", "Commodore 16", new[] { "Commodore 16", "C16" }),
        ("c-plus-4", "Commodore Plus/4", "Commodore Plus/4", new[] { "Commodore Plus/4", "Plus/4" }),
        ("commodore-cdtv", "Commodore CDTV", "Commodore CDTV", new[] { "Commodore CDTV", "CDTV" }),
        ("segacd32", "Sega CD 32X", "Sega CD 32X", new[] { "Sega CD 32X", "Sega Mega-CD 32X" }),
        ("sega-pico", "Sega Pico", "Sega Pico", new[] { "Sega Pico" }),
        ("satellaview", "Satellaview", "Satellaview", new[] { "Satellaview" }),
        ("pokemon-mini", "Pokémon Mini", "Pokémon mini", new[] { "Pokémon mini", "Pokemon mini" }),
        ("g-and-w", "Game & Watch", "Game & Watch", new[] { "Game & Watch" }),
        ("supervision", "Watara Supervision", "Watara/QuickShot Supervision", new[] { "Watara/QuickShot Supervision", "Watara Supervision", "Supervision" }),
        ("mega-duck-slash-cougar-boy", "Mega Duck", "Mega Duck/Cougar Boy", new[] { "Mega Duck/Cougar Boy", "Mega Duck" }),
        ("fairchild-channel-f", "Fairchild Channel F", "Fairchild Channel F", new[] { "Fairchild Channel F", "Channel F" }),
        ("vmu", "Dreamcast VMU", "Visual Memory Unit / Visual Memory System", new[] { "Visual Memory Unit / Visual Memory System", "Visual Memory Unit", "VMU" }),
        ("thomson-mo5", "Thomson MO5", "Thomson MO5", new[] { "Thomson MO5" }),
        ("x1", "Sharp X1", "Sharp X1", new[] { "Sharp X1" }),
        ("uzebox", "Uzebox", "Uzebox", new[] { "Uzebox" }),
        ("arduboy", "Arduboy", "Arduboy", new[] { "Arduboy" })
    };

    private static readonly Regex Punctuation = new Regex("[^a-z0-9]+", RegexOptions.Compiled);

    private static readonly Dictionary<string, Console> ByName = BuildByName();

    private static Dictionary<string, Console> BuildByName()
    {
        var byName = new Dictionary<string, Console>();

        foreach (var entry in Table)
        {
            var console = new Console(entry.Slug, entry.Name, entry.SendAs);
            byName.TryAdd(Fold(entry.Slug), console);
            foreach (string name in entry.IgdbNames) byName.TryAdd(Fold(name), console);
        }

        return byName;
    }

    private static string Fold(string text) => Punctuation.Replace((text ?? "").Trim().ToLowerInvariant(), " ").Trim();

    // Every slug the table covers.
    public static IEnumerable<string> Slugs => Table.Select(entry => entry.Slug);

    // The GillCube console for a platform name from the request server, or null when there is none.
    public static Console Find(string platformName)
    {
        return string.IsNullOrWhiteSpace(platformName) ? null : ByName.GetValueOrDefault(Fold(platformName));
    }

    // The consoles GillCube can play this game on, in the order the server lists them, each once.
    public static List<Console> Playable(IEnumerable<string> platformNames, ISet<string> playableSlugs)
    {
        var consoles = new List<Console>();
        if (platformNames == null || playableSlugs == null) return consoles;

        foreach (string name in platformNames)
        {
            Console console = Find(name);
            if (console != null && playableSlugs.Contains(console.Slug) && consoles.All(known => known.Slug != console.Slug))
            {
                consoles.Add(console);
            }
        }

        return consoles;
    }

    // The console names ROMarr 1.30 can search for and file. A request under any other name is
    // approved and then never arrives, so only these are offered.
    private static readonly HashSet<string> Fetchable = new HashSet<string>(new[]
    {
        "3DO Interactive Multiplayer", "Amiga", "Amiga CD32", "Amstrad CPC", "Apple II", "Arcade",
        "Atari 2600", "Atari 5200", "Atari 7800", "Atari 8-bit", "Atari Jaguar", "Atari Jaguar CD",
        "Atari Lynx", "Atari ST/STE", "ColecoVision", "Commodore C64/128/MAX", "Commodore PET",
        "Commodore VIC-20", "DOS", "Dreamcast", "Family Computer", "Family Computer Disk System", "Game Boy",
        "Game Boy Advance", "Game Boy Color", "Intellivision", "MSX", "MSX2", "Mac", "Neo Geo AES",
        "Neo Geo CD", "Neo Geo MVS", "Neo Geo Pocket", "Neo Geo Pocket Color", "New Nintendo 3DS",
        "Nintendo 3DS", "Nintendo 64", "Nintendo DS", "Nintendo DSi", "Nintendo Entertainment System",
        "Nintendo GameCube", "Nintendo Switch", "Nintendo Switch 2", "Odyssey 2 / Videopac G7000",
        "PC Engine SuperGrafx", "PC-8800 Series", "PC-9800 Series", "PC-FX", "Palm OS", "Philips CD-i",
        "PlayStation", "PlayStation 2", "PlayStation 3", "PlayStation 4", "PlayStation 5",
        "PlayStation Portable", "PlayStation Vita", "SG-1000", "Sega 32X", "Sega CD", "Sega Game Gear",
        "Sega Master System/Mark III", "Sega Mega Drive/Genesis", "Sega Saturn", "Sharp X68000",
        "Sinclair ZX81", "Super Famicom", "Super Nintendo Entertainment System", "TurboGrafx-16",
        "Turbografx-16/PC Engine CD", "Vectrex", "Virtual Boy", "Wii", "Wii U", "Windows", "WonderSwan",
        "WonderSwan Color", "Xbox", "Xbox 360", "ZX Spectrum"
    }.Select(Fold));

    // IGDB names ROMarr knows under another name.
    private static readonly Dictionary<string, string> FetchableAs = new Dictionary<string, string>
    {
        { Fold("PC (Microsoft Windows)"), "Windows" }
    };

    public static bool CanBeFetched(Console console) => console != null && Fetchable.Contains(Fold(console.SendAs));

    // Every console of the game a request can name, each once: the ones GillCube can play first,
    // then the rest. A console the server can't fetch is left out. A console outside the table
    // is sent under the server's own name for it.
    public static List<Console> Requestable(IEnumerable<string> platformNames, ISet<string> playableSlugs)
    {
        List<Console> consoles = Playable(platformNames, playableSlugs).Where(CanBeFetched).ToList();
        if (platformNames == null) return consoles;

        foreach (string name in platformNames)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            string sendAs = FetchableAs.GetValueOrDefault(Fold(name), name.Trim());
            Console console = Find(name) ?? new Console(null, name.Trim(), sendAs);
            if (CanBeFetched(console) && consoles.All(known => known.SendAs != console.SendAs)) consoles.Add(console);
        }

        return consoles;
    }

    public static bool IsPlayable(Console console, ISet<string> playableSlugs)
    {
        return console?.Slug != null && playableSlugs != null && playableSlugs.Contains(console.Slug);
    }
}
