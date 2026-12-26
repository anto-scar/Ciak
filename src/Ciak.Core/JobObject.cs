using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Ciak.Core;

/// <summary>Job Object con chiusura automatica: se l'app finisce, anche per un crash, Windows chiude il motore.</summary>
internal sealed partial class JobObject : IDisposable
{
    private nint _handle;

    public JobObject()
    {
        _handle = CreateJobObjectW(0, null);
        if (_handle == 0) throw new Win32Exception();
        var info = new ExtendedLimit { Basic = { LimitFlags = 0x2000 } }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        unsafe
        {
            if (!SetInformationJobObject(_handle, 9, &info, (uint)sizeof(ExtendedLimit))) throw new Win32Exception();
        }
    }

    public void Add(nint process) { if (!AssignProcessToJobObject(_handle, process)) throw new Win32Exception(); }

    public void Dispose()
    {
        var h = Interlocked.Exchange(ref _handle, 0);
        if (h != 0) CloseHandle(h);
        GC.SuppressFinalize(this);
    }
    ~JobObject() => Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit; public nuint Affinity; public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters { public ulong A, B, C, D, E, F; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimit { public BasicLimit Basic; public IoCounters Io; public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateJobObjectW(nint attr, string? name);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool SetInformationJobObject(nint job, int cls, void* info, uint len);
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool AssignProcessToJobObject(nint job, nint process);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);
}
