using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Ciak.Core;

namespace Ciak.App;

public partial class App : Application
{
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int pid);

    private Mutex? _single;

    public App()
    {
        AppInfo.AddRuntimeToPath();
        // Su questo PC le finestre WPF disegnate dalla scheda restano bianche, anche una di prova con un solo pulsante.
        // Il rendering software basta per questa interfaccia e non toglie VRAM alla generazione.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        // L'interfaccia è in inglese (richiesta dell'utente) anche se Windows usa un'altra lingua: date e numeri devono seguirla.
        // Va impostato qui: dentro OnStartup, che è async, la scelta si perderebbe alla fine del metodo.
        var en = CultureInfo.GetCultureInfo("en-GB");
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = en;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = en;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("en-GB")));
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--selftest"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(await RunSelfTest() ? 0 : 1);
            return;
        }
        // Due copie insieme si contenderebbero scheda, impostazioni e cronologia.
        _single = new Mutex(true, @"Local\" + AppInfo.Name + ".unica", out bool first);
        if (!first)
        {
            MessageBox.Show($"{AppInfo.Name} is already open.", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }
        DispatcherUnhandledException += (_, x) =>
        {
            Directory.CreateDirectory(AppInfo.LogDir);
            File.AppendAllText(Path.Combine(AppInfo.LogDir, "errori.log"), $"{DateTime.Now:s} {x.Exception}\n\n");
            MessageBox.Show($"An unexpected error occurred:\n\n{x.Exception.Message}\n\nDetails are in {AppInfo.LogDir}.", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            x.Handled = true;
        };
        Theme.Start(this);
        MainWindow = new MainWindow();
        MainWindow.Show();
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
        catch (Exception ex) { Print("ERROR " + ex); return false; }
    }
}
