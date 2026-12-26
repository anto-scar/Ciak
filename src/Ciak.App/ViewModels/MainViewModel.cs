using System.Diagnostics;
using System.IO;
using System.Net.Http;
using Ciak.Core;

namespace Ciak.App.ViewModels;

public sealed record NavItem(int Page, string Text, string Icon);

/// <summary>Stato comune alle quattro schermate: impostazioni, motore, ricette, file e set.</summary>
public sealed class MainViewModel : Observable, IAsyncDisposable
{
    private readonly SettingsStore _store = new();
    private readonly SemaphoreSlim _dialogs = new(1, 1);
    private readonly SemaphoreSlim _catalog = new(1, 1);

    public Settings Settings { get; }
    public EngineServer Server { get; } = new();
    public VideoGenerator Generator { get; }
    public EngineUpdater Updater { get; } = new();
    public GpuMemory GpuMemory { get; } = new();

    public IReadOnlyList<Recipe> Recipes { get; private set; } = [];
    public IReadOnlyList<ModelFile> Files { get; private set; } = [];
    public IReadOnlyList<ModelSet> Sets { get; private set; } = [];
    public IReadOnlyList<GpuDevice> Devices { get; private set; } = [];
    public EngineOptions Options { get; private set; } = new([], []);

    public GenerateViewModel Generate { get; }
    public ModelsViewModel Models { get; }
    public SettingsViewModel SettingsPage { get; }
    public HistoryViewModel History { get; }

    private int _page;
    public int Page { get => _page; set { if (Set(ref _page, value)) Raise(nameof(PageContent)); } }
    /// <summary>L'ordine del menu; i numeri sono quelli di <see cref="PageContent"/>.</summary>
    public IReadOnlyList<NavItem> Pages { get; } = [new(0, "Generate", "\uE768"), new(3, "History", "\uE81C"), new(1, "Models", "\uE7B8"), new(2, "Settings", "\uE713")];
    public object PageContent => Page switch { 1 => Models, 2 => SettingsPage, 3 => History, _ => Generate };
    public string AppName => AppInfo.Name;

    private string _engineStatus = "Starting the engine...";
    public string EngineStatus { get => _engineStatus; private set { if (Set(ref _engineStatus, value)) { Raise(nameof(EngineReady)); Raise(nameof(EngineLost)); } } }
    public bool EngineReady { get; private set; }
    public bool EngineLost => EngineError is not null;
    private string? _engineError;
    public string? EngineError { get => _engineError; private set { if (Set(ref _engineError, value)) Raise(nameof(EngineLost)); } }
    public Command RetryEngine { get; }
    public Command OpenLog { get; }

    private DialogViewModel? _dialog;
    public DialogViewModel? Dialog { get => _dialog; private set => Set(ref _dialog, value); }

    public MainViewModel()
    {
        Settings = _store.Load();
        Generator = new(Server, Settings, Save);
        RetryEngine = new(async () => await ReloadAsync(true));
        OpenLog = new(ShowLog);
        History = new(this);
        Generate = new(this);
        Models = new(this);
        SettingsPage = new(this);
    }

    public async Task StartAsync()
    {
        // Resti di una chiusura improvvisa durante una generazione.
        await Task.Run(() => { try { Directory.Delete(Path.Combine(AppInfo.DataDir, "lavoro"), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } });
        Files = await Task.Run(() => ModelLibrary.Scan(Settings));
        Models.Refresh();
        await ReloadAsync(false);
    }

    public void Save() => _store.Save(Settings);

    /// <summary>Avvia il motore se serve, rilegge ricette e file. Restituisce le ricette video mai viste prima.</summary>
    public async Task<IReadOnlyList<Recipe>> ReloadAsync(bool refresh)
    {
        await _catalog.WaitAsync();
        try
        {
            EngineError = null;
            EngineReady = false;
            EngineStatus = "Starting the engine...";
            if (Devices.Count == 0) Devices = await Task.Run(() => GpuDevices.ListAsync());
            var gpu = GpuDevices.Choose(Devices, Settings.GpuName);
            // Durante un lavoro il motore è già acceso: non va riavviato, solo interrogato.
            var client = Generate.IsWorking && Server.IsRunning ? EngineClient.For(Server) : await Task.Run(() => Generator.ConnectAsync());
            var errors = refresh ? await client.RefreshAsync() : [];
            if (!await client.SupportsMp4Async()) throw new CiakException("The engine can't use FFmpeg to create MP4 files. Check that ffmpeg.exe is in the engine folder.");
            Recipes = await client.RecipesAsync();
            Options = await client.OptionsAsync();
            Files = await Task.Run(() => ModelLibrary.Scan(Settings));

            var video = Recipes.Where(r => r.IsVideo).ToList();
            var fresh = Settings.KnownRecipes.Count == 0 ? [] : video.Where(r => !Settings.KnownRecipes.Contains(r.Id)).ToList();
            if (Settings.KnownRecipes.Count == 0 || fresh.Count > 0) { foreach (var r in video) Settings.KnownRecipes.Add(r.Id); Save(); }

            EngineReady = true;
            EngineStatus = $"Engine ready · {gpu?.Name}";
            Rebuild();
            if (errors.Count > 0) await TellAsync("Recipes with errors", string.Join("\n", errors.Select(e => $"{Path.GetFileName(e.File)}: {e.Message}")));
            return fresh;
        }
        catch (Exception e) when (e is CiakException or HttpRequestException or IOException or TaskCanceledException or System.ComponentModel.Win32Exception)
        {
            EngineStatus = "Engine not available";
            EngineError = e is CiakException ? e.Message : "The engine is not responding: " + e.Message;
            Rebuild();
            return [];
        }
        finally { _catalog.Release(); }
    }

    /// <summary>Ricalcola i set dopo un cambio di file o impostazioni.</summary>
    public void Rebuild()
    {
        Sets = ModelLibrary.BuildSets(Recipes, Files, Settings);
        if (Settings.MigrateAdvanced(Sets)) Save();
        Generate.Refresh();
        Models.Refresh();
        SettingsPage.Refresh();
    }

    public async Task RescanAsync()
    {
        if (Server.IsRunning) { await ReloadAsync(true); return; }
        Files = await Task.Run(() => ModelLibrary.Scan(Settings));
        Rebuild();
    }

    public async Task<int> AskAsync(DialogViewModel d)
    {
        await _dialogs.WaitAsync();
        try { Dialog = d; return await d.Result; }
        finally { Dialog = null; _dialogs.Release(); }
    }
    public Task<int> AskAsync(string title, string text, params string[] buttons) => AskAsync(new DialogViewModel(title, text, buttons));
    public Task TellAsync(string title, string text) => AskAsync(title, text, "OK");

    public static void Shell(string file, string? args = null)
    {
        try { Process.Start(args is null ? new ProcessStartInfo(file) { UseShellExecute = true } : new ProcessStartInfo(file, args) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }
    public static void ShowInFolder(string file) => Shell("explorer.exe", File.Exists(file) ? $"/select,\"{file}\"" : $"\"{Path.GetDirectoryName(file)}\"");
    private void ShowLog()
    {
        if (File.Exists(Server.LogFile)) Shell("notepad.exe", $"\"{Server.LogFile}\"");
        else { Directory.CreateDirectory(AppInfo.LogDir); Shell("explorer.exe", $"\"{AppInfo.LogDir}\""); }
    }

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        GpuMemory.Dispose();
    }
}
