using Ciak.Core;

namespace Ciak.App.ViewModels;

public static class Labels
{
    public static string AspectName(Aspect a) => a switch { Aspect.Orizzontale => "16:9", Aspect.Verticale => "9:16", _ => "1:1" };
    public static string Summary(VideoRequest q)
    {
        var plan = q.Plan; var p = q.Profile;
        int s = Math.Min(q.Seconds, Frames.MaxSeconds(q.Set.Recipe));
        return $"{q.Quality.Label()} · {s} s · {AspectName(q.Aspect)} · {plan.Fps} fps · {p.Width}×{p.Height}";
    }
    public static string Summary(Settings s) => $"{s.Quality.Label()} · {s.DurationSeconds} s · {AspectName(s.Aspect)}" + (s.Fps > 0 ? $" · {s.Fps} fps" : "");
    public static string Gb(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:N1} GB" : $"{bytes / 1e6:N0} MB";
    public static string Time(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{t.Seconds} s";
    public static string Program(string process) => process.ToLowerInvariant() switch { "lm studio" or "lmstudio" or "llmster" => "LM Studio", "dwm" => "Windows (desktop)", _ => process };
}
