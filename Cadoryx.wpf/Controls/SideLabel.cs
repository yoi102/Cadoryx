using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Cadoryx.ViewModels;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// A panel's name on the narrow side button strips: Chinese and Japanese stand upright one character under the other,
/// as they are written vertically; other names are turned a quarter to read top down. Delegates to <see cref="SideLabelFormatter"/>.
/// </summary>
public static class SideLabel
{
    public static bool Upright(string? text)=>SideLabelFormatter.Upright(text);
    public static string Text(string? text)=>SideLabelFormatter.Text(text);
}

/// <summary>The side strip's label text (<see cref="SideLabel.Text"/>).</summary>
public sealed class SideLabelTextConverter:IValueConverter
{
    public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>SideLabel.Text(value as string);
    public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
}

/// <summary>The side strip's label turn: none for upright names, a quarter turn for the others.</summary>
public sealed class SideLabelTurnConverter:IValueConverter
{
    private static readonly Transform Quarter=new RotateTransform(90);
    static SideLabelTurnConverter()=>Quarter.Freeze();
    public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>SideLabel.Upright(value as string)?Transform.Identity:Quarter;
    public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
}
