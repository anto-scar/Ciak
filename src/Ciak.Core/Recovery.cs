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

public enum WorkStage { Text, Model, Vae, Saving }
public enum Symptom { Memory, DriverRestarted, BlankPicture, Other }

/// <param name="Next">Rimedi con cui riprovare, null se non resta altro da tentare.</param>
/// <param name="SuggestLowerResolution">Da proporre all'utente, mai da fare da soli.</param>
public sealed record RecoveryStep(Remedies? Next, string Message, bool SuggestLowerResolution = false);

/// <summary>La tabella "Errori e recupero" della specifica.</summary>
public static partial class Recovery
{
    [GeneratedRegex(@"device ?lost|ErrorDeviceLost|VK_ERROR_DEVICE_LOST", RegexOptions.IgnoreCase)] private static partial Regex DeviceLost();
    [GeneratedRegex(@"out ?of ?(device|host)? ?memory|OutOf(Device|Host)Memory|allocation failed|failed to allocate|unable to allocate|insufficient memory|bad_alloc", RegexOptions.IgnoreCase)] private static partial Regex Memory();

    public static Symptom Classify(string text, bool serverDied) =>
        DeviceLost().IsMatch(text) ? Symptom.DriverRestarted :
        serverDied || Memory().IsMatch(text) ? Symptom.Memory : Symptom.Other;

    /// <summary>In quale passaggio era il lavoro, secondo il log e l'ultimo avanzamento ricevuto.</summary>
    public static WorkStage StageOf(string log, string? progressStage)
    {
        if (progressStage is "encoding") return WorkStage.Saving;
        if (progressStage is "tiling" or "vae_decode" or "vae_encode" || log.Contains("sample completed in")) return WorkStage.Vae;
        if (progressStage is "sampling" || log.Contains("encode_prompt completed in")) return WorkStage.Model;
        return WorkStage.Text;
    }

    public static RecoveryStep Next(Symptom symptom, WorkStage stage, Remedies r, MemoryMode mode = MemoryMode.Automatica)
    {
        const string retry = " Trying again ";
        switch (symptom)
        {
            case Symptom.DriverRestarted:
                return !r.Segmented
                    ? new(r with { Segmented = true }, "The graphics driver restarted." + retry + "with the work split into smaller parts.")
                    : new(null, "The graphics driver keeps restarting: this resolution is too heavy for the card.", true);
            case Symptom.BlankPicture:
                return r.Scale == 0 ? new(r with { Scale = 0.0078125 }, "The video came out all black or all white." + retry + "with smaller intermediate values in the calculation.")
                    : r.Scale > 0.00390625 ? new(r with { Scale = 0.00390625 }, "The video is still blank." + retry + "with even smaller intermediate values.")
                    : new(null, "The video is still all black or all white after two fixes.");
            case Symptom.Memory when stage == WorkStage.Text:
                return !r.TextOnCpu ? new(r with { TextOnCpu = true }, "Not enough memory while reading the description." + retry + "using the processor for this stage.")
                    : new(null, "Reading the description fails even on the processor.");
            case Symptom.Memory when stage == WorkStage.Model:
                return !r.LowVram && mode != MemoryMode.Risparmio ? new(r with { LowVram = true }, "Not enough video memory during generation." + retry + "in saver mode, which is slower.")
                    : new(null, "There isn't enough video memory for this resolution.", true);
            case Symptom.Memory when stage == WorkStage.Vae:
                return !r.SmallTiles ? new(r with { SmallTiles = true }, "Not enough video memory while creating the frames." + retry + "with smaller tiles.")
                    : !r.VaeOnCpu ? new(r with { VaeOnCpu = true }, "Still not enough video memory." + retry + "creating the frames on the processor: this will be much slower.")
                    : new(null, "The frames can't be created even on the processor.", true);
            default:
                return new(null, "The engine reported an error.");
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
