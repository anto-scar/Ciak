using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Ciak.Core;

public sealed record GpuDevice(string Id, string Name);

public static class GpuDevices
{
    public const string Preferred = "RX 9060 XT";

    /// <summary>Le righe utili sono "nome TAB descrizione"; il resto è log.</summary>
    public static List<GpuDevice> Parse(string output) =>
        [.. output.Split('\n').Select(l => l.TrimEnd('\r').Split('\t')).Where(p => p.Length == 2 && p[0].Length > 0 && !p[0].Contains(' '))
            .Select(p => new GpuDevice(p[0].Trim(), p[1].Trim())).Where(d => !d.Id.StartsWith("CPU", StringComparison.OrdinalIgnoreCase))];

    private static bool LooksIntegrated(string n) => Regex.IsMatch(n, @"Radeon\(TM\) (\d+M )?Graphics|Radeon Graphics|UHD Graphics|Iris|Intel\(R\) (HD )?Graphics", RegexOptions.IgnoreCase);

    /// <summary>Sceglie in base al nome, mai all'indice.</summary>
    public static GpuDevice? Choose(IReadOnlyList<GpuDevice> all, string savedName) =>
        all.FirstOrDefault(d => savedName.Length > 0 && d.Name.Equals(savedName, StringComparison.OrdinalIgnoreCase))
        ?? all.FirstOrDefault(d => d.Name.Contains(Preferred, StringComparison.OrdinalIgnoreCase))
        ?? all.FirstOrDefault(d => !LooksIntegrated(d.Name)) ?? all.FirstOrDefault();

    public static async Task<List<GpuDevice>> ListAsync(CancellationToken ct = default)
    {
        var r = await ProcessRunner.RunAsync(AppInfo.ServerExe, ["--list-devices"], AppInfo.EngineDir, ct, TimeSpan.FromSeconds(60));
        return Parse(r.Output);
    }
}

public sealed record RunResult(int ExitCode, string Output, string Error, byte[] Raw);

internal static class ProcessRunner
{
    public static async Task<RunResult> RunAsync(string exe, IEnumerable<string> args, string? cwd, CancellationToken ct, TimeSpan? timeout = null)
    {
        if (!File.Exists(exe)) throw new CiakException($"{Path.GetFileName(exe)} is missing from {Path.GetDirectoryName(exe)}.");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = cwd ?? "" };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout is { } t) cts.CancelAfter(t);
        try
        {
            using var mem = new MemoryStream();
            var o = p.StandardOutput.BaseStream.CopyToAsync(mem, cts.Token);
            var e = p.StandardError.ReadToEndAsync(cts.Token);
            await Task.WhenAll(o, e);
            await p.WaitForExitAsync(cts.Token);
            var raw = mem.ToArray();
            return new(p.ExitCode, Encoding.UTF8.GetString(raw), await e, raw);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            ct.ThrowIfCancellationRequested();
            throw new CiakException($"{Path.GetFileName(exe)} did not respond in time.");
        }
    }
}

/// <summary>Avvia, controlla e chiude sd-server.exe.</summary>
public sealed class EngineServer : IAsyncDisposable
{
    private const int KeepLines = 5000;
    private readonly JobObject _job = new();
    private readonly Lock _gate = new();
    private readonly Queue<string> _lines = new();
    private long _lineCount;
    private Process? _process;
    private StreamWriter? _log;
    private string _signature = "";

    public string LogFile { get; private set; } = "";
    public int Port { get; private set; }
    public int? ProcessId => IsRunning ? _process!.Id : null;
    public bool IsRunning => _process is { HasExited: false };
    public Uri BaseUri => new($"http://127.0.0.1:{Port}/");

    public long LogMark { get { lock (_gate) return _lineCount; } }
    public string LogSince(long mark)
    {
        lock (_gate)
        {
            long first = _lineCount - _lines.Count;
            return string.Join('\n', _lines.Skip((int)Math.Max(0, mark - first)));
        }
    }

    /// <summary>Avvia il server, o lo riavvia se le opzioni sono cambiate. Restituisce true se è ripartito.</summary>
    public async Task<bool> EnsureAsync(string device, Settings s, Remedies r, CancellationToken ct = default)
    {
        var sig = string.Join('|', EngineArgs.Build(device, 0, s.ModelDirs, s.Memory, r));
        if (IsRunning && sig == _signature) return false;
        await StopAsync();
        if (!File.Exists(AppInfo.ServerExe)) throw new CiakException($"The engine is missing: {AppInfo.ServerExe} was not found.");
        foreach (var d in s.ModelDirs.Where(d => d.StartsWith(AppInfo.Root, StringComparison.OrdinalIgnoreCase))) Directory.CreateDirectory(d);
        // Una cartella mancante, per esempio su un disco scollegato, non deve impedire l'avvio.
        var dirs = s.ModelDirs.Where(Directory.Exists).ToList();
        if (dirs.Count == 0) throw new CiakException("None of the model folders exist. Check the settings.");

        Port = FreePort();
        OpenLog();
        var args = EngineArgs.Build(device, Port, dirs, s.Memory, r);
        var psi = new ProcessStartInfo(AppInfo.ServerExe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppInfo.DataDir,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["SD_FFMPEG_PATH"] = AppInfo.FfmpegExe;
        Write($"[{AppInfo.Name}] start: sd-server.exe {string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}");

        var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => Write(e.Data);
        p.ErrorDataReceived += (_, e) => Write(e.Data);
        p.Start();
        try { _job.Add(p.Handle); }
        catch { p.Kill(); throw; }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        _process = p;

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var limit = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (p.HasExited) throw new CiakException($"The engine closed right after starting (code {p.ExitCode}). The log says why.");
            try
            {
                using var res = await http.GetAsync(new Uri(BaseUri, "sdcpp/v1/capabilities"), ct);
                if (res.StatusCode == HttpStatusCode.OK) break;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
            if (limit.Elapsed > TimeSpan.FromSeconds(60)) { await StopAsync(); throw new CiakException("The engine is still not responding one minute after starting."); }
            await Task.Delay(200, ct);
        }
        _signature = sig;
        return true;
    }

    public async Task StopAsync()
    {
        var p = _process;
        _process = null;
        _signature = "";
        if (p is null) return;
        try
        {
            if (!p.HasExited) p.Kill(true);
            using var t = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await p.WaitForExitAsync(t.Token);
        }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception) { }
        p.Dispose();
    }

    private static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private void OpenLog()
    {
        Directory.CreateDirectory(AppInfo.LogDir);
        lock (_gate)
        {
            if (_log is not null) return;
            foreach (var old in new DirectoryInfo(AppInfo.LogDir).GetFiles("motore-*.log").OrderByDescending(f => f.LastWriteTimeUtc).Skip(9))
                try { old.Delete(); } catch (IOException) { }
            LogFile = Path.Combine(AppInfo.LogDir, $"motore-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
            _log = new StreamWriter(new FileStream(LogFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        }
    }

    public void Note(string text) => Write($"[{AppInfo.Name}] {text}");

    private void Write(string? line)
    {
        // Le barre di avanzamento e le mie interrogazioni riempirebbero il log senza dire nulla.
        if (string.IsNullOrWhiteSpace(line) || line.Contains("it/s") || line.Contains("s/it") || line.Contains("GB/s") || line.Contains("GET /sdcpp")) return;
        lock (_gate)
        {
            _lines.Enqueue(line);
            _lineCount++;
            if (_lines.Count > KeepLines) _lines.Dequeue();
            try { _log?.WriteLine($"{DateTime.Now:HH:mm:ss} {line}"); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _job.Dispose();
        lock (_gate) { _log?.Dispose(); _log = null; }
    }
}
