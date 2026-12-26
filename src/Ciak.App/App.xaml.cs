using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Ciak.Core;

namespace Ciak.App;

public partial class App : Application
{
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int pid);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--selftest"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(await RunSelfTest() ? 0 : 1);
            return;
        }
        new MainWindow().Show();
    }

    private static async Task<bool> RunSelfTest()
    {
        // Un'app grafica non ha una console: uso quella di chi l'ha lanciata e scrivo anche su file.
        AttachConsole(-1);
        Directory.CreateDirectory(AppInfo.LogDir);
        await using var file = new StreamWriter(Path.Combine(AppInfo.LogDir, "selftest.txt")) { AutoFlush = true };
        using var con = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        void Print(string s) { file.WriteLine(s); try { con.WriteLine(s); } catch (IOException) { } }
        try { return await Task.Run(() => SelfTest.RunAsync(Print)); }
        catch (Exception ex) { Print("ERRORE " + ex); return false; }
    }
}
