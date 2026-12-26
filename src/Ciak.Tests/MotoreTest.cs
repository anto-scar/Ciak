using System.Globalization;
using Ciak.Core;

namespace Ciak.Tests;

public class MotoreTest
{
    [Fact]
    public void Schede_scelte_per_nome()
    {
        // Uscita reale di --list-devices su questo PC, con l'ordine invertito.
        var all = GpuDevices.Parse("ggml_vulkan: 0 = AMD Radeon RX 9060 XT (AMD proprietary driver) | uma: 0\r\nload_backend: loaded CPU\r\nVulkan0\tAMD Radeon(TM) Graphics\r\nVulkan1\tAMD Radeon RX 9060 XT\r\nCPU\tAMD Ryzen 7 7700X 8-Core Processor             \r\n");
        Assert.Equal(2, all.Count);
        Assert.Equal("Vulkan1", GpuDevices.Choose(all, "")!.Id);
        Assert.Equal("Vulkan0", GpuDevices.Choose(all, "AMD Radeon(TM) Graphics")!.Id);
        Assert.Equal("Vulkan1", GpuDevices.Choose(all, "Scheda tolta")!.Id);
        Assert.Equal("Vulkan1", GpuDevices.Choose([new("Vulkan0", "Intel(R) UHD Graphics 770"), new("Vulkan1", "NVIDIA GeForce RTX 4070")], "")!.Id);
    }

    [Fact]
    public void Argomenti_di_avvio()
    {
        CultureInfo.CurrentCulture = new("it-IT");
        string A(MemoryMode m, Remedies r) => string.Join(' ', EngineArgs.Build("Vulkan0", 5000, [@"C:\m"], m, r));
        Assert.Equal(@"--listen-ip 127.0.0.1 --listen-port 5000 --model-dir C:\m --backend Vulkan0 --weight-residency-ttl 120 --conv-direct auto,vae=on --offload-to-cpu -v", A(0, Remedies.None));
        Assert.Contains("--max-vram -1", A(MemoryMode.Risparmio, Remedies.None));
        Assert.Contains("--backend all=Vulkan0,te=cpu,vae=cpu ", A(0, new() { TextOnCpu = true, VaeOnCpu = true }));
        Assert.Contains("--linear-scale 0.0078125 --attn-scale 0.0078125", A(0, new() { Scale = 0.0078125 }));
        Assert.Contains("--linear-scale 0.00390625", A(0, new() { Scale = 0.00390625 }));
        Assert.Contains("--segmented-compute on", A(0, new() { Segmented = true }));
    }

    [Theory]
    [InlineData("vk::Queue::submit: ErrorDeviceLost", false, Symptom.DriverRiavviato)]
    [InlineData("vk::Device::allocateMemory: ErrorOutOfDeviceMemory", false, Symptom.Memoria)]
    [InlineData("wan_vae graph allocation failed", false, Symptom.Memoria)]
    [InlineData("nulla di utile", true, Symptom.Memoria)]
    [InlineData("unknown sampler", false, Symptom.Altro)]
    public void Sintomi(string log, bool morto, Symptom s) => Assert.Equal(s, Recovery.Classify(log, morto));

    [Fact]
    public void Passaggio_dal_log()
    {
        Assert.Equal(WorkStage.Testo, Recovery.StageOf("", null));
        Assert.Equal(WorkStage.Modello, Recovery.StageOf("[I] encode_prompt completed in 3.76 s", null));
        Assert.Equal(WorkStage.Vae, Recovery.StageOf("encode_prompt completed in 3 s\nsample completed in 7.18 s", "sampling"));
        Assert.Equal(WorkStage.Vae, Recovery.StageOf("", "tiling"));
    }

    private static List<Remedies> Tutti(Symptom s, WorkStage w, out RecoveryStep ultimo, MemoryMode m = 0)
    {
        var l = new List<Remedies>(); var r = Remedies.None;
        while ((ultimo = Recovery.Next(s, w, r, m)).Next is { } n) { l.Add(n); r = n; Assert.True(l.Count < 5); }
        return l;
    }

    [Fact]
    public void Un_tentativo_per_rimedio_e_nell_ordine_della_tabella()
    {
        Assert.Equal([new() { TextOnCpu = true }], Tutti(Symptom.Memoria, WorkStage.Testo, out var u)); Assert.False(u.SuggestLowerResolution);
        Assert.Equal([new() { LowVram = true }], Tutti(Symptom.Memoria, WorkStage.Modello, out u)); Assert.True(u.SuggestLowerResolution);
        Assert.Empty(Tutti(Symptom.Memoria, WorkStage.Modello, out _, MemoryMode.Risparmio));
        Assert.Equal([new() { SmallTiles = true }, new() { SmallTiles = true, VaeOnCpu = true }], Tutti(Symptom.Memoria, WorkStage.Vae, out _));
        Assert.Equal([new() { Segmented = true }], Tutti(Symptom.DriverRiavviato, WorkStage.Modello, out u)); Assert.True(u.SuggestLowerResolution);
        Assert.Equal([new() { Scale = 0.0078125 }, new() { Scale = 0.00390625 }], Tutti(Symptom.ImmagineVuota, WorkStage.Vae, out _));
        Assert.Empty(Tutti(Symptom.Altro, WorkStage.Modello, out _));
    }

    [Fact]
    public void Video_vuoto()
    {
        byte[] nero = new byte[200], bianco = [.. Enumerable.Repeat((byte)250, 200)];
        Assert.True(Ffmpeg.LooksBlank(nero, 100)); Assert.True(Ffmpeg.LooksBlank(bianco, 100)); Assert.True(Ffmpeg.LooksBlank([], 100));
        nero[150] = 90; Assert.False(Ffmpeg.LooksBlank(nero, 100));
    }

    [Fact]
    public void Nome_del_file()
    {
        using var c = new Cartella();
        Assert.Matches(@"\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d_citta-caffe-perche-no\.mp4$", VideoGenerator.FreeName(c.Path, "Città & \"caffè\": perché no?", "mp4"));
        Assert.EndsWith(".webm", VideoGenerator.FreeName(c.Path, "日本", "webm"));
    }

    [Fact]
    public void Unione_scarta_i_doppioni()
    {
        var a = string.Join(' ', Ffmpeg.ConcatArgs(["a", "b"], 24, 241, false, "o.mp4"));
        Assert.Contains("[0:v]setpts=PTS-STARTPTS[v0];[1:v]trim=start_frame=1,setpts=PTS-STARTPTS[v1];[v0][v1]concat=n=2:v=1:a=0[v]", a);
        Assert.Contains("-frames:v 241", a);
    }

    [Fact]
    public async Task Unione_vera_con_ffmpeg()
    {
        if (!File.Exists(AppInfo.FfmpegExe)) return;
        using var c = new Cartella();
        var parti = new[] { Path.Combine(c.Path, "a.mp4"), Path.Combine(c.Path, "b.mp4") };
        foreach (var p in parti)
            Assert.Equal(0, (await ProcessRunner.RunAsync(AppInfo.FfmpegExe, ["-v", "error", "-f", "lavfi", "-i", "testsrc=s=64x64:r=24", "-frames:v", "9", "-pix_fmt", "yuv420p", p], null, default)).ExitCode);
        var o = Path.Combine(c.Path, "o.mp4");
        await Ffmpeg.ConcatAsync(parti, 24, 17, false, o);
        var i = await Ffmpeg.ProbeAsync(o);
        Assert.Equal(("h264", 64, 64, 24.0, 17, false), (i.Codec, i.Width, i.Height, i.Fps, i.Frames, i.HasAudio));
        Assert.False(await Ffmpeg.IsBlankAsync(o));
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], (await Ffmpeg.FramePngAsync(o, 16))[..4]);
    }
}
