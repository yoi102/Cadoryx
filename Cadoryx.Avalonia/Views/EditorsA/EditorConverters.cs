using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Material.Icons;

namespace Cadoryx.Ava.Views.EditorsA;

/// <summary>
/// True when a value (a sketch tool's key, an enum member) is one of the names in the parameter, separated by "|": the port of the WPF
/// editors' DataTriggers that show a field only for some tools or choices (Value="Polygon", Value="{x:Static db:ExtrusionTermination.Plane}").
/// </summary>
public sealed class ValueIsConverter(bool when) : IValueConverter
{
    /// <summary>True when the value is one of the names.</summary>
    public static readonly ValueIsConverter Instance=new(true);
    /// <summary>True when the value is none of the names.</summary>
    public static readonly ValueIsConverter Not=new(false);
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)
    {
        if(value is null||parameter is not string names)return !when;
        var text=value.ToString();
        bool found=names.Split('|',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Any(n=>string.Equals(n,text,StringComparison.Ordinal));
        return found==when;
    }
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>A Material Design icon name of a view model (WPF: PackIcon Kind="{Binding Icon}") as Material.Icons' kind.</summary>
public sealed class IconKindConverter : IValueConverter
{
    public static readonly IconKindConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>
        value is string name&&Enum.TryParse<MaterialIconKind>(name,false,out var kind)?kind:Avalonia.AvaloniaProperty.UnsetValue;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}
