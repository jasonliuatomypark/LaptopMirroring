using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Wpf.Ui.Controls;

namespace LaptopMirroring.App.ViewModels;

/// <summary>SymbolRegular → SymbolIcon（ui:Button.Icon 需要 IconElement）。</summary>
public sealed class SymbolToIconConverter : IValueConverter
{
    public static SymbolToIconConverter Instance { get; } = new();
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is SymbolRegular s ? new SymbolIcon { Symbol = s } : null;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>bool → Visibility，ConverterParameter="Invert" 反轉。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is true;
        if (parameter is string p && p == "Invert") b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>數字非 0 → Visible（例如字串長度）。</summary>
public sealed class NonZeroToVisibilityConverter : IValueConverter
{
    public static NonZeroToVisibilityConverter Instance { get; } = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int n && n != 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
