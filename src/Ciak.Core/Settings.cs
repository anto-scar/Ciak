using System.Text.Json;

namespace Ciak.Core;

public enum Quality { Bozza, Veloce, Alta, Massima }
public static class QualityLabels
{
    /// <summary>Nome mostrato. I nomi dell'enum restano in italiano perché sono salvati in impostazioni e cronologia.</summary>
    public static string Label(this Quality q) => q switch { Quality.Bozza => "Draft", Quality.Veloce => "Fast", Quality.Alta => "High", _ => "Maximum" };
}
public enum Aspect { Orizzontale, Verticale, Quadrato }
public enum MemoryMode { Automatica, Risparmio }

/// <summary>Valori avanzati: null vuol dire "quello del profilo".</summary>
public sealed class AdvancedSettings
{
    public int? Steps { get; set; }
    public double? Cfg { get; set; }
    public string? Sampler { get; set; }
    public string? Scheduler { get; set; }
    public double? FlowShift { get; set; }
    public bool IsEmpty => Steps is null && Cfg is null && string.IsNullOrEmpty(Sampler) && string.IsNullOrEmpty(Scheduler) && FlowShift is null;
    public AdvancedSettings Clone() => (AdvancedSettings)MemberwiseClone();
}

/// <summary>Un file non riconosciuto, assegnato a mano a una ricetta e a uno slot.</summary>
public sealed record SlotAssignment(string RecipeId, string SlotId);

public sealed class Settings
{
    public Quality Quality { get; set; } = Quality.Alta;
    public int DurationSeconds { get; set; } = 5;
    public Aspect Aspect { get; set; } = Aspect.Orizzontale;
    /// <summary>0 = nativo del modello.</summary>
    public int Fps { get; set; }
    public bool FixedSeed { get; set; }
    public long Seed { get; set; } = 1234;
    public string NegativePrompt { get; set; } = "";
    public string VideoDir { get; set; } = AppInfo.DefaultVideoDir;
    public string FileFormat { get; set; } = "mp4";
    public List<string> ModelDirs { get; set; } = [AppInfo.DefaultModelsDir];
    public string GpuName { get; set; } = "";
    public MemoryMode Memory { get; set; } = MemoryMode.Automatica;
    /// <summary>Solo per leggere i file della 1.0.0, dove i valori valevano per tutti i modelli: <see cref="MigrateAdvanced"/> li sposta.</summary>
    public AdvancedSettings? Advanced { get; set; }
    /// <summary>Valori avanzati per modello, con la chiave di <see cref="ModelSet.OptionsKey"/>.</summary>
    public Dictionary<string, AdvancedSettings> AdvancedByModel { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string LastSetKey { get; set; } = "";
    /// <summary>Correzioni a mano della casella "modello veloce", per nome di file.</summary>
    public Dictionary<string, bool> FastOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>File non riconosciuti assegnati dall'utente, per nome di file.</summary>
    public Dictionary<string, List<SlotAssignment>> Assignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> HiddenRecipes { get; set; } = [];
    public HashSet<string> TriedRecipes { get; set; } = [];
    /// <summary>Ricette video già viste: serve a elencare le novità dopo un aggiornamento del motore.</summary>
    public HashSet<string> KnownRecipes { get; set; } = [];
    /// <summary>Rimedi che hanno funzionato, per modello e risoluzione.</summary>
    public Dictionary<string, Remedies> LearnedRemedies { get; set; } = [];
    /// <summary>Tempi misurati in secondi, per modello, risoluzione e durata.</summary>
    public Dictionary<string, double> Timings { get; set; } = [];

    /// <summary>Una copia: per cambiarla serve <see cref="SetAdvanced"/>.</summary>
    public AdvancedSettings AdvancedFor(ModelSet set, Quality q) => AdvancedByModel.TryGetValue(set.OptionsKey(q), out var a) ? a.Clone() : new();

    public void SetAdvanced(ModelSet set, Quality q, AdvancedSettings a)
    {
        if (a.IsEmpty) AdvancedByModel.Remove(set.OptionsKey(q)); else AdvancedByModel[set.OptionsKey(q)] = a.Clone();
    }

    /// <summary>Assegna i valori della 1.0.0 all'ultimo modello usato, l'unico a cui erano di sicuro destinati. Vero se le impostazioni vanno salvate.</summary>
    public bool MigrateAdvanced(IReadOnlyList<ModelSet> sets)
    {
        if (Advanced is null || sets.Count == 0) return false;
        var last = LastSetKey.Length == 0
            ? sets.FirstOrDefault(s => s.IsReady && s.Recipe.Id == "wan22-ti2v-5b") ?? sets.FirstOrDefault(s => s.IsReady)
            : sets.FirstOrDefault(s => s.Key == LastSetKey) ?? sets.FirstOrDefault(s => s.Recipe.Id == LastSetKey.Split('|')[0]);
        if (!Advanced.IsEmpty && last?.DiffusionFor(Quality) is not null) SetAdvanced(last, Quality, Advanced);
        Advanced = null;
        return true;
    }

    public void Normalize()
    {
        DurationSeconds = Math.Clamp(DurationSeconds, 1, 30);
        if (Fps is not (0 or 16 or 24)) Fps = 0;
        if (FileFormat is not ("mp4" or "webm")) FileFormat = "mp4";
        if (!Enum.IsDefined(Quality)) Quality = Quality.Alta;
        if (!Enum.IsDefined(Aspect)) Aspect = Aspect.Orizzontale;
        if (!Enum.IsDefined(Memory)) Memory = MemoryMode.Automatica;
        ModelDirs = [.. (ModelDirs ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (ModelDirs.Count == 0) ModelDirs = [AppInfo.DefaultModelsDir];
        if (string.IsNullOrWhiteSpace(VideoDir)) VideoDir = AppInfo.DefaultVideoDir;
        AdvancedByModel = new((AdvancedByModel ?? []).Where(p => p.Value is { IsEmpty: false }), StringComparer.OrdinalIgnoreCase);
        FastOverrides = new(FastOverrides ?? [], StringComparer.OrdinalIgnoreCase);
        Assignments = new(Assignments ?? [], StringComparer.OrdinalIgnoreCase);
    }
}

public sealed class SettingsStore(string? path = null)
{
    private readonly string _path = path ?? AppInfo.SettingsFile;
    private readonly Lock _gate = new();

    public Settings Load()
    {
        lock (_gate)
        {
            Settings s;
            try { s = File.Exists(_path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(_path), Json.Options) ?? new() : new(); }
            catch (JsonException)
            {
                // File rovinato: lo conservo per poterlo guardare e riparto dai valori predefiniti.
                File.Copy(_path, _path + ".rovinato", true);
                s = new();
            }
            s.Normalize();
            return s;
        }
    }

    public void Save(Settings s)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json.Options));
            File.Move(tmp, _path, true);
        }
    }
}
