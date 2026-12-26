namespace Ciak.Core;

/// <summary>Parametri di campionamento. I campi null non si inviano: il server usa quelli della ricetta.</summary>
public sealed record SampleParams(int? Steps = null, double? Cfg = null, string? Sampler = null, string? Scheduler = null, double? FlowShift = null, IReadOnlyList<double>? Sigmas = null);

public sealed record RenderProfile(int Width, int Height, SampleParams Sample, bool NegativePromptWorks);

public static class Profiles
{
    public static readonly double[] FastWanSigmas = [1.0, 0.757, 0.522, 0.0];

    public static (int W, int H) Resolution(Recipe r, Quality q, Aspect a)
    {
        if (ModelFamilies.Of(r) == ModelFamily.Wan22_5B)
        {
            var (w, h, s) = q switch { Quality.Bozza => (640, 352, 480), Quality.Veloce => (832, 480, 640), _ => (1280, 704, 960) };
            return a switch { Aspect.Orizzontale => (w, h), Aspect.Verticale => (h, w), _ => (s, s) };
        }
        int m = Math.Max(1, r.SizeMultiple);
        double dw = r.Defaults.Width ?? 832, dh = r.Defaults.Height ?? 480;
        if (dw < dh) (dw, dh) = (dh, dw);
        double k = q switch { Quality.Bozza => 0.5, Quality.Veloce => 0.67, _ => 1.0 };
        int R(double v) => Math.Max(Math.Max(m, 64 / m * m), (int)Math.Round(v * k / m) * m);
        if (a == Aspect.Quadrato) { int s = R(Math.Sqrt(dw * dh)); return (s, s); }
        return a == Aspect.Orizzontale ? (R(dw), R(dh)) : (R(dh), R(dw));
    }

    /// <param name="fastFile">Il file di diffusione è una versione veloce (FastWan).</param>
    public static RenderProfile Build(Recipe r, Quality q, Aspect a, bool fastFile, AdvancedSettings adv)
    {
        var (w, h) = Resolution(r, q, a);
        SampleParams p;
        double effectiveCfg;
        // I parametri per file valgono solo per la ricetta di serie: una ricetta nuova porta già i suoi.
        if (r.Id == "wan22-ti2v-5b")
        {
            p = fastFile ? new(3, 1.0, "lcm", null, null, FastWanSigmas) : new(30, 5.0, "euler", null, 5.0);
            effectiveCfg = p.Cfg!.Value;
        }
        else
        {
            p = q == Quality.Massima && !r.IsDistilled ? new((int)Math.Round((r.Defaults.Steps ?? 20) * 1.5)) : new();
            effectiveCfg = r.Defaults.CfgScale ?? 7;
        }
        if (!adv.IsEmpty)
        {
            p = p with
            {
                Steps = adv.Steps ?? p.Steps, Cfg = adv.Cfg ?? p.Cfg, FlowShift = adv.FlowShift ?? p.FlowShift,
                Sampler = string.IsNullOrEmpty(adv.Sampler) ? p.Sampler : adv.Sampler,
                Scheduler = string.IsNullOrEmpty(adv.Scheduler) ? p.Scheduler : adv.Scheduler,
                // L'elenco dei sigma fissa il numero di passi: se i passi cambiano va svuotato.
                Sigmas = adv.Steps is int n && ((p.Sigmas ?? r.Defaults.CustomSigmas) is { Count: > 0 } s) && s.Count - 1 != n ? [] : p.Sigmas
            };
            effectiveCfg = adv.Cfg ?? effectiveCfg;
        }
        return new(w, h, p, effectiveCfg != 1.0);
    }
}
