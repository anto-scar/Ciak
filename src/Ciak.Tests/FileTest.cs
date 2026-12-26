using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Ciak.Core;

namespace Ciak.Tests;

public class FileTest
{
    private static readonly byte[] Data = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 31))];
    private static DownloadItem Item(string? sha = null) => new() { Nome = "m.gguf", Cartella = "vae", Byte = Data.Length, Sha256 = sha ?? Convert.ToHexString(SHA256.HashData(Data)), Url = "http://x/m" };

    private sealed class Server(bool range, int cutFirst = 0, HttpStatusCode? error = null) : HttpMessageHandler
    {
        public List<long> Starts { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct)
        {
            if (error is { } e) return Task.FromResult(new HttpResponseMessage(e));
            long from = range ? q.Headers.Range?.Ranges.First().From ?? 0 : 0;
            Starts.Add(from);
            var b = Data[(int)from..];
            if (cutFirst > 0 && Starts.Count == 1) b = b[..cutFirst];
            var r = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(b) };
            if (from > 0) r.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, Data.Length - 1, Data.Length);
            return Task.FromResult(r);
        }
    }
    private static Downloader D(Server s) => new(new HttpClient(s)) { RetryDelay = TimeSpan.Zero };

    [Fact]
    public async Task Download_riprende_dopo_un_interruzione()
    {
        using var c = new Cartella(); var s = new Server(true, 100_000);
        await D(s).GetAllAsync([Item()], c.Path);
        Assert.Equal([0, 100_000], s.Starts);
        Assert.Equal(Data, File.ReadAllBytes(Path.Combine(c.Path, "vae", "m.gguf")));
        Assert.Empty(Downloader.Missing([Item()], c.Path));
    }

    [Fact]
    public async Task Download_riprende_il_part_lasciato_dall_app()
    {
        using var c = new Cartella(); var p = c.File(@"vae\m.gguf.part", Data[..5000]); var s = new Server(true);
        Assert.Equal(Data.Length - 5000, Downloader.BytesToGet([Item()], c.Path));
        await D(s).GetAllAsync([Item()], c.Path);
        Assert.Equal([5000], s.Starts); Assert.False(File.Exists(p));
    }

    [Fact]
    public async Task Server_senza_ripresa_ricomincia()
    {
        using var c = new Cartella(); c.File(@"vae\m.gguf.part", new byte[5000]);
        await D(new Server(false)).GetAllAsync([Item()], c.Path);
        Assert.Equal(Data, File.ReadAllBytes(Path.Combine(c.Path, "vae", "m.gguf")));
    }

    [Fact]
    public async Task Impronta_sbagliata_elimina_il_file()
    {
        using var c = new Cartella();
        var e = await Assert.ThrowsAsync<CiakException>(() => D(new Server(true)).GetAllAsync([Item(new string('0', 64))], c.Path));
        Assert.Contains("SHA-256", e.Message); Assert.Empty(Directory.GetFiles(c.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task File_non_piu_disponibile() =>
        Assert.Contains("404", (await Assert.ThrowsAsync<CiakException>(async () => { using var c = new Cartella(); await D(new Server(true, 0, HttpStatusCode.NotFound)).GetAllAsync([Item()], c.Path); })).Message);

    [Fact]
    public async Task Hard_link_copia_e_sposta()
    {
        using var c = new Cartella(); var src = c.File(@"altrove\m.gguf", Data); var m = Path.Combine(c.Path, "models");
        Assert.True(ModelImporter.CanHardLink(src, m));
        var l = await ModelImporter.ImportAsync(src, m, "vae", ImportMethod.HardLink);
        Assert.Equal(Data, File.ReadAllBytes(l));
        await Assert.ThrowsAsync<CiakException>(() => ModelImporter.ImportAsync(src, m, "vae", ImportMethod.HardLink));
        File.Delete(l); Assert.True(File.Exists(src)); // togliere il collegamento non tocca l'originale
        await ModelImporter.ImportAsync(src, m, "vae", ImportMethod.Copia); Assert.True(File.Exists(src));
        await ModelImporter.ImportAsync(src, m, "text_encoders", ImportMethod.Sposta); Assert.False(File.Exists(src));
        Assert.Equal(Data, File.ReadAllBytes(Path.Combine(m, "text_encoders", "m.gguf")));
    }

    [Fact]
    public void Impostazioni_salvate_e_rilette()
    {
        using var c = new Cartella(); var st = new SettingsStore(Path.Combine(c.Path, "s.json"));
        Assert.Equal((Quality.Alta, 5, "mp4"), (st.Load().Quality, st.Load().DurationSeconds, st.Load().FileFormat));
        var s = new Settings { Quality = Quality.Bozza, DurationSeconds = 12, Aspect = Aspect.Verticale, Fps = 16, NegativePrompt = "più \"scuro\"" };
        s.AdvancedByModel["m|x.gguf"] = new() { Steps = 7 }; s.AdvancedByModel["vuoto"] = new(); s.FastOverrides["A.gguf"] = false; s.Assignments["B.gguf"] = [new("ltx25-dev", "vae")]; s.LearnedRemedies["k"] = new() { VaeOnCpu = true, Scale = 0.0078125 };
        st.Save(s); var r = st.Load();
        Assert.Equal((s.Quality, 12, s.Aspect, 16, s.NegativePrompt, 7, 1), (r.Quality, r.DurationSeconds, r.Aspect, r.Fps, r.NegativePrompt, r.AdvancedByModel["M|x.gguf"].Steps, r.AdvancedByModel.Count));
        Assert.False(r.FastOverrides["a.GGUF"]); Assert.Equal(new SlotAssignment("ltx25-dev", "vae"), r.Assignments["b.gguf"][0]); Assert.Equal(s.LearnedRemedies["k"], r.LearnedRemedies["k"]);
    }

    [Fact]
    public void Impostazioni_rovinate_non_bloccano()
    {
        using var c = new Cartella(); var p = c.File("s.json", "{rotto"u8.ToArray());
        Assert.Equal(Quality.Alta, new SettingsStore(p).Load().Quality); Assert.True(File.Exists(p + ".rovinato"));
        File.WriteAllText(p, """{"durationSeconds": 900, "fps": 7, "fileFormat": "avi", "modelDirs": []}"""); var s = new SettingsStore(p).Load();
        Assert.Equal((30, 0, "mp4", 1), (s.DurationSeconds, s.Fps, s.FileFormat, s.ModelDirs.Count));
    }
}
