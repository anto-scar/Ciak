using System.Globalization;
using System.Text.Json;

namespace Ciak.Core;

public sealed record VideoInfo(string Codec, int Width, int Height, double Fps, int Frames, double Seconds, bool HasAudio);

public static class Ffmpeg
{
    private static async Task<RunResult> Run(IEnumerable<string> args, CancellationToken ct)
    {
        var r = await ProcessRunner.RunAsync(AppInfo.FfmpegExe, ["-hide_banner", "-nostdin", "-v", "error", "-y", .. args], null, ct);
        return r.ExitCode == 0 ? r : throw new CiakException($"FFmpeg non è riuscito a lavorare il video: {r.Error.Trim()}");
    }

    /// <summary>L'MP4 del server è frammentato: così diventa scorribile ovunque.</summary>
    public static Task FaststartAsync(string input, string output, CancellationToken ct = default) =>
        Run(["-i", input, "-c", "copy", "-movflags", "+faststart", output], ct);

    public static async Task<VideoInfo> ProbeAsync(string file, CancellationToken ct = default)
    {
        var r = await ProcessRunner.RunAsync(AppInfo.FfprobeExe, ["-v", "error", "-count_frames", "-show_entries", "stream=codec_type,codec_name,width,height,r_frame_rate,nb_read_frames:format=duration", "-of", "json", file], null, ct);
        if (r.ExitCode != 0) throw new CiakException($"Il video non si legge: {r.Error.Trim()}");
        using var d = JsonDocument.Parse(r.Output);
        var streams = d.RootElement.GetProperty("streams").EnumerateArray().ToList();
        var v = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "video");
        if (v.ValueKind == JsonValueKind.Undefined) throw new CiakException("Il file non contiene un video.");
        var rate = v.GetProperty("r_frame_rate").GetString()!.Split('/');
        double fps = double.Parse(rate[0], CultureInfo.InvariantCulture) / double.Parse(rate[1], CultureInfo.InvariantCulture);
        int frames = int.Parse(v.GetProperty("nb_read_frames").GetString()!, CultureInfo.InvariantCulture);
        double dur = d.RootElement.GetProperty("format").TryGetProperty("duration", out var x) ? double.Parse(x.GetString()!, CultureInfo.InvariantCulture) : frames / fps;
        return new(v.GetProperty("codec_name").GetString()!, v.GetProperty("width").GetInt32(), v.GetProperty("height").GetInt32(), fps, frames, dur,
            streams.Any(s => s.GetProperty("codec_type").GetString() == "audio"));
    }

    public static async Task<byte[]> FramePngAsync(string file, int index, CancellationToken ct = default) =>
        (await Run(["-i", file, "-vf", $"select=eq(n\\,{index})", "-frames:v", "1", "-f", "image2pipe", "-c:v", "png", "-"], ct)).Raw is { Length: > 0 } b
            ? b : throw new CiakException("Non riesco a leggere l'ultimo fotogramma dello spezzone.");

    public static Task ThumbnailAsync(string file, string jpg, CancellationToken ct = default) =>
        Run(["-i", file, "-vf", "thumbnail=24,scale=320:320:force_original_aspect_ratio=decrease", "-frames:v", "1", "-q:v", "4", jpg], ct);

    /// <summary>Copia MP4 solo per la riproduzione nell'app: Windows non legge i WebM.</summary>
    public static Task PlayableAsync(string file, string mp4, CancellationToken ct = default) =>
        Run(["-i", file, "-c:v", "libx264", "-preset", "veryfast", "-crf", "14", "-pix_fmt", "yuv420p", mp4], ct);

    /// <summary>Vero se tutti i fotogrammi sono di un solo colore, nero o bianco.</summary>
    public static async Task<bool> IsBlankAsync(string file, CancellationToken ct = default)
    {
        const int size = 64 * 36;
        return LooksBlank((await Run(["-i", file, "-vf", "scale=64:36,format=gray", "-f", "rawvideo", "-"], ct)).Raw, size);
    }

    internal static bool LooksBlank(byte[] gray, int frameSize)
    {
        int frames = gray.Length / frameSize;
        if (frames == 0) return true;
        for (int f = 0; f < frames; f++)
        {
            int min = 255, max = 0;
            foreach (var b in gray.AsSpan(f * frameSize, frameSize)) { if (b < min) min = b; if (b > max) max = b; }
            if (!(max <= 20 || min >= 235)) return false;
        }
        return true;
    }

    /// <summary>Unisce gli spezzoni scartando il primo fotogramma dal secondo in poi.</summary>
    public static Task ConcatAsync(IReadOnlyList<string> parts, int fps, int totalFrames, bool audio, string output, CancellationToken ct = default) =>
        Run(ConcatArgs(parts, fps, totalFrames, audio, output), ct);

    internal static List<string> ConcatArgs(IReadOnlyList<string> parts, int fps, int totalFrames, bool audio, string output)
    {
        var a = new List<string>();
        foreach (var p in parts) { a.Add("-i"); a.Add(p); }
        var g = new System.Text.StringBuilder();
        var skip = (1.0 / fps).ToString("0.########", CultureInfo.InvariantCulture);
        for (int i = 0; i < parts.Count; i++)
        {
            g.Append($"[{i}:v]{(i == 0 ? "" : "trim=start_frame=1,")}setpts=PTS-STARTPTS[v{i}];");
            if (audio) g.Append($"[{i}:a]{(i == 0 ? "" : $"atrim=start={skip},")}asetpts=PTS-STARTPTS[a{i}];");
        }
        for (int i = 0; i < parts.Count; i++) g.Append($"[v{i}]{(audio ? $"[a{i}]" : "")}");
        g.Append($"concat=n={parts.Count}:v=1:a={(audio ? 1 : 0)}[v]{(audio ? "[a]" : "")}");
        a.AddRange(["-filter_complex", g.ToString(), "-map", "[v]"]);
        if (audio) a.AddRange(["-map", "[a]"]);
        a.AddRange(["-frames:v", totalFrames.ToString(CultureInfo.InvariantCulture), "-r", fps.ToString(CultureInfo.InvariantCulture)]);
        a.AddRange(output.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
            ? ["-c:v", "libvpx-vp9", "-crf", "20", "-b:v", "0", "-row-mt", "1", "-pix_fmt", "yuv420p"]
            : ["-c:v", "libx264", "-preset", "medium", "-crf", "14", "-pix_fmt", "yuv420p", "-movflags", "+faststart"]);
        a.Add(output);
        return a;
    }
}
