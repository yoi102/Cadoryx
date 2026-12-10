using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public sealed record SheetMetalReliefChoice(SheetMetalReliefKind Kind,string Text);
public sealed record SheetMetalCornerChoice(SheetMetalRipCorner Corner,string Text);

/// <summary>
/// Convert to Sheet Metal (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), as SOLIDWORKS' Convert to Sheet Metal PropertyManager
/// works: the button starts the tool, a planar face of a solid clicked in the view is the fixed face and the edges clicked after it are the
/// bends (a second click takes an edge back; a face clicked again is the new fixed face). Its values (thickness, inside or outside, bend radius,
/// K-factor, rip gap, relief and rip corners) are in the Properties panel while it runs; the view shows at once what the picks make, the outline
/// of the fixed face green, the bend edges orange and the edges that become rips red, or the reason they make nothing. Enter converts the solid,
/// Esc ends without it. Opened from the model tree it edits a conversion's values: the solid it was made from is not in the view then, so its
/// fixed face and bend edges stay as they were picked.
/// </summary>
public partial class SheetMetalConversionToolViewModel : ObservableObject
{
    private readonly CadDocumentViewModel document;
    private GeometryAssetRef? source;
    private BodyId? body;
    private DefinitionId? part;
    private string bodyName="";
    private SheetMetalConversionFace? fixedFace;
    private readonly List<SheetMetalConversionBend> bends=[];
    private FeatureId? editing;
    private string? staleReason;
    /// <summary>What the last pick did that is worth saying (it started the picks again on another solid).</summary>
    private string? pickNote;
    private int previewVersion;
    private CancellationTokenSource? previewCancel;
    /// <summary>The conversion of the last preview, laid out without a refusal; Enter makes this.</summary>
    private SheetMetalConversionRecipe? previewed;
    private bool loading;
    private static string Label(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public SheetMetalConversionToolViewModel(CadDocumentViewModel document)
    {
        this.document=document;
        document.PropertyChanged+=OnDocumentProperty;
        LoadChoices(null,null);
    }
    [ObservableProperty] private bool isActive;
    /// <summary>The thickness of the walls (mm).</summary>
    [ObservableProperty] private double thickness=SheetMetalConversionRecipe.DefaultThickness;
    /// <summary>The inner radius of the bends (mm).</summary>
    [ObservableProperty] private double bendRadius=SheetMetalConversionRecipe.DefaultBendRadius;
    [ObservableProperty] private double kFactor=SheetMetalConversionRecipe.DefaultKFactor;
    /// <summary>The thickness goes outside the solid (its inner size kept) instead of inside it (its outer size kept).</summary>
    [ObservableProperty] private bool reverse;
    /// <summary>The gap of a rip (mm).</summary>
    [ObservableProperty] private double ripGap=SheetMetalConversionRecipe.DefaultRipGap;
    [ObservableProperty] private double reliefRatio=SheetMetalConversionRecipe.DefaultReliefRatio;
    public ObservableCollection<SheetMetalReliefChoice> Reliefs {get;}=[];
    public ObservableCollection<SheetMetalCornerChoice> Corners {get;}=[];
    [ObservableProperty] private SheetMetalReliefChoice? selectedRelief;
    [ObservableProperty] private SheetMetalCornerChoice? selectedCorner;
    [ObservableProperty] private string name="";
    [ObservableProperty] private string status="";
    [ObservableProperty] private string fixedFaceText="";
    /// <summary>How many walls, bends and rips the picks make; empty while they make nothing.</summary>
    [ObservableProperty] private string layoutText="";
    /// <summary>The fixed face's outline, the bend edges and the rips, in world coordinates, drawn over the model while the tool runs.</summary>
    [ObservableProperty] private ImmutableArray<DatumGlyph> previewGlyphs=[];
    /// <summary>The run of the tool now going on, or the last one (tests wait for it).</summary>
    public Task Running {get;private set;}=Task.CompletedTask;
    /// <summary>The preview being worked out, or the last one (tests wait for it).</summary>
    public Task Previewing {get;private set;}=Task.CompletedTask;
    /// <summary>The conversion opened from the model tree, null for a new one.</summary>
    public FeatureId? EditingFeature=>editing;
    public bool IsEditing=>editing is not null;
    public bool HasFixedFace=>fixedFace is not null;
    /// <summary>The bend edges picked, in the order they were picked.</summary>
    public IReadOnlyList<SheetMetalConversionBend> Bends=>bends;

    public string Title=>IsEditing?Label("SheetMetalConversionEdit","Edit sheet metal conversion"):Label("SheetMetalConversion","Sheet metal conversion");
    public string FixedFaceLabel=>Label("SheetMetalConversionFixedFace","Fixed face");
    public string ThicknessLabel=>Label("SheetMetalConversionThickness","Thickness (mm)");
    public string BendRadiusLabel=>Label("SheetMetalConversionBendRadius","Bend radius (mm)");
    public string KFactorLabel=>Label("SheetMetalConversionKFactor","K-factor");
    public string ReverseLabel=>Label("SheetMetalConversionReverse","Thickness outside the solid");
    public string RipGapLabel=>Label("SheetMetalConversionRipGap","Rip gap (mm)");
    public string ReliefLabel=>Label("SheetMetalConversionRelief","Relief");
    public string ReliefRatioLabel=>Label("SheetMetalConversionReliefRatio","Relief ratio");
    public string CornerLabel=>Label("SheetMetalConversionCorner","Rip corners");
    public string NameLabel=>Label("EntityName","Name");
    public string PickHint=>IsEditing?Label("SheetMetalConversionEditHint","Change the values; the fixed face and the bend edges stay as picked (delete the conversion to pick others). Enter applies, Esc ends."):
        Label("SheetMetalConversionPick","Click a planar face of the solid as the fixed face, then the edges to bend (a second click takes an edge back). Enter converts, Esc ends.");
    public bool ShowsName=>!IsEditing;
    public void RefreshLanguage()
    {
        loading=true;
        try{LoadChoices(SelectedRelief?.Kind,SelectedCorner?.Corner);}
        finally{loading=false;}
        ShowPicks();OnPropertyChanged(string.Empty);
        if(IsActive)Preview();
    }

    /// <summary>Starts the tool for a new conversion.</summary>
    [RelayCommand] private void Start()
    {
        if(document.IsReadOnly||document.IsClosingRequested)return;
        if(IsActive&&!IsEditing)return;
        if(document.RefuseEdit())return;
        if(IsActive)Close();
        TakeView();
        if(document.Session.IsRolledBack){document.ToolStatus=Strings.HistoryEditRequiresEnd;return;}
        Load(null,null);
        IsActive=true;Notify();Preview();
        Running=RunGuardedAsync();
    }
    /// <summary>Opens the conversion <paramref name="id"/> (from the model tree): its values can be changed, its picks stay.</summary>
    public void Edit(FeatureId id)
    {
        if(document.IsReadOnly||document.IsClosingRequested)return;
        var snapshot=document.Session.Snapshot;
        if(!snapshot.Features.TryGetValue(id,out var feature)||feature.Recipe is not SheetMetalConversionRecipe recipe)return;
        if(document.RefuseEdit())return;
        if(IsActive)Close();
        TakeView();
        Load(id,recipe);part=feature.PartId;Name=feature.Name;
        // The solid is gone into the sheet: the fixed face is named by the sheet's body.
        bodyName=snapshot.Bodies.Values.FirstOrDefault(b=>b.Producer==id)?.Name??feature.Name;ShowPicks();
        IsActive=true;Notify();
        Running=EditGuardedAsync(id,feature.IsStale||!recipe.HasCurrentSource(snapshot));
    }
    /// <summary>Ends what else takes the view's clicks or the Properties panel.</summary>
    private void TakeView()
    {
        if(document.IsViewportSketching)document.CancelViewportSketch();
        if(document.ModelingMode!=CadModelingMode.None)document.CancelModeling();
        document.AssemblyConstraints.CancelPick();
        if(document.IsInsertingComponent)document.ComponentInsertion.Stop();
        if(document.IsDatumToolActive)document.DatumTool.Stop();
    }
    private void Load(FeatureId? id,SheetMetalConversionRecipe? recipe)
    {
        loading=true;
        try
        {
            editing=id;staleReason=null;pickNote=null;previewed=null;bends.Clear();
            source=recipe?.Source;fixedFace=recipe?.FixedFace;body=null;part=null;bodyName="";
            if(recipe is not null)bends.AddRange(recipe.Bends);
            Thickness=recipe?.Thickness??SheetMetalConversionRecipe.DefaultThickness;BendRadius=recipe?.BendRadius??SheetMetalConversionRecipe.DefaultBendRadius;
            KFactor=recipe?.KFactor??SheetMetalConversionRecipe.DefaultKFactor;Reverse=recipe?.ReverseThickness??false;
            RipGap=recipe?.RipGap??SheetMetalConversionRecipe.DefaultRipGap;ReliefRatio=recipe?.ReliefRatio??SheetMetalConversionRecipe.DefaultReliefRatio;
            LoadChoices(recipe?.Relief??SheetMetalReliefKind.Rectangular,recipe?.Corner??SheetMetalRipCorner.Overlap);
            Name="";Status="";LayoutText="";PreviewGlyphs=[];
        }
        finally{loading=false;}
        ShowPicks();
    }
    private void LoadChoices(SheetMetalReliefKind? relief,SheetMetalRipCorner? corner)
    {
        var keepRelief=relief??SelectedRelief?.Kind??SheetMetalReliefKind.Rectangular;var keepCorner=corner??SelectedCorner?.Corner??SheetMetalRipCorner.Overlap;
        Reliefs.Clear();
        Reliefs.Add(new(SheetMetalReliefKind.Rectangular,Label("SheetMetalConversionReliefRectangular","Rectangular")));
        Reliefs.Add(new(SheetMetalReliefKind.Obround,Label("SheetMetalConversionReliefObround","Obround")));
        Reliefs.Add(new(SheetMetalReliefKind.Tear,Label("SheetMetalConversionReliefTear","Tear")));
        Corners.Clear();
        Corners.Add(new(SheetMetalRipCorner.Overlap,Label("SheetMetalConversionOverlap","Overlap")));
        Corners.Add(new(SheetMetalRipCorner.Underlap,Label("SheetMetalConversionUnderlap","Underlap")));
        SelectedRelief=Reliefs.First(r=>r.Kind==keepRelief);SelectedCorner=Corners.First(c=>c.Corner==keepCorner);
    }
    private void Notify()
    {
        foreach(var property in new[]{nameof(Title),nameof(PickHint),nameof(IsEditing),nameof(ShowsName),nameof(EditingFeature),nameof(HasFixedFace),nameof(Bends)})OnPropertyChanged(property);
    }
    private void ShowPicks()
    {
        FixedFaceText=fixedFace is null?Label("SheetMetalConversionNoFace","Not picked yet"):
            bodyName.Length>0?string.Format(CultureInfo.CurrentCulture,Label("SheetMetalConversionFaceFormat","Planar face · {0}"),bodyName):Label("DatumToolPlanarFace","Planar face");
        OnPropertyChanged(nameof(HasFixedFace));OnPropertyChanged(nameof(Bends));
    }

    private async Task RunGuardedAsync()
    {
        try{await RunAsync();}
        catch(Exception ex){document.Report(ex);}
        finally{if(!IsEditing)Close();}
    }
    private async Task RunAsync()
    {
        while(IsActive&&!IsEditing&&!document.IsDetached)
        {
            var pick=await document.PickModelFaceOrEdgeAsync(PickHint);
            // Esc, Enter, or another command that took the view: the tool ends.
            if(pick is null||!IsActive||IsEditing)break;
            await AddPickAsync(pick);
        }
    }
    private async Task EditGuardedAsync(FeatureId id,bool stale)
    {
        try
        {
            if(stale)
            {
                try
                {
                    var followed=await document.FollowSheetMetalConversionAsync(id);
                    if(!IsActive||editing!=id)return;
                    source=followed.Source;fixedFace=followed.FixedFace;bends.Clear();bends.AddRange(followed.Bends);
                }
                catch(Exception ex) when(ex is not OperationCanceledException)
                {
                    if(!IsActive||editing!=id)return;
                    staleReason=string.Format(CultureInfo.CurrentCulture,Label("SheetMetalConversionStaleFormat","The conversion is out of date: {0}"),CadMessageText.Of(ex));
                }
            }
            if(IsActive&&editing==id){ShowPicks();Preview();}
        }
        catch(Exception ex){document.Report(ex);}
    }
    /// <summary>Ends the tool without converting (Esc, another command).</summary>
    public void Stop()
    {
        if(!IsActive)return;
        Close();
    }
    private void Close()
    {
        if(!IsActive)return;
        bool edited=IsEditing;
        IsActive=false;previewCancel?.Cancel();
        PreviewGlyphs=[];previewed=null;LayoutText="";
        if(!edited&&document.IsModelPickPending)document.CancelModelPick();
        editing=null;Notify();
    }
    partial void OnIsActiveChanged(bool value)=>document.RaiseSheetMetalConversion();
    /// <summary>Esc ends the tool, Enter converts (the main window hands both keys over wherever the keyboard is).</summary>
    public bool HandleKey(bool enter)
    {
        if(!IsActive)return false;
        if(enter)_=ConfirmAsync();else Stop();
        return true;
    }

    /// <summary>A face is the new fixed face, an edge a bend taken or taken back; a pick on another solid starts the picks again on it.</summary>
    private async Task AddPickAsync(ModelPick pick)
    {
        try
        {
            var snapshot=document.Session.Snapshot;
            if(snapshot.Bodies.TryGetValue(pick.Body,out var picked)&&picked.Producer is {} producer&&snapshot.Features.TryGetValue(producer,out var feature)&&
               AddSheetMetalConversionCommand.IsSheetMetal(feature.Recipe))
                throw CadMessage.Failure("Commands.ConvertSourceIsSheetMetal","The body is sheet metal already; only a solid that is not sheet metal can be converted.");
            var read=await document.ReadSheetMetalConversionPickAsync(pick);
            if(!IsActive||IsEditing)return;
            var owner=document.Session.Snapshot.Bodies[pick.Body];
            bool other=source is not null&&(read.Source!=source||body!=pick.Body);
            if(other){fixedFace=null;bends.Clear();}
            source=read.Source;body=pick.Body;part=owner.PartId;bodyName=owner.Name;
            if(read.Face is {} face)fixedFace=face;
            else if(read.Edge is {} edge)
            {
                int at=bends.FindIndex(b=>b.Edge.FullTopologyIndex==edge.Edge.FullTopologyIndex);
                if(at>=0)bends.RemoveAt(at);else bends.Add(edge);
            }
            ShowPicks();
            pickNote=other?Label("SheetMetalConversionOtherSolid","That is another solid: the picks start again on it."):null;
            Status=pickNote??"";
            Preview();
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);}
    }

    /// <summary>The conversion the picks and values make now; null without a fixed face.</summary>
    private SheetMetalConversionRecipe? Recipe()=>fixedFace is {} face&&source is {} solid?
        new SheetMetalConversionRecipe(solid,face,[..bends],Thickness,BendRadius,KFactor)
        {
            ReverseThickness=Reverse,RipGap=RipGap,Relief=SelectedRelief?.Kind??SheetMetalReliefKind.Rectangular,ReliefRatio=ReliefRatio,
            Corner=SelectedCorner?.Corner??SheetMetalRipCorner.Overlap
        }:null;
    partial void OnSelectedReliefChanged(SheetMetalReliefChoice? value){if(!loading&&IsActive)Preview();}
    partial void OnSelectedCornerChanged(SheetMetalCornerChoice? value){if(!loading&&IsActive)Preview();}
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(!loading&&IsActive&&e.PropertyName is nameof(Thickness) or nameof(BendRadius) or nameof(KFactor) or nameof(Reverse) or nameof(RipGap) or nameof(ReliefRatio))Preview();
    }
    /// <summary>Works out the preview again: what Enter would make, drawn in the view, or why it makes nothing.</summary>
    private void Preview()
    {
        if(!IsActive)return;
        previewCancel?.Cancel();var cancel=new CancellationTokenSource();previewCancel=cancel;
        int version=++previewVersion;
        Previewing=PreviewAsync(version,cancel.Token);
    }
    private async Task PreviewAsync(int version,CancellationToken token)
    {
        SheetMetalConversionRecipe? made=null;SheetMetalConversionLayout? layout=null;string? failure=null;
        try
        {
            if(Recipe() is {} recipe)
            {
                recipe.Validate();
                layout=await document.LayOutSheetMetalConversionAsync(recipe,token);
                token.ThrowIfCancellationRequested();made=recipe;
            }
        }
        catch(OperationCanceledException){return;}
        catch(Exception ex){failure=CadMessageText.Of(ex);made=null;layout=null;}
        if(version!=previewVersion||!IsActive)return;
        previewed=made;
        var snapshot=document.Session.Snapshot;
        IEnumerable<DatumGlyph> glyphs=layout is null?Glyphs(snapshot,bends.Select(b=>(b.Start,b.End)),DatumGlyphState.Preview):
            Glyphs(snapshot,layout.FixedOutline.Select(l=>(l.Start,l.End)),DatumGlyphState.Fixed)
                .Concat(Glyphs(snapshot,layout.Bends.Select(l=>(l.Start,l.End)),DatumGlyphState.Preview))
                .Concat(Glyphs(snapshot,layout.Rips.Select(l=>(l.Start,l.End)),DatumGlyphState.Marked));
        PreviewGlyphs=[..glyphs.Take(MostGlyphs)];
        LayoutText=layout is null?"":string.Format(CultureInfo.CurrentCulture,Label("SheetMetalConversionLayoutFormat","{0} walls · {1} bends · {2} rips"),
            layout.Walls,layout.Bends.Length,layout.Rips.Length);
        Status=failure??staleReason??(fixedFace is null&&bends.Count>0?Label("SheetMetalConversionNeedsFace","Pick the fixed face first: a planar face of the solid."):pickNote??"");
    }
    /// <summary>The view draws at most 2000 datum glyphs, the document's datums among them.</summary>
    private const int MostGlyphs=1500;
    /// <summary>Straight lines in the coordinates of the part, at each instance of the part in the view.</summary>
    private IEnumerable<DatumGlyph> Glyphs(DocumentSnapshot snapshot,IEnumerable<(Vector3d Start,Vector3d End)> lines,DatumGlyphState state)
    {
        if(part is not {} owner)yield break;
        var places=snapshot.EnumerateOccurrences().Where(o=>o.DefinitionId==owner).Select(o=>o.WorldTransform).ToArray();
        foreach(var (start,end) in lines)
        {
            var along=end-start;double length=along.Length;
            if(!(length>1e-9))continue;
            var frame=DatumConstructions.AxisFrame((start+end)*.5,along);
            foreach(var world in places)yield return new(DatumGlyphKind.Axis,world*frame,length,state);
        }
    }
    private static string DefaultName(DocumentSnapshot snapshot)
    {
        var name=Label("SheetMetalConversion","Sheet metal conversion");
        var taken=snapshot.Features.Values.Select(f=>f.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        for(int n=1;;n++){var candidate=name+" "+n.ToString(CultureInfo.CurrentCulture);if(!taken.Contains(candidate))return candidate;}
    }

    /// <summary>Enter: the solid is converted (or the conversion opened takes the values), one undo step, and the tool ends.</summary>
    [RelayCommand] private async Task ConfirmAsync()
    {
        if(!IsActive)return;
        await Previewing;
        if(!IsActive)return;
        if(previewed is not {} recipe)
        {
            if(Status.Length==0)Status=fixedFace is null?Label("SheetMetalConversionNeedsFace","Pick the fixed face first: a planar face of the solid."):PickHint;
            return;
        }
        if(document.IsReadOnly||document.IsClosingRequested||document.RefuseEdit())return;
        try
        {
            if(editing is {} id)
            {
                await document.Session.ExecuteAsync(new RecomputeCommand(id,recipe));
                document.ToolStatus=string.Format(CultureInfo.CurrentCulture,Label("SheetMetalConversionDoneFormat","{0}: the solid is sheet metal now."),
                    document.Session.Snapshot.Features.TryGetValue(id,out var feature)?feature.Name:Name);
            }
            else
            {
                if(body is not {} solid)return;
                var typed=Name.Trim();var name=typed.Length>0?typed:DefaultName(document.Session.Snapshot);
                await document.Session.ExecuteAsync(new AddSheetMetalConversionCommand(solid,recipe,name));
                document.ToolStatus=string.Format(CultureInfo.CurrentCulture,Label("SheetMetalConversionDoneFormat","{0}: the solid is sheet metal now."),name);
            }
            Close();
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);}
    }

    private void OnDocumentProperty(object? sender,PropertyChangedEventArgs e)
    {
        // A tool, an editor, a sketch drawn in the view or Plane, Axis and Point take the view's clicks: the conversion ends (as the datum tool does).
        if(IsActive&&e.PropertyName is nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsLockedByEditor) or
               nameof(CadDocumentViewModel.IsViewportConstructing) or nameof(CadDocumentViewModel.IsReadOnly) or nameof(CadDocumentViewModel.IsClosingRequested) or
               nameof(CadDocumentViewModel.IsInsertingComponent) or nameof(CadDocumentViewModel.IsDatumToolActive)&&
           (document.ModelingMode!=CadModelingMode.None||document.IsLockedByEditor||document.IsViewportConstructing||document.IsReadOnly||document.IsClosingRequested||
            document.IsInsertingComponent||document.IsDatumToolActive))Stop();
    }
}
