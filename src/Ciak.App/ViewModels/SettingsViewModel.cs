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
        ResetAdvanced = new(() => Edit(a => (a.Steps, a.Cfg, a.Sampler, a.Scheduler, a.FlowShift) = (null, null, null, null, null)), () => !A.IsEmpty);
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

    public IReadOnlyList<Choice<Quality>> Qualities => [.. Enum.GetValues<Quality>().Select(q => new Choice<Quality>(q, q.Label(), QualityDetail(q)))];
    private string QualityDetail(Quality q)
    {
        if (Recipe is not { } r) return "";
        var (w, h) = Profiles.Resolution(r, q, S.Aspect);
        bool missing = _m.Generate.SelectedSet?.NeedsBaseDownload(q) == true;
        return $"{w}×{h}" + (q == Quality.Massima ? missing ? ", to download" : r.IsDistilled ? "" : ", more steps" : "");
    }
    public Quality Quality { get => S.Quality; set { if (S.Quality != value) { S.Quality = value; Changed(); } } }
    public string QualityNote => S.Quality == Quality.Massima && _m.Generate.SelectedSet?.NeedsBaseDownload(Quality.Massima) == true
        ? "\"Maximum\" needs the Wan 2.2 5B base model (5.4 GB): you can download it from the Models page. It does 60 calculations instead of 3, so it takes much longer."
        : "";

    public int MaxSeconds => Recipe is { } r ? Frames.MaxSeconds(r) : 30;
    public int Duration { get => Math.Min(S.DurationSeconds, MaxSeconds); set { if (S.DurationSeconds != value) { S.DurationSeconds = value; Changed(); } } }
    public string DurationNote
    {
        get
        {
            if (Recipe is not { } r) return "";
            var p = Frames.Plan(r, S.DurationSeconds, S.Fps);
            var t = $"{p.TotalFrames} frames at {p.Fps} fps.";
            if (p.IsChained) t += $" The video will be made of {p.Segments.Count} parts joined together: after a few parts, colours and subject may change.";
            else if (!r.CanChain) t += " This model can't join several parts, so it stops at 5 seconds.";
            return t;
        }
    }

    public IReadOnlyList<Choice<Aspect>> Aspects { get; } = [new(Aspect.Orizzontale, "16:9 landscape"), new(Aspect.Verticale, "9:16 portrait"), new(Aspect.Quadrato, "1:1 square")];
    public Aspect Aspect { get => S.Aspect; set { if (S.Aspect != value) { S.Aspect = value; Changed(); } } }

    public IReadOnlyList<Choice<int>> FpsChoices => [new(0, Recipe is { } r ? $"Model's native rate ({r.NativeFps})" : "Model's native rate"), new(16, "16"), new(24, "24")];
    public int Fps { get => S.Fps; set { if (S.Fps != value) { S.Fps = value; Changed(); } } }
    public string FpsNote => Recipe?.Constraints.FixedFps is { } f ? $"This model always works at {f} fps." : "";

    public bool FixedSeed { get => S.FixedSeed; set { if (S.FixedSeed != value) { S.FixedSeed = value; Changed(); } } }
    public string Seed { get => S.Seed.ToString(CultureInfo.InvariantCulture); set { if (long.TryParse(value, out var v) && v is >= 0 and <= int.MaxValue) { S.Seed = v; Changed(); } else Raise(); } }

    public string NegativePrompt { get => S.NegativePrompt; set { if (S.NegativePrompt != value) { S.NegativePrompt = value; Changed(); } } }
    public bool NegativeWorks => _m.Generate.SelectedSet is not { } s || VideoRequest.From(S, s, "").Profile.NegativePromptWorks;
    public string NegativeNote => NegativeWorks ? "For example: blurry, text, watermark." : "This field has no effect with the fast model, because it works at CFG 1. It works with \"Maximum\" quality.";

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
    public IReadOnlyList<Choice<MemoryMode>> MemoryModes { get; } = [new(MemoryMode.Automatica, "Automatic"), new(MemoryMode.Risparmio, "Saver: slower, leaves about 1 GB of VRAM free")];
    public MemoryMode Memory { get => S.Memory; set { if (S.Memory != value) { S.Memory = value; Changed(); } } }

    // ---- avanzate: vuoto = valore del profilo ----
    private const string FromProfile = "From profile";
    public IReadOnlyList<string> Samplers => [FromProfile, .. _m.Options.Samplers];
    public IReadOnlyList<string> Schedulers => [FromProfile, .. _m.Options.Schedulers];
    /// <summary>Copia dei valori del modello scelto: ogni modifica passa da <see cref="Edit"/>.</summary>
    private AdvancedSettings A => _m.Generate.SelectedSet is { } s ? S.AdvancedFor(s, S.Quality) : new();
    private void Edit(Action<AdvancedSettings> change)
    {
        if (_m.Generate.SelectedSet is { } s) { var a = A; change(a); S.SetAdvanced(s, S.Quality, a); }
        Changed();
    }
    public bool HasModel => _m.Generate.SelectedSet is not null;
    public string AdvancedTarget => _m.Generate.SelectedSet is { } s ? $"These values apply only to {s.Recipe.Name} ({s.DiffusionFor(S.Quality)?.Name ?? "model to download"})." : "Add a model first: these values are kept separately for each one.";
    public string Sampler { get => A.Sampler is { Length: > 0 } x ? x : FromProfile; set { if (value is null || value == Sampler) return; Edit(a => a.Sampler = value == FromProfile ? null : value); } }
    public string Scheduler { get => A.Scheduler is { Length: > 0 } x ? x : FromProfile; set { if (value is null || value == Scheduler) return; Edit(a => a.Scheduler = value == FromProfile ? null : value); } }
    public string Steps { get => A.Steps?.ToString() ?? ""; set => Edit(a => { if (value.Trim() == "") a.Steps = null; else if (int.TryParse(value, out var v) && v is >= 1 and <= 200) a.Steps = v; }); }
    public string Cfg { get => Show(A.Cfg); set => Edit(a => { if (Read(value, 0, 50, out var v)) a.Cfg = v; }); }
    public string FlowShift { get => Show(A.FlowShift); set => Edit(a => { if (Read(value, 0, 100, out var v)) a.FlowShift = v; }); }
    private bool IsFastModel => _m.Generate.SelectedSet is { } s && (s.DiffusionFor(S.Quality)?.IsFast == true || s.Recipe.Defaults.CustomSigmas is { Count: > 0 });
    public string AdvancedNote => A.IsEmpty ? "Empty fields use the right values for the chosen model and quality."
        : IsFastModel ? "You have changed some values. With a fast model, values other than the profile's ruin the video without giving any error." : "You have changed some values for this model.";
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
    public string RollbackText => _m.Updater.CanRollback ? $"Go back to {_m.Updater.PreviousTag}" : "No previous version";

    private async Task UpdateAsync()
    {
        IsUpdating = true;
        try
        {
            UpdateText = "Looking for a new version...";
            var r = await _m.Updater.LatestAsync();
            if (r.Tag == _m.Updater.Current) { UpdateText = "You already have the latest version."; return; }
            if (await _m.AskAsync("Update the engine?", $"Current version: {_m.Updater.Current}\nNew version: {r.Tag} ({Labels.Gb(r.Size)})\n\nOn some AMD cards, certain versions have turned out to be much slower. The current one is kept, so you can go back.", "Update", "Cancel") != 0) { UpdateText = ""; return; }
            await _m.Server.StopAsync();
            await _m.Updater.InstallAsync(r, new Progress<DownloadProgress>(p => UpdateText = $"Downloading {Labels.Gb(p.Done)} of {Labels.Gb(p.Total)}"));
            await AfterChangeAsync();
        }
        catch (Exception e) when (e is CiakException or IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException) { UpdateText = ""; await _m.TellAsync("Update failed", e.Message); if (!_m.Server.IsRunning) await _m.ReloadAsync(false); }
        finally { IsUpdating = false; RaiseAll(); }
    }

    private async Task RollbackAsync()
    {
        IsUpdating = true;
        try
        {
            if (await _m.AskAsync("Go back to the previous version?", $"The engine changes from {_m.Updater.Current} to {_m.Updater.PreviousTag}. You can restore the current one in the same way.", "Go back", "Cancel") != 0) return;
            await _m.Server.StopAsync();
            await Task.Run(_m.Updater.Rollback);
            await AfterChangeAsync();
        }
        catch (Exception e) when (e is CiakException or IOException or UnauthorizedAccessException) { await _m.TellAsync("Couldn't go back", e.Message); if (!_m.Server.IsRunning) await _m.ReloadAsync(false); }
        finally { IsUpdating = false; RaiseAll(); }
    }

    private async Task AfterChangeAsync()
    {
        // I rimedi imparati valgono per la versione con cui sono stati provati.
        S.LearnedRemedies.Clear();
        S.Timings.Clear();
        _m.Generator.ForgetDevice();
        var fresh = await _m.ReloadAsync(true);
        UpdateText = $"Engine {_m.Updater.Current} ready.";
        await _m.TellAsync("Engine changed", fresh.Count == 0 ? $"You are now using {_m.Updater.Current}. No new video models." : $"You are now using {_m.Updater.Current}. Video models that weren't there before:\n\n" + string.Join("\n", fresh.Select(r => $"• {r.Name}")) + "\n\nYou'll find them on the Models page.");
    }

    private static string? PickFolder(string start)
    {
        var d = new OpenFolderDialog { Title = "Choose the folder" };
        if (Directory.Exists(start)) d.InitialDirectory = start;
        return d.ShowDialog() == true ? d.FolderName : null;
    }
}
