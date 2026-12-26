using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Ciak.App.ViewModels;

namespace Ciak.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        // Con lo schermo al 150% lo spazio può essere meno della dimensione prevista.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.96);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.96);
        DataContext = _vm;
        Loaded += async (_, _) => await _vm.StartAsync();
        // Con una domanda aperta il resto della finestra non risponde, nemmeno da tastiera.
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Dialog)) Body.IsEnabled = _vm.Dialog is null; };
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm.Dialog is { } d) { d.Close(); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // La coda va svuotata qui, sul thread della finestra.
        _vm.Generate.CancelAll();
        // Chiude subito anche il motore, senza aspettare la fine del video.
        Task.Run(async () => await _vm.DisposeAsync()).Wait(TimeSpan.FromSeconds(12));
    }
}
