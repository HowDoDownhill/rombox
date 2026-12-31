// Moves every multiplayer port by the number in ROMBOX_TEST_PORTS, so copies under test on a PC never
// take the ports of a RomBox someone is playing on there. 0 without it.
public static class TestPorts
{
    public static readonly int Shift = int.TryParse(System.Environment.GetEnvironmentVariable("ROMBOX_TEST_PORTS"), out int shift) && shift is > 0 and < 9000 ? shift : 0;
}
