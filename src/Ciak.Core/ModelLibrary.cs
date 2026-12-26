namespace Ciak.Core;

public enum ModelFamily { Sconosciuta, Wan22_5B, WanT2V, WanVace }

public static class ModelFamilies
{
    /// <summary>Le ricette nuove che puntano allo stesso modello di una nota ne ereditano i file compatibili.</summary>
    public static ModelFamily Of(Recipe r) => r.Id switch
    {
        "wan22-ti2v-5b" => ModelFamily.Wan22_5B,
        "wan22-t2v" or "wan21-t2v" => ModelFamily.WanT2V,
        "wan21-vace" => ModelFamily.WanVace,
        _ when RecipeGroups.GroupOf(r.Id) != RecipeGroup.Nuova => ModelFamily.Sconosciuta,
        _ when r.ModelUrl?.Contains("Wan2.2-TI2V-5B", StringComparison.OrdinalIgnoreCase) == true => ModelFamily.Wan22_5B,
        _ when r.ModelUrl is { } u && u.Contains("/Wan2.", StringComparison.OrdinalIgnoreCase) && u.Contains("T2V", StringComparison.OrdinalIgnoreCase) => ModelFamily.WanT2V,
        _ => ModelFamily.Sconosciuta
    };
}

public sealed record ModelFile(string Path, string Category, long Size, FileKind Kind, string Detail, bool IsFast)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>I file che servono insieme per una ricetta.</summary>
public sealed class ModelSet
{
    public required string Key { get; init; }
    public required Recipe Recipe { get; init; }
    public required string Title { get; init; }
    /// <summary>Slot → file. Per Wan 2.2 5B il modello di diffusione lo sceglie <see cref="DiffusionFor"/>.</summary>
    public required IReadOnlyDictionary<string, ModelFile> Files { get; init; }
    public required IReadOnlyList<string> Missing { get; init; }
    public ModelFile? FastFile { get; init; }
    public ModelFile? BaseFile { get; init; }
    public bool IsReady => Missing.Count == 0;
    public string Status => IsReady ? "pronto" : "manca " + JoinIt(Missing);
    public long TotalBytes(Quality q) => FilesFor(q).Values.Sum(f => f.Size);

    private bool IsBuiltin5B => Recipe.Id == "wan22-ti2v-5b";
    /// <summary>"Massima" vuole il modello base; le altre qualità la versione veloce, se c'è.</summary>
    public ModelFile? DiffusionFor(Quality q) => !IsBuiltin5B ? Files.GetValueOrDefault("diffusion_model")
        : q == Quality.Massima ? BaseFile : FastFile ?? BaseFile;
    public bool NeedsBaseDownload(Quality q) => IsBuiltin5B && q == Quality.Massima && BaseFile is null;

    public Dictionary<string, ModelFile> FilesFor(Quality q)
    {
        var d = new Dictionary<string, ModelFile>(Files);
        if (DiffusionFor(q) is { } m) d["diffusion_model"] = m;
        return d;
    }

    internal static string JoinIt(IReadOnlyList<string> p) => p.Count <= 1 ? string.Concat(p) : string.Join(", ", p.Take(p.Count - 1)) + " e " + p[^1];
}

public static class ModelLibrary
{
    private static readonly string[] FastWords = ["fastwan", "turbo", "distill", "lightning"];
    private static readonly Dictionary<(string, long, DateTime), Inspection> Cache = [];

    public static bool LooksFast(string name) => FastWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
    public static bool IsModelFile(string p) => p.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase);

    /// <summary>Legge i file nelle sottocartelle, come fa il server.</summary>
    public static List<ModelFile> Scan(Settings s)
    {
        var list = new List<ModelFile>();
        foreach (var root in s.ModelDirs.Where(Directory.Exists))
            foreach (var dir in Directory.EnumerateDirectories(root))
                foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(IsModelFile))
                    list.Add(Describe(f, System.IO.Path.GetFileName(dir), s));
        return [.. list.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).OrderBy(f => f.Category).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public static ModelFile Describe(string path, string category, Settings s)
    {
        var fi = new FileInfo(path);
        var key = (path.ToLowerInvariant(), fi.Length, fi.LastWriteTimeUtc);
        Inspection? i;
        lock (Cache) Cache.TryGetValue(key, out i);
        if (i is null)
        {
            i = ModelInspector.Inspect(path);
            lock (Cache) Cache[key] = i;
        }
        return new(path, category, fi.Length, i.Kind, i.Detail, s.FastOverrides.TryGetValue(fi.Name, out var fast) ? fast : LooksFast(fi.Name));
    }

    /// <summary>Cartella giusta per un tipo riconosciuto, null se va chiesto all'utente.</summary>
    public static string? CategoryOf(FileKind k) => k switch
    {
        FileKind.Wan5B or FileKind.WanT2V or FileKind.WanVace => "diffusion_models",
        FileKind.VaeWan22 or FileKind.VaeWan21 => "vae",
        FileKind.Umt5 or FileKind.T5Xxl => "text_encoders",
        _ => null
    };

    public static bool Fits(Recipe r, string slot, ModelFile f)
    {
        if (f.Kind == FileKind.Rovinato) return false;
        return (ModelFamilies.Of(r), slot, f.Kind) switch
        {
            (ModelFamily.Wan22_5B, "diffusion_model", FileKind.Wan5B) => true,
            (ModelFamily.Wan22_5B, "vae", FileKind.VaeWan22) => true,
            (ModelFamily.WanT2V, "diffusion_model" or "high_noise_diffusion_model", FileKind.WanT2V) => true,
            (ModelFamily.WanVace, "diffusion_model", FileKind.WanVace) => true,
            (ModelFamily.WanT2V or ModelFamily.WanVace, "vae", FileKind.VaeWan21) => true,
            (ModelFamily.Wan22_5B or ModelFamily.WanT2V or ModelFamily.WanVace, "t5xxl", FileKind.Umt5) => true,
            _ => false
        };
    }

    private static bool Assigned(Settings s, ModelFile f, Recipe r, string slot) =>
        s.Assignments.TryGetValue(f.Name, out var a) && a.Contains(new(r.Id, slot));

    private static bool HasNoiseWord(string n, string w) => n.Contains(w + "_noise", StringComparison.OrdinalIgnoreCase) || n.Contains(w + "-noise", StringComparison.OrdinalIgnoreCase) || n.Contains(w + "noise", StringComparison.OrdinalIgnoreCase);

    private static List<ModelFile> Candidates(Recipe r, RecipeSlot slot, IReadOnlyList<ModelFile> files, Settings s)
    {
        bool twoStage = r.Slot("high_noise_diffusion_model") is not null;
        return [.. files.Where(f =>
            {
                if (slot.Categories.Count > 0 && !slot.Categories.Contains(f.Category, StringComparer.OrdinalIgnoreCase)) return false;
                if (Assigned(s, f, r, slot.Id)) return true;
                if (!Fits(r, slot.Id, f)) return false;
                if (f.Kind != FileKind.WanT2V) return true;
                bool hi = HasNoiseWord(f.Name, "high"), lo = HasNoiseWord(f.Name, "low");
                return twoStage ? (slot.Id == "high_noise_diffusion_model" ? hi : lo) : !hi && !lo;
            })
            .OrderByDescending(f => Assigned(s, f, r, slot.Id)).ThenByDescending(f => f.Size)];
    }

    public static string SlotName(RecipeSlot s) => s.Id switch
    {
        "diffusion_model" or "model" => "il modello di diffusione",
        "high_noise_diffusion_model" => "il modello \"high noise\"",
        "t5xxl" => $"il codificatore di testo{(s.Label is "" ? "" : $" ({s.Label})")}",
        "llm" => $"il modello di testo di supporto{(s.Label is "" ? "" : $" ({s.Label})")}",
        "vae" => "il VAE",
        "tae" => "il TAE",
        "audio_vae" => "il VAE audio",
        _ => $"\"{(s.Label is "" ? s.Id : s.Label)}\""
    };

    public static List<ModelSet> BuildSets(IEnumerable<Recipe> recipes, IReadOnlyList<ModelFile> files, Settings s)
    {
        var sets = new List<ModelSet>();
        foreach (var r in recipes.Where(r => RecipeGroups.IsVisible(r, s)))
        {
            var bySlot = r.Slots.ToDictionary(x => x.Id, x => Candidates(r, x, files, s));
            var main = bySlot.GetValueOrDefault("diffusion_model") ?? [];
            ModelFile? fast = main.FirstOrDefault(f => f.IsFast), basic = main.FirstOrDefault(f => !f.IsFast);

            if (r.Id == "wan22-ti2v-5b") { sets.Add(Make(r, fast ?? basic, bySlot, "", fast, basic)); continue; }
            if (ModelFamilies.Of(r) == ModelFamily.Wan22_5B)
            {
                // Ricetta nuova sullo stesso modello: i suoi parametri dicono quale versione vuole.
                sets.Add(Make(r, r.IsDistilled ? fast ?? basic : basic ?? fast, bySlot, "", null, null));
                continue;
            }
            if (main.Count == 0) sets.Add(Make(r, null, bySlot, "", null, null));
            foreach (var m in main) sets.Add(Make(r, m, bySlot, main.Count > 1 ? m.Name : "", null, null));
        }
        return sets;
    }

    private static ModelSet Make(Recipe r, ModelFile? main, Dictionary<string, List<ModelFile>> bySlot, string suffix, ModelFile? fast, ModelFile? basic)
    {
        var chosen = new Dictionary<string, ModelFile>();
        if (main is not null) chosen["diffusion_model"] = main;
        foreach (var slot in r.Slots.Where(x => x.Id != "diffusion_model"))
        {
            var c = bySlot[slot.Id];
            // Nei modelli a due stadi il file "high" deve avere lo stesso nome del "low".
            var pick = slot.Id == "high_noise_diffusion_model" && main is not null
                ? c.FirstOrDefault(f => f.Name.Replace("high", "low", StringComparison.OrdinalIgnoreCase).Equals(main.Name, StringComparison.OrdinalIgnoreCase)) ?? c.FirstOrDefault()
                : c.FirstOrDefault();
            if (pick is not null) chosen[slot.Id] = pick;
        }
        // Se ci sono entrambi il server userebbe il TAE, che è una versione ridotta: tengo il VAE.
        if (chosen.ContainsKey("vae")) chosen.Remove("tae");

        var missing = r.Slots.Where(x => x.Required && !chosen.ContainsKey(x.Id)).Select(SlotName).ToList();
        foreach (var g in r.RequiredAny.Where(g => !g.Any(chosen.ContainsKey)))
            if (r.Slot(g.Contains("vae") ? "vae" : g[0]) is { } first) missing.Add(SlotName(first));
        return new()
        {
            Key = suffix.Length == 0 ? r.Id : $"{r.Id}|{suffix}", Recipe = r, Title = suffix.Length == 0 ? r.Name : $"{r.Name} · {suffix}",
            Files = chosen, Missing = missing, FastFile = fast, BaseFile = basic
        };
    }

    /// <summary>Perché un file non si può usare adesso, o null se va bene.</summary>
    public static string? Problem(ModelFile f, IReadOnlyList<ModelSet> sets, IEnumerable<Recipe> recipes, Settings s)
    {
        if (s.Assignments.TryGetValue(f.Name, out var a) && a.Count > 0) return null;
        if (f.Kind is FileKind.WanI2V or FileKind.WanS2V or FileKind.Lora or FileKind.Rovinato) return f.Detail;
        if (f.Kind == FileKind.ModelloDiTesto)
        {
            var need = recipes.Where(r => RecipeGroups.IsVisible(r, s) && r.Slot("llm") is not null).Select(r => r.Name).ToList();
            return f.Detail + (need.Count == 0 ? "" : " Può servire solo come aiuto per alcuni modelli video, per esempio " + need[0] + ".");
        }
        if (f.Kind == FileKind.NonRiconosciuto) return f.Detail + " Dimmi tu a quale modello appartiene.";
        if (sets.Any(x => x.IsReady && (x.Files.Values.Contains(f) || x.FastFile == f || x.BaseFile == f))) return null;
        var wanted = CategoryOf(f.Kind);
        if (wanted is not null && !wanted.Equals(f.Category, StringComparison.OrdinalIgnoreCase)) return $"È nella cartella sbagliata: spostalo in {wanted}.";
        var partial = sets.FirstOrDefault(x => x.Files.Values.Contains(f));
        return partial is null ? "Al momento nessun set lo usa." : $"Per {partial.Recipe.Name} {partial.Status}.";
    }
}
