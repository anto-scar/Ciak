using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ciak.Core;

public sealed class RecipeSlot
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Required { get; set; }
    public List<string> Categories { get; set; } = [];
}

public sealed class VideoConstraints
{
    [JsonPropertyName("frame_step")] public int FrameStep { get; set; } = 1;
    [JsonPropertyName("frame_offset")] public int FrameOffset { get; set; }
    [JsonPropertyName("frame_rounding")] public string FrameRounding { get; set; } = "floor";
    [JsonPropertyName("min_frames")] public int MinFrames { get; set; } = 1;
    [JsonPropertyName("max_frames")] public int MaxFrames { get; set; } = 4096;
    [JsonPropertyName("fixed_fps")] public int? FixedFps { get; set; }
}

public sealed class RecipeDefaults
{
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? Steps { get; set; }
    public int? Fps { get; set; }
    [JsonPropertyName("video_frames")] public int? VideoFrames { get; set; }
    [JsonPropertyName("cfg_scale")] public double? CfgScale { get; set; }
    [JsonPropertyName("flow_shift")] public double? FlowShift { get; set; }
    [JsonPropertyName("sampling_method")] public string? SamplingMethod { get; set; }
    public string? Scheduler { get; set; }
    [JsonPropertyName("custom_sigmas")] public List<double>? CustomSigmas { get; set; }
}

public sealed class Recipe
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    [JsonPropertyName("model_url")] public string? ModelUrl { get; set; }
    [JsonPropertyName("size_multiple")] public int SizeMultiple { get; set; } = 8;
    public List<RecipeSlot> Slots { get; set; } = [];
    [JsonPropertyName("required_any")] public List<List<string>> RequiredAny { get; set; } = [];
    public RecipeDefaults Defaults { get; set; } = new();
    [JsonPropertyName("video_constraints")] public VideoConstraints? VideoConstraints { get; set; }
    public List<string> Features { get; set; } = [];
    public string Source { get; set; } = "builtin";

    [JsonIgnore] public bool IsVideo => Defaults.VideoFrames is not null;
    [JsonIgnore] public bool CanChain => Features.Contains("init_image");
    /// <summary>Modelli distillati: i passi fanno parte del modello e non si toccano.</summary>
    [JsonIgnore] public bool IsDistilled => Defaults.CfgScale == 1 || Defaults.CustomSigmas is { Count: > 0 };
    [JsonIgnore] public VideoConstraints Constraints => VideoConstraints ?? new();
    [JsonIgnore] public int NativeFps => Constraints.FixedFps ?? Defaults.Fps ?? 24;
    public RecipeSlot? Slot(string id) => Slots.FirstOrDefault(s => s.Id == id);
}

public sealed record CatalogError(string? File, string? Message);

public sealed class RecipeResponse
{
    public List<Recipe> Recipes { get; set; } = [];
    public List<CatalogError> Errors { get; set; } = [];
}

public enum RecipeGroup { DalTesto, RichiedeAltro, Nuova }

/// <summary>Divide le ricette video nei tre gruppi della specifica. Gli elenchi stanno in Data\gruppi-ricette.json.</summary>
public static class RecipeGroups
{
    private sealed class Lists
    {
        public HashSet<string> PartonoDalTesto { get; set; } = [];
        public HashSet<string> RichiedonoAltro { get; set; } = [];
    }

    private static readonly Lists Data = AppInfo.ReadEmbedded<Lists>("gruppi-ricette.json");

    public static RecipeGroup GroupOf(string recipeId) =>
        Data.PartonoDalTesto.Contains(recipeId) ? RecipeGroup.DalTesto :
        Data.RichiedonoAltro.Contains(recipeId) ? RecipeGroup.RichiedeAltro : RecipeGroup.Nuova;

    public static bool IsVisible(Recipe r, Settings s) =>
        r.IsVideo && GroupOf(r.Id) != RecipeGroup.RichiedeAltro && !s.HiddenRecipes.Contains(r.Id);

    public static bool IsUntried(Recipe r, Settings s) =>
        GroupOf(r.Id) == RecipeGroup.Nuova && !s.TriedRecipes.Contains(r.Id);

    public static IReadOnlyList<Recipe> Parse(string json) =>
        JsonSerializer.Deserialize<RecipeResponse>(json, Json.Options)?.Recipes ?? [];
}
