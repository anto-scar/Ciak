using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Ciak.Core;

namespace Ciak.Tests;

public class ExtraTest
{
    [Fact]
    public async Task Numero_di_collegamenti()
    {
        using var c = new Cartella(); var a = c.File("a.bin", [1]);
        Assert.Equal(1, FileLinks.Count(a));
        await ModelImporter.ImportAsync(a, c.Path, "vae", ImportMethod.HardLink);
        Assert.Equal(2, FileLinks.Count(a));
    }

    [Fact]
    public void Memoria_della_scheda()
    {
        using var g = new GpuMemory();
        Assert.Null(g.Read("Scheda inesistente"));
        if (g.Read("AMD Radeon RX 9060 XT") is not { } u) return; // PC senza questa scheda
        Assert.InRange(u.Total, 7L << 30, 9L << 30); Assert.InRange(u.Used, 1, u.Total); Assert.NotEmpty(u.Processes);
        Assert.True(SystemMemory.FreeRam() > 0);
    }

    [Theory]
    [InlineData(1000, null, 1000)] // la somma dei processi (2100) supera l'uso reale
    [InlineData(7000, 9, 2000)]    // il motore ne usa 5000: agli altri restano 2000
    [InlineData(9000, 9, 2100)]
    public void Vram_degli_altri_programmi(long used, int? motore, long attesa)
    {
        var u = new GpuUsage(used, 8000, [new(1, "dwm", 1300), new(2, "LM Studio", 800), .. motore is null ? (GpuProcess[])[] : [new(9, "sd-server", 5000)]]);
        Assert.Equal(attesa, u.OthersThan(motore));
    }

    [Fact]
    public void Passaggi_mostrati_nella_seconda_parte()
    {
        // Sequenza vera del motore: "loading" copre subito il primo passo, i riquadri iniziali leggono il fotogramma di partenza.
        var t = new StageTracker(3);
        string Dopo(string stage, int pass, int? n = null, int? di = null) { t.Update(stage, pass, n, di); return new GenProgress(t.Stage, t.Done, t.Total, 2, 2, null, null).Text; }
        Assert.Equal("Part 2 of 2: Reading the description", Dopo("preparing", 0));
        Assert.Equal("Part 2 of 2: Continuing from the last frame", Dopo("tiling", 0, 2, 6));
        Assert.Equal("Part 2 of 2: Generating, step 1 of 3", Dopo("loading", 1, 40, 825));
        Assert.Equal("Part 2 of 2: Generating, step 3 of 3", Dopo("sampling", 1, 2, 3));
        Assert.Equal("Part 2 of 2: Generating, step 3 of 3", Dopo("loading", 1));
        Assert.Equal("Part 2 of 2: Creating frames, tile 5 of 6", Dopo("tiling", 1, 4, 6));
        Assert.Equal("Part 2 of 2: Saving the video", Dopo("encoding", 1));
    }

    [Fact]
    public void Cronologia_salvata_e_riletta()
    {
        using var c = new Cartella(); var h = new HistoryStore(c.Path);
        Assert.Empty(h.Load());
        h.Save([new() { Prompt = "perché", Seed = 42, Quality = Quality.Veloce, Advanced = new() { Cfg = 1.5 } }]);
        var e = Assert.Single(h.Load()); Assert.Equal(("perché", 42L, Quality.Veloce, 1.5), (e.Prompt, e.Seed, e.Quality, e.Advanced.Cfg));
    }

    private sealed class Fisso(byte[] b) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(b) });
    }

    [Fact]
    public async Task Motore_che_non_parte_non_sostituisce_quello_attuale()
    {
        using var c = new Cartella(); c.File(@"engine\sd-server.exe", [1]); c.File(@"engine\ffmpeg.exe", [2]);
        var m = new MemoryStream();
        // Uso cmd.exe come finto motore: parte, ma non elenca schede.
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true)) { using var s = z.CreateEntry("sd-server.exe").Open(); s.Write(File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "whoami.exe"))); }
        var b = m.ToArray(); var dir = Path.Combine(c.Path, "engine");
        var u = new EngineUpdater(new HttpClient(new Fisso(b)), dir);
        await Assert.ThrowsAsync<CiakException>(() => u.InstallAsync(new("nuovo", "http://x/z", b.Length, Convert.ToHexString(SHA256.HashData(b)))));
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(dir, "sd-server.exe"))); Assert.False(u.CanRollback); Assert.False(Directory.Exists(Path.Combine(dir, "nuova")));
    }

    [Fact]
    public void Ritorno_alla_versione_precedente()
    {
        using var c = new Cartella(); var dir = Path.Combine(c.Path, "engine");
        c.File(@"engine\sd-server.exe", [2]); c.File(@"engine\versione.txt", "nuova"u8.ToArray()); c.File(@"engine\ffmpeg.exe", [9]);
        c.File(@"engine\precedente\sd-server.exe", [1]); c.File(@"engine\precedente\versione.txt", "vecchia"u8.ToArray());
        var u = new EngineUpdater(null, dir);
        u.Rollback(); Assert.Equal(("vecchia", "nuova", true), (u.Current, u.PreviousTag, u.CanRollback));
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(dir, "sd-server.exe")));
        u.Rollback(); Assert.Equal("nuova", u.Current); Assert.True(File.Exists(Path.Combine(dir, "ffmpeg.exe")));
    }
}
