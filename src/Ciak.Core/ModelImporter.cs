using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Ciak.Core;

public enum ImportMethod { HardLink, Copia, Sposta }

public static partial class ModelImporter
{
    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string newFile, string existing, nint reserved);

    public static bool SameVolume(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>Stesso disco NTFS: hard link. Altrimenti bisogna chiedere se copiare o spostare.</summary>
    public static bool CanHardLink(string source, string modelsDir)
    {
        if (!SameVolume(source, modelsDir)) return false;
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(source))!).DriveFormat is "NTFS" or "ReFS"; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    public static async Task<string> ImportAsync(string source, string modelsDir, string category, ImportMethod method, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var dir = Path.Combine(modelsDir, category);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, Path.GetFileName(source));
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return target;
        if (File.Exists(target)) throw new CiakException($"In {category} c'è già un file che si chiama {Path.GetFileName(source)}. Rimuovilo prima di aggiungere quello nuovo.");

        if (method == ImportMethod.HardLink)
        {
            if (!CreateHardLink(target, Path.GetFullPath(source), 0))
                throw new CiakException($"Windows non ha creato il collegamento al file: {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
            progress?.Report(1);
            return target;
        }

        long size = new FileInfo(source).Length;
        EnsureSpace(modelsDir, size);
        var part = target + ".part";
        try
        {
            await using (var i = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var o = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous))
            {
                var buf = new byte[4 << 20];
                long done = 0; int n;
                while ((n = await i.ReadAsync(buf, ct)) > 0)
                {
                    await o.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    progress?.Report(size == 0 ? 1 : (double)done / size);
                }
                if (done != size) throw new CiakException("La copia non è completa: il file di origine è cambiato durante la lettura.");
            }
            File.Move(part, target);
        }
        catch { File.Delete(part); throw; }
        // L'originale si toglie solo a copia riuscita.
        if (method == ImportMethod.Sposta) File.Delete(source);
        return target;
    }

    public static void EnsureSpace(string dir, long bytes)
    {
        const long margin = 1L << 30;
        long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!).AvailableFreeSpace;
        if (free < bytes + margin)
            throw new CiakException($"Spazio insufficiente: servono {(bytes + margin) / 1e9:N1} GB, ma sul disco ce ne sono {free / 1e9:N1} liberi.");
    }
}

public static partial class FileLinks
{
    // Pack = 4: in Windows le date sono coppie di interi a 32 bit, senza spazio di allineamento prima.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Info { public uint Attr; public long Created, Accessed, Written; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }
    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, out Info i);

    /// <summary>Quanti nomi ha il file sul disco: più di uno vuol dire che toglierne uno non elimina i dati.</summary>
    public static int Count(string path)
    {
        try { using var h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return GetFileInformationByHandle(h, out var i) ? (int)i.Links : 1; }
        catch (IOException) { return 1; }
    }
}
