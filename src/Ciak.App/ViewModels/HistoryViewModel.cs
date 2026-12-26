using System.Collections.ObjectModel;
using System.IO;
using Ciak.Core;

namespace Ciak.App.ViewModels;

public sealed class HistoryItem(HistoryEntry e)
{
    public HistoryEntry Entry { get; } = e;
    public string Prompt => Entry.Prompt;
    public string? Thumbnail => File.Exists(Entry.Thumbnail) ? Entry.Thumbnail : null;
    public string Details => $"{Entry.Quality.Label()} · {Entry.Seconds} s · {Labels.AspectName(Entry.Aspect)} · {Entry.Fps:0.##} fps · {Entry.Width}×{Entry.Height} · {Entry.Format.ToUpperInvariant()}";
    public string More => $"{Entry.When:d MMMM yyyy, HH:mm} · {Entry.ModelName} · seed {Entry.Seed} · made in {Labels.Time(TimeSpan.FromSeconds(Entry.ElapsedSeconds))}" + (File.Exists(Entry.File) ? "" : " · the file is no longer there");
}

public sealed class HistoryViewModel : Observable
{
    private readonly MainViewModel _m;
    private readonly HistoryStore _store = new();
    public ObservableCollection<HistoryItem> Items { get; }
    public bool IsEmpty => Items.Count == 0;
    public Command Reuse { get; }
    public Command Open { get; }
    public Command OpenFolder { get; }
    public Command GoGenerate { get; }

    public HistoryViewModel(MainViewModel m)
    {
        _m = m;
        Items = [.. _store.Load().Select(e => new HistoryItem(e))];
        GoGenerate = new(() => _m.Page = 0);
        Open = new(p => { if (p is HistoryItem i) MainViewModel.Shell(i.Entry.File); }, p => p is HistoryItem i && File.Exists(i.Entry.File));
        OpenFolder = new(p => { if (p is HistoryItem i) MainViewModel.ShowInFolder(i.Entry.File); });
        Reuse = new(p =>
        {
            if (p is not HistoryItem { Entry: var e }) return;
            var s = _m.Settings;
            (s.Quality, s.Aspect, s.DurationSeconds, s.Fps, s.FileFormat, s.NegativePrompt, s.FixedSeed, s.Seed) =
                (e.Quality, e.Aspect, e.Seconds, e.FpsChoice, e.Format, e.NegativePrompt, true, e.Seed);
            _m.Save();
            _m.Generate.Reuse(e);
            _m.SettingsPage.Refresh();
        });
    }

    public async Task AddAsync(VideoRequest q, VideoOutcome v)
    {
        Items.Insert(0, new(await _store.CreateAsync(q, v)));
        Raise(nameof(IsEmpty));
        _store.Save(Items.Select(i => i.Entry));
    }
}
