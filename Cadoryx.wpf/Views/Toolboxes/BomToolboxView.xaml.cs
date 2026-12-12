using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Cadoryx.Db.Assemblies;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.wpf.Views.Toolboxes;

/// <summary>
/// The bill of materials panel (2026-12-09, A8). 2026-12-10: after its three columns, one for each custom property the listed parts
/// have, made again when the list is (a part without the property shows an empty cell).
/// </summary>
public partial class BomToolboxView
{
    private BomToolboxViewModel? model;
    private readonly List<DataGridColumn> propertyColumns=[];
    public BomToolboxView()
    {
        InitializeComponent();
        DataContextChanged+=(_,_)=>Attach(DataContext as BomToolboxViewModel);
        Unloaded+=(_,_)=>Attach(null);
        Loaded+=(_,_)=>Attach(DataContext as BomToolboxViewModel);
    }
    private void Attach(BomToolboxViewModel? next)
    {
        if(model is not null){model.PropertyColumnsChanged-=OnPropertyColumns;if(model.ChooseCsvPath==ChooseCsvPath)model.ChooseCsvPath=null;}
        model=next;
        if(model is not null){model.PropertyColumnsChanged+=OnPropertyColumns;model.ChooseCsvPath??=ChooseCsvPath;}
        ShowPropertyColumns();
    }
    private string? ChooseCsvPath(string suggested)
    {
        var dialog=new Microsoft.Win32.SaveFileDialog{FileName=suggested,DefaultExt=".csv",Filter="CSV|*.csv",AddExtension=true};
        return dialog.ShowDialog(Window.GetWindow(this))==true?dialog.FileName:null;
    }
    private void OnPropertyColumns(object? sender,EventArgs e)=>ShowPropertyColumns();
    private void ShowPropertyColumns()
    {
        var names=model?.PropertyColumns??[];
        if(propertyColumns.Select(c=>(string)c.Header).SequenceEqual(names,StringComparer.Ordinal))
        {
            // The same columns: a value changed keeps its row's part (a record equal to the one before), so the cells are shown again.
            foreach(var cell in Cells(BomGrid))BindingOperations.GetBindingExpression(cell,TextBlock.TextProperty)?.UpdateTarget();
            return;
        }
        foreach(var column in propertyColumns)BomGrid.Columns.Remove(column);
        propertyColumns.Clear();
        if(model is not {} panel)return;
        foreach(var name in names)
        {
            var column=new DataGridTextColumn{Header=name,Width=DataGridLength.Auto,CanUserSort=false,
                Binding=new Binding{Mode=BindingMode.OneWay,Converter=new PropertyCell(panel,name)}};
            BomGrid.Columns.Add(column);propertyColumns.Add(column);
        }
    }
    /// <summary>The cells of the property columns the grid shows now.</summary>
    private static IEnumerable<TextBlock> Cells(DependencyObject root)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is TextBlock text&&BindingOperations.GetBinding(text,TextBlock.TextProperty)?.Converter is PropertyCell)yield return text;
            foreach(var cell in Cells(child))yield return cell;
        }
    }
    /// <summary>A part's value of one property, as the panel has it now.</summary>
    private sealed class PropertyCell(BomToolboxViewModel panel,string name):IValueConverter
    {
        public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>value is BomPart part?panel.PropertyValue(part,name):"";
        public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
    }
}
