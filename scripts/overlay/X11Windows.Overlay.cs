using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// The in-game overlay's side of X11Windows: where the game's window is on screen, raising the
// overlay over it, and moving the focus between them. Used by GameWindowBounds on Linux when RomBox
// itself runs on X11, on an X11 desktop or through XWayland (RomBox moves itself there under Steam
// and starts emulators there too). A native Wayland window can't be found or placed from outside.
//
// The focus moves with a _NET_ACTIVE_WINDOW request marked as coming from a pager (source 2), which
// window managers carry out instead of treating it as focus stealing. One connection is kept open,
// because the overlay asks several times a second while it settles.
public static partial class X11Windows
{
    private static IntPtr overlayConnection;
    private static uint overlayRoot;
    private static bool overlayConnectionFailed;
    private static readonly Dictionary<string, uint> overlayAtoms = new Dictionary<string, uint>();

    public static bool IsAvailableForOverlay => OperatingSystem.IsLinux()
        && DisplayServer.GetName().Equals("X11", StringComparison.OrdinalIgnoreCase)
        && OverlayConnection() != IntPtr.Zero;

    private static IntPtr OverlayConnection()
    {
        if (overlayConnection != IntPtr.Zero)
        {
            if (xcb_connection_has_error(overlayConnection) == 0)
            {
                return overlayConnection;
            }

            xcb_disconnect(overlayConnection);
            overlayConnection = IntPtr.Zero;
            overlayAtoms.Clear();
        }

        if (overlayConnectionFailed)
        {
            return IntPtr.Zero;
        }

        try
        {
            IntPtr connection = xcb_connect(null, IntPtr.Zero);
            ScreenIterator screens = connection == IntPtr.Zero || xcb_connection_has_error(connection) != 0
                ? default
                : xcb_setup_roots_iterator(xcb_get_setup(connection));

            if (screens.Remaining <= 0 || screens.Screen == IntPtr.Zero)
            {
                if (connection != IntPtr.Zero)
                {
                    xcb_disconnect(connection);
                }

                overlayConnectionFailed = true;
                return IntPtr.Zero;
            }

            overlayRoot = (uint)Marshal.ReadInt32(screens.Screen);
            overlayConnection = connection;
        }

        catch (Exception failure) when (failure is DllNotFoundException || failure is EntryPointNotFoundException)
        {
            GD.PrintErr($"[Overlay] libxcb isn't available: {failure.Message}");
            overlayConnectionFailed = true;
        }

        return overlayConnection;
    }

    private static uint OverlayAtom(string name)
    {
        if (!overlayAtoms.TryGetValue(name, out uint atom))
        {
            atom = Atom(overlayConnection, name);
            overlayAtoms[name] = atom;
        }

        return atom;
    }

    // The largest viewable window owned by one of the processes, in root coordinates, which are
    // Godot's screen coordinates on X11.
    public static GameWindow? FindLargestOnScreen(ICollection<int> processIds, int smallestSide)
    {
        IntPtr connection = OverlayConnection();

        if (connection == IntPtr.Zero)
        {
            return null;
        }

        uint windowPid = OverlayAtom("_NET_WM_PID");
        uint hidden = OverlayAtom("_NET_WM_STATE_HIDDEN");
        uint state = OverlayAtom("_NET_WM_STATE");
        Rect2I? largest = null;
        uint largestWindow = 0;
        long largestArea = 0;

        foreach (uint window in ReadNumbers(connection, overlayRoot, OverlayAtom("_NET_CLIENT_LIST"), 4096))
        {
            uint[] owner = ReadNumbers(connection, window, windowPid, 1);

            if (owner.Length == 0 || !processIds.Contains((int)owner[0]) || !IsViewable(connection, window)
                || Array.IndexOf(ReadNumbers(connection, window, state, 32), hidden) >= 0)
            {
                continue;
            }

            IntPtr geometry = xcb_get_geometry_reply(connection, xcb_get_geometry(connection, window), IntPtr.Zero);

            if (geometry == IntPtr.Zero)
            {
                continue;
            }

            // Width and height are 16-bit numbers at bytes 16 and 18 of the reply.
            int width = (ushort)Marshal.ReadInt16(geometry, 16);
            int height = (ushort)Marshal.ReadInt16(geometry, 18);
            free(geometry);

            IntPtr place = xcb_translate_coordinates_reply(connection, xcb_translate_coordinates(connection, window, overlayRoot, 0, 0), IntPtr.Zero);

            if (place == IntPtr.Zero)
            {
                continue;
            }

            // The window's corner on the root window: 16-bit signed numbers at bytes 12 and 14.
            int left = Marshal.ReadInt16(place, 12);
            int top = Marshal.ReadInt16(place, 14);
            free(place);

            long area = (long)width * height;

            if (width >= smallestSide && height >= smallestSide && area > largestArea)
            {
                largestArea = area;
                largest = new Rect2I(left, top, width, height);
                largestWindow = window;
            }
        }

        return largest == null ? null : new GameWindow(largest.Value, new IntPtr(largestWindow));
    }

    private static bool IsViewable(IntPtr connection, uint window)
    {
        IntPtr attributes = xcb_get_window_attributes_reply(connection, xcb_get_window_attributes(connection, window), IntPtr.Zero);

        if (attributes == IntPtr.Zero)
        {
            return false;
        }

        // map_state is the byte at 26; 2 is viewable.
        bool viewable = Marshal.ReadByte(attributes, 26) == 2;
        free(attributes);
        return viewable;
    }

    public static uint ActiveWindow()
    {
        IntPtr connection = OverlayConnection();

        if (connection == IntPtr.Zero)
        {
            return 0;
        }

        uint[] active = ReadNumbers(connection, overlayRoot, OverlayAtom("_NET_ACTIVE_WINDOW"), 1);
        return active.Length == 0 ? 0 : active[0];
    }

    public static int ProcessOfWindow(uint window)
    {
        IntPtr connection = OverlayConnection();

        if (connection == IntPtr.Zero || window == 0)
        {
            return 0;
        }

        uint[] owner = ReadNumbers(connection, window, OverlayAtom("_NET_WM_PID"), 1);
        return owner.Length == 0 ? 0 : (int)owner[0];
    }

    // Puts the window above its siblings, and with takeFocus asks the window manager to make it the
    // active window.
    public static void Raise(uint window, bool takeFocus)
    {
        IntPtr connection = OverlayConnection();

        if (connection == IntPtr.Zero || window == 0)
        {
            return;
        }

        uint[] stackAbove = { StackModeAbove };
        Check(connection, xcb_configure_window_checked(connection, window, ConfigWindowStackMode, stackAbove));

        if (takeFocus)
        {
            // A ClientMessage event: type 33, format 32, the window at byte 4, the message's atom at
            // byte 8, then five 32-bit values: source 2 (a pager), time 0 (now), no current window.
            byte[] request = new byte[32];
            request[0] = 33;
            request[1] = 32;
            BitConverter.GetBytes(window).CopyTo(request, 4);
            BitConverter.GetBytes(OverlayAtom("_NET_ACTIVE_WINDOW")).CopyTo(request, 8);
            BitConverter.GetBytes(2u).CopyTo(request, 12);
            Check(connection, xcb_send_event_checked(connection, 0, overlayRoot, SubstructureRedirectMask | SubstructureNotifyMask, request));
        }

        xcb_flush(connection);
    }

    // Asking for each answer keeps a failed request (a window that just closed) from waiting in the
    // connection's queue.
    private static void Check(IntPtr connection, Cookie cookie)
    {
        IntPtr error = xcb_request_check(connection, cookie);

        if (error != IntPtr.Zero)
        {
            free(error);
        }
    }

    private const ushort ConfigWindowStackMode = 64;
    private const uint StackModeAbove = 0;
    private const uint SubstructureNotifyMask = 1u << 19;
    private const uint SubstructureRedirectMask = 1u << 20;

    [DllImport(Xcb)] private static extern Cookie xcb_get_window_attributes(IntPtr connection, uint window);
    [DllImport(Xcb)] private static extern IntPtr xcb_get_window_attributes_reply(IntPtr connection, Cookie cookie, IntPtr error);
    [DllImport(Xcb)] private static extern Cookie xcb_translate_coordinates(IntPtr connection, uint source, uint destination, short sourceX, short sourceY);
    [DllImport(Xcb)] private static extern IntPtr xcb_translate_coordinates_reply(IntPtr connection, Cookie cookie, IntPtr error);
    [DllImport(Xcb)] private static extern Cookie xcb_configure_window_checked(IntPtr connection, uint window, ushort valueMask, uint[] values);
    [DllImport(Xcb)] private static extern Cookie xcb_send_event_checked(IntPtr connection, byte propagate, uint destination, uint eventMask, byte[] sentEvent);
    [DllImport(Xcb)] private static extern IntPtr xcb_request_check(IntPtr connection, Cookie cookie);
    [DllImport(Xcb)] private static extern int xcb_flush(IntPtr connection);
}
