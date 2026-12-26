using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ciak.Core;

public sealed record GpuProcess(int Pid, string Name, long Bytes);
public sealed record GpuUsage(long Used, long Total, IReadOnlyList<GpuProcess> Processes)
{
    /// <summary>
    /// VRAM occupata dagli altri programmi. La somma dei processi conta più volte le superfici condivise con il desktop:
    /// per questo non può superare quella occupata in tutto, meno la parte del motore.
    /// </summary>
    public long OthersThan(int? pid)
    {
        long mine = Processes.Where(p => p.Pid == pid).Sum(p => p.Bytes), others = Processes.Where(p => p.Pid != pid).Sum(p => p.Bytes);
        return Math.Min(others, Math.Max(0, Used - mine));
    }
}

/// <summary>VRAM usata, dai contatori di Windows "GPU Adapter Memory" e "GPU Process Memory".</summary>
public sealed unsafe partial class GpuMemory : IDisposable
{
    private readonly record struct Adapter(string Name, long Memory, string Luid);
    private readonly Lock _gate = new();
    private nint _query, _adapters, _processes;

    public GpuMemory()
    {
        if (PdhOpenQueryW(null, 0, out _query) != 0) { _query = 0; return; }
        // Nomi inglesi: funzionano anche con Windows in italiano.
        _ = PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", 0, out _adapters);
        _ = PdhAddEnglishCounterW(_query, @"\GPU Process Memory(*)\Dedicated Usage", 0, out _processes);
    }

    public GpuUsage? Read(string gpuName)
    {
        lock (_gate)
        {
            if (_query == 0 || PdhCollectQueryData(_query) != 0) return null;
            var cards = ListAdapters().Where(a => a.Name.Equals(gpuName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (cards.Count == 0) return null;
            var use = Values(_adapters);
            // La stessa scheda può comparire più volte: vale quella con memoria in uso.
            var (card, used) = cards.Select(c => (c, use.Where(v => v.Name.Contains(c.Luid, StringComparison.OrdinalIgnoreCase)).Sum(v => v.Value))).MaxBy(x => x.Item2);
            var list = new List<GpuProcess>();
            foreach (var (name, value) in Values(_processes))
            {
                if (value <= 0 || !name.Contains(card.Luid, StringComparison.OrdinalIgnoreCase) || !name.StartsWith("pid_")) continue;
                if (!int.TryParse(name.AsSpan(4, name.IndexOf('_', 4) - 4), out int pid)) continue;
                list.Add(new(pid, ProcessName(pid), value));
            }
            return new(used, card.Memory, [.. list.OrderByDescending(p => p.Bytes)]);
        }
    }

    private static string ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return "?"; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Item { public char* Name; public uint Status; public long Value; }

    private static List<(string Name, long Value)> Values(nint counter)
    {
        var res = new List<(string, long)>();
        uint size = 0;
        if (counter == 0 || PdhGetFormattedCounterArrayW(counter, 0x400, ref size, out _, null) != 0x800007D2 || size == 0) return res;
        var buf = NativeMemory.Alloc(size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, 0x400, ref size, out uint n, buf) != 0) return res;
            var it = (Item*)buf;
            for (int i = 0; i < n; i++) if (it[i].Status is 0 or 1) res.Add((new string(it[i].Name), it[i].Value));
        }
        finally { NativeMemory.Free(buf); }
        return res;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow; public int LuidHigh;
        public uint Flags;
    }

    private static List<Adapter> ListAdapters()
    {
        var res = new List<Adapter>();
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        if (CreateDXGIFactory1(&iid, out var factory) < 0) return res;
        try
        {
            for (uint i = 0; i < 16; i++)
            {
                nint adapter;
                var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)factory)[12];
                if (enumAdapters1(factory, i, &adapter) < 0) break;
                AdapterDesc1 d;
                var getDesc1 = (delegate* unmanaged[Stdcall]<nint, AdapterDesc1*, int>)(*(void***)adapter)[10];
                if (getDesc1(adapter, &d) >= 0) res.Add(new(new string(d.Description), (long)d.DedicatedVideoMemory, $"luid_0x{d.LuidHigh:x8}_0x{d.LuidLow:x8}"));
                Release(adapter);
            }
        }
        finally { Release(factory); }
        return res;
    }

    private static void Release(nint p) => ((delegate* unmanaged[Stdcall]<nint, uint>)(*(void***)p)[2])(p);

    public void Dispose() { lock (_gate) { if (_query != 0) _ = PdhCloseQuery(_query); _query = 0; } }

    [LibraryImport("dxgi.dll")] private static partial int CreateDXGIFactory1(Guid* iid, out nint factory);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint PdhOpenQueryW(string? source, nint user, out nint query);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint PdhAddEnglishCounterW(nint query, string path, nint user, out nint counter);
    [LibraryImport("pdh.dll")] private static partial uint PdhCollectQueryData(nint query);
    [LibraryImport("pdh.dll")] private static partial uint PdhGetFormattedCounterArrayW(nint counter, uint fmt, ref uint size, out uint count, void* items);
    [LibraryImport("pdh.dll")] private static partial uint PdhCloseQuery(nint query);
}

public static partial class SystemMemory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Status { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExt; }
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool GlobalMemoryStatusEx(Status* s);

    /// <summary>RAM libera, contando anche quella del motore: quando cambia modello libera i file che non servono più.</summary>
    public static long FreeRamWith(int? enginePid)
    {
        long engine = 0;
        try { if (enginePid is { } id) { using var p = Process.GetProcessById(id); engine = p.WorkingSet64; } }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return FreeRam() is var f && f == long.MaxValue ? f : f + engine;
    }

    public static unsafe long FreeRam()
    {
        var s = new Status { Length = (uint)sizeof(Status) };
        return GlobalMemoryStatusEx(&s) ? (long)s.AvailPhys : long.MaxValue;
    }
}
