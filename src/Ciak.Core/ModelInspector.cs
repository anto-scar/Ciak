using System.Text;
using System.Text.Json;

namespace Ciak.Core;

public enum FileKind { NonRiconosciuto, Wan5B, WanT2V, WanI2V, WanS2V, WanVace, VaeWan22, VaeWan21, Umt5, T5Xxl, ModelloDiTesto, Lora, Rovinato }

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
            return Classify(h);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or JsonException or OverflowException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(FileKind.Rovinato, "L'intestazione non si legge: il file è incompleto o rovinato. Scaricalo di nuovo.");
        }
    }

    public static Inspection Classify(ModelHeader h)
    {
        var arch = h.Architecture?.ToLowerInvariant();
        bool isT5Arch = arch is null or "t5" or "t5encoder" or "umt5";

        if (h.Tensors.Count > 0 && h.Tensors.All(t => t.Name.Contains("lora", StringComparison.OrdinalIgnoreCase) || t.Name.EndsWith(".alpha") || t.Name.Contains(".diff")))
            return new(FileKind.Lora, "È una LoRA, cioè un'aggiunta a un altro modello. Questa versione non le usa.");

        if (h.Find("patch_embedding.weight") is { } patch && h.Has("blocks.0.self_attn.q.weight"))
        {
            long dim = h.Find("patch_embedding.bias")?.Elements ?? (h.IsGguf ? 0 : patch.Dims[0]);
            // Conv3d [larghezza, canali, 1, 2, 2]. Nei GGUF canali e larghezza sono moltiplicati tra loro.
            long merged = patch.Elements / 4;
            long ch = dim > 0 ? merged / dim : merged switch { 147456 => 48, 184320 => 36, 81920 => 16, 24576 => 16, 55296 => 36, _ => 0 };
            if (dim == 0) dim = ch > 0 ? merged / ch : 0;
            if (h.Has("vace_patch_embedding.weight")) return new(FileKind.WanVace, "Wan VACE.");
            if (h.Tensors.Any(t => t.Name.Contains("casual_audio_encoder"))) return new(FileKind.WanS2V, "Wan S2V: richiede un audio e un'immagine di partenza, quindi qui non si può usare.");
            if (ch == 48 && dim == 3072) return new(FileKind.Wan5B, "Wan 2.2 5B.");
            if (ch == 16) return new(FileKind.WanT2V, dim == 1536 ? "Wan 2.1 1.3B, da testo a video." : "Wan 2.1 o 2.2 A14B, da testo a video.");
            if (ch == 36) return new(FileKind.WanI2V, "Wan I2V: richiede un'immagine di partenza, quindi qui non si può usare.");
            return new(FileKind.NonRiconosciuto, $"Sembra della famiglia Wan, ma con {ch} canali in ingresso, che non conosco.");
        }

        if (h.Find("decoder.conv1.weight") is { } dec)
        {
            long width = h.Find("decoder.conv1.bias")?.Elements ?? (h.IsGguf ? 0 : dec.Dims[0]);
            long merged = dec.Elements / 27;
            long ch = width > 0 ? merged / width : merged switch { 49152 => 48, 6144 => 16, _ => 0 };
            if (dec.Elements % 27 == 0 && ch == 48) return new(FileKind.VaeWan22, "VAE Wan 2.2: va bene solo per il modello Wan 2.2 5B.");
            if (dec.Elements % 27 == 0 && ch == 16) return new(FileKind.VaeWan21, "VAE Wan 2.1: va bene per tutti i Wan tranne il 2.2 5B.");
        }

        var embed = h.Find("shared.weight") ?? h.Find("token_embd.weight");
        if (isT5Arch && embed is not null && !h.Has("model.layers.0.self_attn.q_proj.weight"))
        {
            long vocab = embed.Dims.Max(), width = embed.Dims.Min();
            if (width == 4096 && vocab == 256384) return new(FileKind.Umt5, "Codificatore di testo UMT5-XXL, quello giusto per tutti i Wan.");
            if (width == 4096 && vocab == 32128) return new(FileKind.T5Xxl, "Codificatore T5-XXL normale: non va bene per i Wan, che vogliono UMT5-XXL.");
        }

        bool llmTensors = (h.Has("token_embd.weight") && h.Tensors.Any(t => t.Name.StartsWith("blk.0.") && !t.Name.StartsWith("blk.0.enc"))) || h.Has("model.layers.0.self_attn.q_proj.weight")
            || h.Has("model.layers.0.input_layernorm.weight");
        if (llmTensors && arch is not ("t5" or "t5encoder" or "umt5" or "clip"))
            return new(FileKind.ModelloDiTesto, $"È un modello di testo{(arch is null ? "" : $" ({h.Architecture})")}, come quelli di LM Studio: scrive testi, non genera video.");

        return new(FileKind.NonRiconosciuto, arch is null ? "Non riconosco questo file. Potrebbe essere di una famiglia nuova." : $"Non riconosco questo file (architettura \"{h.Architecture}\"). Potrebbe essere di una famiglia nuova.");
    }

    public static ModelHeader ReadSafetensors(Stream s)
    {
        using var r = new BinaryReader(s, Encoding.UTF8, true);
        ulong n = r.ReadUInt64();
        if (n < 2 || n > MaxHeader || (long)n > s.Length - 8) throw new InvalidDataException("intestazione safetensors non valida");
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
        if (r.ReadUInt32() != 0x46554747) throw new InvalidDataException("non è un GGUF");
        uint version = r.ReadUInt32();
        if (version is < 2 or > 100) throw new InvalidDataException("versione GGUF non gestita");
        ulong tensors = r.ReadUInt64(), kvs = r.ReadUInt64();
        if (tensors > 1_000_000 || kvs > 1_000_000) throw new InvalidDataException("contatori GGUF non validi");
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
            if (nd > 8) throw new InvalidDataException("dimensioni non valide");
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
        if (n > 16 * 1024 * 1024) throw new InvalidDataException("testo GGUF troppo lungo");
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
        if (size == 0) throw new InvalidDataException("tipo GGUF sconosciuto");
        Jump((ulong)size);
    }
}
