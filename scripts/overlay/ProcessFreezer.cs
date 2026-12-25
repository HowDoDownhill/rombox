using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Freezes a running game, and every process it started, while RomBox's in-game menu is open, so
// the game stands still and ignores the buttons pressed in the menu. Thaw undoes exactly what
// Freeze did. A frozen game left behind would look like a hang, so callers thaw on every way out.
public sealed class ProcessFreezer
{
    private readonly List<int> frozenProcessIds = new List<int>();

    public bool IsFrozen => frozenProcessIds.Count > 0;

    public bool Freeze(Process root)
    {
        if (IsFrozen || root == null)
        {
            return IsFrozen;
        }

        try
        {
            if (root.HasExited)
            {
                return false;
            }
        }

        catch (InvalidOperationException)
        {
            return false;
        }

        foreach (int processId in ProcessTree(root.Id))
        {
            if (SetFrozen(processId, true))
            {
                frozenProcessIds.Add(processId);
            }
        }

        GD.Print($"[Overlay] froze {frozenProcessIds.Count} process(es) of the game.");
        return IsFrozen;
    }

    public void Thaw()
    {
        if (!IsFrozen)
        {
            return;
        }

        int thawed = 0;

        // The reverse order of freezing: children before the process that watches them.
        for (int index = frozenProcessIds.Count - 1; index >= 0; index--)
        {
            if (SetFrozen(frozenProcessIds[index], false))
            {
                thawed++;
            }
        }

        GD.Print($"[Overlay] thawed {thawed} of {frozenProcessIds.Count} process(es) of the game.");
        frozenProcessIds.Clear();
    }

    // The process and everything below it, parents first.
    internal static List<int> ProcessTree(int rootId)
    {
        var tree = new List<int> { rootId };

        // On Linux an AppImage's runtime is the process RomBox started; the emulator that owns the
        // window runs below it (Dolphin's sharun launcher, xbased's AppRun script).
        if (OperatingSystem.IsLinux())
        {
            foreach (int processId in X11Windows.ProcessFamily(rootId))
            {
                if (processId != rootId)
                {
                    tree.Add(processId);
                }
            }

            return tree;
        }

        if (!OperatingSystem.IsWindows())
        {
            return tree;
        }

        Dictionary<int, List<int>> childrenByParent = WindowsChildren();

        for (int index = 0; index < tree.Count; index++)
        {
            if (childrenByParent.TryGetValue(tree[index], out List<int> children))
            {
                foreach (int child in children)
                {
                    if (!tree.Contains(child))
                    {
                        tree.Add(child);
                    }
                }
            }
        }

        return tree;
    }

    private static bool SetFrozen(int processId, bool frozen)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                IntPtr handle = OpenProcess(ProcessSuspendResume, false, (uint)processId);

                if (handle == IntPtr.Zero)
                {
                    return false;
                }

                try
                {
                    return (frozen ? NtSuspendProcess(handle) : NtResumeProcess(handle)) == 0;
                }

                finally
                {
                    CloseHandle(handle);
                }
            }

            return kill(processId, frozen ? SignalStop : SignalContinue) == 0;
        }

        catch (Exception failure) when (failure is DllNotFoundException || failure is EntryPointNotFoundException)
        {
            GD.PrintErr($"[Overlay] the game can't be paused here: {failure.Message}");
            return false;
        }
    }

    private static Dictionary<int, List<int>> WindowsChildren()
    {
        var childrenByParent = new Dictionary<int, List<int>>();
        IntPtr snapshot = CreateToolhelp32Snapshot(SnapshotProcesses, 0);

        if (snapshot == InvalidHandle)
        {
            return childrenByParent;
        }

        try
        {
            var entry = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };

            for (bool found = Process32FirstW(snapshot, ref entry); found; found = Process32NextW(snapshot, ref entry))
            {
                int parent = (int)entry.th32ParentProcessID;
                int child = (int)entry.th32ProcessID;

                if (parent == child)
                {
                    continue;
                }

                if (!childrenByParent.TryGetValue(parent, out List<int> children))
                {
                    children = new List<int>();
                    childrenByParent[parent] = children;
                }

                children.Add(child);
            }
        }

        finally
        {
            CloseHandle(snapshot);
        }

        return childrenByParent;
    }

    private const uint ProcessSuspendResume = 0x0800;
    private const uint SnapshotProcesses = 0x00000002;
    private static readonly IntPtr InvalidHandle = new IntPtr(-1);
    private const int SignalStop = 19;
    private const int SignalContinue = 18;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr processHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("libc", SetLastError = true)]
    private static extern int kill(int processId, int signal);
}
