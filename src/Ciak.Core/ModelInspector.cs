using System.Text;
using System.Text.Json;

namespace Ciak.Core;

public enum FileKind { NonRiconosciuto, Wan5B, WanT2V, WanI2V, WanS2V, WanVace, VaeWan22, VaeWan21, Umt5, T5Xxl, H3, H3HyperFlow, H3NonUsabile, H3Testo, H3Vae, H3VaeAudio, ModelloDiTesto, Lora, Rovinato }

public sealed record TensorInfo(string Name, long[] Dims)
{
    public long Elements => Dims.Aggregate(1L, (a, b) => a * b);
}

public sealed record ModelHeader(bool IsGguf, string? Architecture, IReadOnlyList<TensorInfo> Tensors)
{
    /// <summary>Cerca un tensore anche se il file aggiunge un prefisso, per esempio "model.diffusion_model.".</summary>
    public TensorInfo? Find(string name) =>
        Tensors.FirstOrDefault(t => t.Name == name) ?? Tensors.FirstOrDefault(t => t.Name.EndsWith("." + name, StringComparison.Ordinal));
    public bool Has(string name) => Find(name) is not null;
}

public sealed record Inspection(FileKind Kind, string Detail);

/// <summary>Riconosce un modello leggendo solo l'intestazione del file, mai i pesi.</summary>
public static class ModelInspector
{
    private const long MaxHeader = 200L * 1024 * 1024;

    public static Inspection Inspect(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            var h = path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ? ReadGguf(fs) : ReadSafetensors(fs);
            return Classify(h, Path.GetFileName(path));
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or JsonException or OverflowException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(FileKind.Rovinato, "The header can't be read: the file is incomplete or damaged. Download it again.");
        }
    }

    /// <summary>
    /// Famiglia MiniMax H3. FL2VA (parte dal testo) e Ref2VA (vuole immagini di riferimento) hanno le stesse identiche intestazioni:
    /// le distingue solo il nome del file. Un file diviso in parti non ha tutti i pezzi cercati e resta non riconosciuto.
    /// </summary>
    private static Inspection? ClassifyH3(ModelHeader h, string name)
    {
        if (h.Has("video_patch_proj.weight") && h.Has("condition_proj.weight") && h.Has("final_layer.video_out.weight") && h.Has("blocks.0.attn.qkv_proj.weight"))
        {
            // Il modello per immagini di P-H3 ha una tabella 4097×16, quello per i video 1025×8.
            if (!h.Has("audio_patch_proj.weight") || h.Find("adaln_t_table") is { Elements: 4097 * 16 })
                return new(FileKind.H3NonUsabile, "MiniMax H3 image model: it makes still pictures, so it can't be used here.");
            if (name.Contains("ref2v", StringComparison.OrdinalIgnoreCase))
                return new(FileKind.H3NonUsabile, "MiniMax H3 Ref2VA: it needs reference images, so it can't be used here. The version for text is FL2VA.");
            return h.Has("hyperflow_gate") ? new(FileKind.H3HyperFlow, "HyperFlow H3 Flash.")
                : new(FileKind.H3, name.Contains("fl2v", StringComparison.OrdinalIgnoreCase) ? "MiniMax H3 FL2VA." : "MiniMax H3. If its download page says Ref2VA, it needs reference images and won't work properly here.");
        }
        if (h.Has("decoder.x_embedder.weight") && h.Has("decoder.register_tokens") && h.Find("decoder.proj_out.bias") is { } proj)
            return proj.Elements == 3072 ? new(FileKind.H3Vae, "MiniMax H3 video VAE.")
                : new(FileKind.H3NonUsabile, "VAE for the MiniMax H3 image models: it doesn't work with videos.");
        if (h.Has("dec_in_proj.weight") && h.Has("logs_proj.weight") && h.Has("pre_block.attn.qkv.weight"))
            return new(FileKind.H3VaeAudio, "MiniMax H3 audio VAE: optional, it adds sound to the videos.");
        if (h.Has("text_connector.proj.weight") && h.Has("text_connector.sink_embedding") && h.Tensors.Any(t => t.Name.EndsWith("layers.0.self_attn.q_proj.weight", StringComparison.Ordinal)))
            return new(FileKind.H3Testo, "Text encoder for MiniMax H3 (small version, Qwen3-VL 4B).");
        // La versione grande è un Qwen3-VL 32B fermato a 50 strati e senza normalizzazione finale: quelli completi restano modelli di testo.
        if (h.Find("model.embed_tokens.weight") is { Elements: 151936L * 5120 } && h.Has("visual.pos_embed.weight") && h.Has("model.layers.49.input_layernorm.weight")
            && !h.Has("model.layers.50.input_layernorm.weight") && !h.Has("model.norm.weight"))
            return new(FileKind.H3Testo, "Text encoder for MiniMax H3 (large version, Qwen3-VL 32B).");
        return null;
    }

    public static Inspection Classify(ModelHeader h, string name = "")
    {
        var arch = h.Architecture?.ToLowerInvariant();
        bool isT5Arch = arch is null or "t5" or "t5encoder" or "umt5";

        if (h.Tensors.Count > 0 && h.Tensors.All(t => t.Name.Contains("lora", StringComparison.OrdinalIgnoreCase) || t.Name.EndsWith(".alpha") || t.Name.Contains(".diff")))
            return new(FileKind.Lora, "This is a LoRA, an add-on for another model. This version doesn't use them.");

        if (ClassifyH3(h, name) is { } h3) return h3;

        if (h.Find("patch_embedding.weight") is { } patch && h.Has("blocks.0.self_attn.q.weight"))
        {
            long dim = h.Find("patch_embedding.bias")?.Elements ?? (h.IsGguf ? 0 : patch.Dims[0]);
            // Conv3d [larghezza, canali, 1, 2, 2]. Nei GGUF canali e larghezza sono moltiplicati tra loro.
            long merged = patch.Elements / 4;
            long ch = dim > 0 ? merged / dim : merged switch { 147456 => 48, 184320 => 36, 81920 => 16, 24576 => 16, 55296 => 36, _ => 0 };
            if (dim == 0) dim = ch > 0 ? merged / ch : 0;
            if (h.Has("vace_patch_embedding.weight")) return new(FileKind.WanVace, "Wan VACE.");
            if (h.Tensors.Any(t => t.Name.Contains("casual_audio_encoder"))) return new(FileKind.WanS2V, "Wan S2V: it needs an audio file and a starting image, so it can't be used here.");
            if (ch == 48 && dim == 3072) return new(FileKind.Wan5B, "Wan 2.2 5B.");
            if (ch == 16) return new(FileKind.WanT2V, dim == 1536 ? "Wan 2.1 1.3B, text to video." : "Wan 2.1 or 2.2 A14B, text to video.");
            if (ch == 36) return new(FileKind.WanI2V, "Wan I2V: it needs a starting image, so it can't be used here.");
            return new(FileKind.NonRiconosciuto, $"It looks like a Wan model, but with {ch} input channels, which the app doesn't recognise.");
        }

        if (h.Find("decoder.conv1.weight") is { } dec)
        {
            long width = h.Find("decoder.conv1.bias")?.Elements ?? (h.IsGguf ? 0 : dec.Dims[0]);
            long merged = dec.Elements / 27;
            long ch = width > 0 ? merged / width : merged switch { 49152 => 48, 6144 => 16, _ => 0 };
            if (dec.Elements % 27 == 0 && ch == 48) return new(FileKind.VaeWan22, "Wan 2.2 VAE: only works with the Wan 2.2 5B model.");
            if (dec.Elements % 27 == 0 && ch == 16) return new(FileKind.VaeWan21, "Wan 2.1 VAE: works with every Wan model except 2.2 5B.");
        }

        var embed = h.Find("shared.weight") ?? h.Find("token_embd.weight");
        if (isT5Arch && embed is not null && !h.Has("model.layers.0.self_attn.q_proj.weight"))
        {
            long vocab = embed.Dims.Max(), width = embed.Dims.Min();
            if (width == 4096 && vocab == 256384) return new(FileKind.Umt5, "UMT5-XXL text encoder, the right one for every Wan model.");
            if (width == 4096 && vocab == 32128) return new(FileKind.T5Xxl, "Standard T5-XXL encoder: it doesn't work with Wan models, which need UMT5-XXL.");
        }

        bool llmTensors = (h.Has("token_embd.weight") && h.Tensors.Any(t => t.Name.StartsWith("blk.0.") && !t.Name.StartsWith("blk.0.enc"))) || h.Has("model.layers.0.self_attn.q_proj.weight")
            || h.Has("model.layers.0.input_layernorm.weight");
        if (llmTensors && arch is not ("t5" or "t5encoder" or "umt5" or "clip"))
            return new(FileKind.ModelloDiTesto, $"This is a text model{(arch is null ? "" : $" ({h.Architecture})")}, like the ones in LM Studio: it writes text, it doesn't generate videos.");

        return new(FileKind.NonRiconosciuto, arch is null ? "The app doesn't recognise this file. It may belong to a new family." : $"The app doesn't recognise this file (architecture \"{h.Architecture}\"). It may belong to a new family.");
    }

    public static ModelHeader ReadSafetensors(Stream s)
    {
        using var r = new BinaryReader(s, Encoding.UTF8, true);
        ulong n = r.ReadUInt64();
        if (n < 2 || n > MaxHeader || (long)n > s.Length - 8) throw new InvalidDataException("invalid safetensors header");
        var buf = r.ReadBytes((int)n);
        if (buf.Length != (int)n) throw new EndOfStreamException();
        using var doc = JsonDocument.Parse(buf);
        var list = new List<TensorInfo>();
        long end = 0;
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (p.Name == "__metadata__") continue;
            list.Add(new(p.Name, [.. p.Value.GetProperty("shape").EnumerateArray().Select(x => x.GetInt64())]));
            end = Math.Max(end, p.Value.GetProperty("data_offsets")[1].GetInt64());
        }
        if (s.Length < 8 + (long)n + end) throw new InvalidDataException("file incompleto");
        return new(false, null, list);
    }

    public static ModelHeader ReadGguf(Stream s)
    {
        using var r = new BinaryReader(s, Encoding.UTF8, true);
        if (r.ReadUInt32() != 0x46554747) throw new InvalidDataException("not a GGUF file");
        uint version = r.ReadUInt32();
        if (version is < 2 or > 100) throw new InvalidDataException("unsupported GGUF version");
        ulong tensors = r.ReadUInt64(), kvs = r.ReadUInt64();
        if (tensors > 1_000_000 || kvs > 1_000_000) throw new InvalidDataException("invalid GGUF counters");
        string? arch = null;
        for (ulong i = 0; i < kvs; i++)
        {
            var key = ReadString(r);
            uint type = r.ReadUInt32();
            if (key == "general.architecture" && type == 8) arch = ReadString(r);
            else Skip(r, type);
        }
        var list = new List<TensorInfo>((int)tensors);
        for (ulong i = 0; i < tensors; i++)
        {
            var name = ReadString(r);
            uint nd = r.ReadUInt32();
            if (nd > 8) throw new InvalidDataException("invalid dimensions");
            var dims = new long[nd];
            for (int d = 0; d < nd; d++) dims[d] = checked((long)r.ReadUInt64());
            r.ReadUInt32();
            ulong offset = r.ReadUInt64();
            if (offset > (ulong)s.Length) throw new InvalidDataException("file incompleto");
            list.Add(new(name, dims));
        }
        return new(true, arch, list);
    }

    private static string ReadString(BinaryReader r)
    {
        ulong n = r.ReadUInt64();
        if (n > 16 * 1024 * 1024) throw new InvalidDataException("GGUF text too long");
        var b = r.ReadBytes((int)n);
        return b.Length == (int)n ? Encoding.UTF8.GetString(b) : throw new EndOfStreamException();
    }

    private static int FixedSize(uint t) => t switch { 0 or 1 or 7 => 1, 2 or 3 => 2, 4 or 5 or 6 => 4, 10 or 11 or 12 => 8, _ => 0 };

    private static void Skip(BinaryReader r, uint type)
    {
        void Jump(ulong bytes)
        {
            if (bytes > (ulong)(r.BaseStream.Length - r.BaseStream.Position)) throw new EndOfStreamException();
            r.BaseStream.Seek((long)bytes, SeekOrigin.Current);
        }
        if (type == 8) { Jump(r.ReadUInt64()); return; }
        if (type == 9)
        {
            uint et = r.ReadUInt32(); ulong n = r.ReadUInt64();
            if (FixedSize(et) is var fs and > 0) { Jump(checked(n * (ulong)fs)); return; }
            for (ulong i = 0; i < n; i++) Skip(r, et);
            return;
        }
        int size = FixedSize(type);
        if (size == 0) throw new InvalidDataException("unknown GGUF type");
        Jump((ulong)size);
    }
}
