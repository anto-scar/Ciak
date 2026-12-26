using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ciak.Core;

namespace Ciak.App.ViewModels;

public sealed class QueueItem(VideoRequest request) : Observable
{
    public VideoRequest Request { get; } = request;
    public string Prompt => Request.Prompt;
    public string Summary => Labels.Summary(Request);
    private string _state = "Waiting";
    public string State { get => _state; set => Set(ref _state, value); }
}

/// <summary>Una casella del ciak con le impostazioni.</summary>
public sealed record SlateCell(string Label, string Value);

public sealed class GenerateViewModel : Observable
{
    private const long OthersLimit = 2L << 30;
    private readonly MainViewModel _m;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private CancellationTokenSource? _cts;
    private VideoRequest? _last;
    private bool _starting;

    public GenerateViewModel(MainViewModel m)
    {
        _m = m;
        GenerateCommand = new(async () => { if (IsWorking) Cancel(); else await EnqueueAsync(FromScreen()); }, () => IsWorking ? !IsCancelling : CanAdd);
        AddCommand = new(async () => await EnqueueAsync(FromScreen()), () => IsWorking && CanAdd);
        RemoveCommand = new(p => { if (p is QueueItem q) Queue.Remove(q); Raise(nameof(HasQueue)); });
        SameSeedCommand = new(async () => { if (_last is { } l) await EnqueueAsync(FromScreen(l.Seed)); }, () => _last is not null && CanAdd);
        VariantCommand = new(async () => { if (_last is { } l) await EnqueueAsync(l with { Seed = VideoRequest.NewSeed() }); }, () => _last is not null);
        OpenFolderCommand = new(() => { if (ResultFile is { } f) MainViewModel.ShowInFolder(f); });
        OpenFileCommand = new(() => { if (ResultFile is { } f && File.Exists(f)) MainViewModel.Shell(f); });
        GoSettings = new(() => _m.Page = 2);
        GoModels = new(() => _m.Page = 1);
        _timer = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, async (_, _) => await TickAsync(), Dispatcher.CurrentDispatcher);
    }

    public Command GenerateCommand { get; }
    public Command AddCommand { get; }
    public Command RemoveCommand { get; }
    public Command SameSeedCommand { get; }
    public Command VariantCommand { get; }
    public Command OpenFolderCommand { get; }
    public Command OpenFileCommand { get; }
    public Command GoSettings { get; }
    public Command GoModels { get; }
    public Command OpenLog => _m.OpenLog;

    private string _prompt = "";
    public string Prompt { get => _prompt; set => Set(ref _prompt, value); }

    public ObservableCollection<QueueItem> Queue { get; } = [];
    public bool HasQueue => Queue.Count > 0;

    public IReadOnlyList<ModelSet> ReadySets { get; private set; } = [];
    public bool HasSets => ReadySets.Count > 0;
    public bool ShowInvite => !HasSets;
    public string InviteText => _m.EngineError is not null ? "The engine is not available: " + _m.EngineError
        : _m.Recipes.Count == 0 ? "Preparing the list of models..."
        : "No model is ready yet. " + (_m.Sets.FirstOrDefault(s => s.Recipe.Id == "wan22-ti2v-5b") is { } w ? $"Recommended set: {w.Status}. " : "") + "Download the recommended set or add your own files.";

    private ModelSet? _set;
    public ModelSet? SelectedSet
    {
        get => _set;
        set
        {
            // Quando l'elenco viene ricostruito la casella azzera la scelta da sola: non è una decisione dell'utente.
            if (value is null && HasSets) return;
            if (!Set(ref _set, value) || value is null) return;
            if (_m.Settings.LastSetKey != value.Key) { _m.Settings.LastSetKey = value.Key; _m.Save(); }
            RaiseSummary();
            _m.SettingsPage.Refresh();
        }
    }

    public string Summary => SelectedSet is { } s ? Labels.Summary(VideoRequest.From(_m.Settings, s, "")) : Labels.Summary(_m.Settings);
    public IReadOnlyList<SlateCell> Slate
    {
        get
        {
            var s = _m.Settings;
            var q = SelectedSet is { } set ? VideoRequest.From(s, set, "") : null;
            int seconds = q is null ? s.DurationSeconds : Math.Min(q.Seconds, Frames.MaxSeconds(q.Set.Recipe));
            return [new("Quality", s.Quality.Label()), new("Length", $"{seconds} s"), new("Shape", Labels.AspectName(s.Aspect)), new("Rate", q is not null ? $"{q.Plan.Fps} fps" : s.Fps > 0 ? $"{s.Fps} fps" : "auto")];
        }
    }
    public string SlateNote => SelectedSet is { } set && VideoRequest.From(_m.Settings, set, "") is var q ? $"{q.Profile.Width}×{q.Profile.Height} · {q.Plan.TotalFrames} frames" : "";
    // Il riquadro vuoto ha già le proporzioni del video che si sta per fare.
    public double FrameWidth => _m.Settings.Aspect switch { Aspect.Orizzontale => 384, Aspect.Verticale => 162, _ => 240 };
    public double FrameHeight => _m.Settings.Aspect switch { Aspect.Orizzontale => 216, Aspect.Verticale => 288, _ => 240 };
    /// <summary>Avviso per i video lunghi, visibile prima di generare.</summary>
    public string? LengthNotice => SelectedSet is not { } s ? null
        : VideoRequest.From(_m.Settings, s, "").Plan is { IsChained: true } p ? $"The video is made of {p.Segments.Count} parts joined together: after a few parts, colours and subject may change."
        : _m.Settings.DurationSeconds > Frames.MaxSeconds(s.Recipe) ? $"This model can make at most {Frames.MaxSeconds(s.Recipe)} seconds." : null;

    private void RaiseSummary() { foreach (var p in new[] { nameof(Summary), nameof(LengthNotice), nameof(Slate), nameof(SlateNote), nameof(FrameWidth), nameof(FrameHeight) }) Raise(p); }

    public void Refresh()
    {
        ReadySets = [.. _m.Sets.Where(s => s.IsReady)];
        var keep = _set?.Key ?? _m.Settings.LastSetKey;
        _set = ReadySets.FirstOrDefault(s => s.Key == keep) ?? ReadySets.FirstOrDefault(s => s.Recipe.Id == "wan22-ti2v-5b") ?? ReadySets.FirstOrDefault();
        foreach (var p in new[] { nameof(ReadySets), nameof(HasSets), nameof(ShowInvite), nameof(InviteText), nameof(SelectedSet) }) Raise(p);
        RaiseSummary();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private bool CanAdd => !_starting && SelectedSet is not null && !string.IsNullOrWhiteSpace(Prompt);
    private VideoRequest? FromScreen(long? seed = null) => SelectedSet is { } s ? VideoRequest.From(_m.Settings, s, Prompt, seed) : null;

    // ---- stato del lavoro ----
    private bool _working;
    public bool IsWorking { get => _working; private set { if (Set(ref _working, value)) { Raise(nameof(MainButton)); Raise(nameof(ShowPlaceholder)); } } }
    private bool _cancelling;
    public bool IsCancelling { get => _cancelling; private set { if (Set(ref _cancelling, value)) Raise(nameof(MainButton)); } }
    public string MainButton => IsCancelling ? "Cancelling..." : IsWorking ? "Cancel" : "Generate";
    private string _stage = "";
    public string StageText { get => _stage; private set => Set(ref _stage, value); }
    private string? _notice;
    public string? Notice { get => _notice; private set => Set(ref _notice, value); }
    private string _time = "";
    public string TimeText { get => _time; private set => Set(ref _time, value); }
    private double _progress;
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    private bool _indeterminate;
    public bool IsIndeterminate { get => _indeterminate; private set => Set(ref _indeterminate, value); }
    private BitmapImage? _preview;
    public BitmapImage? Preview { get => _preview; private set { if (Set(ref _preview, value)) { Raise(nameof(ShowPlaceholder)); Raise(nameof(ShowFrame)); } } }
    private string? _result;
    public string? ResultFile { get => _result; private set { if (Set(ref _result, value)) { Raise(nameof(ResultUri)); Raise(nameof(ShowPlaceholder)); Raise(nameof(ShowFrame)); } } }
    /// <summary>Il file da riprodurre: per i WebM è una copia MP4, eliminata al prossimo avvio insieme alla cartella "lavoro".</summary>
    public Uri? ResultUri => _result is null ? null : new Uri(_playable ?? _result);
    private string? _playable;
    private string _resultText = "";
    public string ResultText { get => _resultText; private set => Set(ref _resultText, value); }
    public bool ShowFrame => ResultFile is null && Preview is null;
    public bool ShowPlaceholder => !IsWorking && ResultFile is null && Preview is null;
    private string? _error;
    public string? Error { get => _error; private set => Set(ref _error, value); }
    private string _vram = "";
    public string VramText { get => _vram; private set => Set(ref _vram, value); }
    private double _vramPercent;
    public double VramPercent { get => _vramPercent; private set => Set(ref _vramPercent, value); }

    private const double SlowVideo = 600;
    private double? _estimate;
    private TimeEstimator _live = new();
    private string? _remedyNotice, _slowNotice;
    private bool _stepsCanChange;

    private async Task TickAsync()
    {
        if (IsWorking) UpdateTime();
        var name = GpuDevices.Choose(_m.Devices, _m.Settings.GpuName)?.Name;
        if (name is null) return;
        if (await Task.Run(() => _m.GpuMemory.Read(name)) is { } u)
        {
            VramText = $"VRAM {(double)u.Used / (1L << 30):N1} of {(double)u.Total / (1L << 30):N1} GB";
            VramPercent = u.Total > 0 ? 100.0 * u.Used / u.Total : 0;
        }
    }

    private void UpdateTime()
    {
        var t = $"Elapsed {Labels.Time(_clock.Elapsed)}";
        double now = _clock.Elapsed.TotalSeconds;
        double? live = _live.Remaining(now), known = _estimate - now;
        // Il tempo della volta scorsa comprende tutto, ma se questa volta va più piano conta la misura in corso.
        if (known > (live ?? 0)) t += $" · about {Labels.Time(TimeSpan.FromSeconds(known.Value))} left";
        else if (live > 0) t += $" · about {Labels.Time(TimeSpan.FromSeconds(live.Value))} left" + (_live.FramesExcluded ? ", plus creating the frames" : "");
        else if (known is not null) t += " · almost done";
        TimeText = t;
        if (live is { } l) _slowNotice = now + l <= SlowVideo ? null
            : $"This video needs about {Math.Round((now + l) / 60)} minutes in total{(_live.FramesExcluded ? ", plus the time to create the frames" : "")}. You can cancel it and choose a lower quality or a shorter duration" + (_stepsCanChange ? ", or fewer steps in Settings → Advanced." : ".");
        Notice = _remedyNotice ?? _slowNotice;
    }

    public async Task EnqueueAsync(VideoRequest? q)
    {
        if (q is null || _starting) return;
        Error = null;
        _starting = true;
        try
        {
            if (q.Set.NeedsBaseDownload(q.Quality))
            {
                if (await _m.AskAsync("The model for \"Maximum\" is missing", "\"Maximum\" quality uses the Wan 2.2 5B base model (5.4 GB), which isn't here yet. Do you want to download it?", "Download", "Not now") == 0)
                {
                    _m.Page = 1;
                    _m.Models.DownloadBase.Execute(null);
                }
                return;
            }
            if (!IsWorking && !await ResourcesOkAsync(q)) return;
            Queue.Add(new(q));
            Raise(nameof(HasQueue));
        }
        finally { _starting = false; }
        if (!IsWorking) await RunQueueAsync();
    }

    /// <summary>Avvisa se altri programmi occupano la VRAM o se la RAM libera non basta per il set.</summary>
    private async Task<bool> ResourcesOkAsync(VideoRequest q)
    {
        var name = GpuDevices.Choose(_m.Devices, _m.Settings.GpuName)?.Name ?? "";
        var u = await Task.Run(() => _m.GpuMemory.Read(name));
        if (u is not null && u.OthersThan(_m.Server.ProcessId) is var others && others > OthersLimit)
        {
            var top = u.Processes.Where(p => p.Pid != _m.Server.ProcessId).GroupBy(p => p.Name).Select(g => (g.Key, Bytes: g.Sum(p => p.Bytes))).OrderByDescending(p => p.Bytes).Take(4);
            var list = string.Join("\n", top.Select(p => $"• {Labels.Program(p.Key)}: {Labels.Gb(p.Bytes)}"));
            if (await _m.AskAsync("The graphics card memory is in use", $"Other programs are using {Labels.Gb(others)} of VRAM:\n\n{list}\n\nIf you have a model loaded in LM Studio, unload it before continuing. Otherwise generation may be very slow or fail.", "Generate anyway", "Cancel") != 0) return false;
        }
        long need = q.Set.TotalBytes(q.Quality), free = SystemMemory.FreeRamWith(_m.Server.ProcessId);
        if (!_m.Server.IsRunning || q.Set.Key != _lastKey)
            if (need > free && await _m.AskAsync("Low free RAM", $"This model's files take {Labels.Gb(need)}, but only {Labels.Gb(free)} of RAM is free. It may work, but slowly. Closing other programs helps.", "Generate anyway", "Cancel") != 0) return false;
        return true;
    }
    private string? _lastKey;

    private async Task RunQueueAsync()
    {
        IsWorking = true;
        try
        {
            while (Queue.FirstOrDefault() is { } item)
            {
                Queue.RemoveAt(0);
                Raise(nameof(HasQueue));
                await RunOneAsync(item.Request);
            }
        }
        finally
        {
            IsWorking = false;
            // Senza un clic WPF non si accorge che i pulsanti sono di nuovo utilizzabili.
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task RunOneAsync(VideoRequest q)
    {
        _cts = new();
        _clock.Restart();
        _estimate = _m.Settings.Timings.TryGetValue(q.TimingKey, out var t) ? t : null;
        (Preview, ResultFile, Notice, StageText, Progress, IsIndeterminate) = (null, null, null, "Preparing the engine", 0, true);
        (_live, _remedyNotice, _slowNotice) = (new(), null, null);
        // Dove l'elenco dei sigma fa parte del modello, cambiare i passi rovina il video: non va suggerito.
        _stepsCanChange = q.Profile.Sample.Sigmas is null && q.Set.Recipe.Defaults.CustomSigmas is not { Count: > 0 };
        UpdateTime();
        var progress = new Progress<GenProgress>(OnProgress);
        bool wasUntried = RecipeGroups.IsUntried(q.Set.Recipe, _m.Settings);
        try
        {
            var token = _cts.Token;
            var v = await Task.Run(() => _m.Generator.GenerateAsync(q, progress, token));
            _last = q;
            _lastKey = q.Set.Key;
            ResultText = $"{Labels.Summary(q)} · seed {q.Seed} · made in {Labels.Time(v.Elapsed)}";
            Preview = null;
            _playable = await PlayableAsync(v.File);
            ResultFile = v.File;
            await _m.History.AddAsync(q, v);
            if (wasUntried) _m.Rebuild();
        }
        catch (OperationCanceledException) { Preview = null; ResultText = ""; }
        catch (GenerationException e) when (e.NeedsImage)
        {
            Fail(e.Message);
            if (await _m.AskAsync("This model doesn't start from text", $"{q.Set.Recipe.Name} needs a starting image, which this version can't load. Do you want to hide it from the list?", "Hide", "Keep it visible") == 0)
            {
                _m.Settings.HiddenRecipes.Add(q.Set.Recipe.Id);
                _m.Save();
                _m.Rebuild();
            }
        }
        catch (GenerationException e) when (e.SuggestLowerResolution && q.Quality != Quality.Bozza)
        {
            Fail(e.Message);
            var lower = q.Quality == Quality.Veloce ? Quality.Bozza : Quality.Veloce;
            var (w, h) = Profiles.Resolution(q.Set.Recipe, lower, q.Aspect);
            if (await _m.AskAsync("Resolution too high", $"{e.Message}\n\nDo you want to try again with \"{lower.Label()}\" quality ({w}×{h})? Your settings stay as you chose them.", $"Try again in {lower.Label()}", "No") == 0)
            {
                Error = null;
                Queue.Insert(0, new(q with { Quality = lower }));
            }
        }
        catch (Exception e) when (e is CiakException or HttpRequestException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Fail(e is CiakException ? e.Message : "Something went wrong: " + e.Message);
        }
        finally
        {
            _clock.Stop();
            _cts.Dispose();
            _cts = null;
            (IsCancelling, Notice, StageText, TimeText) = (false, null, "", "");
        }
    }

    private static async Task<string?> PlayableAsync(string file)
    {
        if (!file.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(AppInfo.DataDir, "lavoro")).FullName;
            var mp4 = Path.Combine(dir, $"riproduzione-{Guid.NewGuid():N}.mp4");
            await Task.Run(() => Ffmpeg.PlayableAsync(file, mp4));
            return mp4;
        }
        // Se non riesce resta il pulsante per aprirlo con un altro programma.
        catch (Exception e) when (e is CiakException or IOException or UnauthorizedAccessException) { return null; }
    }

    private void Fail(string text) { Preview = null; Error = text; _m.Server.Note("shown to the user: " + text); }

    private void OnProgress(GenProgress p)
    {
        if (_cts is null || IsCancelling) return;
        StageText = p.Text;
        _remedyNotice = p.Notice;
        _live.Update(_clock.Elapsed.TotalSeconds, p);
        UpdateTime();
        // La barra riguarda il passaggio in corso, non tutto il lavoro: per questo accanto c'è sempre il nome del passaggio.
        IsIndeterminate = p.Total is null or 0;
        Progress = p.Total > 0 ? 100.0 * (p.Done ?? 0) / p.Total.Value : 0;
        if (p.Preview is { } png) Preview = ToImage(png);
    }

    private static BitmapImage? ToImage(byte[] png)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(png); b.EndInit(); b.Freeze();
            return b;
        }
        catch (NotSupportedException) { return null; }
    }

    private void Cancel()
    {
        if (_cts is null) return;
        IsCancelling = true;
        StageText = "Cancelling the current video";
        IsIndeterminate = true;
        _cts.Cancel();
    }
    public void CancelAll() { _timer.Stop(); Queue.Clear(); _cts?.Cancel(); }

    /// <summary>Riporta sulla schermata tutto quello che serve per rifare un video della cronologia.</summary>
    public void Reuse(HistoryEntry e)
    {
        Prompt = e.Prompt;
        // I valori avanzati sono del modello con cui è stato fatto il video: se non c'è più non vanno dati a un altro.
        if (ReadySets.FirstOrDefault(s => s.Key == e.SetKey) is { } s)
        {
            _m.Settings.SetAdvanced(s, e.Quality, e.Advanced);
            _m.Save();
            SelectedSet = s;
        }
        RaiseSummary();
        _m.Page = 0;
    }
}
