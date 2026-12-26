using System.Globalization;
using System.Text.RegularExpressions;

namespace Ciak.Core;

/// <summary>Rimedi attivi. Alcuni sono opzioni di avvio del motore, SmallTiles riguarda la richiesta.</summary>
public sealed record Remedies
{
    public bool TextOnCpu { get; init; }
    public bool LowVram { get; init; }
    public bool SmallTiles { get; init; }
    public bool VaeOnCpu { get; init; }
    public bool Segmented { get; init; }
    public double Scale { get; init; }
    public static readonly Remedies None = new();
}

public enum WorkStage { Testo, Modello, Vae, Salvataggio }
public enum Symptom { Memoria, DriverRiavviato, ImmagineVuota, Altro }

/// <param name="Next">Rimedi con cui riprovare, null se non resta altro da tentare.</param>
/// <param name="SuggestLowerResolution">Da proporre all'utente, mai da fare da soli.</param>
public sealed record RecoveryStep(Remedies? Next, string Message, bool SuggestLowerResolution = false);

/// <summary>La tabella "Errori e recupero" della specifica.</summary>
public static partial class Recovery
{
    [GeneratedRegex(@"device ?lost|ErrorDeviceLost|VK_ERROR_DEVICE_LOST", RegexOptions.IgnoreCase)] private static partial Regex DeviceLost();
    [GeneratedRegex(@"out ?of ?(device|host)? ?memory|OutOf(Device|Host)Memory|allocation failed|failed to allocate|unable to allocate|insufficient memory|bad_alloc", RegexOptions.IgnoreCase)] private static partial Regex Memory();

    public static Symptom Classify(string text, bool serverDied) =>
        DeviceLost().IsMatch(text) ? Symptom.DriverRiavviato :
        serverDied || Memory().IsMatch(text) ? Symptom.Memoria : Symptom.Altro;

    /// <summary>In quale passaggio era il lavoro, secondo il log e l'ultimo avanzamento ricevuto.</summary>
    public static WorkStage StageOf(string log, string? progressStage)
    {
        if (progressStage is "encoding") return WorkStage.Salvataggio;
        if (progressStage is "tiling" or "vae_decode" or "vae_encode" || log.Contains("sample completed in")) return WorkStage.Vae;
        if (progressStage is "sampling" || log.Contains("encode_prompt completed in")) return WorkStage.Modello;
        return WorkStage.Testo;
    }

    public static RecoveryStep Next(Symptom symptom, WorkStage stage, Remedies r, MemoryMode mode = MemoryMode.Automatica)
    {
        const string retry = " Riprovo ";
        switch (symptom)
        {
            case Symptom.DriverRiavviato:
                return !r.Segmented
                    ? new(r with { Segmented = true }, "Il driver video si è riavviato." + retry + "dividendo il lavoro in parti più piccole.")
                    : new(null, "Il driver video si riavvia ancora: questa risoluzione è troppo pesante per la scheda.", true);
            case Symptom.ImmagineVuota:
                return r.Scale == 0 ? new(r with { Scale = 0.0078125 }, "Il video è venuto tutto nero o tutto bianco." + retry + "riducendo i valori intermedi del calcolo.")
                    : r.Scale > 0.00390625 ? new(r with { Scale = 0.00390625 }, "Il video è ancora vuoto." + retry + "con valori intermedi più piccoli.")
                    : new(null, "Il video resta tutto nero o tutto bianco anche dopo due rimedi.");
            case Symptom.Memoria when stage == WorkStage.Testo:
                return !r.TextOnCpu ? new(r with { TextOnCpu = true }, "Memoria insufficiente mentre leggo la descrizione." + retry + "usando il processore per questo passaggio.")
                    : new(null, "La lettura della descrizione non riesce nemmeno sul processore.");
            case Symptom.Memoria when stage == WorkStage.Modello:
                return !r.LowVram && mode != MemoryMode.Risparmio ? new(r with { LowVram = true }, "Memoria video insufficiente durante la generazione." + retry + "in modalità risparmio, più lenta.")
                    : new(null, "La memoria video non basta per questa risoluzione.", true);
            case Symptom.Memoria when stage == WorkStage.Vae:
                return !r.SmallTiles ? new(r with { SmallTiles = true }, "Memoria video insufficiente mentre creo i fotogrammi." + retry + "a riquadri più piccoli.")
                    : !r.VaeOnCpu ? new(r with { VaeOnCpu = true }, "Memoria video ancora insufficiente." + retry + "creando i fotogrammi con il processore: sarà molto più lento.")
                    : new(null, "I fotogrammi non si riescono a creare nemmeno sul processore.", true);
            default:
                return new(null, "Il motore ha segnalato un errore.");
        }
    }
}

public static class EngineArgs
{
    /// <summary>Opzioni di avvio. I motivi di --offload-to-cpu e --conv-direct sono in MISURE.md.</summary>
    public static List<string> Build(string device, int port, IEnumerable<string> modelDirs, MemoryMode mode, Remedies r)
    {
        var backend = device;
        if (r.TextOnCpu || r.VaeOnCpu) backend = $"all={device}" + (r.TextOnCpu ? ",te=cpu" : "") + (r.VaeOnCpu ? ",vae=cpu" : "");
        var a = new List<string> { "--listen-ip", "127.0.0.1", "--listen-port", port.ToString(CultureInfo.InvariantCulture) };
        foreach (var d in modelDirs) { a.Add("--model-dir"); a.Add(d); }
        a.AddRange(["--backend", backend, "--weight-residency-ttl", "120", "--conv-direct", "auto,vae=on", "--offload-to-cpu"]);
        if (r.LowVram || mode == MemoryMode.Risparmio) a.AddRange(["--max-vram", "-1"]);
        if (r.Segmented) a.AddRange(["--segmented-compute", "on"]);
        if (r.Scale > 0)
        {
            var s = r.Scale.ToString("0.##########", CultureInfo.InvariantCulture);
            a.AddRange(["--linear-scale", s, "--attn-scale", s]);
        }
        a.Add("-v");
        return a;
    }
}
