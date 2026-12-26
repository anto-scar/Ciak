using Ciak.Core;
using static Ciak.Tests.Finti;

namespace Ciak.Tests;

public class SetTest
{
    private static ModelFile F(string name, FileKind k, string? cat = null, bool? fast = null) =>
        new($@"C:\m\{cat ?? ModelLibrary.CategoryOf(k)}\{name}", cat ?? ModelLibrary.CategoryOf(k)!, 100, k, "", fast ?? ModelLibrary.LooksFast(name));
    private static readonly ModelFile Fast = F("FastWan2.2-TI2V-5B-q8_0.gguf", FileKind.Wan5B), Base = F("Wan2.2-TI2V-5B-Q8_0.gguf", FileKind.Wan5B),
        T5 = F("umt5.gguf", FileKind.Umt5), Vae22 = F("wan2.2_vae.safetensors", FileKind.VaeWan22), Vae21 = F("wan_2.1_vae.safetensors", FileKind.VaeWan21);
    private static ModelSet Set(string id, Settings? s = null, params ModelFile[] f) => ModelLibrary.BuildSets(Ricette(), f, s ?? new()).First(x => x.Recipe.Id == id);

    [Fact] public void Le_19_ricette_video_ci_sono() => Assert.Equal(19, Ricette().Count(r => r.IsVideo));

    [Fact]
    public void Gruppi()
    {
        var v = Ricette().Where(r => r.IsVideo).ToList();
        Assert.Equal(12, v.Count(r => RecipeGroups.GroupOf(r.Id) == RecipeGroup.DalTesto));
        Assert.Equal(7, v.Count(r => RecipeGroups.GroupOf(r.Id) == RecipeGroup.RichiedeAltro));
        Assert.Equal(12, v.Count(r => RecipeGroups.IsVisible(r, new())));
    }

    [Fact]
    public void Dice_che_cosa_manca()
    {
        Assert.Equal("manca il VAE", Set("wan22-ti2v-5b", null, Fast, T5).Status);
        Assert.Equal("manca il VAE", Set("wan22-ti2v-5b", null, Fast, T5, Vae21).Status);
        Assert.Equal("manca il modello di diffusione, il codificatore di testo (UMT5-XXL) e il VAE", Set("wan22-ti2v-5b").Status);
        Assert.Equal("pronto", Set("wan22-ti2v-5b", null, Fast, T5, Vae22).Status);
    }

    [Fact]
    public void Qualita_massima_usa_il_modello_base()
    {
        var s = Set("wan22-ti2v-5b", null, Fast, Base, T5, Vae22);
        Assert.Equal((Fast, Base), (s.DiffusionFor(Quality.Alta), s.DiffusionFor(Quality.Massima)));
        var solo = Set("wan22-ti2v-5b", null, Fast, T5, Vae22);
        Assert.True(solo.IsReady); Assert.True(solo.NeedsBaseDownload(Quality.Massima)); Assert.False(solo.NeedsBaseDownload(Quality.Alta));
    }

    [Fact]
    public void Ricetta_mai_vista_eredita_i_file()
    {
        // Punto 9.9 della specifica.
        var json = Dati("recipes.json").Replace("\"id\":\"wan22-ti2v-5b\"", "\"id\":\"prova-nuova\"").Replace("\"cfg_scale\":5,\"flow_shift\":5,\"height\":704,\"sampling_method\":\"euler\",\"steps\":20",
            "\"cfg_scale\":1,\"custom_sigmas\":[1.0,0.757,0.522,0.0],\"fps\":24,\"height\":704,\"sampling_method\":\"lcm\",\"steps\":3");
        var rec = RecipeGroups.Parse(json); var st = new Settings();
        var n = rec.Single(r => r.Id == "prova-nuova");
        Assert.True(RecipeGroups.IsVisible(n, st)); Assert.True(RecipeGroups.IsUntried(n, st)); Assert.True(n.IsDistilled);
        var set = ModelLibrary.BuildSets(rec, [Fast, Base, T5, Vae22], st).Single(x => x.Recipe.Id == "prova-nuova");
        Assert.True(set.IsReady); Assert.Equal(Fast, set.DiffusionFor(Quality.Massima));
        Assert.Equal(new SampleParams(), Profiles.Build(n, Quality.Massima, Aspect.Orizzontale, true, new()).Sample);
    }

    [Fact]
    public void A14B_vuole_high_e_low()
    {
        ModelFile hi = F("wan2.2_t2v_high_noise_14B.gguf", FileKind.WanT2V), lo = F("wan2.2_t2v_low_noise_14B.gguf", FileKind.WanT2V);
        Assert.Contains("high noise", Set("wan22-t2v", null, lo, T5, Vae21).Status);
        var s = Set("wan22-t2v", null, hi, lo, T5, Vae21);
        Assert.True(s.IsReady); Assert.Equal((lo, hi), (s.Files["diffusion_model"], s.Files["high_noise_diffusion_model"]));
        Assert.False(Set("wan21-t2v", null, hi, lo, T5, Vae21).IsReady);
    }

    [Fact]
    public void Assegnazione_a_mano()
    {
        var st = new Settings();
        st.Assignments["misterioso.gguf"] = [new("ltx25-dev", "diffusion_model")];
        st.Assignments["gemma.gguf"] = [new("ltx25-dev", "llm")];
        st.Assignments["ltxvae.safetensors"] = [new("ltx25-dev", "vae")];
        var s = Set("ltx25-dev", st, F("misterioso.gguf", FileKind.NonRiconosciuto, "diffusion_models"), F("gemma.gguf", FileKind.ModelloDiTesto, "text_encoders"), F("ltxvae.safetensors", FileKind.NonRiconosciuto, "vae"));
        Assert.True(s.IsReady);
    }

    [Fact]
    public void Spiega_perche_un_file_non_va()
    {
        var llm = F("qwen3.gguf", FileKind.ModelloDiTesto, "text_encoders");
        var i2v = F("i2v.gguf", FileKind.WanI2V, "diffusion_models") with { Detail = "Wan I2V: richiede un'immagine" };
        var all = new[] { Fast, T5, Vae22, llm, i2v, Vae21 };
        var sets = ModelLibrary.BuildSets(Ricette(), all, new());
        string? P(ModelFile f) => ModelLibrary.Problem(f, sets, Ricette(), new());
        Assert.Null(P(Fast)); Assert.Null(P(Vae22));
        Assert.Contains("può servire solo", P(llm)!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("immagine", P(i2v)!); Assert.NotNull(P(Vae21));
    }
}
