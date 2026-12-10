using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// An edge the edge flange tool holds: picked in the view (its index on the body shown, with the face it lies on), or, while a feature is
/// edited, one the feature stands on (<see cref="Stored"/>).
/// </summary>
public sealed record EdgeFlangeToolEdge(int Index,Vector3d Start,Vector3d End,Vector3d Normal,string AdapterVersion,string Text)
{
    public SheetMetalFlangeEdge? Stored {get;init;}
    public double Length=>(End-Start).Length;
}
public sealed record EdgeFlangeMeasureChoice(EdgeFlangeLengthMeasure Value,string Text);
public sealed record EdgeFlangePositionChoice(EdgeFlangePosition Value,string Text);
public sealed record EdgeFlangeReliefChoice(EdgeFlangeRelief Value,string Text);

/// <summary>
/// Edge flange (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), as SOLIDWORKS' Edge Flange PropertyManager works: the ribbon's
/// button, or the 3D view's menu with edges of a sheet-metal body selected, starts the tool; straight edges of one sheet-metal body are
/// clicked in the view (a click adds an edge, another click on it takes it away), and the values (length and how it is measured, angle,
/// position, flip, bend radius and K-factor of the sheet, offsets, reliefs, mitre gap) are in the Properties panel while it runs. Enter makes
/// one flange on each edge, Esc ends without them. Editing the feature from the model tree opens the tool with its values; its edges stay
/// those it was made on (they are on the body before it, which the view no longer shows) and can only be taken away.
/// </summary>
public partial class SheetMetalEdgeFlangeToolViewModel : ObservableObject
{
    private readonly CadDocumentViewModel document;
    /// <summary>The body the picked edges are on, its geometry when the first was picked and the topology map their indices belong to.</summary>
    private BodyId? body;
    private GeometryAssetRef? geometry;
    private string? fingerprint;
    private double thickness;
    private FeatureId? editing;
    public SheetMetalEdgeFlangeToolViewModel(CadDocumentViewModel document)
    {
        this.document=document;
        document.PropertyChanged+=OnDocumentProperty;
        Edges.CollectionChanged+=(_,_)=>OnPropertyChanged(nameof(HasEdges));
        LoadChoices();
    }
    [ObservableProperty] private bool isActive;
    public ObservableCollection<EdgeFlangeToolEdge> Edges {get;}=[];
    public ObservableCollection<EdgeFlangeMeasureChoice> Measures {get;}=[];
    public ObservableCollection<EdgeFlangePositionChoice> Positions {get;}=[];
    public ObservableCollection<EdgeFlangeReliefChoice> Reliefs {get;}=[];
    [ObservableProperty] private EdgeFlangeMeasureChoice? selectedMeasure;
    [ObservableProperty] private EdgeFlangePositionChoice? selectedPosition;
    [ObservableProperty] private EdgeFlangeReliefChoice? selectedRelief;
    /// <summary>Millimetres and degrees, as the panel shows them.</summary>
    [ObservableProperty] private double length=20;
    [ObservableProperty] private double angle=90;
    [ObservableProperty] private double bendRadius=1;
    [ObservableProperty] private double kFactor=.5;
    [ObservableProperty] private bool flip;
    [ObservableProperty] private double startOffset;
    [ObservableProperty] private double endOffset;
    [ObservableProperty] private double reliefWidth=1;
    [ObservableProperty] private double reliefDepth=1;
    [ObservableProperty] private double mitreGap=SheetMetalEdgeFlangeRecipe.DefaultMitreGap;
    [ObservableProperty] private string name="";
    [ObservableProperty] private string bodyText="";
    [ObservableProperty] private string status="";
    /// <summary>The tool's run: picks until Enter, Esc or another command ends it.</summary>
    public Task Running {get;private set;}=Task.CompletedTask;
    /// <summary>The edges being read now (the preselected ones, or the last click).</summary>
    public Task Reading {get;private set;}=Task.CompletedTask;
    /// <summary>The last Enter: the flanges made, or the values applied to the edited feature.</summary>
    public Task Applying {get;private set;}=Task.CompletedTask;
    public bool IsEditing=>editing is not null;
    public bool IsNew=>editing is null;
    public bool HasEdges=>Edges.Count>0;
    public string Title=>editing is {} id&&document.Session.Snapshot.Features.TryGetValue(id,out var feature)?string.Format(Strings.EdgeFlangeEditTitleFormat,feature.Name):Strings.EdgeFlange;
    public string EdgesLabel=>Strings.EdgeFlangeEdges;
    public string RemoveLabel=>Strings.EdgeFlangeRemove;
    public string ClearLabel=>Strings.EdgeFlangeClear;
    public string LengthLabel=>Strings.EdgeFlangeLength;
    public string MeasureLabel=>Strings.EdgeFlangeMeasure;
    public string AngleLabel=>Strings.SheetMetalAngle;
    public string PositionLabel=>Strings.EdgeFlangePosition;
    public string FlipLabel=>Strings.EdgeFlangeFlip;
    public string BendRadiusLabel=>Strings.SheetMetalBendRadius;
    public string KFactorLabel=>Strings.SheetMetalKFactor;
    public string StartOffsetLabel=>Strings.EdgeFlangeStartOffset;
    public string EndOffsetLabel=>Strings.EdgeFlangeEndOffset;
    public string ReliefLabel=>Strings.EdgeFlangeRelief;
    public string ReliefWidthLabel=>Strings.EdgeFlangeReliefWidth;
    public string ReliefDepthLabel=>Strings.EdgeFlangeReliefDepth;
    public string MitreGapLabel=>Strings.EdgeFlangeMitreGap;
    public string NameLabel=>Strings.EdgeFlangeName;
    public string PickHint=>editing is null?Strings.EdgeFlangePick:Strings.EdgeFlangeEditHint;

    public void RefreshLanguage()
    {
        LoadChoices();
        for(int i=0;i<Edges.Count;i++)Edges[i]=Edges[i] with{Text=EdgeText(Edges[i].Index,Edges[i].Length)};
        RefreshBodyText();
        OnPropertyChanged(string.Empty);
    }
    private void LoadChoices()
    {
        var measure=SelectedMeasure?.Value??EdgeFlangeLengthMeasure.OuterVirtualSharp;
        var position=SelectedPosition?.Value??EdgeFlangePosition.MaterialInside;
        var relief=SelectedRelief?.Value??EdgeFlangeRelief.Rectangular;
        Measures.Clear();
        Measures.Add(new(EdgeFlangeLengthMeasure.OuterVirtualSharp,Strings.EdgeFlangeMeasureOuter));
        Measures.Add(new(EdgeFlangeLengthMeasure.InnerVirtualSharp,Strings.EdgeFlangeMeasureInner));
        Measures.Add(new(EdgeFlangeLengthMeasure.Straight,Strings.EdgeFlangeMeasureStraight));
        Positions.Clear();
        Positions.Add(new(EdgeFlangePosition.MaterialInside,Strings.EdgeFlangeMaterialInside));
        Positions.Add(new(EdgeFlangePosition.MaterialOutside,Strings.EdgeFlangeMaterialOutside));
        Positions.Add(new(EdgeFlangePosition.BendOutside,Strings.EdgeFlangeBendOutside));
        Reliefs.Clear();
        Reliefs.Add(new(EdgeFlangeRelief.Rectangular,Strings.EdgeFlangeReliefRectangular));
        Reliefs.Add(new(EdgeFlangeRelief.Obround,Strings.EdgeFlangeReliefObround));
        Choose(measure,position,relief);
    }
    private void Choose(EdgeFlangeLengthMeasure measure,EdgeFlangePosition position,EdgeFlangeRelief relief)
    {
        SelectedMeasure=Measures.First(m=>m.Value==measure);SelectedPosition=Positions.First(p=>p.Value==position);SelectedRelief=Reliefs.First(r=>r.Value==relief);
    }
    private static string EdgeText(int index,double length)=>string.Format(Strings.EdgeFlangeEdgeFormat,index+1,length);
    private void RefreshBodyText()
    {
        var snapshot=document.Session.Snapshot;
        BodyText=body is {} id&&snapshot.Bodies.TryGetValue(id,out var value)?
            (thickness>0?string.Format(Strings.EdgeFlangeBodyFormat,value.Name,thickness):value.Name):"";
    }

    /// <summary>The ribbon's button and the 3D view's menu: starts the tool with the edges selected in the view, if any.</summary>
    [RelayCommand] private void Start()
    {
        if(IsActive&&editing is null){Reading=ReadPreselectionAsync(document.PreselectedSubshapes);return;}
        Begin(null);
    }
    /// <summary>Opens the tool with the values of the edge flange <paramref name="feature"/> (from the model tree).</summary>
    public void Edit(FeatureId feature)=>Begin(feature);
    private void Begin(FeatureId? feature)
    {
        if(document.IsReadOnly||document.IsClosingRequested)return;
        if(IsActive)Stop();
        if(document.RefuseEdit())return;
        SheetMetalEdgeFlangeRecipe? recipe=null;
        if(feature is {} id&&(!document.Session.Snapshot.Features.TryGetValue(id,out var found)||(recipe=found.Recipe as SheetMetalEdgeFlangeRecipe) is null))return;
        if(document.IsViewportSketching)document.CancelViewportSketch();
        if(document.ModelingMode!=CadModelingMode.None)document.CancelModeling();
        document.AssemblyConstraints.CancelPick();
        if(document.IsInsertingComponent)document.ComponentInsertion.Stop();
        if(document.IsDatumToolActive)document.DatumTool.Stop();
        if(document.Session.IsRolledBack){document.ToolStatus=Strings.HistoryEditRequiresEnd;return;}
        Edges.Clear();body=null;geometry=null;fingerprint=null;thickness=0;editing=feature;Status="";
        if(recipe is not null&&feature is {} edited)Load(edited,recipe);
        else
        {
            Length=20;Angle=90;Flip=false;StartOffset=0;EndOffset=0;MitreGap=SheetMetalEdgeFlangeRecipe.DefaultMitreGap;ReliefWidth=ReliefDepth=1;
            Choose(EdgeFlangeLengthMeasure.OuterVirtualSharp,EdgeFlangePosition.MaterialInside,EdgeFlangeRelief.Rectangular);
            Name=NextName();
        }
        RefreshBodyText();
        OnPropertyChanged(nameof(IsEditing));OnPropertyChanged(nameof(IsNew));OnPropertyChanged(nameof(Title));OnPropertyChanged(nameof(PickHint));
        IsActive=true;
        if(editing is null)Running=RunGuardedAsync(document.PreselectedSubshapes);
        else{Running=Task.CompletedTask;document.ToolStatus=PickHint;}
    }
    private void Load(FeatureId id,SheetMetalEdgeFlangeRecipe recipe)
    {
        var feature=document.Session.Snapshot.Features[id];
        body=feature.OutputBodyId;Name=feature.Name;
        Length=recipe.Length;Angle=recipe.AngleDegrees;BendRadius=recipe.BendRadius;KFactor=recipe.KFactor;Flip=recipe.Flip;
        StartOffset=recipe.StartOffset;EndOffset=recipe.EndOffset;ReliefWidth=recipe.ReliefWidth;ReliefDepth=recipe.ReliefDepth;MitreGap=recipe.MitreGap;
        Choose(recipe.LengthMeasure,recipe.Position,recipe.Relief);
        foreach(var edge in recipe.Edges)
            Edges.Add(new(edge.Edge.FullTopologyIndex,edge.Start,edge.End,edge.Normal,edge.Edge.AdapterVersion,EdgeText(edge.Edge.FullTopologyIndex,edge.Length)){Stored=edge});
    }
    private string NextName()
    {
        var names=document.Session.Snapshot.Features.Values.Select(f=>f.Name).ToHashSet(StringComparer.Ordinal);
        for(int i=1;;i++){var candidate=Strings.EdgeFlange+" "+i;if(!names.Contains(candidate))return candidate;}
    }
    private async Task RunGuardedAsync(ImmutableArray<ModelSubshape> preselected)
    {
        try{await RunAsync(preselected);}
        catch(Exception ex){document.Report(ex);}
        finally{Close();}
    }
    private async Task RunAsync(ImmutableArray<ModelSubshape> preselected)
    {
        Reading=ReadPreselectionAsync(preselected);await Reading;
        while(IsActive&&!document.IsDetached)
        {
            var pick=await document.PickModelAsync(TopologyKind.Edge,PickHint);
            // Esc, Enter, or another command that took the view: the tool ends.
            if(pick is null||!IsActive)break;
            Reading=ToggleAsync(pick.Body,pick.Index,pick.Fingerprint);await Reading;
        }
    }
    private async Task ReadPreselectionAsync(ImmutableArray<ModelSubshape> preselected)
    {
        foreach(var edge in preselected.Where(s=>s.Kind==TopologyKind.Edge))
        {
            if(!IsActive)return;
            if(Edges.Any(e=>e.Index==edge.Index)&&body==edge.Body)continue;
            await ToggleAsync(edge.Body,edge.Index,edge.Fingerprint);
        }
    }
    /// <summary>Ends the tool without making anything (Esc, another command).</summary>
    public void Stop()
    {
        if(!IsActive)return;
        Close();
    }
    private void Close()
    {
        if(!IsActive)return;
        IsActive=false;
        if(document.IsModelPickPending)document.CancelModelPick();
    }
    partial void OnIsActiveChanged(bool value)=>document.RaiseEdgeFlangeTool();
    /// <summary>Esc ends the tool, Enter makes the flanges (the main window hands both keys over wherever the keyboard is).</summary>
    public bool HandleKey(bool enter)
    {
        if(!IsActive)return false;
        if(enter)Applying=ConfirmAsync();else Stop();
        return true;
    }

    /// <summary>A click on an edge: taken if it is not held, else let go.</summary>
    private async Task ToggleAsync(BodyId picked,int index,string pickedFingerprint)
    {
        if(editing is not null)return;
        try
        {
            var snapshot=document.Session.Snapshot;
            if(!snapshot.Bodies.TryGetValue(picked,out var value))return;
            if(body is {} held)
            {
                // The body the edges are on has changed since they were picked (an undo, say): they are let go.
                if(!snapshot.Bodies.TryGetValue(held,out var heldValue)||!Same(heldValue.Geometry,geometry))Clear();
                else if(held!=picked){Status=Strings.EdgeFlangeOtherBody;return;}
            }
            if(Edges.FirstOrDefault(e=>e.Index==index) is {} taken){Edges.Remove(taken);Status="";if(Edges.Count==0)Clear();return;}
            if(!SheetMetalFlatViewCommands.IsSheetMetal(snapshot,picked))
                throw CadMessage.Failure("Commands.EdgeFlangeNeedsSheetMetal","Edge flanges are put on sheet-metal bodies.");
            var reader=document.GeometryKernel as ISheetMetalEdgeReader??
                throw CadMessage.Failure("Ui.SheetMetalEdgeReaderUnavailable","This kernel cannot read the edges of sheet-metal bodies.");
            var edge=await reader.ReadSheetMetalEdgeAsync(value.Geometry,index,pickedFingerprint,document.Session.Assets);
            if(!IsActive||document.Session.Snapshot.Bodies.TryGetValue(picked,out var now)&&!Same(now.Geometry,value.Geometry))return;
            if(Edges.Count==0)
            {
                body=picked;geometry=value.Geometry;fingerprint=pickedFingerprint;thickness=edge.Thickness;
                // The sheet's own bend radius and K-factor, and reliefs of half its thickness, as SOLIDWORKS' defaults.
                if(SheetMetalSource.Defaults(snapshot,picked) is var (radius,k)){BendRadius=radius;KFactor=k;}
                ReliefWidth=ReliefDepth=Math.Round(SheetMetalEdgeFlangeRecipe.DefaultRelief(edge.Thickness),6);
                RefreshBodyText();
            }
            if(Edges.Any(e=>e.Index==edge.FullTopologyIndex))return;
            Edges.Add(new(edge.FullTopologyIndex,edge.Start,edge.End,edge.Normal,edge.AdapterVersion,EdgeText(edge.FullTopologyIndex,(edge.End-edge.Start).Length)));
            Status="";
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);}
    }
    private static bool Same(GeometryAssetRef a,GeometryAssetRef? b)=>b is not null&&a.Revision==b.Revision&&a.AssetId==b.AssetId;
    [RelayCommand] private void RemoveEdge(EdgeFlangeToolEdge? edge)
    {
        if(edge is null||!Edges.Remove(edge))return;
        Status="";
        if(Edges.Count==0&&editing is null)Clear();
    }
    [RelayCommand] private void ClearEdges(){if(editing is null)Clear();else Edges.Clear();Status="";}
    private void Clear(){Edges.Clear();body=null;geometry=null;fingerprint=null;thickness=0;RefreshBodyText();}

    private SheetMetalEdgeFlangeRecipe WithValues(SheetMetalEdgeFlangeRecipe recipe)=>recipe with
    {
        Length=Length,AngleDegrees=Angle,BendRadius=BendRadius,KFactor=KFactor,Flip=Flip,StartOffset=StartOffset,EndOffset=EndOffset,
        LengthMeasure=SelectedMeasure?.Value??EdgeFlangeLengthMeasure.OuterVirtualSharp,Position=SelectedPosition?.Value??EdgeFlangePosition.MaterialInside,
        Relief=SelectedRelief?.Value??EdgeFlangeRelief.Rectangular,ReliefWidth=ReliefWidth,ReliefDepth=ReliefDepth,MitreGap=MitreGap
    };
    /// <summary>
    /// The command Enter runs: the new feature on the picked edges, or the edited feature recomputed with the values; null, with the reason
    /// in <see cref="Status"/>, when there is no edge or the body has changed since its edges were picked.
    /// </summary>
    public ICadDocumentCommand? BuildCommand()
    {
        var snapshot=document.Session.Snapshot;
        if(Edges.Count==0){Status=Strings.EdgeFlangeNoEdges;return null;}
        if(editing is {} id)
        {
            var old=(SheetMetalEdgeFlangeRecipe)snapshot.Features[id].Recipe;
            return new RecomputeCommand(id,WithValues(old with{Edges=[..Edges.Select(e=>e.Stored!)]}));
        }
        if(body is not {} picked||!snapshot.Bodies.TryGetValue(picked,out var value)||!Same(value.Geometry,geometry)||fingerprint is null||
           value.Producer is not {} producer||!snapshot.Features.TryGetValue(producer,out var source)||!Same(source.Result,value.Geometry))
        {Clear();Status=Strings.EdgeFlangeBodyChanged;return null;}
        var result=source.Result;
        var edges=Edges.Select(e=>new SheetMetalFlangeEdge(new ExactTopologySelection(snapshot.Id,producer,result.Revision,result.AssetId,fingerprint,e.Index,
            HistoryShapeKind.Edge,e.AdapterVersion),e.Start,e.End,e.Normal));
        return new AddSheetMetalEdgeFlangeCommand(picked,WithValues(new SheetMetalEdgeFlangeRecipe(result,[..edges],Length,Angle,BendRadius,KFactor)),Name.Trim());
    }
    private async Task ConfirmAsync()
    {
        if(!IsActive)return;
        await Reading;
        if(!IsActive)return;
        if(document.IsReadOnly||document.IsClosingRequested||document.RefuseEdit())return;
        try
        {
            if(BuildCommand() is not {} command)return;
            var made=editing is {} id?document.Session.Snapshot.Features[id].Name:Name.Trim();
            await document.Session.ExecuteAsync(command);
            document.ToolStatus=string.Format(Strings.EdgeFlangeMadeFormat,made);
            Close();
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);}
    }

    private void OnDocumentProperty(object? sender,PropertyChangedEventArgs e)
    {
        // A tool, an editor, a sketch drawn in the view or the datum tool takes the view's clicks: the edge flange tool ends.
        if(IsActive&&e.PropertyName is nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsLockedByEditor) or
               nameof(CadDocumentViewModel.IsViewportConstructing) or nameof(CadDocumentViewModel.IsReadOnly) or nameof(CadDocumentViewModel.IsClosingRequested) or
               nameof(CadDocumentViewModel.IsInsertingComponent) or nameof(CadDocumentViewModel.IsDatumToolActive)&&
           (document.ModelingMode!=CadModelingMode.None||document.IsLockedByEditor||document.IsViewportConstructing||document.IsReadOnly||document.IsClosingRequested||
            document.IsInsertingComponent||document.IsDatumToolActive))Stop();
    }
}
