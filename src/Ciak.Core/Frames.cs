namespace Ciak.Core;

/// <summary>Uno o più spezzoni. Dal secondo in poi il primo fotogramma è un doppione e si scarta.</summary>
public sealed record FramePlan(int TotalFrames, IReadOnlyList<int> Segments, int Fps)
{
    public bool IsChained => Segments.Count > 1;
    public double Seconds => (double)TotalFrames / Fps;
}

public static class Frames
{
    public const int MaxSecondsPerSegment = 5;
    /// <summary>Lunghezza di addestramento di Wan 2.2 5B.</summary>
    public const int Wan5BMaxFrames = 121;

    /// <summary>Porta i fotogrammi a un valore valido: step × n + offset, entro i limiti.</summary>
    public static int Align(int frames, VideoConstraints c)
    {
        int step = Math.Max(1, c.FrameStep), off = c.FrameOffset;
        double exact = (frames - off) / (double)step;
        long n = (long)Math.Max(0, c.FrameRounding == "ceil" ? Math.Ceiling(exact) : Math.Floor(exact));
        long lo = Math.Max(0, (long)Math.Ceiling((c.MinFrames - off) / (double)step));
        long hi = Math.Max(lo, (long)Math.Floor((c.MaxFrames - off) / (double)step));
        return (int)(step * Math.Clamp(n, lo, hi) + off);
    }

    public static int Fps(Recipe r, int chosen) => r.Constraints.FixedFps ?? (chosen > 0 ? chosen : r.NativeFps);

    public static int MaxSegment(Recipe r, int fps)
    {
        int five = Align(MaxSecondsPerSegment * fps, r.Constraints);
        return ModelFamilies.Of(r) == ModelFamily.Wan22_5B ? Math.Max(five, Align(Wan5BMaxFrames, r.Constraints)) : five;
    }

    /// <summary>Senza init_image non si può concatenare: la durata si ferma a uno spezzone.</summary>
    public static int MaxSeconds(Recipe r) => r.CanChain ? 30 : MaxSecondsPerSegment;

    public static FramePlan Plan(Recipe r, int seconds, int chosenFps)
    {
        int fps = Fps(r, chosenFps);
        seconds = Math.Clamp(seconds, 1, MaxSeconds(r));
        int max = MaxSegment(r, fps);
        // Il totale si allinea senza max_frames, che vale per il singolo spezzone.
        var free = new VideoConstraints { FrameStep = r.Constraints.FrameStep, FrameOffset = r.Constraints.FrameOffset, FrameRounding = r.Constraints.FrameRounding, MinFrames = r.Constraints.MinFrames, MaxFrames = int.MaxValue / 2 };
        int total = Align(seconds * fps, free);
        if (total <= max || !r.CanChain) { int one = Math.Min(total, max); return new(one, [one], fps); }

        // Spezzoni di lunghezza simile: uno finale di pochi fotogrammi verrebbe peggio.
        int count = (int)Math.Ceiling((total - 1) / (double)(max - 1));
        var segs = new List<int>(count);
        int left = total - 1;
        var up = new VideoConstraints { FrameStep = free.FrameStep, FrameOffset = free.FrameOffset, FrameRounding = "ceil", MinFrames = free.MinFrames, MaxFrames = max };
        for (int i = count; i > 0; i--)
        {
            int f = Align((int)Math.Ceiling(left / (double)i) + 1, up);
            segs.Add(f);
            left -= f - 1;
        }
        return new(total, segs, fps);
    }
}
