// Moves every multiplayer port by the number in ROMBOX_TEST_PORTS, so copies under test on a PC never
// take the ports of a GillCube someone is playing on there. 0 without it.
public static class TestPorts
{
    public static readonly int Shift = int.TryParse(System.Environment.GetEnvironmentVariable("ROMBOX_TEST_PORTS"), out int shift) && shift is > 0 and < 9000 ? shift : 0;

    // ROMBOX_TEST_LOCAL=1 keeps every listening port on this PC, so Windows Firewall has nothing to ask about a copy
    // under test. Other computers can't reach such a copy, and it leaves the router alone.
    public static readonly bool IsLocalOnly = System.Environment.GetEnvironmentVariable("ROMBOX_TEST_LOCAL") == "1";

    public const string LocalAddress = "127.0.0.1";

    public static int FreeLocalPort()
    {
        using var probe = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        return ((System.Net.IPEndPoint)probe.Client.LocalEndPoint).Port;
    }
}
