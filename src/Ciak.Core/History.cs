using System.Text.Json;

namespace Ciak.Core;

public sealed class HistoryEntry
{
    public DateTime When { get; set; }
    public string File { get; set; } = "";
    public string Thumbnail { get; set; } = "";
    public string Prompt { get; set; } = "";
    public string NegativePrompt { get; set; } = "";
    public string SetKey { get; set; } = "";
    public string ModelName { get; set; } = "";
    public Quality Quality { get; set; }
    public Aspect Aspect { get; set; }
    public int Seconds { get; set; }
    /// <summary>La scelta dell'utente: 0 = nativo.</summary>
    public int FpsChoice { get; set; }
    public string Format { get; set; } = "mp4";
    public long Seed { get; set; }
    public AdvancedSettings Advanced { get; set; } = new();
    public int Width { get; set; }
    public int Height { get; set; }
    public double Fps { get; set; }
    public int Frames { get; set; }
    public double ElapsedSeconds { get; set; }
}

public sealed class HistoryStore(string? dir = null)
{
    private const int Max = 500;
    private readonly string _dir = dir ?? AppInfo.DataDir;
    private string FilePath => Path.Combine(_dir, "cronologia.json");

    public List<HistoryEntry> Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(FilePath), Json.Options) ?? [] : []; }
        catch (JsonException) { File.Copy(FilePath, FilePath + ".rovinato", true); return []; }
    }

    public void Save(IEnumerable<HistoryEntry> entries)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(entries.Take(Max), Json.Options));
        File.Move(FilePath + ".tmp", FilePath, true);
    }

    public async Task<HistoryEntry> CreateAsync(VideoRequest q, VideoOutcome v)
    {
        var thumb = Path.Combine(_dir, "miniature", Path.GetFileNameWithoutExtension(v.File) + ".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(thumb)!);
        // Una miniatura mancata non deve far perdere il video.
        try { await Ffmpeg.ThumbnailAsync(v.File, thumb); } catch (CiakException) { thumb = ""; }
        return new()
        {
            When = DateTime.Now, File = v.File, Thumbnail = thumb, Prompt = q.Prompt, NegativePrompt = q.NegativePrompt, SetKey = q.Set.Key, ModelName = q.Set.DiffusionFor(q.Quality)?.Name ?? q.Set.Title,
            Quality = q.Quality, Aspect = q.Aspect, Seconds = q.Seconds, FpsChoice = q.Fps, Format = q.Format, Seed = q.Seed, Advanced = q.Advanced,
            Width = v.Info.Width, Height = v.Info.Height, Fps = v.Info.Fps, Frames = v.Info.Frames, ElapsedSeconds = v.Elapsed.TotalSeconds
        };
    }
}
