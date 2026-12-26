using Ciak.Core;
using static Ciak.Tests.Finti;

namespace Ciak.Tests;

/// <summary>Novità della 1.0.1: valori avanzati per modello, MiniMax H3, stima della durata.</summary>
public class Versione101Test
{
    private static ModelFile F(string name, FileKind k, string cat, bool fast = false) => new(@"C:\m\" + cat + @"\" + name, cat, 100, k, "", fast);
    private static readonly ModelFile[] File =
    [
        F("FastWan.gguf", FileKind.Wan5B, "diffusion_models", true), F("Wan5B.gguf", FileKind.Wan5B, "diffusion_models"), F("umt5.gguf", FileKind.Umt5, "text_encoders"), F("wan_vae.safetensors", FileKind.VaeWan22, "vae"),
        F("Modello1.safetensors", FileKind.H3, "diffusion_models"), F("enc.safetensors", FileKind.H3Testo, "text_encoders"), F("h3_vae.safetensors", FileKind.H3Vae, "vae")
    ];
    private static List<ModelSet> Sets() => ModelLibrary.BuildSets(Ricette(), File, new());
    private static ModelSet Set(string id) => Sets().Single(s => s.Recipe.Id == id);

    [Fact]
    public void Valori_avanzati_separati_per_modello()
    {
        var s = new Settings { Quality = Quality.Bozza }; var h3 = Set("minimax-h3-fl2va"); var wan = Set("wan22-ti2v-5b");
        s.SetAdvanced(h3, Quality.Bozza, new() { Steps = 8 });
        Assert.Equal(8, VideoRequest.From(s, h3, "x").Profile.Sample.Steps);
        Assert.Equal((3, Profiles.FastWanSigmas), (VideoRequest.From(s, wan, "x").Profile.Sample.Steps, VideoRequest.From(s, wan, "x").Profile.Sample.Sigmas));
        // FastWan e il modello base ("Maximum") hanno la stessa ricetta ma non gli stessi valori.
        s.SetAdvanced(wan, Quality.Massima, new() { Steps = 40 });
        Assert.True(s.AdvancedFor(wan, Quality.Alta).IsEmpty); Assert.Equal(40, s.AdvancedFor(wan, Quality.Massima).Steps);
        var copia = s.AdvancedFor(h3, Quality.Bozza); copia.Steps = 99; Assert.Equal(8, s.AdvancedFor(h3, Quality.Bozza).Steps);
        s.SetAdvanced(h3, Quality.Bozza, new()); Assert.Single(s.AdvancedByModel);
    }

    [Theory]
    [InlineData("minimax-h3-fl2va", 8, null)]
    [InlineData("minimax-h3-fl2va|Modello1.safetensors", 8, null)]
    [InlineData("", null, 8)] // mai scelto un modello: era quello proposto dall'app
    [InlineData("modello-tolto", null, null)]
    public void Valori_della_versione_precedente(string ultimo, int? h3, int? wan)
    {
        using var c = new Cartella(); var p = Path.Combine(c.Path, "s.json"); var st = new SettingsStore(p);
        System.IO.File.WriteAllText(p, "{\"quality\":\"Bozza\",\"advanced\":{\"steps\":8,\"cfg\":null,\"isEmpty\":false},\"lastSetKey\":\"" + ultimo + "\"}");
        var s = st.Load();
        Assert.False(s.MigrateAdvanced([])); Assert.NotNull(s.Advanced); // senza elenco dei modelli si aspetta
        Assert.True(s.MigrateAdvanced(Sets())); st.Save(s); s = st.Load();
        Assert.Null(s.Advanced); Assert.False(s.MigrateAdvanced(Sets()));
        Assert.Equal((h3, wan), (s.AdvancedFor(Set("minimax-h3-fl2va"), Quality.Bozza).Steps, s.AdvancedFor(Set("wan22-ti2v-5b"), Quality.Bozza).Steps));
    }

    private static (string, long[])[] H3(params (string, long[])[] altri) =>
        [("video_patch_proj.weight", [5376, 96]), ("condition_proj.weight", [5376, 5120]), ("final_layer.video_out.weight", [96, 5376]), ("blocks.0.attn.qkv_proj.weight", [21504, 5376]), .. altri];
    private static readonly (string, long[]) Audio = ("audio_patch_proj.weight", [5376, 32]);

    [Fact]
    public void Riconosce_la_famiglia_H3()
    {
        using var c = new Cartella();
        FileKind K(string nome, params (string, long[])[] t) => ModelInspector.Inspect(c.File(nome, nome.EndsWith(".gguf") ? Gguf(null, t) : Safetensors(t))).Kind;
        Assert.Equal(FileKind.H3, K("Modello1.safetensors", H3(Audio, ("adaln_t_table", [1025, 8]))));
        Assert.Equal(FileKind.H3, K("fl2va.gguf", H3(Audio, ("adaln_t_table", [8, 1025]))));
        Assert.Equal(FileKind.H3, K("completo.safetensors", H3(Audio, ("time_embedder.proj_in.weight", [5376, 256]))));
        Assert.Equal(FileKind.H3HyperFlow, K("flash.gguf", H3(Audio, ("hyperflow_gate", [1]))));
        Assert.Equal(FileKind.H3NonUsabile, K("minimax_h3_Ref2VA_pruned.safetensors", H3(Audio, ("adaln_t_table", [1025, 8]))));
        Assert.Equal(FileKind.H3NonUsabile, K("p-h3-image.safetensors", H3(Audio, ("adaln_t_table", [4097, 16]))));
        Assert.Equal(FileKind.H3NonUsabile, K("h3-image.safetensors", H3()));
        Assert.Equal(FileKind.NonRiconosciuto, K("model-00001-of-00006.safetensors", H3(Audio)[1..])); // un pezzo solo non basta

        (string, long[])[] Vae(long uscita) => [("decoder.x_embedder.weight", [2048, 24]), ("decoder.register_tokens", [1, 4, 2048]), ("decoder.proj_out.bias", [uscita])];
        Assert.Equal(FileKind.H3Vae, K("vae.safetensors", Vae(3072)));
        Assert.Equal(FileKind.H3NonUsabile, K("vae_immagini.safetensors", Vae(768)));
        Assert.Equal(FileKind.H3VaeAudio, K("audio.safetensors", ("dec_in_proj.weight", [2048, 32, 1]), ("logs_proj.weight", [32, 32, 1]), ("pre_block.attn.qkv.weight", [6144, 2048])));

        Assert.Equal(FileKind.H3Testo, K("4b.safetensors", ("text_connector.proj.weight", [5120, 12800]), ("text_connector.sink_embedding", [5120]), ("model.language_model.layers.0.self_attn.q_proj.weight", [4096, 2560])));
        (string, long[])[] Grande(int strati) => [("model.embed_tokens.weight", [151936, 5120]), ("visual.pos_embed.weight", [2304, 1152]), .. Enumerable.Range(0, strati).Select(i => ($"model.layers.{i}.input_layernorm.weight", new long[] { 5120 }))];
        Assert.Equal(FileKind.H3Testo, K("32b.safetensors", Grande(50)));
        Assert.Equal(FileKind.ModelloDiTesto, K("32b_intero.safetensors", Grande(64)));
    }

    [Fact]
    public void H3_pronto_senza_assegnare_nulla()
    {
        Assert.True(Set("minimax-h3-fl2va").IsReady);
        Assert.Equal("missing the diffusion model", Set("hyperflow-h3-flash-fl2va").Status); // stessi codificatore e VAE, altro modello
        Assert.Equal("wan_vae.safetensors", Set("wan22-ti2v-5b").Files["vae"].Name);
        Assert.All(new[] { (FileKind.H3, "diffusion_models"), (FileKind.H3Testo, "text_encoders"), (FileKind.H3VaeAudio, "vae") }, x => Assert.Equal(x.Item2, ModelLibrary.CategoryOf(x.Item1)));
        Assert.Null(ModelLibrary.CategoryOf(FileKind.H3NonUsabile));
    }

    [Fact]
    public void File_H3_veri_se_presenti()
    {
        foreach (var (f, k) in new[] { (@"diffusion_models\Modello1.safetensors", FileKind.H3), (@"text_encoders\p-image-oss_text_encoder_int8_convrot.safetensors", FileKind.H3Testo), (@"vae\minimax_h3_video_vae_int8_convrot (1).safetensors", FileKind.H3Vae) })
            if (System.IO.File.Exists(Path.Combine(AppInfo.DefaultModelsDir, f))) Assert.Equal(k, ModelInspector.Inspect(Path.Combine(AppInfo.DefaultModelsDir, f)).Kind);
    }

    private static GenProgress P(GenStage s, int? fatti = null, int? di = null, int parte = 1, int parti = 1) => new(s, fatti, di, parte, parti, null, null);

    [Fact]
    public void Stima_dopo_il_primo_passo()
    {
        // Tempi veri di MiniMax H3 su questo PC: primo passo 50 s, poi 72 s l'uno.
        var t = new TimeEstimator();
        t.Update(0, P(GenStage.Testo)); Assert.Null(t.Remaining(3));
        t.Update(4, P(GenStage.Modello, 0)); t.Update(5, P(GenStage.Modello, 0, 20)); Assert.Null(t.Remaining(30));
        t.Update(54, P(GenStage.Modello, 1, 20)); Assert.Equal(19 * 50, t.Remaining(54)!.Value, 1.0); Assert.True(t.FramesExcluded);
        t.Update(126, P(GenStage.Modello, 2, 20)); Assert.Equal(18 * 72, t.Remaining(126)!.Value, 1.0); // il primo non conta più
        Assert.Equal(18 * 72 - 30, t.Remaining(156)!.Value, 1.0);
        Assert.Equal(0, t.Remaining(9999)!.Value);
        t.Update(1422, P(GenStage.Fotogrammi, 0, 6)); Assert.Null(t.Remaining(1425)); Assert.False(t.FramesExcluded);
        t.Update(1432, P(GenStage.Fotogrammi, 1, 6)); Assert.Equal(50, t.Remaining(1432)!.Value, 1.0);
    }

    [Fact]
    public void Stima_dei_video_in_piu_parti()
    {
        var t = new TimeEstimator();
        t.Update(0, P(GenStage.Modello, 0, 3, 1, 2)); t.Update(10, P(GenStage.Modello, 1, 3, 1, 2));
        Assert.Equal(20 + 30, t.Remaining(10)!.Value, 0.1); Assert.True(t.FramesExcluded);
        t.Update(30, P(GenStage.Fotogrammi, 0, 4, 1, 2)); t.Update(40, P(GenStage.Fotogrammi, 1, 4, 1, 2));
        Assert.Equal(30 + 30 + 40, t.Remaining(40)!.Value, 0.1);
        t.Update(70, P(GenStage.Avvio, null, null, 2, 2)); t.Update(72, P(GenStage.Modello, 0, 3, 2, 2)); t.Update(82, P(GenStage.Modello, 1, 3, 2, 2));
        Assert.Equal(20 + 40, t.Remaining(82)!.Value, 0.1); Assert.False(t.FramesExcluded); // ora sa quanto durano i fotogrammi
    }
}
