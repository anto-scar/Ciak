using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Ciak.Core;

public sealed class DownloadItem
{
    public string Nome { get; set; } = "";
    public string Cartella { get; set; } = "";
    public long Byte { get; set; }
    public string Sha256 { get; set; } = "";
    public string Url { get; set; } = "";
}

public static class DownloadCatalog
{
    private sealed class Data { public List<DownloadItem> Consigliati { get; set; } = []; public DownloadItem Massima { get; set; } = new(); }
    private static readonly Data D = AppInfo.ReadEmbedded<Data>("download.json");
    public static IReadOnlyList<DownloadItem> Recommended => D.Consigliati;
    public static DownloadItem MaxQuality => D.Massima;
}

public enum DownloadPhase { Scarico, Verifico }
public sealed record DownloadProgress(string File, DownloadPhase Phase, long Done, long Total);

public sealed class Downloader(HttpClient? http = null)
{
    private readonly HttpClient _http = http ?? new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(30) }) { Timeout = Timeout.InfiniteTimeSpan };
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(60);

    public static List<DownloadItem> Missing(IEnumerable<DownloadItem> items, string modelsDir) =>
        [.. items.Where(i => !File.Exists(Path.Combine(modelsDir, i.Cartella, i.Nome)))];

    public static long BytesToGet(IEnumerable<DownloadItem> items, string modelsDir) =>
        items.Sum(i => { var p = new FileInfo(Path.Combine(modelsDir, i.Cartella, i.Nome + ".part")); return i.Byte - (p.Exists ? Math.Min(p.Length, i.Byte) : 0); });

    /// <summary>Scarica i file mancanti. Se interrotto, la volta dopo riparte da dove era arrivato.</summary>
    public async Task GetAllAsync(IEnumerable<DownloadItem> items, string modelsDir, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        var todo = Missing(items, modelsDir);
        Directory.CreateDirectory(modelsDir);
        ModelImporter.EnsureSpace(modelsDir, BytesToGet(todo, modelsDir));
        foreach (var i in todo) await GetAsync(i, Path.Combine(modelsDir, i.Cartella, i.Nome), progress, ct);
    }

    public async Task GetAsync(DownloadItem item, string target, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        for (int attempt = 1; ; attempt++)
        {
            long before = File.Exists(part) ? new FileInfo(part).Length : 0;
            try { await FetchAsync(item, part, progress, ct); break; }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                // Se qualcosa è arrivato, il conteggio dei tentativi riparte.
                if (File.Exists(part) && new FileInfo(part).Length > before) attempt = 0;
                if (attempt >= 5) throw new CiakException($"The download of {item.Nome} was interrupted: {e.Message} Try again: it resumes from where it stopped.", e);
                await Task.Delay(RetryDelay, ct);
            }
        }
        if (!string.IsNullOrEmpty(item.Sha256))
        {
            var hash = await HashAsync(part, item, progress, ct);
            if (!hash.Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(part);
                throw new CiakException($"{item.Nome} arrived damaged: its SHA-256 fingerprint doesn't match. It has been deleted, download it again.");
            }
        }
        File.Move(part, target, true);
    }

    private async Task FetchAsync(DownloadItem item, string part, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (item.Byte > 0 && have > item.Byte) { File.Delete(part); have = 0; }
        if (item.Byte > 0 && have == item.Byte) return;

        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(StallTimeout);
        using var req = new HttpRequestMessage(HttpMethod.Get, item.Url);
        if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        if (res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new CiakException($"{item.Nome} is no longer available at the expected address (error {(int)res.StatusCode}).");
        res.EnsureSuccessStatusCode();
        // Se il server ignora la ripresa rimanda tutto da capo.
        bool resume = have > 0 && res.StatusCode == HttpStatusCode.PartialContent;
        if (!resume) have = 0;
        long total = item.Byte > 0 ? item.Byte : have + (res.Content.Headers.ContentLength ?? 0);

        await using var src = await res.Content.ReadAsStreamAsync(stall.Token);
        await using var dst = new FileStream(part, resume ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20, FileOptions.Asynchronous);
        var buf = new byte[1 << 20];
        int n; var last = Environment.TickCount64;
        while ((n = await src.ReadAsync(buf, stall.Token)) > 0)
        {
            stall.CancelAfter(StallTimeout);
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            have += n;
            if (Environment.TickCount64 - last > 150) { last = Environment.TickCount64; progress?.Report(new(item.Nome, DownloadPhase.Scarico, have, total)); }
        }
        await dst.FlushAsync(ct);
        if (total > 0 && have < total) throw new IOException("the connection closed before the end.");
        progress?.Report(new(item.Nome, DownloadPhase.Scarico, have, total));
    }

    private static async Task<string> HashAsync(string path, DownloadItem item, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buf = new byte[4 << 20]; long done = 0; int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            sha.AppendData(buf, 0, n);
            done += n;
            progress?.Report(new(item.Nome, DownloadPhase.Verifico, done, s.Length));
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }
}
