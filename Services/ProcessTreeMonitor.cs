using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WpfApp1.Services;

public sealed class ProcessTreeMonitor
{
    public IReadOnlySet<uint> GetTrackedProcessIds(uint seedPid)
    {
        var snapshot = GetProcessSnapshot();
        if (!snapshot.ContainsKey(seedPid))
        {
            return new HashSet<uint> { seedPid };
        }

        var childrenByParent = snapshot
            .Values
            .GroupBy(static entry => entry.ParentProcessId)
            .ToDictionary(static group => group.Key, static group => group.Select(static entry => entry.ProcessId).ToArray());

        var results = new HashSet<uint> { seedPid };
        var queue = new Queue<uint>();
        queue.Enqueue(seedPid);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var children))
            {
                continue;
            }

            foreach (var child in children)
            {
                if (results.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        return results;
    }

    public static string? TryGetProcessName(uint pid)
    {
        try
        {
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private static Dictionary<uint, ProcessSnapshotEntry> GetProcessSnapshot()
    {
        var snapshotHandle = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
        if (snapshotHandle == IntPtr.Zero || snapshotHandle == NativeMethods.InvalidHandleValue)
        {
            throw new InvalidOperationException("无法创建进程快照。");
        }

        try
        {
            var entry = new NativeMethods.PROCESSENTRY32
            {
                dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32>()
            };

            var processes = new Dictionary<uint, ProcessSnapshotEntry>();
            if (!NativeMethods.Process32First(snapshotHandle, ref entry))
            {
                return processes;
            }

            do
            {
                processes[entry.th32ProcessID] = new ProcessSnapshotEntry(
                    entry.th32ProcessID,
                    entry.th32ParentProcessID);
            }
            while (NativeMethods.Process32Next(snapshotHandle, ref entry));

            return processes;
        }
        finally
        {
            _ = NativeMethods.CloseHandle(snapshotHandle);
        }
    }

    private sealed record ProcessSnapshotEntry(uint ProcessId, uint ParentProcessId);
}
