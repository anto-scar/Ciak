using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Ciak.Core;

public sealed class ServerFile { public string Id { get; set; } = ""; public string Category { get; set; } = ""; public string Path { get; set; } = ""; }

public sealed class JobProgress
{
    public string Stage { get; set; } = "";
    public string Detail { get; set; } = "";
    /// <summary>Zero finché il campionamento non è iniziato.</summary>
    public int Pass { get; set; }
    public int? Completed { get; set; }
    public int? Total { get; set; }
}
public sealed class JobPreview
{
    public int Pass { get; set; }
    public int Step { get; set; }
    [JsonPropertyName("b64_json")] public string? Data { get; set; }
}
public sealed class JobResult
{
    [JsonPropertyName("b64_json")] public string Data { get; set; } = "";
    [JsonPropertyName("mime_type")] public string MimeType { get; set; } = "";
    public int Fps { get; set; }
    [JsonPropertyName("frame_count")] public int FrameCount { get; set; }
}
public sealed class JobError { public string Code { get; set; } = ""; public string Message { get; set; } = ""; }
public sealed class Job
{
    public string Id { get; set; } = "";
    public string Status { get; set; } = "";
    public JobProgress? Progress { get; set; }
    public JobPreview? Preview { get; set; }
    public JobResult? Result { get; set; }
    public JobError? Error { get; set; }
    [JsonIgnore] public bool IsFinal => Status is "completed" or "failed" or "cancelled";
}

/// <summary>Quello che serve per generare un singolo spezzone.</summary>
public sealed record ClipRequest(
    Recipe Recipe, IReadOnlyDictionary<string, ModelFile> Files, string Prompt, string NegativePrompt,
    RenderProfile Profile, int Frames, int Fps, long Seed, string Format, byte[]? InitImage = null);

public sealed class EngineClient(HttpClient http)
{
    private const string Api = "sdcpp/v1/";

    public static EngineClient For(EngineServer s) => new(new HttpClient { BaseAddress = s.BaseUri, Timeout = TimeSpan.FromSeconds(60) });

    public async Task<IReadOnlyList<Recipe>> RecipesAsync(CancellationToken ct = default) => RecipeGroups.Parse(await http.GetStringAsync(Api + "recipes", ct));

    public async Task<bool> SupportsMp4Async(CancellationToken ct = default)
    {
        var n = JsonNode.Parse(await http.GetStringAsync(Api + "capabilities", ct));
        return n?["output_formats_by_mode"]?["vid_gen"]?.AsArray().Any(x => (string?)x == "mp4") == true;
    }

    public async Task<EngineOptions> OptionsAsync(CancellationToken ct = default) => EngineOptions.Parse(await http.GetStringAsync(Api + "capabilities", ct));

    public async Task<List<ServerFile>> FilesAsync(CancellationToken ct = default)
    {
        var n = JsonNode.Parse(await http.GetStringAsync(Api + "model-files", ct));
        return n?["files"].Deserialize<List<ServerFile>>(Json.Options) ?? [];
    }

    /// <summary>Rilegge file e ricette. Restituisce gli eventuali errori, per esempio una ricetta scritta male.</summary>
    public async Task<List<CatalogError>> RefreshAsync(CancellationToken ct = default)
    {
        using var res = await http.PostAsync(Api + "models/refresh", null, ct);
        res.EnsureSuccessStatusCode();
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))?["errors"].Deserialize<List<CatalogError>>(Json.Options) ?? [];
    }

    public async Task<string> SubmitAsync(JsonObject body, CancellationToken ct = default)
    {
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var res = await http.PostAsync(Api + "vid_gen", content, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode != HttpStatusCode.Accepted)
            throw new CiakException($"Il motore ha rifiutato la richiesta ({(int)res.StatusCode}): {ErrorText(text)}");
        return (string?)JsonNode.Parse(text)?["id"] ?? throw new CiakException("Il motore non ha restituito il numero del lavoro.");
    }

    public async Task<Job> JobAsync(string id, CancellationToken ct = default) =>
        JsonSerializer.Deserialize<Job>(await http.GetStringAsync($"{Api}jobs/{id}", ct), Json.Options)!;

    public async Task CancelAsync(string id, CancellationToken ct = default)
    {
        using var _ = await http.PostAsync($"{Api}jobs/{id}/cancel", null, ct);
    }

    private static string ErrorText(string body)
    {
        try
        {
            var n = JsonNode.Parse(body);
            return n?["message"]?.ToString() ?? (n?["error"] is JsonObject o ? o["message"]?.ToString() : n?["error"]?.ToString()) ?? body;
        }
        catch (JsonException) { return body; }
    }

    public static JsonObject BuildBody(ClipRequest c, IReadOnlyList<ServerFile> files, Remedies r)
    {
        var models = new JsonObject();
        foreach (var (slot, f) in c.Files)
        {
            var id = files.FirstOrDefault(x => SamePath(x.Path, f.Path))?.Id
                ?? throw new CiakException($"Il motore non vede {f.Name}. Premi \"Aggiorna elenco\" nella pagina Modelli.");
            models[slot] = id;
        }
        var body = new JsonObject
        {
            ["model"] = new JsonObject { ["recipe"] = c.Recipe.Id, ["models"] = models },
            ["prompt"] = c.Prompt,
            ["negative_prompt"] = c.Profile.NegativePromptWorks ? c.NegativePrompt : "",
            ["width"] = c.Profile.Width, ["height"] = c.Profile.Height,
            ["video_frames"] = c.Frames, ["fps"] = c.Fps, ["seed"] = c.Seed,
            ["vae_tiling_params"] = Tiling(r),
            ["preview"] = "proj", ["output_format"] = c.Format, ["output_compression"] = 100
        };
        var p = c.Profile.Sample;
        var s = new JsonObject();
        if (p.Sampler is not null) s["sample_method"] = p.Sampler;
        if (p.Scheduler is not null) s["scheduler"] = p.Scheduler;
        if (p.Steps is { } n) s["sample_steps"] = n;
        if (p.FlowShift is { } fs) s["flow_shift"] = fs;
        if (p.Sigmas is not null) s["custom_sigmas"] = new JsonArray([.. p.Sigmas.Select(x => (JsonNode)x)]);
        if (p.Cfg is { } cfg) s["guidance"] = new JsonObject { ["txt_cfg"] = cfg };
        if (s.Count > 0) body["sample_params"] = s;
        if (c.InitImage is not null) body["init_image"] = Convert.ToBase64String(c.InitImage);
        return body;
    }

    private static JsonObject Tiling(Remedies r)
    {
        int t = r.SmallTiles ? 128 : 256;
        var o = new JsonObject { ["enabled"] = true, ["tile_size_w"] = t, ["tile_size_h"] = t, ["target_overlap"] = 0.25 };
        if (r.SmallTiles) o["temporal_tiling"] = true;
        return o;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}

public sealed record EngineOptions(IReadOnlyList<string> Samplers, IReadOnlyList<string> Schedulers)
{
    public static EngineOptions Parse(string capabilities)
    {
        var n = JsonNode.Parse(capabilities);
        List<string> L(string k) => n?[k]?.AsArray().Select(x => (string)x!).ToList() ?? [];
        return new(L("samplers"), L("schedulers"));
    }
}
