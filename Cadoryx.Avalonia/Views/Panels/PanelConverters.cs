using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Cadoryx.AI.Contracts;
using Material.Icons;

namespace Cadoryx.Ava.Views.Panels;

/// <summary>
/// The type icon of a model tree row. The view model names a Material Design icon (ModelTreeItemViewModel.Icon); the names it uses are an
/// explicit table here, so nothing is looked up by reflection (NativeAOT).
/// </summary>
public sealed class TreeIconConverter : IValueConverter
{
    public static readonly TreeIconConverter Instance=new();
    public static MaterialIconKind Kind(string? name)=>name switch
    {
        "PackageVariantClosed"=>MaterialIconKind.PackageVariantClosed,
        "PackageVariant"=>MaterialIconKind.PackageVariant,
        "History"=>MaterialIconKind.History,
        "CubeOutline"=>MaterialIconKind.CubeOutline,
        "CogOutline"=>MaterialIconKind.CogOutline,
        "VectorPolyline"=>MaterialIconKind.VectorPolyline,
        "SourceBranch"=>MaterialIconKind.SourceBranch,
        "Magnet"=>MaterialIconKind.Magnet,
        "AlertCircleOutline"=>MaterialIconKind.AlertCircleOutline,
        "RhombusOutline"=>MaterialIconKind.RhombusOutline,
        "VectorSquare"=>MaterialIconKind.VectorSquare,
        "VectorLine"=>MaterialIconKind.VectorLine,
        "RecordCircleOutline"=>MaterialIconKind.RecordCircleOutline,
        _=>MaterialIconKind.FolderOutline
    };
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>Kind(value as string);
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>The colour of a command panel line's type (Cadoryx.wpf CommandLineToolboxView: errors red, warnings amber, actions blue).</summary>
public sealed class TerminalKindBrushConverter : IValueConverter
{
    public static readonly TerminalKindBrushConverter Instance=new();
    private static readonly IBrush Error=new SolidColorBrush(Color.Parse("#E66D78"));
    private static readonly IBrush Warning=new SolidColorBrush(Color.Parse("#DDA647"));
    private static readonly IBrush Action=new SolidColorBrush(Color.Parse("#579FE8"));
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value switch
    {
        "Error"=>Error,
        "Warning"=>Warning,
        "Action"=>Action,
        _=>AvaloniaProperty.UnsetValue
    };
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>The card colour of a chat line by its role (Cadoryx.wpf AiAssistantToolboxView's data triggers).</summary>
public sealed class ChatRoleBrushConverter : IValueConverter
{
    public static readonly ChatRoleBrushConverter Instance=new();
    private static readonly IBrush Default=new SolidColorBrush(Color.Parse("#12000000"));
    private static readonly IBrush User=new SolidColorBrush(Color.Parse("#243F51B5"));
    private static readonly IBrush Tool=new SolidColorBrush(Color.Parse("#1828A745"));
    private static readonly IBrush Error=new SolidColorBrush(Color.Parse("#20D32F2F"));
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value switch
    {
        "User"=>User,
        "System"=>Brushes.Transparent,
        "Tool"=>Tool,
        "Error"=>Error,
        _=>Default
    };
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>True when a text equals the converter's parameter (WPF: a DataTrigger on a string value, e.g. the tool kind "Extrude").</summary>
public sealed class TextEqualsConverter : IValueConverter
{
    public static readonly TextEqualsConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value is string text&&parameter is string expected&&string.Equals(text,expected,StringComparison.Ordinal);
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>Whether the assistant's provider is Codex (<see cref="IsCodex"/>) or not (<see cref="IsNotCodex"/>): which settings show.</summary>
public sealed class CodexProviderConverter(bool codex) : IValueConverter
{
    public static readonly CodexProviderConverter IsCodex=new(true);
    public static readonly CodexProviderConverter IsNotCodex=new(false);
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value is AiAssistantProvider provider&&(provider==AiAssistantProvider.Codex)==codex;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}
