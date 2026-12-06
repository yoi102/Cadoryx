using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace Cadoryx.Ava.Views.Settings;

/// <summary>
/// Places each 54 px badge at the radial midpoint of the 348 px preview's annulus (Cadoryx.wpf/Views/Settings/RadialSlotPositionConverter.cs).
/// The parameter "X" or "Y" gives the left or top edge; "Margin" gives both as the badge's margin, which places it in the canvas of the
/// slots (an item's own position, as WPF's container style set Canvas.Left and Canvas.Top).
/// </summary>
public sealed class RadialSlotPositionConverter : IValueConverter
{
    public static readonly RadialSlotPositionConverter Instance=new();
    internal const double Center=174;
    internal const double Radius=(46+156)/2.0;
    internal const double HalfBadge=27;
    /// <summary>The radius of the delete target in the middle of the preview.</summary>
    internal const double DeleteRadius=46;

    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)
    {
        if(value is not int index||index is <0 or >7)return AvaloniaProperty.UnsetValue;
        var (x,y)=Position(index);
        return parameter switch{"Y"=>y,"Margin"=>new Thickness(x,y,0,0),_=>x};
    }
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
    /// <summary>The top-left corner of the badge of slot <paramref name="index"/> (0 at the top, clockwise).</summary>
    internal static (double X,double Y) Position(int index)
    {
        var angle=-Math.PI/2+index*Math.PI/4;
        return (Center+Radius*Math.Cos(angle)-HalfBadge,Center+Radius*Math.Sin(angle)-HalfBadge);
    }
}
