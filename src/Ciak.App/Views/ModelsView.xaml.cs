using System.Windows;
using System.Windows.Controls;
using Ciak.App.ViewModels;

namespace Ciak.App.Views;

public partial class ModelsView : UserControl
{
    public ModelsView() => InitializeComponent();

    private void OnDragOver(object s, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object s, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] f && DataContext is ModelsViewModel m) await m.ImportAsync(f);
    }
}
