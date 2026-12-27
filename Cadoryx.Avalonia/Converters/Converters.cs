using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Notifications;

namespace Cadoryx.Ava.Converters;

// The converters of the WPF interface (Cadoryx.wpf/Converters). Visibility becomes IsVisible (a bool); nothing creates instances by
// reflection (NativeAOT): the default of a boxed value type is an uninitialized instance of the type the value already has.

/// <summary>True for a value that is set (not null, not its type's default), as the WPF DefaultToBooleanConverter / DefaultToVisibilityConverter.</summary>
public sealed class IsSetConverter(bool whenSet) : IValueConverter
{
    /// <summary>True when the value is set (WPF: DefaultToBooleanConverter, DefaultToVisibilityConverter.NotCollapsedInstance).</summary>
    public static readonly IsSetConverter Set=new(true);
    /// <summary>True when the value is not set (WPF: DefaultToVisibilityConverter.CollapsedInstance).</summary>
    public static readonly IsSetConverter NotSet=new(false);
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>IsDefault(value)!=whenSet;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming","IL2072",Justification="The type is that of a boxed value that exists; an uninitialized value type needs no constructor.")]
    internal static bool IsDefault(object? value)
    {
        if(value is null||value==AvaloniaPropertyUnset||ReferenceEquals(value,BindingOperations.DoNothing))return true;
        var type=value.GetType();
        return type.IsValueType&&value.Equals(RuntimeHelpers.GetUninitializedObject(type));
    }
    private static readonly object AvaloniaPropertyUnset=Avalonia.AvaloniaProperty.UnsetValue;
}

/// <summary>
/// For the value of a drop-down list (SelectedValue="{Binding ..., Converter={x:Static cv:ListValueConverter.Chosen}}"): what is chosen goes
/// to the view model, "nothing chosen" does not (2026-12-16). Avalonia's list clears its value whenever it gets its items: when its window or
/// panel is made, when another document is shown in the panel, when the view model makes the list again. A two-way binding wrote that to
/// the view model as null, and the value the list found again a moment later could not undo what the null had done there: a new fillet of
/// edges was followed by the full-round editor, a draft angle typed for an extrusion went back to 0 when its result was chosen, and a
/// document that was not shown for a moment lost the part and the layer its next body goes to. Every SelectedValue binding of the views has
/// this converter, and so has the row (SelectedItem) of a list whose rows are the shown document's: shown another document, such a list let
/// go of its row and wrote that to the document shown before, whose tool lost its sketch profile. ListValues selects the same row again when
/// the rows are made again. A row whose value is null ("none") cannot be chosen through the converter: a list that has one is bound by its
/// row, to a property that ignores null (SupportKindChoice, MoveKindChoice). ListValueBindingTests holds the views to all of this.
/// </summary>
public sealed class ListValueConverter : IValueConverter
{
    public static readonly ListValueConverter Chosen=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>value??BindingOperations.DoNothing;
}

/// <summary>True when an enum value equals the parameter (the enum member's name); back: the parameter's member when checked.</summary>
public sealed class EnumToBooleanConverter : IValueConverter
{
    public static EnumToBooleanConverter Instance {get;}=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>
        value is Enum&&parameter is not null&&(parameter is string name?string.Equals(value.ToString(),name,StringComparison.Ordinal):value.Equals(parameter));
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)
    {
        if(parameter is null||value is not true)return BindingOperations.DoNothing;
        if(parameter is not string name)return parameter;
        var enumType=Nullable.GetUnderlyingType(targetType)??targetType;
        return enumType.IsEnum&&Enum.TryParse(enumType,name,out var member)?member:BindingOperations.DoNothing;
    }
}

/// <summary>The short name of an interface language (EN, CN, JP) for its LCID.</summary>
public sealed class LcidToStringConverter : IValueConverter
{
    public static readonly LcidToStringConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>
        value is int lcid?lcid switch{2052=>"CN",1041=>"JP",_=>"EN"}:Avalonia.AvaloniaProperty.UnsetValue;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>The level of a message (information, warning, error) in the interface language instead of the enum name.</summary>
public sealed class MessageLevelConverter : IValueConverter
{
    public static MessageLevelConverter Instance {get;}=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>
        value is CadMessageLevel level?Strings.ResourceManager.GetString("MessageLevel"+level,Strings.Culture)??level.ToString():value;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>
/// True when the first text says something the other texts of the panel do not already say (2026-12-02: the modeling panel showed the
/// drawing hint under its button and again as the status line at its foot).
/// </summary>
public sealed class NewTextConverter : IMultiValueConverter
{
    public static readonly NewTextConverter Instance=new();
    public object? Convert(IList<object?> values,Type targetType,object? parameter,CultureInfo culture)
    {
        if(values.Count==0||values[0] is not string {Length:>0} text)return false;
        return !values.Skip(1).Any(other=>other is string shown&&string.Equals(shown.Trim(),text.Trim(),StringComparison.Ordinal));
    }
}

/// <summary>The ARGB <see cref="uint"/> of the settings as a <see cref="Color"/> for a colour picker, and back.</summary>
public sealed class UIntColorConverter : IValueConverter
{
    public static readonly UIntColorConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>
        value is uint color?Color.FromUInt32(color):Avalonia.AvaloniaProperty.UnsetValue;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>
        value is Color color?color.ToUInt32():BindingOperations.DoNothing;
}

/// <summary>A double of a view model for a NumericUpDown's decimal value, and back (NaN and infinities are not set).</summary>
public sealed class DoubleDecimalConverter : IValueConverter
{
    public static readonly DoubleDecimalConverter Instance=new();
    /// <summary>
    /// The number by its shortest text, which WPF's boxes show too (2026-12-16): a cast gives the binary number in full since .NET 11, and
    /// 12.7 stood in a box as 12.699999999999999289457264240. The double read back is the same. Null for what no decimal holds.
    /// </summary>
    internal static decimal? Written(double value)=>double.IsFinite(value)&&Math.Abs(value)<7.9e27?
        decimal.Parse(value.ToString("R",CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture):null;
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value switch
    {
        double d=>Written(d),
        float f=>Written(double.Parse(f.ToString("R",CultureInfo.InvariantCulture),CultureInfo.InvariantCulture)),
        int i=>(decimal?)i,
        _=>null
    };
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)
    {
        if(value is not decimal d)return BindingOperations.DoNothing;
        var target=Nullable.GetUnderlyingType(targetType)??targetType;
        if(target==typeof(int))return (int)Math.Round(d);
        if(target==typeof(float))return (float)d;
        return (double)d;
    }
}

/// <summary>A text for a key of the interface's resources (a view model that names a resource key), in the current language.</summary>
public sealed class ResourceTextConverter : IValueConverter
{
    public static readonly ResourceTextConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>
        value is string key?Strings.ResourceManager.GetString(key,Strings.Culture)??key:value;
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}
