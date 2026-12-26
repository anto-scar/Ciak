using System.Globalization;
using Ciak.Core;
using static Ciak.Tests.Finti;

namespace Ciak.Tests;

public class ProfiliTest
{
    [Theory]
    [InlineData(Quality.Bozza, Aspect.Orizzontale, 640, 352)]
    [InlineData(Quality.Bozza, Aspect.Quadrato, 480, 480)]
    [InlineData(Quality.Veloce, Aspect.Orizzontale, 832, 480)]
    [InlineData(Quality.Veloce, Aspect.Verticale, 480, 832)]
    [InlineData(Quality.Alta, Aspect.Orizzontale, 1280, 704)]
    [InlineData(Quality.Massima, Aspect.Quadrato, 960, 960)]
    public void Risoluzioni_wan_5b(Quality q, Aspect a, int w, int h) => Assert.Equal((w, h), Profiles.Resolution(Ricetta("wan22-ti2v-5b"), q, a));

    [Fact]
    public void Risoluzioni_multiple_per_tutte_le_ricette()
    {
        foreach (var r in Ricette().Where(r => r.IsVideo))
            foreach (var q in Enum.GetValues<Quality>())
                foreach (var a in Enum.GetValues<Aspect>())
                {
                    var (w, h) = Profiles.Resolution(r, q, a);
                    Assert.True(w % r.SizeMultiple == 0 && h % r.SizeMultiple == 0 && w >= 64 && h >= 64, $"{r.Id} {w}x{h}");
                    Assert.True(a switch { Aspect.Orizzontale => w > h, Aspect.Verticale => h > w, _ => w == h });
                }
    }

    [Fact]
    public void Parametri_veloce_e_base()
    {
        var r = Ricetta("wan22-ti2v-5b");
        var f = Profiles.Build(r, Quality.Alta, Aspect.Orizzontale, true, new());
        Assert.Equal(("lcm", 3, 1.0), (f.Sample.Sampler, f.Sample.Steps, f.Sample.Cfg)); Assert.Equal(Profiles.FastWanSigmas, f.Sample.Sigmas); Assert.False(f.NegativePromptWorks);
        var b = Profiles.Build(r, Quality.Massima, Aspect.Orizzontale, false, new());
        Assert.Equal(new SampleParams(30, 5, "euler", null, 5), b.Sample); Assert.True(b.NegativePromptWorks);
    }

    [Fact]
    public void Massima_aumenta_i_passi_solo_se_non_distillato()
    {
        Assert.Equal(30, Profiles.Build(Ricetta("ltx25-dev"), Quality.Massima, Aspect.Orizzontale, false, new()).Sample.Steps);
        Assert.Null(Profiles.Build(Ricetta("ltx23-distilled"), Quality.Massima, Aspect.Orizzontale, false, new()).Sample.Steps);
        Assert.Equal(new SampleParams(), Profiles.Build(Ricetta("ltx25-dev"), Quality.Alta, Aspect.Orizzontale, false, new()).Sample);
    }

    [Fact]
    public void Passi_a_mano_svuotano_i_sigma()
    {
        var p = Profiles.Build(Ricetta("wan22-ti2v-5b"), Quality.Alta, Aspect.Orizzontale, true, new() { Steps = 5 });
        Assert.Equal(5, p.Sample.Steps); Assert.Empty(p.Sample.Sigmas!);
        Assert.Equal(3, Profiles.Build(Ricetta("wan22-ti2v-5b"), Quality.Alta, Aspect.Orizzontale, true, new() { Steps = 3 }).Sample.Sigmas!.Count - 1);
    }

    [Fact]
    public void Richiesta_come_nella_specifica()
    {
        CultureInfo.CurrentCulture = new("it-IT");
        var r = Ricetta("wan22-ti2v-5b");
        ModelFile M(string c, string n, FileKind k) => new($@"C:\Claude\Ciak\models\{c}\{n}", c, 1, k, "", true);
        var files = new Dictionary<string, ModelFile> { ["diffusion_model"] = M("diffusion_models", "FastWan2.2-TI2V-5B-q8_0.gguf", FileKind.Wan5B), ["t5xxl"] = M("text_encoders", "umt5-xxl-encoder-Q8_0.gguf", FileKind.Umt5), ["vae"] = M("vae", "wan2.2_vae.safetensors", FileKind.VaeWan22) };
        var srv = System.Text.Json.Nodes.JsonNode.Parse(Dati("model-files.json"))!["files"]!;
        var sf = System.Text.Json.JsonSerializer.Deserialize<List<ServerFile>>(srv.ToJsonString(), Json.Options)!;
        var j = EngineClient.BuildBody(new(r, files, "x", "sfocato", Profiles.Build(r, Quality.Veloce, Aspect.Orizzontale, true, new()), 121, 24, 1234, "mp4"), sf, Remedies.None);
        Assert.Equal("diffusion_models/FastWan2.2-TI2V-5B-q8_0.gguf", (string?)j["model"]!["models"]!["diffusion_model"]);
        Assert.Equal("[1,0.757,0.522,0]", j["sample_params"]!["custom_sigmas"]!.ToJsonString());
        Assert.Equal("{\"txt_cfg\":1}", j["sample_params"]!["guidance"]!.ToJsonString());
        Assert.Equal(("", 256, 24, 121), ((string?)j["negative_prompt"], (int)j["vae_tiling_params"]!["tile_size_w"]!, (int)j["fps"]!, (int)j["video_frames"]!));
        Assert.False(j.ContainsKey("init_image"));
        var small = EngineClient.BuildBody(new(r, files, "x", "", Profiles.Build(r, Quality.Veloce, Aspect.Orizzontale, true, new()), 121, 24, 1, "mp4", [1, 2]), sf, new() { SmallTiles = true });
        Assert.Equal((128, true, "AQI="), ((int)small["vae_tiling_params"]!["tile_size_h"]!, (bool)small["vae_tiling_params"]!["temporal_tiling"]!, (string?)small["init_image"]));
    }
}
