using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Ciak.Core;

public sealed record EngineRelease(string Tag, string Url, long Size, string Sha256);

/// <summary>Aggiornamento manuale del motore. La versione precedente resta in engine\precedente.</summary>
public sealed class EngineUpdater(HttpClient? http = null, string? engineDir = null)
{
    public const string VerifiedTag = "master-1307-0a45f1e";
    private const string Repo = "https://api.github.com/repos/leejet/stable-diffusion.cpp/releases/";
    private readonly string _dir = engineDir ?? AppInfo.EngineDir;
    private readonly HttpClient _http = http ?? new() { Timeout = Timeout.InfiniteTimeSpan };

    private string Previous => Path.Combine(_dir, "precedente");
    public bool CanRollback => File.Exists(Path.Combine(Previous, "sd-server.exe"));
    public string Current => ReadTag(_dir) ?? (File.Exists(Path.Combine(_dir, "sd-server.exe")) ? VerifiedTag : "not installed");
    public string PreviousTag => ReadTag(Previous) ?? VerifiedTag;

    private static string? ReadTag(string dir) { var f = Path.Combine(dir, "versione.txt"); return File.Exists(f) ? File.ReadAllText(f).Trim() : null; }

    public async Task<EngineRelease> LatestAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Repo + "latest");
        req.Headers.UserAgent.ParseAdd(AppInfo.Name); // GitHub lo pretende; non contiene dati personali
        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, ct); } catch (HttpRequestException e) { throw new CiakException("Can't reach GitHub: " + e.Message, e); }
        using (res)
        {
            if (!res.IsSuccessStatusCode) throw new CiakException($"GitHub responded with error {(int)res.StatusCode}. Try again later.");
            return ParseRelease(await res.Content.ReadAsStringAsync(ct));
        }
    }

    internal static EngineRelease ParseRelease(string json)
    {
        var n = JsonNode.Parse(json)!;
        var a = n["assets"]!.AsArray().FirstOrDefault(x => ((string?)x!["name"])?.EndsWith("bin-win-vulkan-x64.zip") == true)
            ?? throw new CiakException("The latest engine version has no Vulkan package for Windows.");
        var digest = (string?)a["digest"] ?? "";
        return new((string)n["tag_name"]!, (string)a["browser_download_url"]!, (long)a["size"]!, digest.StartsWith("sha256:") ? digest[7..] : "");
    }

    /// <summary>Il server deve essere fermo. Se la versione nuova non parte, quella attuale non viene toccata.</summary>
    public async Task InstallAsync(EngineRelease r, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        var temp = Path.Combine(_dir, "nuova");
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        try
        {
            var zip = Path.Combine(temp, "motore.zip");
            await new Downloader(_http).GetAsync(new() { Nome = $"engine {r.Tag}", Url = r.Url, Byte = r.Size, Sha256 = r.Sha256 }, zip, progress, ct);
            var files = Path.Combine(temp, "file");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, files), ct);
            var exe = Directory.GetFiles(files, "sd-server.exe", SearchOption.AllDirectories).FirstOrDefault() ?? throw new CiakException("The downloaded package doesn't contain sd-server.exe.");
            var src = Path.GetDirectoryName(exe)!;
            foreach (var f in Directory.GetFiles(src).Where(f => Path.GetExtension(f) is ".bat" or ".sh")) File.Delete(f);
            await File.WriteAllTextAsync(Path.Combine(src, "versione.txt"), r.Tag, ct);
            var test = await ProcessRunner.RunAsync(exe, ["--list-devices"], src, ct, TimeSpan.FromSeconds(60));
            if (test.ExitCode != 0 || GpuDevices.Parse(test.Output).Count == 0) throw new CiakException($"Version {r.Tag} doesn't work on this PC. The current one was kept.");
            Swap(src);
        }
        finally { await DeleteAsync(temp); }
    }

    /// <summary>Il motore appena provato può restare occupato per un attimo: qualche nuovo tentativo basta.</summary>
    private static async Task DeleteAsync(string dir)
    {
        for (int i = 0; i < 20; i++)
        {
            try { Directory.Delete(dir, true); return; }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(250); }
        }
    }

    public void Rollback()
    {
        if (!CanRollback) throw new CiakException("There is no previous engine version.");
        var temp = Path.Combine(_dir, "nuova");
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.Move(Previous, temp);
        Swap(temp);
        Directory.Delete(temp, true);
    }

    private static bool Belongs(string file) => !Path.GetFileName(file).StartsWith("ff", StringComparison.OrdinalIgnoreCase);

    /// <summary>La versione attuale va in "precedente", quella nuova prende il suo posto. FFmpeg non si tocca.</summary>
    private void Swap(string source)
    {
        var current = Directory.GetFiles(_dir).Where(Belongs).ToList();
        if (current.Count > 0)
        {
            if (ReadTag(_dir) is null) File.WriteAllText(Path.Combine(_dir, "versione.txt"), VerifiedTag);
            if (Directory.Exists(Previous)) Directory.Delete(Previous, true);
            Directory.CreateDirectory(Previous);
            foreach (var f in Directory.GetFiles(_dir).Where(Belongs)) File.Move(f, Path.Combine(Previous, Path.GetFileName(f)));
        }
        foreach (var f in Directory.GetFiles(source)) File.Move(f, Path.Combine(_dir, Path.GetFileName(f)), true);
    }
}
