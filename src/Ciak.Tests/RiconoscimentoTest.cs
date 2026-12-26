using Ciak.Core;
using static Ciak.Tests.Finti;

namespace Ciak.Tests;

public class RiconoscimentoTest
{
    private static FileKind K(byte[] b, string ext = ".gguf") { using var c = new Cartella(); return ModelInspector.Inspect(c.File("x" + ext, b)).Kind; }

    [Theory]
    [InlineData(147456, 3072, FileKind.Wan5B)]
    [InlineData(184320, 5120, FileKind.WanI2V)]
    [InlineData(81920, 5120, FileKind.WanT2V)]
    [InlineData(24576, 1536, FileKind.WanT2V)]
    [InlineData(48 * 1536, 1536, FileKind.NonRiconosciuto)]
    public void Wan_gguf(long merged, long dim, FileKind k)
    {
        Assert.Equal(k, K(Gguf("wan", Q, ("patch_embedding.weight", [2, 2, 1, merged]), ("patch_embedding.bias", [dim]))));
        // Come il vero FastWan: nessun metadato utile.
        Assert.Equal(k, K(Gguf(null, Q, ("model.diffusion_model.patch_embedding.weight", [2, 2, 1, merged]), ("model.diffusion_model.patch_embedding.bias", [dim]))));
    }

    [Theory]
    [InlineData(48, 3072, FileKind.Wan5B)]
    [InlineData(36, 5120, FileKind.WanI2V)]
    [InlineData(16, 5120, FileKind.WanT2V)]
    public void Wan_safetensors(long ch, long dim, FileKind k) => Assert.Equal(k, K(Safetensors(Q, ("patch_embedding.weight", [dim, ch, 1, 2, 2])), ".safetensors"));

    [Fact] public void Vace_e_s2v()
    {
        Assert.Equal(FileKind.WanVace, K(Safetensors(Q, ("patch_embedding.weight", [5120, 16, 1, 2, 2]), ("vace_patch_embedding.weight", [5120, 96, 1, 2, 2])), ".safetensors"));
        Assert.Equal(FileKind.WanS2V, K(Safetensors(Q, ("patch_embedding.weight", [5120, 16, 1, 2, 2]), ("casual_audio_encoder.weights", [1])), ".safetensors"));
    }

    [Theory]
    [InlineData(1024, 48, FileKind.VaeWan22)]
    [InlineData(384, 16, FileKind.VaeWan21)]
    [InlineData(512, 4, FileKind.NonRiconosciuto)]
    public void Vae(long w, long ch, FileKind k)
    {
        Assert.Equal(k, K(Safetensors(("decoder.conv1.weight", [w, ch, 3, 3, 3])), ".safetensors"));
        Assert.Equal(k, K(Gguf(null, ("decoder.conv1.weight", [3, 3, 3, ch * w]), ("decoder.conv1.bias", [w]))));
    }

    [Theory]
    [InlineData(256384, FileKind.Umt5)]
    [InlineData(32128, FileKind.T5Xxl)]
    public void Codificatori(long vocab, FileKind k)
    {
        Assert.Equal(k, K(Gguf("t5encoder", ("token_embd.weight", [4096, vocab]), ("enc.blk.0.attn_q.weight", [4096, 4096]))));
        Assert.Equal(k, K(Safetensors(("shared.weight", [vocab, 4096])), ".safetensors"));
    }

    [Theory]
    [InlineData("llama")]
    [InlineData("qwen3")]
    [InlineData("gemma3")]
    [InlineData("mistral")]
    public void Modelli_di_testo(string arch) => Assert.Equal(FileKind.ModelloDiTesto, K(Gguf(arch, ("token_embd.weight", [4096, 128256]), ("blk.0.attn_q.weight", [4096, 4096]))));

    [Fact] public void Sconosciuto_non_diventa_testo() => Assert.Equal(FileKind.NonRiconosciuto, K(Gguf("nuovissimo-video", ("transformer.0.weight", [10, 10]))));

    [Fact]
    public void Clip_vision_non_sembra_wan() =>
        Assert.Equal(FileKind.NonRiconosciuto, K(Safetensors(("vision_model.embeddings.patch_embedding.weight", [1280, 3, 14, 14])), ".safetensors"));

    [Fact]
    public void File_rovinati_non_danno_errore()
    {
        var ok = Gguf("wan", Q, ("patch_embedding.weight", [2, 2, 1, 147456]));
        for (int n = 0; n < ok.Length; n += 7) Assert.Equal(FileKind.Rovinato, K(ok[..n]));
        Assert.Equal(FileKind.Rovinato, K(new byte[500]));
        Assert.Equal(FileKind.Rovinato, K(new byte[500], ".safetensors"));
        Assert.Equal(FileKind.Rovinato, K([.. BitConverter.GetBytes(4UL), .. "ciao"u8.ToArray()], ".safetensors"));
        Assert.Equal(FileKind.Rovinato, K("<!DOCTYPE html><html>errore 404</html>"u8.ToArray(), ".safetensors"));
    }

    [Fact]
    public void File_veri_se_presenti()
    {
        var m = AppInfo.DefaultModelsDir;
        foreach (var (f, k) in new[] { (@"diffusion_models\FastWan2.2-TI2V-5B-q8_0.gguf", FileKind.Wan5B), (@"text_encoders\umt5-xxl-encoder-Q8_0.gguf", FileKind.Umt5), (@"vae\wan2.2_vae.safetensors", FileKind.VaeWan22) })
            if (File.Exists(Path.Combine(m, f))) Assert.Equal(k, ModelInspector.Inspect(Path.Combine(m, f)).Kind);
    }
}
