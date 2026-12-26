using System.Reflection;
using System.Text.Json;

namespace Ciak.Core;

/// <summary>Nome dell'app e percorsi. Il nome provvisorio sta solo qui.</summary>
public static class AppInfo
{
    public const string Name = "Ciak";
    public const string DefaultRoot = @"C:\Claude\Ciak";

    /// <summary>Cartella che contiene engine\, models\ e video\.</summary>
    public static string Root { get; } = FindRoot(AppContext.BaseDirectory);

    public static string EngineDir => Path.Combine(Root, "engine");
    public static string ServerExe => Path.Combine(EngineDir, "sd-server.exe");
    public static string FfmpegExe => Path.Combine(EngineDir, "ffmpeg.exe");
    public static string FfprobeExe => Path.Combine(EngineDir, "ffprobe.exe");
    public static string DefaultModelsDir => Path.Combine(Root, "models");
    public static string DefaultVideoDir => VideoDirFor(Root, IsInstalled(AppContext.BaseDirectory));

    /// <summary>Il programma di installazione lascia accanto all'exe il proprio disinstallatore.</summary>
    public static bool IsInstalled(string exeDir) => File.Exists(Path.Combine(exeDir, "unins000.exe"));
    /// <summary>Installata, l'app sta in una cartella nascosta (AppData): i video vanno dove l'utente li trova.</summary>
    internal static string VideoDirFor(string root, bool installed) => installed
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), Name)
        : Path.Combine(root, "video");

    /// <summary>
    /// Librerie Visual C++ per il motore, incluse dal setup per i PC che non le hanno. Stanno fuori da engine\ perché un aggiornamento
    /// del motore la svuota. In fondo al PATH: se Windows ha già le sue, vincono quelle.
    /// </summary>
    public static void AddRuntimeToPath()
    {
        var dir = Path.Combine(Root, "runtime");
        if (Directory.Exists(dir)) Environment.SetEnvironmentVariable("PATH", Environment.GetEnvironmentVariable("PATH") + ";" + dir);
    }

    /// <summary>%LOCALAPPDATA%\Ciak: impostazioni, log e cartella di lavoro del motore.</summary>
    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);

    public static string LogDir => Path.Combine(DataDir, "log");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");

    /// <summary>Risale dalle cartelle superiori (dist\, src\...\bin\...) finché trova il motore.</summary>
    public static string FindRoot(string start)
    {
        for (var d = new DirectoryInfo(start); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "engine", "sd-server.exe"))) return d.FullName;
        if (Directory.Exists(DefaultRoot)) return DefaultRoot;
        // Su un altro PC: accanto all'exe, o una cartella sopra se l'exe sta in dist\.
        var dir = new DirectoryInfo(start);
        return dir.Name.Equals("dist", StringComparison.OrdinalIgnoreCase) && dir.Parent is not null ? dir.Parent.FullName : dir.FullName;
    }

    internal static T ReadEmbedded<T>(string file)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Ciak.Core.Data.{file}")
            ?? throw new InvalidOperationException($"Missing internal data: {file}");
        return JsonSerializer.Deserialize<T>(s, Json.Options)!;
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };
}

/// <summary>Errore già spiegato in italiano, da mostrare così com'è.</summary>
public class CiakException(string message, Exception? inner = null) : Exception(message, inner);
