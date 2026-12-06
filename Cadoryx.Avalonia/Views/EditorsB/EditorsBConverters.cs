using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Cadoryx.Ava.Views.EditorsB;

/// <summary>
/// The path data of a view model (SVG/WPF path mini-language, "M10,10L20,20…") as a geometry: WPF converts the text by itself
/// (Cadoryx.wpf/Views/CamEditorWindow.xaml binds Path.Data to a string); Avalonia's compiled bindings need the conversion said.
/// An empty text is no geometry.
/// </summary>
public sealed class PathDataConverter : IValueConverter
{
    public static readonly PathDataConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)
    {
        if(value is not string {Length:>0} text)return null;
        try{return StreamGeometry.Parse(text);}
        catch(FormatException){return null;}
    }
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>
/// An opacity for a flag, in place of the WPF interface's style triggers on Opacity and Visibility="Hidden": <see cref="Dimmed"/> greys a
/// cell whose value the row ignores (the static study's loads), <see cref="Hidden"/> keeps the place of something not shown (the mark of
/// the active configuration).
/// </summary>
public sealed class FlagOpacityConverter(double whenFalse) : IValueConverter
{
    public static readonly FlagOpacityConverter Dimmed=new(0.35);
    public static readonly FlagOpacityConverter Hidden=new(0);
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value is true?1.0:whenFalse;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}
