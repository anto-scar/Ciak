using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Ciak.App.ViewModels;

namespace Ciak.App.Views;

public partial class GenerateView : UserControl
{
    private GenerateViewModel? _vm;

    public GenerateView()
    {
        InitializeComponent();
        // La schermata viene ricreata a ogni cambio di pagina: il video riparte quando ci si torna.
        Loaded += (_, _) => { _vm = DataContext as GenerateViewModel; if (_vm is null) return; _vm.PropertyChanged += Changed; Restart(); };
        Unloaded += (_, _) => { if (_vm is not null) _vm.PropertyChanged -= Changed; Player.Close(); };
    }

    private void Changed(object? s, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(GenerateViewModel.ResultUri)) Restart(); }

    private void Restart()
    {
        CannotPlay.Visibility = Visibility.Collapsed;
        if (_vm?.ResultUri is null) Player.Close();
        else Player.Play();
    }

    private void Loop(object s, RoutedEventArgs e) { Player.Position = TimeSpan.Zero; Player.Play(); }
    private void Failed(object? s, ExceptionRoutedEventArgs e) => CannotPlay.Visibility = Visibility.Visible;
}
