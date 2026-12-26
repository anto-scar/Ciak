using System.Text;
using System.Text.Json;
using Ciak.Core;

namespace Ciak.Tests;

/// <summary>Costruisce file modello con la sola intestazione.</summary>
internal static class Finti
{
    public static string Dati(string f) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Dati", f));
    public static IReadOnlyList<Recipe> Ricette() => RecipeGroups.Parse(Dati("recipes.json"));
    public static Recipe Ricetta(string id) => Ricette().Single(r => r.Id == id);

    public static byte[] Gguf(string? arch, params (string Name, long[] Dims)[] tensors)
    {
        var m = new MemoryStream(); var w = new BinaryWriter(m);
        void S(string s) { var b = Encoding.UTF8.GetBytes(s); w.Write((ulong)b.Length); w.Write(b); }
        w.Write(0x46554747u); w.Write(3u); w.Write((ulong)tensors.Length); w.Write(arch is null ? 1UL : 4UL);
        S("tokenizer.ggml.tokens"); w.Write(9u); w.Write(8u); w.Write(2UL); S("a"); S("b");
        if (arch is not null)
        {
            S("general.quantization_version"); w.Write(4u); w.Write(2u);
            S("tokenizer.ggml.scores"); w.Write(9u); w.Write(6u); w.Write(3UL); w.Write(1f); w.Write(2f); w.Write(3f);
            S("general.architecture"); w.Write(8u); S(arch);
        }
        foreach (var (n, d) in tensors) { S(n); w.Write((uint)d.Length); foreach (var x in d) w.Write((ulong)x); w.Write(0u); w.Write(0UL); }
        return m.ToArray();
    }

    public static byte[] Safetensors(params (string Name, long[] Dims)[] tensors)
    {
        var d = tensors.ToDictionary(t => t.Name, t => (object)new { dtype = "F16", shape = t.Dims, data_offsets = new[] { 0, 0 } });
        d["__metadata__"] = new { format = "pt" };
        var j = JsonSerializer.SerializeToUtf8Bytes(d);
        return [.. BitConverter.GetBytes((ulong)j.Length), .. j];
    }

    public static readonly (string, long[]) Q = ("blocks.0.self_attn.q.weight", [3072, 3072]);
}

internal sealed class Cartella : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("ciak-test-").FullName;
    public string File(string rel, byte[] data) { var p = System.IO.Path.Combine(Path, rel); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!); System.IO.File.WriteAllBytes(p, data); return p; }
    public void Dispose() => Directory.Delete(Path, true);
}
