namespace Ciak.Core;

/// <summary>Ciak.exe --selftest: genera un video breve da 640×352 con la scheda vera e ne controlla il risultato.</summary>
public static class SelfTest
{
    public static async Task<bool> RunAsync(Action<string> print, CancellationToken ct = default)
    {
        var saved = new SettingsStore().Load();
        // Copia di lavoro: la prova non cambia le impostazioni dell'utente.
        var s = new Settings { ModelDirs = saved.ModelDirs, GpuName = saved.GpuName, Memory = saved.Memory, FastOverrides = saved.FastOverrides, Quality = Quality.Bozza, DurationSeconds = 1, FixedSeed = true };
        var dir = Path.Combine(AppInfo.DataDir, "selftest");
        s.VideoDir = dir;
        int? pid = null;
        bool ok = true;
        void Check(string what, bool good, string detail = "") { ok &= good; print($"{(good ? "OK    " : "ERRORE")} {what}{(detail.Length > 0 ? ": " + detail : "")}"); }

        await using (var server = new EngineServer())
        {
            try
            {
                foreach (var f in new[] { AppInfo.ServerExe, AppInfo.FfmpegExe, AppInfo.FfprobeExe }) Check(Path.GetFileName(f), File.Exists(f), f);
                if (!ok) return false;
                var gen = new VideoGenerator(server, s, () => { });
                var gpu = await gen.DeviceAsync(ct);
                Check("scheda video", true, $"{gpu.Name} ({gpu.Id})");
                var client = await gen.ConnectAsync(null, ct);
                pid = server.ProcessId;
                Check("motore avviato con uscita MP4", await client.SupportsMp4Async(ct));
                var recipes = await client.RecipesAsync(ct);
                Check("ricette video", recipes.Any(r => r.IsVideo), recipes.Count(r => r.IsVideo).ToString());
                var set = ModelLibrary.BuildSets(recipes, ModelLibrary.Scan(s), s).FirstOrDefault(x => x.Recipe.Id == "wan22-ti2v-5b");
                Check("set Wan 2.2 5B", set?.IsReady == true, set?.Status ?? "ricetta assente");
                if (!ok) return false;

                string last = "";
                int previews = 0;
                var progress = new Direct(p =>
                {
                    if (p.Preview is not null) previews++;
                    var line = p.Text + (p.Notice is null ? "" : $" [{p.Notice}]");
                    if (line != last) print("       " + (last = line));
                });
                var q = VideoRequest.From(s, set!, "A red fox walks through fresh snow in a pine forest, soft morning light, slow tracking shot");
                var v = await gen.GenerateAsync(q, progress, ct);
                Check("video", v.Info is { Codec: "h264", Width: 640, Height: 352, Fps: 24, Frames: 25 }, $"{v.Info.Codec} {v.Info.Width}x{v.Info.Height}, {v.Info.Fps} fps, {v.Info.Frames} fotogrammi, {v.Elapsed.TotalSeconds:N0} s");
                Check("anteprime ricevute", previews > 0, previews.ToString());
                Check("immagine non vuota", !await Ffmpeg.IsBlankAsync(v.File, ct));
                print("       file: " + v.File);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Check("generazione", false, e.Message);
                print("       log: " + server.LogFile);
            }
        }
        if (pid is { } id)
        {
            bool alive;
            try { using var p = System.Diagnostics.Process.GetProcessById(id); alive = !p.HasExited; } catch (ArgumentException) { alive = false; }
            Check("motore chiuso alla fine", !alive);
        }
        print(ok ? "SELFTEST RIUSCITO" : "SELFTEST FALLITO");
        return ok;
    }

    private sealed class Direct(Action<GenProgress> a) : IProgress<GenProgress> { public void Report(GenProgress p) => a(p); }
}
