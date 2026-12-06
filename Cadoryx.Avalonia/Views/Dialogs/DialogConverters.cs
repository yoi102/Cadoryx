using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Cadoryx.Db;
using Cadoryx.Pdm;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views.Dialogs;

/// <summary>
/// The name or the value of a choice of the view models (<see cref="MaterialAppearanceEditorViewModel.Choice{T}"/>,
/// <see cref="PdmChoice{T}"/>) for a combo box. The WPF interface shows them with DisplayMemberPath="Name" and SelectedValuePath="Value";
/// a compiled binding cannot name a generic type in XAML, so the choice types are listed here instead of being read by reflection
/// (NativeAOT). Used as <c>ItemTemplate</c> text and as <c>SelectedValueBinding</c>.
/// </summary>
public sealed class ChoiceConverter(bool value) : IValueConverter
{
    /// <summary>The name a choice is shown with.</summary>
    public static readonly ChoiceConverter Name=new(false);
    /// <summary>The value a choice stands for (the combo box's selected value).</summary>
    public static readonly ChoiceConverter Value=new(true);
    public object? Convert(object? item,Type targetType,object? parameter,CultureInfo culture)=>Of(item) is {} choice?(value?choice.Value:choice.Name):item;
    public object? ConvertBack(object? item,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
    internal static (object Value,string Name)? Of(object? choice)=>choice switch
    {
        MaterialAppearanceEditorViewModel.Choice<CadMaterialShading> c=>(c.Value,c.Name),
        MaterialAppearanceEditorViewModel.Choice<CadMaterialCulling> c=>(c.Value,c.Name),
        MaterialAppearanceEditorViewModel.Choice<CadMaterialAlphaMode> c=>(c.Value,c.Name),
        MaterialAppearanceEditorViewModel.Choice<CadTextureFilter> c=>(c.Value,c.Name),
        MaterialAppearanceEditorViewModel.Choice<CadTextureAnisotropy> c=>(c.Value,c.Name),
        PdmChoice<VaultRelationKind> c=>(c.Value,c.Name),
        _=>null
    };
}

/// <summary>
/// A nullable double of a view model for a NumericUpDown, and back; an emptied field gives null, as MahApps' NumericUpDown does for a
/// nullable value (the engineering properties of a material are optional).
/// </summary>
public sealed class NullableNumberConverter : IValueConverter
{
    public static readonly NullableNumberConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value switch
    {
        double d when double.IsFinite(d)&&Math.Abs(d)<7.9e27=>(decimal?)(decimal)d,
        _=>null
    };
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>value switch
    {
        decimal d=>(double?)(double)d,
        null when Nullable.GetUnderlyingType(targetType) is not null||!targetType.IsValueType=>null,
        _=>BindingOperations.DoNothing
    };
}

/// <summary>
/// The order of a data grid's column by a value of its rows (a DataGridColumn's CustomSortComparer), so that template columns sort as the
/// WPF interface's text columns do and nothing is looked up by reflection (NativeAOT). Values compare as their own type does (text in the
/// current culture); empty values come first.
/// </summary>
public sealed class RowComparer<TRow>(Func<TRow,object?> key) : System.Collections.IComparer
{
    public int Compare(object? x,object? y)=>System.Collections.Comparer.Default.Compare(x is TRow a?key(a):null,y is TRow b?key(b):null);
}

/// <summary>True when an integer (a selected index) is one of the comma-separated values of the parameter, as the WPF DataTriggers on it.</summary>
public sealed class IndexInConverter : IValueConverter
{
    public static readonly IndexInConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>
        value is int index&&parameter is string list&&list.Split(',',StringSplitOptions.TrimEntries).Contains(index.ToString(CultureInfo.InvariantCulture));
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}
