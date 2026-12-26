using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using Ciak.Core;
using Microsoft.Win32;

namespace Ciak.App.ViewModels;

public sealed record Choice<T>(T Value, string Text, string? Detail = null);

public sealed class SettingsViewModel : Observable
{
    private readonly MainViewModel _m;
    private Settings S => _m.Settings;
    private Recipe? Recipe => _m.Generate.SelectedSet?.Recipe;

    public SettingsViewModel(MainViewModel m)
    {
        _m = m;
        PickVideoDir = new(() => { if (PickFolder(S.VideoDir) is { } d) { S.VideoDir = d; Changed(); } });
        AddModelDir = new(async () => { if (PickFolder(S.ModelDirs[0]) is { } d && !S.ModelDirs.Contains(d, StringComparer.OrdinalIgnoreCase)) { S.ModelDirs.Add(d); Changed(); await _m.ReloadAsync(true); } }, () => !_m.Generate.IsWorking);
        RemoveModelDir = new(async p => { if (p is string d && S.ModelDirs.Count > 1) { S.ModelDirs.Remove(d); Changed(); await _m.ReloadAsync(true); } }, _ => S.ModelDirs.Count > 1 && !_m.Generate.IsWorking);
        ResetAdvanced = new(() => { S.Advanced = new(); Changed(); }, () => !S.Advanced.IsEmpty);
        UpdateEngine = new(async () => await UpdateAsync(), () => !IsUpdating && !_m.Generate.IsWorking);
        RollbackEngine = new(async () => await RollbackAsync(), () => !IsUpdating && !_m.Generate.IsWorking && _m.Updater.CanRollback);
    }

    public Command PickVideoDir { get; }
    public Command AddModelDir { get; }
    public Command RemoveModelDir { get; }
    public Command ResetAdvanced { get; }
    public Command UpdateEngine { get; }
    public Command RollbackEngine { get; }
    public Command OpenLog => _m.OpenLog;

    public void Refresh() => RaiseAll();
    private void Changed() { S.Normalize(); _m.Save(); RaiseAll(); _m.Generate.Refresh(); }

    public IReadOnlyList<Choice<Quality>> Qualities => [.. Enum.GetValues<Quality>().Select(q => new Choice<Quality>(q, q.ToString(), QualityDetail(q)))];
    private string QualityDetail(Quality q)
    {
        if (Recipe is not { } r) return "";
        var (w, h) = Profiles.Resolution(r, q, S.Aspect);
        bool missing = _m.Generate.SelectedSet?.NeedsBaseDownload(q) == true;
        return $"{w}×{h}" + (q == Quality.Massima ? missing ? ", da scaricare" : r.IsDistilled ? "" : ", più passi" : "");
    }
    public Quality Quality { get => S.Quality; set { if (S.Quality != value) { S.Quality = value; Changed(); } } }
    public string QualityNote => S.Quality == Quality.Massima && _m.Generate.SelectedSet?.NeedsBaseDownload(Quality.Massima) == true
        ? "Per \"Massima\" serve il modello Wan 2.2 5B base (5,4 GB): puoi scaricarlo dalla pagina Modelli. Fa 60 calcoli al posto di 3, quindi richiede molto più tempo."
        : "";

    public int MaxSeconds => Recipe is { } r ? Frames.MaxSeconds(r) : 30;
    public int Duration { get => Math.Min(S.DurationSeconds, MaxSeconds); set { if (S.DurationSeconds != value) { S.DurationSeconds = value; Changed(); } } }
    public string DurationNote
    {
        get
        {
            if (Recipe is not { } r) return "";
            var p = Frames.Plan(r, S.DurationSeconds, S.Fps);
            var t = $"{p.TotalFrames} fotogrammi a {p.Fps} fps.";
            if (p.IsChained) t += $" Il video sarà composto da {p.Segments.Count} parti unite tra loro: dopo alcune parti colori e soggetto possono cambiare.";
            else if (!r.CanChain) t += " Questo modello non permette di unire più parti, quindi si ferma a 5 secondi.";
            return t;
        }
    }

    public IReadOnlyList<Choice<Aspect>> Aspects { get; } = [new(Aspect.Orizzontale, "16:9 orizzontale"), new(Aspect.Verticale, "9:16 verticale"), new(Aspect.Quadrato, "1:1 quadrato")];
    public Aspect Aspect { get => S.Aspect; set { if (S.Aspect != value) { S.Aspect = value; Changed(); } } }

    public IReadOnlyList<Choice<int>> FpsChoices => [new(0, Recipe is { } r ? $"Nativo del modello ({r.NativeFps})" : "Nativo del modello"), new(16, "16"), new(24, "24")];
    public int Fps { get => S.Fps; set { if (S.Fps != value) { S.Fps = value; Changed(); } } }
    public string FpsNote => Recipe?.Constraints.FixedFps is { } f ? $"Questo modello lavora sempre a {f} fps." : "";

    public bool FixedSeed { get => S.FixedSeed; set { if (S.FixedSeed != value) { S.FixedSeed = value; Changed(); } } }
    public string Seed { get => S.Seed.ToString(CultureInfo.InvariantCulture); set { if (long.TryParse(value, out var v) && v is >= 0 and <= int.MaxValue) { S.Seed = v; Changed(); } else Raise(); } }

    public string NegativePrompt { get => S.NegativePrompt; set { if (S.NegativePrompt != value) { S.NegativePrompt = value; Changed(); } } }
    public bool NegativeWorks => _m.Generate.SelectedSet is not { } s || VideoRequest.From(S, s, "").Profile.NegativePromptWorks;
    public string NegativeNote => NegativeWorks ? "Per esempio: blurry, text, watermark." : "Con il modello veloce questo campo non ha effetto, perché lavora con CFG 1. Funziona con la qualità \"Massima\".";

    public string VideoDir => S.VideoDir;
    public IReadOnlyList<Choice<string>> Formats { get; } = [new("mp4", "MP4 (H.264)"), new("webm", "WebM")];
    public string FileFormat { get => S.FileFormat; set { if (S.FileFormat != value) { S.FileFormat = value; Changed(); } } }

    public IReadOnlyList<string> ModelDirs => [.. S.ModelDirs];
    public IReadOnlyList<string> Gpus => [.. _m.Devices.Select(d => d.Name).Distinct()];
    public string? Gpu
    {
        get => GpuDevices.Choose(_m.Devices, S.GpuName)?.Name;
        set
        {
            if (value is null || value == Gpu) return;
            S.GpuName = value;
            _m.Generator.ForgetDevice();
            Changed();
            if (!_m.Generate.IsWorking) _ = _m.ReloadAsync(false);
        }
    }
    public IReadOnlyList<Choice<MemoryMode>> MemoryModes { get; } = [new(MemoryMode.Automatica, "Automatica"), new(MemoryMode.Risparmio, "Risparmio: più lenta, lascia libero circa 1 GB di VRAM")];
    public MemoryMode Memory { get => S.Memory; set { if (S.Memory != value) { S.Memory = value; Changed(); } } }

    // ---- avanzate: vuoto = valore del profilo ----
    private const string FromProfile = "Dal profilo";
    public IReadOnlyList<string> Samplers => [FromProfile, .. _m.Options.Samplers];
    public IReadOnlyList<string> Schedulers => [FromProfile, .. _m.Options.Schedulers];
    public string Sampler { get => string.IsNullOrEmpty(S.Advanced.Sampler) ? FromProfile : S.Advanced.Sampler; set { if (value is null || value == Sampler) return; S.Advanced.Sampler = value == FromProfile ? null : value; Changed(); } }
    public string Scheduler { get => string.IsNullOrEmpty(S.Advanced.Scheduler) ? FromProfile : S.Advanced.Scheduler; set { if (value is null || value == Scheduler) return; S.Advanced.Scheduler = value == FromProfile ? null : value; Changed(); } }
    public string Steps { get => S.Advanced.Steps?.ToString() ?? ""; set { if (value.Trim() == "") S.Advanced.Steps = null; else if (int.TryParse(value, out var v) && v is >= 1 and <= 200) S.Advanced.Steps = v; Changed(); } }
    public string Cfg { get => Show(S.Advanced.Cfg); set { if (Read(value, 0, 50, out var v)) S.Advanced.Cfg = v; Changed(); } }
    public string FlowShift { get => Show(S.Advanced.FlowShift); set { if (Read(value, 0, 100, out var v)) S.Advanced.FlowShift = v; Changed(); } }
    public string AdvancedNote => S.Advanced.IsEmpty ? "I campi vuoti usano i valori giusti per il modello e la qualità scelti." : "Hai cambiato alcuni valori. Con il modello veloce valori diversi da quelli del profilo rovinano il video senza dare errori.";
    private static string Show(double? d) => d?.ToString("0.###", CultureInfo.CurrentCulture) ?? "";
    private static bool Read(string t, double min, double max, out double? v)
    {
        v = null;
        if (t.Trim() == "") return true;
        if (!double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || d < min || d > max) return false;
        v = d;
        return true;
    }

    // ---- motore ----
    private bool _updating;
    public bool IsUpdating { get => _updating; private set => Set(ref _updating, value); }
    private string _updateText = "";
    public string UpdateText { get => _updateText; private set => Set(ref _updateText, value); }
    public string EngineVersion => _m.Updater.Current;
    public string RollbackText => _m.Updater.CanRollback ? $"Torna a {_m.Updater.PreviousTag}" : "Nessuna versione precedente";

    private async Task UpdateAsync()
    {
        IsUpdating = true;
        try
        {
            UpdateText = "Cerco una versione nuova...";
            var r = await _m.Updater.LatestAsync();
            if (r.Tag == _m.Updater.Current) { UpdateText = "Hai già la versione più recente."; return; }
            if (await _m.AskAsync("Aggiornare il motore?", $"Versione attuale: {_m.Updater.Current}\nVersione nuova: {r.Tag} ({Labels.Gb(r.Size)})\n\nSu alcune schede AMD certe versioni sono risultate molto più lente. Quella attuale viene conservata, così puoi tornare indietro.", "Aggiorna", "Annulla") != 0) { UpdateText = ""; return; }
            await _m.Server.StopAsync();
            await _m.Updater.InstallAsync(r, new Progress<DownloadProgress>(p => UpdateText = $"Scarico {Labels.Gb(p.Done)} di {Labels.Gb(p.Total)}"));
            await AfterChangeAsync();
        }
        catch (Exception e) when (e is CiakException or IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException) { UpdateText = ""; await _m.TellAsync("Aggiornamento non riuscito", e.Message); if (!_m.Server.IsRunning) await _m.ReloadAsync(false); }
        finally { IsUpdating = false; RaiseAll(); }
    }

    private async Task RollbackAsync()
    {
        IsUpdating = true;
        try
        {
            if (await _m.AskAsync("Tornare alla versione precedente?", $"Il motore passa da {_m.Updater.Current} a {_m.Updater.PreviousTag}. Potrai rimettere quella attuale nello stesso modo.", "Torna indietro", "Annulla") != 0) return;
            await _m.Server.StopAsync();
            await Task.Run(_m.Updater.Rollback);
            await AfterChangeAsync();
        }
        catch (Exception e) when (e is CiakException or IOException or UnauthorizedAccessException) { await _m.TellAsync("Non sono riuscito a tornare indietro", e.Message); if (!_m.Server.IsRunning) await _m.ReloadAsync(false); }
        finally { IsUpdating = false; RaiseAll(); }
    }

    private async Task AfterChangeAsync()
    {
        // I rimedi imparati valgono per la versione con cui sono stati provati.
        S.LearnedRemedies.Clear();
        S.Timings.Clear();
        _m.Generator.ForgetDevice();
        var fresh = await _m.ReloadAsync(true);
        UpdateText = $"Motore {_m.Updater.Current} pronto.";
        await _m.TellAsync("Motore cambiato", fresh.Count == 0 ? $"Ora usi {_m.Updater.Current}. Nessun modello video nuovo." : $"Ora usi {_m.Updater.Current}. Modelli video che prima non c'erano:\n\n" + string.Join("\n", fresh.Select(r => $"• {r.Name}")) + "\n\nLi trovi nella pagina Modelli.");
    }

    private static string? PickFolder(string start)
    {
        var d = new OpenFolderDialog { Title = "Scegli la cartella" };
        if (Directory.Exists(start)) d.InitialDirectory = start;
        return d.ShowDialog() == true ? d.FolderName : null;
    }
}
