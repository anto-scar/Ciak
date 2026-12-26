using System.IO;
using System.Net.Http;
using Ciak.Core;
using Microsoft.Win32;

namespace Ciak.App.ViewModels;

public sealed record SetRow(ModelSet Set, bool IsNew)
{
    public string Title => Set.Title;
    public string Description => Set.Recipe.Description;
    public string Status => Set.IsReady ? "Ready" : char.ToUpper(Set.Status[0]) + Set.Status[1..];
    public bool IsReady => Set.IsReady;
    public string? Url => Set.Recipe.ModelUrl;
    public string Id => Set.Recipe.Id;
}

public sealed class FileRow(ModelFile f, string? problem, ModelsViewModel owner)
{
    public ModelFile File { get; } = f;
    public string Name => File.Name;
    public string Info => $"{File.Category} · {Labels.Gb(File.Size)}";
    public string Detail => problem ?? File.Detail;
    public bool IsOk => problem is null;
    public bool CanBeFast => File.Kind == FileKind.Wan5B;
    public bool CanAssign => File.Kind is FileKind.NonRiconosciuto or FileKind.ModelloDiTesto;
    public bool IsFast { get => File.IsFast; set => owner.SetFast(File, value); }
}

public sealed record HiddenRow(string Id, string Name);

public sealed class ModelsViewModel : Observable
{
    private readonly MainViewModel _m;
    private CancellationTokenSource? _cts;

    public ModelsViewModel(MainViewModel m)
    {
        _m = m;
        AddFiles = new(async () =>
        {
            var d = new OpenFileDialog { Title = "Choose the model files", Multiselect = true, Filter = "Models (*.gguf, *.safetensors)|*.gguf;*.safetensors" };
            if (d.ShowDialog() == true) await ImportAsync(d.FileNames);
        }, () => !IsBusy);
        Refresh_ = new(async () => { IsBusy = true; try { BusyText = "Reading files and models again..."; await _m.RescanAsync(); } finally { IsBusy = false; } }, () => !IsBusy);
        DownloadSet = new(async () => await DownloadAsync(DownloadCatalog.Recommended), () => !IsBusy);
        DownloadBase = new(async () => await DownloadAsync([.. DownloadCatalog.Recommended, DownloadCatalog.MaxQuality]), () => !IsBusy);
        CancelBusy = new(() => _cts?.Cancel(), () => _cts is { IsCancellationRequested: false });
        Remove = new(async p => { if (p is FileRow r) await RemoveAsync(r.File); }, _ => !IsBusy && !_m.Generate.IsWorking);
        Assign = new(async p => { if (p is FileRow r) await AssignAsync(r.File); }, _ => !IsBusy);
        Hide = new(p => { if (p is SetRow r) { _m.Settings.HiddenRecipes.Add(r.Id); _m.Save(); _m.Rebuild(); } });
        Unhide = new(p => { if (p is HiddenRow r) { _m.Settings.HiddenRecipes.Remove(r.Id); _m.Save(); _m.Rebuild(); } });
        OpenUrl = new(p => { if (p is string u && u.StartsWith("https://", StringComparison.Ordinal)) MainViewModel.Shell(u); });
    }

    public Command AddFiles { get; }
    public Command Refresh_ { get; }
    public Command DownloadSet { get; }
    public Command DownloadBase { get; }
    public Command CancelBusy { get; }
    public Command Remove { get; }
    public Command Assign { get; }
    public Command Hide { get; }
    public Command Unhide { get; }
    public Command OpenUrl { get; }

    private string Dir => _m.Settings.ModelDirs[0];

    public IReadOnlyList<SetRow> Mine { get; private set; } = [];
    public IReadOnlyList<SetRow> Others { get; private set; } = [];
    public IReadOnlyList<HiddenRow> Hidden { get; private set; } = [];
    public IReadOnlyList<FileRow> Files { get; private set; } = [];
    public bool HasFiles => Files.Count > 0;
    public bool HasHidden => Hidden.Count > 0;
    public string OthersTitle => $"Other supported models ({Others.Count})";
    public bool NeedsRecommended { get; private set; }
    public bool NeedsBase { get; private set; }
    public string RecommendedText { get; private set; } = "";

    public void Refresh()
    {
        var s = _m.Settings;
        var rows = _m.Sets.Select(x => new SetRow(x, RecipeGroups.IsUntried(x.Recipe, s))).ToList();
        // In primo piano il set consigliato, le novità e i modelli per cui c'è già il file principale.
        bool Front(SetRow r) => r.IsReady || r.IsNew || r.Id == "wan22-ti2v-5b" || r.Set.Files.ContainsKey("diffusion_model");
        Mine = [.. rows.Where(Front).OrderByDescending(r => r.IsReady)];
        Others = [.. rows.Where(r => !Front(r))];
        Hidden = [.. _m.Recipes.Where(r => s.HiddenRecipes.Contains(r.Id)).Select(r => new HiddenRow(r.Id, r.Name))];
        Files = [.. _m.Files.Select(f => new FileRow(f, _m.Recipes.Count == 0 ? null : ModelLibrary.Problem(f, _m.Sets, _m.Recipes, s), this))];

        var set = _m.Sets.FirstOrDefault(x => x.Recipe.Id == "wan22-ti2v-5b");
        var missing = Downloader.Missing(DownloadCatalog.Recommended, Dir);
        NeedsRecommended = set is null ? missing.Count > 0 : !set.IsReady || (set.FastFile is null && set.BaseFile is null);
        NeedsBase = !NeedsRecommended && set?.BaseFile is null && Downloader.Missing([DownloadCatalog.MaxQuality], Dir).Count > 0;
        RecommendedText = $"FastWan 2.2 5B with its text encoder and VAE: the right set for an 8 GB card. To download: {string.Join(", ", missing.Select(i => i.Nome))} ({Labels.Gb(Downloader.BytesToGet(missing, Dir))}).";
        RaiseAll();
    }

    public void SetFast(ModelFile f, bool fast)
    {
        if (fast == ModelLibrary.LooksFast(f.Name)) _m.Settings.FastOverrides.Remove(f.Name); else _m.Settings.FastOverrides[f.Name] = fast;
        _m.Save();
        _ = _m.RescanAsync();
    }

    private bool _busy;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value) && !value) { BusyText = ""; BusyPercent = 0; } } }
    private string _busyText = "";
    public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
    private double _busyPercent;
    public double BusyPercent { get => _busyPercent; private set => Set(ref _busyPercent, value); }

    private async Task DownloadAsync(IReadOnlyList<DownloadItem> items)
    {
        if (IsBusy) return;
        IsBusy = true;
        _cts = new();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string file = ""; long start = 0;
        try
        {
            await new Downloader().GetAllAsync(items, Dir, new Progress<DownloadProgress>(p =>
            {
                if (p.File != file) { file = p.File; start = p.Done; sw.Restart(); }
                BusyPercent = p.Total > 0 ? 100.0 * p.Done / p.Total : 0;
                double speed = sw.Elapsed.TotalSeconds > 1 ? (p.Done - start) / sw.Elapsed.TotalSeconds : 0;
                BusyText = p.Phase == DownloadPhase.Verifico ? $"Checking {p.File}" : $"Downloading {p.File}: {Labels.Gb(p.Done)} of {Labels.Gb(p.Total)}" + (speed > 0 ? $" · {speed / 1e6:N0} MB/s" : "");
            }), _cts.Token);
            await _m.RescanAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is CiakException or HttpRequestException or IOException or UnauthorizedAccessException) { await _m.TellAsync("Download failed", e.Message); }
        finally { _cts.Dispose(); _cts = null; IsBusy = false; Refresh(); }
    }

    public async Task ImportAsync(IEnumerable<string> paths)
    {
        if (IsBusy) return;
        IsBusy = true;
        _cts = new();
        try
        {
            foreach (var path in paths.Where(File.Exists))
            {
                var name = Path.GetFileName(path);
                if (!ModelLibrary.IsModelFile(path)) { await _m.TellAsync(name, "This is not a model: .gguf or .safetensors files are needed."); continue; }
                BusyText = $"Reading {name}";
                var info = await Task.Run(() => ModelLibrary.Describe(path, "", _m.Settings));
                var category = ModelLibrary.CategoryOf(info.Kind);
                SlotAssignment? assign = null;
                if (category is null)
                {
                    if (info.Kind is not (FileKind.NonRiconosciuto or FileKind.ModelloDiTesto)) { await _m.TellAsync(name, info.Detail + "\n\nIt was not added."); continue; }
                    if (await AskSlotAsync(info) is not { } a) continue;
                    (assign, category) = a;
                }
                try { await ImportOneAsync(path, category); }
                catch (Exception e) when (e is CiakException or IOException or UnauthorizedAccessException) { await _m.TellAsync($"{name} not added", e.Message); continue; }
                if (assign is not null) SaveAssignment(name, assign);
            }
        }
        catch (OperationCanceledException) { }
        finally { _cts.Dispose(); _cts = null; IsBusy = false; }
        await _m.RescanAsync();
    }

    private async Task ImportOneAsync(string path, string category)
    {
        var method = ImportMethod.HardLink;
        if (!ModelImporter.CanHardLink(path, Dir))
        {
            int c = await _m.AskAsync(Path.GetFileName(path), $"The file is on another drive ({Labels.Gb(new FileInfo(path).Length)}). Do you want to copy it to the models folder or move it?", "Copy", "Move", "Cancel");
            if (c is not (0 or 1)) return;
            method = c == 0 ? ImportMethod.Copia : ImportMethod.Sposta;
        }
        var p = new Progress<double>(v => { BusyPercent = 100 * v; BusyText = $"{(method == ImportMethod.Sposta ? "Moving" : "Copying")} {Path.GetFileName(path)}"; });
        var token = _cts!.Token;
        await Task.Run(() => ModelImporter.ImportAsync(path, Dir, category, method, p, token));
    }

    /// <summary>Chiede a quale ricetta e slot appartiene un file. Un modello di testo può andare solo in uno slot "llm".</summary>
    private async Task<(SlotAssignment, string)?> AskSlotAsync(ModelFile f)
    {
        bool text = f.Kind == FileKind.ModelloDiTesto;
        var recipes = _m.Recipes.Where(r => RecipeGroups.IsVisible(r, _m.Settings) && (!text || r.Slot("llm") is not null)).ToList();
        if (recipes.Count == 0) { await _m.TellAsync(f.Name, f.Detail); return null; }
        var d = new DialogViewModel(f.Name, f.Detail + (text ? " If you want, you can add it only as a helper for one of the models below, which need one." : " Choose which model it belongs to and which part it is: this is usually written on the page you downloaded it from."), "Add", "Don't add")
        { Recipes = recipes, SlotFilter = r => text ? r.Slots.Where(s => s.Id == "llm") : r.Slots };
        // Con più modelli possibili non se ne propone uno: accettare il primo per sbaglio assegna il file a quello sbagliato.
        if (recipes.Count == 1) d.Recipe = recipes[0];
        if (await _m.AskAsync(d) != 0 || d.Recipe is null || d.Slot is null) return null;
        return (new(d.Recipe.Id, d.Slot.Id), d.Slot.Categories.FirstOrDefault() ?? "diffusion_models");
    }

    private void SaveAssignment(string name, SlotAssignment a)
    {
        var l = _m.Settings.Assignments.TryGetValue(name, out var x) ? x : _m.Settings.Assignments[name] = [];
        if (!l.Contains(a)) l.Add(a);
        _m.Save();
    }

    private async Task AssignAsync(ModelFile f)
    {
        if (await AskSlotAsync(f) is not { } a) return;
        try
        {
            if (!a.Item2.Equals(f.Category, StringComparison.OrdinalIgnoreCase))
            {
                var root = _m.Settings.ModelDirs.First(d => f.Path.StartsWith(d, StringComparison.OrdinalIgnoreCase));
                var target = Path.Combine(root, a.Item2, f.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(f.Path, target);
            }
            SaveAssignment(f.Name, a.Item1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await _m.TellAsync("Can't move the file", e.Message); }
        await _m.RescanAsync();
    }

    private async Task RemoveAsync(ModelFile f)
    {
        bool linked = FileLinks.Count(f.Path) > 1;
        var text = linked ? "The file is removed from the app's folder. The original you added stays where it is."
            : $"The file ({Labels.Gb(f.Size)}) is permanently deleted from the disk, because this is the only copy the app knows about.";
        if (await _m.AskAsync($"Remove {f.Name}?", text, linked ? "Remove" : "Delete", "Cancel") != 0) return;
        try
        {
            // Il motore può tenere aperto il file: lo fermo, ripartirà da solo.
            await _m.Server.StopAsync();
            File.Delete(f.Path);
            _m.Settings.Assignments.Remove(f.Name);
            _m.Settings.FastOverrides.Remove(f.Name);
            _m.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await _m.TellAsync("Can't remove the file", e.Message); }
        await _m.ReloadAsync(false);
    }
}
