using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

// A running game's window: where it is on screen, in Godot's screen coordinates, so the in-game
// overlay can cover exactly that window, and its handle, to give it the focus back.
public readonly record struct GameWindow(Rect2I Bounds, IntPtr Handle);

// Finds the game's window, and moves the focus between it and the overlay. Windows only; elsewhere
// Find answers null and the rest do nothing.
public static class GameWindowBounds
{
    // Smaller windows are splash screens, consoles and launchers.
    private const int SmallestGameWindowSide = 320;

    public static GameWindow? Find(Process game)
    {
        if (game == null || !OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            if (game.HasExited)
            {
                return null;
            }
        }

        catch (InvalidOperationException)
        {
            return null;
        }

        var processIds = new HashSet<uint>();

        foreach (int processId in ProcessFreezer.ProcessTree(game.Id))
        {
            processIds.Add((uint)processId);
        }

        Rect2I? largest = null;
        IntPtr largestHandle = IntPtr.Zero;
        long largestArea = 0;

        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint processId);

            if (!processIds.Contains(processId) || !IsWindowVisible(window) || IsIconic(window) || IsCloaked(window)
                || (GetWindowLongPtr(window, WindowExtendedStyle).ToInt64() & ToolWindowStyle) != 0
                || !GetWindowRect(window, out NativeRect rect))
            {
                return true;
            }

            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            long area = (long)width * height;

            if (width >= SmallestGameWindowSide && height >= SmallestGameWindowSide && area > largestArea)
            {
                largestArea = area;
                largest = new Rect2I(rect.Left, rect.Top, width, height);
                largestHandle = window;
            }

            return true;
        }, IntPtr.Zero);

        if (largest == null)
        {
            return null;
        }

        // Godot counts screen positions from the top-left corner of the whole desktop, where Windows
        // counts them from the main monitor's corner.
        var desktopCorner = new Vector2I(GetSystemMetrics(VirtualScreenLeft), GetSystemMetrics(VirtualScreenTop));
        return new GameWindow(new Rect2I(largest.Value.Position - desktopCorner, largest.Value.Size), largestHandle);
    }

    // Puts the overlay above every other window. With takeFocus it also becomes the window that gets
    // the keyboard. Windows only lets the program in front hand over the focus, so the overlay borrows
    // the front window's input for the moment it takes it.
    public static void BringToFront(long overlayHandle, bool takeFocus)
    {
        if (!OperatingSystem.IsWindows() || overlayHandle == 0)
        {
            return;
        }

        var overlay = new IntPtr(overlayHandle);
        SetWindowPos(overlay, TopmostPlace, 0, 0, 0, 0, NoMove | NoSize | ShowWindow | (takeFocus ? 0u : NoActivate));

        if (!takeFocus)
        {
            return;
        }

        IntPtr front = GetForegroundWindow();
        uint frontThread = front == IntPtr.Zero ? 0 : GetWindowThreadProcessId(front, out _);
        uint ownThread = GetCurrentThreadId();
        bool borrowed = frontThread != 0 && frontThread != ownThread && AttachThreadInput(ownThread, frontThread, true);

        try
        {
            BringWindowToTop(overlay);
            SetForegroundWindow(overlay);
        }

        finally
        {
            if (borrowed)
            {
                AttachThreadInput(ownThread, frontThread, false);
            }
        }
    }

    // True when the window in front belongs to GillCube itself.
    public static bool GillCubeIsInFront()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        IntPtr front = GetForegroundWindow();

        if (front == IntPtr.Zero)
        {
            return false;
        }

        GetWindowThreadProcessId(front, out uint processId);
        return processId == (uint)System.Environment.ProcessId;
    }

    public static bool HasFocus(IntPtr window)
    {
        return OperatingSystem.IsWindows() && window != IntPtr.Zero && GetForegroundWindow() == window;
    }

    // Gives the game its focus back when the menu closes. GillCube is the program in front then, so
    // Windows allows it.
    public static void GiveFocusTo(IntPtr gameWindow)
    {
        if (OperatingSystem.IsWindows() && gameWindow != IntPtr.Zero)
        {
            BringWindowToTop(gameWindow);
            SetForegroundWindow(gameWindow);
        }
    }

    private static bool IsCloaked(IntPtr window)
    {
        try
        {
            return DwmGetWindowAttribute(window, DwmCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
        }

        catch (DllNotFoundException)
        {
            return false;
        }
    }

    private const int WindowExtendedStyle = -20;
    private const long ToolWindowStyle = 0x00000080;
    private const int VirtualScreenLeft = 76;
    private const int VirtualScreenTop = 77;
    private const int DwmCloaked = 14;
    private static readonly IntPtr TopmostPlace = new IntPtr(-1);
    private const uint NoSize = 0x0001;
    private const uint NoMove = 0x0002;
    private const uint NoActivate = 0x0010;
    private const uint ShowWindow = 0x0040;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attachThread, uint toThread, bool attach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
