using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Db.Assemblies;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.Ava.Views.Toolboxes;

/// <summary>
/// The bill of materials panel (Cadoryx.wpf/Views/Toolboxes/BomToolboxView, 2026-12-09, A8). 2026-12-10: after its three columns, one
/// for each custom property the listed parts have, made again when the list is (a part without the property shows an empty cell). The
/// cells are built in code from the panel's values, so the rows need no reflection metadata (TrimmerRoots.xml).
/// </summary>
public partial class BomToolboxView : UserControl
{
    private BomToolboxViewModel? model;
    private readonly List<DataGridColumn> propertyColumns=[];
    public BomToolboxView()
    {
        InitializeComponent();
        DataContextChanged+=(_,_)=>Attach(DataContext as BomToolboxViewModel);
        DetachedFromVisualTree+=(_,_)=>Attach(null);
        AttachedToVisualTree+=(_,_)=>Attach(DataContext as BomToolboxViewModel);
    }
    private void Attach(BomToolboxViewModel? next)
    {
        if(model is not null){model.PropertyColumnsChanged-=OnPropertyColumns;if(model.ChooseCsvPath==ChooseCsvPath)model.ChooseCsvPath=null;}
        model=next;
        if(model is not null){model.PropertyColumnsChanged+=OnPropertyColumns;model.ChooseCsvPath??=ChooseCsvPath;}
        ShowPropertyColumns();
    }
    private string? ChooseCsvPath(string suggested)=>CadFileDialogs.Wait(async ()=>
    {
        if(TopLevel.GetTopLevel(this) is not {} owner)return null;
        var file=await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName=CadFileDialogs.SafeName(suggested),DefaultExtension="csv",FileTypeChoices=CadFileDialogs.Types("CSV|*.csv"),ShowOverwritePrompt=true
        });
        return file?.TryGetLocalPath();
    });
    private void OnPropertyColumns(object? sender,EventArgs e)=>ShowPropertyColumns();
    /// <summary>What a cell of a property column shows: the property's name (its row's part is its data context).</summary>
    private sealed record PropertyCell(string Name);
    private void Show(TextBlock cell)=>cell.Text=model is {} panel&&cell.DataContext is BomPart part&&cell.Tag is PropertyCell column?panel.PropertyValue(part,column.Name):"";
    private void ShowPropertyColumns()
    {
        var names=model?.PropertyColumns??[];
        if(propertyColumns.Select(c=>c.Header as string).SequenceEqual(names,StringComparer.Ordinal))
        {
            // The same columns: a value changed keeps its row's part (a record equal to the one before), so the cells are shown again.
            foreach(var cell in BomGrid.GetVisualDescendants().OfType<TextBlock>())if(cell.Tag is PropertyCell)Show(cell);
            return;
        }
        foreach(var column in propertyColumns)BomGrid.Columns.Remove(column);
        propertyColumns.Clear();
        if(model is null)return;
        foreach(var name in names)
        {
            var column=new DataGridTemplateColumn{Header=name,Width=DataGridLength.Auto,CanUserSort=false,
                CellTemplate=new FuncDataTemplate<BomPart>((_,_)=>
                {
                    var cell=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new(4,0),Tag=new PropertyCell(name)};
                    cell.DataContextChanged+=(_,_)=>Show(cell);Show(cell);
                    return cell;
                })};
            BomGrid.Columns.Add(column);propertyColumns.Add(column);
        }
    }
}
