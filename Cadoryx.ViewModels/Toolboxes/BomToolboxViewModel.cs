using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using AvalonDock.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>
/// The bill of materials beside the model (2026-12-09, A8 of docs/CAD_WORKFLOW_COMPARISON.md): the parts of the active document with how
/// many instances there are of each and their mass, made again whenever the document shown changes (an instance inserted, shared, hidden
/// or deleted). It was seen only in the engineering delivery dialog under File, whose list it is (the visible objects, mass from the
/// cached volume and the material). A row clicked selects every instance of its part in the view, to find where they are.
/// </summary>
public partial class BomToolboxViewModel:CadToolboxViewModelBase
{
    private CadDocumentViewModel? document;
    private DocumentStateId? shown;
    private bool shownIncludeHidden;
    private bool refreshing;
    public ImmutableArray<BomPart> Parts {get;private set;}=[];
    /// <summary>2026-12-10: a column for each custom property the listed parts have, in the order they first appear (the CSV export's too).</summary>
    public ImmutableArray<string> PropertyColumns {get;private set;}=[];
    /// <summary>A part's value of the property <paramref name="name"/> as it is now; empty when the part does not have it.</summary>
    public string PropertyValue(BomPart part,string name)=>document?.Session.DisplaySnapshot is {} snapshot&&part is not null?
        CustomPropertyValues.Find(snapshot,part.DefinitionId,name,document.FileStem)??"":"";
    /// <summary>Raised after the rows or the property columns are made again (the views make their property columns again).</summary>
    public event EventHandler? PropertyColumnsChanged;
    /// <summary>Optional view callback to choose a CSV path when exporting from the BOM panel.</summary>
    public Func<string,string?>? ChooseCsvPath {get;set;}
    /// <summary>When true, hidden components and bodies are included in the BOM table and CSV export.</summary>
    [ObservableProperty] private bool includeHidden;
    /// <summary>How many parts and instances there are, as the delivery dialog says it.</summary>
    public string Summary=>string.Format(Strings.DeliverySummary,Parts.Length,Parts.Sum(p=>p.Quantity));
    public bool HasDocument=>document is not null;
    public bool HasParts=>!Parts.IsEmpty;
    /// <summary>A document with no visible part says so instead of showing an empty table.</summary>
    public bool IsEmpty=>document is not null&&Parts.IsEmpty;
    [ObservableProperty] private BomPart? selectedPart;
    public BomToolboxViewModel(IToolboxIconProvider iconProvider):base("toolbox.bom",Strings.BomPanel,DockZone.RightTop,"",false)
    {
        ArgumentNullException.ThrowIfNull(iconProvider);
        Icon=iconProvider.Bom;
    }
    partial void OnIncludeHiddenChanged(bool value)=>Refresh(force:true);
    public void Bind(CadDocumentViewModel? value)
    {
        if(document is not null)document.SceneChanged-=OnScene;
        document=value;shown=null;
        if(document is not null)document.SceneChanged+=OnScene;
        Refresh(force:true);
    }
    private void OnScene(object? sender,EventArgs e)=>Refresh(force:false);
    /// <summary>The list made again when the document shown is another state (a preview or a selection changes nothing in it).</summary>
    private void Refresh(bool force=false)
    {
        var snapshot=document?.Session.DisplaySnapshot;
        if(!force&&snapshot is not null&&snapshot.StateId==shown&&shownIncludeHidden==IncludeHidden)return;
        shown=snapshot?.StateId;shownIncludeHidden=IncludeHidden;
        var key=SelectedPart?.DefinitionId;
        try{Parts=snapshot is null?[]:BillOfMaterials.Create(snapshot,visibleOnly:!IncludeHidden).Parts;}
        catch(CadValidationException ex){Parts=[];document?.Report(ex);}
        ImmutableArray<string> columns=snapshot is null?[]:CustomPropertyValues.NamesOf(snapshot,Parts.Select(p=>p.DefinitionId));
        bool changedColumns=!columns.SequenceEqual(PropertyColumns,StringComparer.Ordinal);PropertyColumns=columns;
        refreshing=true;
        try
        {
            OnPropertyChanged(nameof(Parts));OnPropertyChanged(nameof(Summary));OnPropertyChanged(nameof(HasDocument));
            OnPropertyChanged(nameof(HasParts));OnPropertyChanged(nameof(IsEmpty));
            ExportCsvCommand.NotifyCanExecuteChanged();
            if(changedColumns)OnPropertyChanged(nameof(PropertyColumns));
            // The row stays chosen while its part is still listed; choosing it again selects nothing anew.
            SelectedPart=key is {} id?Parts.FirstOrDefault(p=>p.DefinitionId==id):null;
        }
        finally{refreshing=false;}
        PropertyColumnsChanged?.Invoke(this,EventArgs.Empty);
    }
    /// <summary>Builds RFC 4180 CSV text for the current BOM table including all custom property columns.</summary>
    public string BuildCsv()
    {
        static string Cell(string value)=>value.IndexOfAny([',','"','\n','\r'])>=0?"\""+value.Replace("\"","\"\"")+"\"":value;
        static string Num(double? value)=>value is {} v?v.ToString("0.######",CultureInfo.InvariantCulture):"";
        var sb=new StringBuilder();
        var header=new List<string>{"Part","Quantity","Unit mass (kg)","Total mass (kg)"};
        header.AddRange(PropertyColumns);
        sb.AppendLine(string.Join(',',header.Select(Cell)));
        foreach(var part in Parts)
        {
            var cells=new List<string>
            {
                part.Name,
                part.Quantity.ToString(CultureInfo.InvariantCulture),
                Num(part.UnitMassKg),
                Num(part.TotalMassKg)
            };
            foreach(var col in PropertyColumns)cells.Add(PropertyValue(part,col));
            sb.AppendLine(string.Join(',',cells.Select(Cell)));
        }
        return sb.ToString();
    }
    [RelayCommand(CanExecute=nameof(HasParts))] private async Task ExportCsvAsync()
    {
        if(!HasParts||document is not {} doc)return;
        var suggested=(doc.FileStem is {Length:>0} stem?stem:doc.DisplayName)+"-bom.csv";
        var path=ChooseCsvPath?.Invoke(suggested);
        if(string.IsNullOrWhiteSpace(path))return;
        try
        {
            await File.WriteAllTextAsync(path,BuildCsv(),new UTF8Encoding(true));
            doc.ToolStatus=$"BOM exported to {Path.GetFileName(path)}.";
        }
        catch(Exception ex){doc.Report(ex);}
    }
    partial void OnSelectedPartChanged(BomPart? value)
    {
        if(refreshing||value is null||document is not {} doc)return;
        var snapshot=doc.Session.DisplaySnapshot;
        if(snapshot.Definitions.GetValueOrDefault(value.DefinitionId) is not PartDefinition part)return;
        var targets=snapshot.EnumerateOccurrences().Where(o=>o.DefinitionId==part.Id&&(IncludeHidden||o.IsVisible))
            .SelectMany(o=>part.Bodies.Where(snapshot.Bodies.ContainsKey).Select(b=>snapshot.Bodies[b]).Where(b=>IncludeHidden||b.IsVisible)
                .Select(b=>new SelectionTarget(o.Path,b.Id,b.Geometry.Revision)));
        doc.Selection.Replace(targets);
    }
    public void RefreshLanguage(){Retitle(Strings.BomPanel);OnPropertyChanged(nameof(Summary));}
}
