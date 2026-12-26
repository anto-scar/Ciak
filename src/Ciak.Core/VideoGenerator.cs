using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Ciak.Core;

public enum GenStage { Avvio, Testo, Raccordo, Modello, Fotogrammi, Salvataggio }

/// <param name="Notice">Spiegazione di un rimedio in corso, se c'è.</param>
public sealed record GenProgress(GenStage Stage, int? Done, int? Total, int Segment, int Segments, byte[]? Preview, string? Notice)
{
    public string Text => (Segments > 1 ? $"Parte {Segment} di {Segments}: " : "") + Stage switch
    {
        GenStage.Avvio => "Preparo il motore",
        GenStage.Testo => "Leggo la descrizione",
        GenStage.Raccordo => "Riparto dall'ultimo fotogramma",
        GenStage.Modello => Total > 0 ? $"Genero, passo {Math.Min((Done ?? 0) + 1, Total.Value)} di {Total}" : "Genero",
        GenStage.Fotogrammi => Total > 0 ? $"Creo i fotogrammi, riquadro {Math.Min((Done ?? 0) + 1, Total.Value)} di {Total}" : "Creo i fotogrammi",
        _ => "Salvo il video"
    };
}

/// <summary>
/// Traduce i passaggi del motore in quelli mostrati. "loading" e "preparing" si infilano ovunque e coprono quasi subito
/// l'inizio del primo passo: per capire se sta già generando conta il numero di passata, che da quel momento è almeno 1.
/// </summary>
public sealed class StageTracker(int steps)
{
    private int _pass;
    public GenStage Stage { get; private set; } = GenStage.Testo;
    public int? Done { get; private set; }
    public int? Total { get; private set; }

    public void Update(string stage, int pass, int? completed, int? total)
    {
        if (pass > _pass) { (Stage, Done, Total) = (GenStage.Modello, 0, _pass == 0 && steps > 0 ? steps : null); _pass = pass; }
        switch (stage)
        {
            case "sampling": (Stage, Done, Total) = (GenStage.Modello, completed, total); break;
            case "vae_encode": Set(GenStage.Raccordo); break;
            // Prima della generazione i riquadri servono a leggere il fotogramma di partenza, dopo a creare il video.
            case "tiling" or "vae_decode" when _pass == 0: Set(GenStage.Raccordo); break;
            case "tiling" or "vae_decode": (Stage, Done, Total) = (GenStage.Fotogrammi, completed, total); break;
            case "encoding": Set(GenStage.Salvataggio); break;
        }
    }
    private void Set(GenStage s) => (Stage, Done, Total) = (s, null, null);
}

/// <summary>Tutte le scelte per un video, fissate quando entra in coda.</summary>
public sealed record VideoRequest(
    ModelSet Set, string Prompt, string NegativePrompt, Quality Quality, Aspect Aspect, int Seconds, int Fps,
    long Seed, AdvancedSettings Advanced, string Format, string OutputDir)
{
    public static VideoRequest From(Settings s, ModelSet set, string prompt, long? seed = null) =>
        new(set, prompt.Trim(), s.NegativePrompt, s.Quality, s.Aspect, s.DurationSeconds, s.Fps,
            seed ?? (s.FixedSeed ? s.Seed : NewSeed()), s.Advanced.Clone(), s.FileFormat, s.VideoDir);

    public static long NewSeed() => Random.Shared.NextInt64(0, int.MaxValue);

    public FramePlan Plan => Frames.Plan(Set.Recipe, Seconds, Fps);
    public RenderProfile Profile => Profiles.Build(Set.Recipe, Quality, Aspect, Set.DiffusionFor(Quality)?.IsFast == true, Advanced);
    /// <summary>Chiave dei tempi misurati: stesso modello, risoluzione, fotogrammi e passi.</summary>
    public string TimingKey { get { var p = Profile; return $"{ModelKey}|{p.Width}x{p.Height}|{Plan.TotalFrames}|{p.Sample.Steps}|{p.Sample.Cfg}"; } }
    public string RemedyKey { get { var p = Profile; return $"{ModelKey}|{p.Width}x{p.Height}"; } }
    private string ModelKey => $"{Set.Recipe.Id}|{Set.DiffusionFor(Quality)?.Name}";
}

public sealed record VideoOutcome(string File, VideoInfo Info, TimeSpan Elapsed);

/// <summary>Errore di generazione con il suggerimento da mostrare.</summary>
public sealed class GenerationException(string message, bool suggestLowerResolution, bool needsImage = false) : CiakException(message)
{
    public bool SuggestLowerResolution { get; } = suggestLowerResolution;
    public bool NeedsImage { get; } = needsImage;
}

public sealed class VideoGenerator(EngineServer server, Settings settings, Action saveSettings)
{
    private static readonly TimeSpan CancelLimit = TimeSpan.FromSeconds(20);
    private string? _device;

    public async Task<GpuDevice> DeviceAsync(CancellationToken ct = default)
    {
        var all = await GpuDevices.ListAsync(ct);
        var d = GpuDevices.Choose(all, settings.GpuName) ?? throw new CiakException("Il motore non trova nessuna scheda video compatibile. Controlla i driver AMD.");
        _device = d.Id;
        return d;
    }

    public void ForgetDevice() => _device = null;

    public async Task<EngineClient> ConnectAsync(Remedies? r = null, CancellationToken ct = default)
    {
        if (_device is null) await DeviceAsync(ct);
        await server.EnsureAsync(_device!, settings, r ?? Remedies.None, ct);
        return EngineClient.For(server);
    }

    public async Task<VideoOutcome> GenerateAsync(VideoRequest q, IProgress<GenProgress>? progress = null, CancellationToken ct = default)
    {
        if (q.Prompt.Length == 0) throw new CiakException("Scrivi una descrizione del video.");
        if (!q.Set.IsReady) throw new CiakException($"{q.Set.Title}: {q.Set.Status}.");
        if (q.Set.NeedsBaseDownload(q.Quality)) throw new CiakException("La qualità \"Massima\" richiede il modello Wan 2.2 5B base, che non c'è ancora. Puoi scaricarlo dalla pagina Modelli.");
        var clock = Stopwatch.StartNew();
        var plan = q.Plan;
        var profile = q.Profile;
        var files = q.Set.FilesFor(q.Quality);
        var work = Directory.CreateDirectory(Path.Combine(AppInfo.DataDir, "lavoro", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var parts = new List<string>();
            byte[]? init = null;
            for (int i = 0; i < plan.Segments.Count; i++)
            {
                // Gli spezzoni intermedi sono sempre MP4: il formato scelto vale per il file finale.
                var fmt = plan.IsChained ? "mp4" : q.Format;
                var clip = new ClipRequest(q.Set.Recipe, files, q.Prompt, q.NegativePrompt, profile, plan.Segments[i], plan.Fps, q.Seed + i, fmt, init);
                var file = await ClipAsync(clip, q.RemedyKey, Path.Combine(work, $"parte{i + 1}.{fmt}"), i + 1, plan.Segments.Count, progress, ct);
                parts.Add(file);
                if (i + 1 < plan.Segments.Count)
                    init = await Ffmpeg.FramePngAsync(file, (await Ffmpeg.ProbeAsync(file, ct)).Frames - 1, ct);
            }

            progress?.Report(new(GenStage.Salvataggio, null, null, plan.Segments.Count, plan.Segments.Count, null, null));
            var done = Path.Combine(work, "finale." + q.Format);
            if (plan.IsChained)
            {
                bool audio = true;
                foreach (var p in parts) audio &= (await Ffmpeg.ProbeAsync(p, ct)).HasAudio;
                await Ffmpeg.ConcatAsync(parts, plan.Fps, plan.TotalFrames, audio, done, ct);
            }
            else if (q.Format == "mp4") await Ffmpeg.FaststartAsync(parts[0], done, ct);
            else done = parts[0];

            var info = await Ffmpeg.ProbeAsync(done, ct);
            Directory.CreateDirectory(q.OutputDir);
            var target = FreeName(q.OutputDir, q.Prompt, q.Format);
            File.Move(done, target);
            settings.Timings[q.TimingKey] = clock.Elapsed.TotalSeconds;
            if (RecipeGroups.IsUntried(q.Set.Recipe, settings)) settings.TriedRecipes.Add(q.Set.Recipe.Id);
            saveSettings();
            return new(target, info, clock.Elapsed);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<string> ClipAsync(ClipRequest clip, string remedyKey, string file, int seg, int segs, IProgress<GenProgress>? progress, CancellationToken ct)
    {
        var start = settings.LearnedRemedies.GetValueOrDefault(remedyKey, Remedies.None);
        var remedies = start;
        string? notice = null;
        while (true)
        {
            progress?.Report(new(GenStage.Avvio, null, null, seg, segs, null, notice));
            var client = await ConnectAsync(remedies, ct);
            long mark = server.LogMark;
            var body = EngineClient.BuildBody(clip, await client.FilesAsync(ct), remedies);
            var run = await RunJobAsync(client, body, clip.Profile.Sample.Steps ?? clip.Recipe.Defaults.Steps ?? 0, seg, segs, notice, progress, ct);

            Symptom symptom;
            string detail = "";
            if (run.Job?.Status == "completed" && run.Job.Result is { } res)
            {
                await File.WriteAllBytesAsync(file, Convert.FromBase64String(res.Data), ct);
                if (!await Ffmpeg.IsBlankAsync(file, ct))
                {
                    if (remedies != start) { settings.LearnedRemedies[remedyKey] = remedies; saveSettings(); }
                    return file;
                }
                symptom = Symptom.ImmagineVuota;
            }
            else
            {
                await Task.Delay(300, ct); // lascia arrivare le ultime righe del log
                detail = run.Job?.Error?.Message ?? "";
                symptom = Recovery.Classify(detail + "\n" + server.LogSince(mark), run.ServerDied);
            }

            var stage = Recovery.StageOf(server.LogSince(mark), run.LastStage);
            var next = Recovery.Next(symptom, stage, remedies, settings.Memory);
            server.Note($"sintomo {symptom}, passaggio {stage}, dettaglio \"{detail}\": {next.Message}");
            if (next.Next is null)
            {
                bool image = symptom == Symptom.Altro && clip.InitImage is null && NeedsImage(detail + server.LogSince(mark));
                throw new GenerationException(image
                    ? "Questo modello richiede un'immagine di partenza, mentre questa versione parte solo dal testo."
                    : next.Message + (symptom == Symptom.Altro && detail.Length > 0 ? $" Messaggio originale: {detail}" : ""), next.SuggestLowerResolution, image);
            }
            remedies = next.Next;
            notice = next.Message;
            // Dopo un errore il motore può restare in uno stato incerto: riparte pulito.
            await server.StopAsync();
        }
    }

    internal static bool NeedsImage(string text) =>
        text.Contains("init_image", StringComparison.OrdinalIgnoreCase) || text.Contains("init image", StringComparison.OrdinalIgnoreCase)
        || text.Contains("start image", StringComparison.OrdinalIgnoreCase) || text.Contains("requires an image", StringComparison.OrdinalIgnoreCase)
        || text.Contains("reference image", StringComparison.OrdinalIgnoreCase);

    private sealed record JobRun(Job? Job, bool ServerDied, string? LastStage);

    private async Task<JobRun> RunJobAsync(EngineClient client, System.Text.Json.Nodes.JsonObject body, int steps, int seg, int segs, string? notice, IProgress<GenProgress>? progress, CancellationToken ct)
    {
        var id = await client.SubmitAsync(body, ct);
        string? last = null;
        var track = new StageTracker(steps);
        int previewStep = -1, misses = 0;
        Stopwatch? cancelling = null;
        while (true)
        {
            Job job;
            try { job = await client.JobAsync(id, CancellationToken.None); misses = 0; }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                if (!server.IsRunning || ++misses > 10) return new(null, true, last);
                await Task.Delay(500, CancellationToken.None);
                continue;
            }

            if (ct.IsCancellationRequested)
            {
                if (cancelling is null)
                {
                    cancelling = Stopwatch.StartNew();
                    try { await client.CancelAsync(id, CancellationToken.None); } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
                }
                if (job.IsFinal) throw new OperationCanceledException(ct);
                if (cancelling.Elapsed > CancelLimit)
                {
                    server.Note("annullamento non completato in 20 secondi: chiudo il motore");
                    await server.StopAsync();
                    throw new OperationCanceledException(ct);
                }
                await Task.Delay(200, CancellationToken.None);
                continue;
            }
            if (job.IsFinal) return new(job, false, last);

            if (job.Progress is { } p)
            {
                if (p.Stage is not ("" or "queued" or "waiting" or "preparing" or "loading")) last = p.Stage;
                track.Update(p.Stage, p.Pass, p.Completed, p.Total);
                byte[]? png = null;
                if (job.Preview is { Data: { Length: > 0 } d } v && v.Pass * 10000 + v.Step != previewStep) { previewStep = v.Pass * 10000 + v.Step; png = Convert.FromBase64String(d); }
                progress?.Report(new(track.Stage, track.Done, track.Total, seg, segs, png, notice));
            }
            try { await Task.Delay(400, ct); } catch (OperationCanceledException) { }
        }
    }

    internal static string FreeName(string dir, string prompt, string ext)
    {
        var sb = new StringBuilder();
        foreach (var ch in prompt.ToLower(CultureInfo.CurrentCulture).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
            if (sb.Length >= 40) break;
        }
        var stem = $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{sb.ToString().Trim('-')}".TrimEnd('_');
        var path = Path.Combine(dir, $"{stem}.{ext}");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{stem}_{i}.{ext}");
        return path;
    }
}
