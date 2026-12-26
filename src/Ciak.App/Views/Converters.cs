using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Ciak.App.Views;

/// <summary>Visibile se il valore è vero, non nullo e non vuoto.</summary>
public sealed class ShowIf : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object? v, Type t, object? p, CultureInfo c)
    {
        bool on = v switch { null => false, bool b => b, string s => s.Length > 0, int i => i != 0, _ => true };
        return on != Invert ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object? v, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class Not : IValueConverter
{
    public object Convert(object? v, Type t, object? p, CultureInfo c) => v is not true;
    public object ConvertBack(object? v, Type t, object? p, CultureInfo c) => v is not true;
}
