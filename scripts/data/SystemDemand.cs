using System.Collections.Generic;

// How much computer each system takes to emulate, shown as a note on the system's settings page.
// A system missing from the table gets no note.
public static class SystemDemand
{
    public enum Level
    {
        Light,
        Moderate,
        Demanding,
        VeryDemanding
    }

    private static readonly Dictionary<string, Level> LevelBySystemSlug = new Dictionary<string, Level>
    {
        { "nes", Level.Light },
        { "famicom", Level.Light },
        { "fds", Level.Light },
        { "snes", Level.Light },
        { "sfam", Level.Light },
        { "gb", Level.Light },
        { "gbc", Level.Light },
        { "gba", Level.Light },
        { "nds", Level.Light },
        { "nintendo-dsi", Level.Light },
        { "virtual-boy", Level.Light },
        { "virtualboy", Level.Light },
        { "psx", Level.Light },
        { "genesis", Level.Light },
        { "sms", Level.Light },
        { "game-gear", Level.Light },
        { "gamegear", Level.Light },
        { "sg-1000", Level.Light },
        { "sg1000", Level.Light },
        { "segacd", Level.Light },
        { "sega32", Level.Light },
        { "pce", Level.Light },
        { "tg16", Level.Light },
        { "neogeoaes", Level.Light },
        { "neogeomvs", Level.Light },
        { "neo-geo-pocket", Level.Light },
        { "neo-geo-pocket-color", Level.Light },
        { "atari2600", Level.Light },
        { "atari5200", Level.Light },
        { "atari7800", Level.Light },
        { "lynx", Level.Light },
        { "wonderswan", Level.Light },
        { "wonderswan-color", Level.Light },
        { "colecovision", Level.Light },
        { "intellivision", Level.Light },
        { "msx", Level.Light },
        { "msx2", Level.Light },
        { "c64", Level.Light },
        { "amiga", Level.Light },
        { "vectrex", Level.Light },
        { "turbografx-cd", Level.Light },
        { "supergrafx", Level.Light },
        { "neo-geo-cd", Level.Light },
        { "odyssey-2", Level.Light },
        { "videopac-g7400", Level.Light },
        { "dos", Level.Light },
        { "atari-st", Level.Light },
        { "atari8bit", Level.Light },
        { "atari800", Level.Light },
        { "zxs", Level.Light },
        { "zx81", Level.Light },
        { "acpc", Level.Light },
        { "c128", Level.Light },
        { "vic-20", Level.Light },
        { "cpet", Level.Light },
        { "sharp-x68000", Level.Light },
        { "pc-8800-series", Level.Light },
        { "pc-9800-series", Level.Light },
        { "swancrystal", Level.Light },
        { "pocket-challenge-v2", Level.Light },
        { "atari-xegs", Level.Light },
        { "amstrad-gx4000", Level.Light },
        { "c16", Level.Light },
        { "c-plus-4", Level.Light },
        { "commodore-cdtv", Level.Light },
        { "pc-8000", Level.Light },
        { "timex-sinclair-2068", Level.Light },
        { "segacd32", Level.Light },
        { "sega-pico", Level.Light },
        { "satellaview", Level.Light },
        { "pc-booter", Level.Light },
        { "pc-jr", Level.Light },
        { "pokemon-mini", Level.Light },
        { "g-and-w", Level.Light },
        { "supervision", Level.Light },
        { "mega-duck-slash-cougar-boy", Level.Light },
        { "fairchild-channel-f", Level.Light },
        { "vmu", Level.Light },
        { "visual-memory-unit-slash-visual-memory-system", Level.Light },
        { "creativision", Level.Light },
        { "thomson-mo5", Level.Light },
        { "thomson-to", Level.Light },
        { "x1", Level.Light },
        { "enterprise", Level.Light },
        { "tvc", Level.Light },
        { "uzebox", Level.Light },
        { "tic-80", Level.Light },
        { "wasm-4", Level.Light },
        { "arduboy", Level.Light },
        { "lowresnx", Level.Light },
        { "vircon32", Level.Light },

        { "n64", Level.Moderate },
        { "dc", Level.Moderate },
        { "saturn", Level.Moderate },
        { "psp", Level.Moderate },
        { "3do", Level.Moderate },
        { "jaguar", Level.Moderate },
        { "pcfx", Level.Moderate },
        { "pc-fx", Level.Moderate },
        { "arcade", Level.Moderate },
        { "mame", Level.Moderate },
        { "mame-advmame", Level.Moderate },
        { "fbneo", Level.Moderate },
        { "fba", Level.Moderate },
        { "naomi", Level.Moderate },
        { "atomiswave", Level.Moderate },
        { "philips-cd-i", Level.Moderate },
        { "amiga-cd32", Level.Moderate },
        { "psp-minis", Level.Moderate },
        { "naomi2", Level.Moderate },
        { "naomigd", Level.Moderate },
        { "stv", Level.Moderate },

        { "ngc", Level.Demanding },
        { "wii", Level.Demanding },
        { "ps2", Level.Demanding },
        { "new-nintendo-3ds", Level.Demanding },
        { "3ds", Level.Demanding },
        { "xbox", Level.Demanding },
        { "wiiu", Level.Demanding },

        { "ps3", Level.VeryDemanding },
        { "xbox360", Level.VeryDemanding },
        { "ps4", Level.VeryDemanding },
        { "switch", Level.VeryDemanding }
    };

    public static string DescribeSystem(string systemSlug)
    {
        if (systemSlug == PcGames.SystemSlug)
        {
            return System.OperatingSystem.IsLinux()
                ? "PC games run through the Proton that Steam installed, with no emulator. How well a game runs depends on the game."
                : "PC games run directly on this computer, with no emulator. How well a game runs depends on the game.";
        }

        if (string.IsNullOrEmpty(systemSlug) || !LevelBySystemSlug.TryGetValue(systemSlug, out Level level))
        {
            return null;
        }

        switch (level)
        {
            case Level.Light:
                return "Light to run. Plays well on almost any computer.";

            case Level.Moderate:
                return "Moderate to run. Plays well on most computers from the last several years.";

            case Level.Demanding:
                return "Demanding to run. Plays best on a computer with a recent processor and its own graphics card.";

            default:
                return "Very demanding to run. Needs a fast, recent processor and a graphics card, and some games run slowly even then.";
        }
    }
}
