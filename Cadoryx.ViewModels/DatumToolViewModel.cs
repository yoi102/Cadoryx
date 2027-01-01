using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>A reference the datum tool holds: picked in the view or chosen from the list, with the part it belongs to (null: a base plane).</summary>
public sealed record DatumToolReference(DatumGeometryRef Reference,DefinitionId? Part,string Text);
/// <summary>A base plane, datum or sketch point or curve the datum tool can take from its list.</summary>
public sealed record DatumToolSource(DatumGeometryRef Reference,DefinitionId? Part,string Text);
/// <summary>What the references can make, with the references in the order that construction takes them.</summary>
public sealed record DatumToolKind(DatumConstructionKind Kind,ImmutableArray<DatumGeometryRef> References,string Text,bool IsPlaneOffset=false);
public sealed record DatumToolPosition(DatumCurvePosition Position,string Text);

/// <summary>
/// Plane, Axis and Point (2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, how datums attach), as SOLIDWORKS' reference geometry
/// PropertyManagers work: the button starts the tool, the references are picked in the view (vertices, edges and faces of the model) or
/// added from the list (base planes, datums, sketch points and curves), and what they can make is worked out from them, the first choice
/// taken and the others offered. Its values (offset, angle, where on a curve, how many points, flip) are in the Properties panel while it
/// runs; the result follows the pointer's choices in the view at once, orange. Enter makes it, Esc ends without it.
/// </summary>
public partial class DatumToolViewModel : ObservableObject
{
    private readonly CadDocumentViewModel document;
    /// <summary>The point clicked on the last round face picked: where a plane tangent to it touches it when nothing else is given.</summary>
    private Vector3d? clicked;
    private int previewVersion;
    private CancellationTokenSource? previewCancel;
    /// <summary>The constructions of the last preview, completed natively where they need it; Enter makes these.</summary>
    private ImmutableArray<DatumConstruction> previewed=[];
    /// <summary>Single-plane offset reference of the last preview (2027-01-01: base/datum/planar face + offset distance).</summary>
    private DatumGeometryRef? previewedOffsetPlane;
    private DefinitionId? previewedPart;
    private bool loading;
    private static string Label(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public DatumToolViewModel(CadDocumentViewModel document)
    {
        this.document=document;
        document.PropertyChanged+=OnDocumentProperty;
        References.CollectionChanged+=(_,_)=>{OnPropertyChanged(nameof(HasReferences));Refresh();};
    }
    [ObservableProperty] private bool isActive;
    [ObservableProperty] private DatumConstructionTarget target;
    public ObservableCollection<DatumToolReference> References {get;}=[];
    public ObservableCollection<DatumToolSource> Sources {get;}=[];
    public ObservableCollection<DatumToolKind> Kinds {get;}=[];
    public ObservableCollection<DatumToolPosition> Positions {get;}=[];
    [ObservableProperty] private DatumToolSource? chosenSource;
    [ObservableProperty] private DatumToolKind? selectedKind;
    [ObservableProperty] private DatumToolPosition? selectedPosition;
    /// <summary>A plane's offset along its normal (mm).</summary>
    [ObservableProperty] private double offset;
    /// <summary>A tangent plane's angle about the round face's axis from the plane given (degrees).</summary>
    [ObservableProperty] private double angle;
    /// <summary>The distance along a curve (mm), or between the points of a row of points.</summary>
    [ObservableProperty] private double distance=10;
    /// <summary>The ratio of a curve's length from its start, or between the points of a row of points.</summary>
    [ObservableProperty] private double ratio=.5;
    /// <summary>How many points along a curve: the k-th at k times the distance or ratio.</summary>
    [ObservableProperty] private int count=1;
    [ObservableProperty] private bool reverse;
    [ObservableProperty] private bool alternate;
    [ObservableProperty] private string name="";
    [ObservableProperty] private string status="";
    /// <summary>What Enter would make, in world coordinates, drawn orange in the view while the tool runs.</summary>
    [ObservableProperty] private ImmutableArray<DatumGlyph> previewGlyphs=[];
    /// <summary>The run of the tool now going on, or the last one (tests wait for it).</summary>
    public Task Running {get;private set;}=Task.CompletedTask;
    /// <summary>The preview being worked out, or the last one (tests wait for it).</summary>
    public Task Previewing {get;private set;}=Task.CompletedTask;

    public string Title=>Target switch
    {
        DatumConstructionTarget.Plane=>Label("DatumToolPlane","Plane"),DatumConstructionTarget.Axis=>Label("DatumToolAxis","Axis"),_=>Label("DatumToolPoint","Point")
    };
    public string ReferencesLabel=>Label("DatumToolReferences","References");
    public string SourcesLabel=>Label("DatumToolSources","Add a base plane, datum or sketch item");
    public string AddSourceLabel=>Label("DatumToolAddSource","Add");
    public string ClearLabel=>Label("DatumToolClear","Clear references");
    public string RemoveLabel=>Label("DatumToolRemove","Remove");
    public string KindLabel=>Label("DatumToolKind","Made as");
    public string OffsetLabel=>Label("DatumToolOffset","Offset (mm)");
    public string AngleLabel=>Label("DatumToolAngle","Angle (°)");
    public string PositionLabel=>Label("DatumToolPosition","Where on the curve");
    public string DistanceLabel=>Label("DatumToolDistance","Distance (mm)");
    public string RatioLabel=>Label("DatumToolRatio","Ratio");
    public string CountLabel=>Label("DatumToolCount","Number of points");
    public string ReverseLabel=>Label("DatumToolReverse","Flip");
    public string AlternateLabel=>Label("DatumToolAlternate","Other side");
    public string NameLabel=>Label("DatumToolName","Name");
    public string PickHint=>Label("DatumToolPick","Pick vertices, edges or faces in the view, or add a base plane, datum or sketch item from the list. Enter makes the datum, Esc ends.");
    public bool HasReferences=>References.Count>0;
    public bool ShowsKinds=>Kinds.Count>0;
    public bool ShowsOffset=>Target==DatumConstructionTarget.Plane&&SelectedKind is not null;
    public bool ShowsReverse=>ShowsOffset;
    public bool ShowsAngle=>SelectedKind?.Kind==DatumConstructionKind.TangentAngle;
    public bool ShowsAlternate=>SelectedKind?.Kind==DatumConstructionKind.TangentParallel;
    /// <summary>Where on a curve, for a plane normal to it or a point on it given by the curve alone.</summary>
    public bool ShowsPosition=>SelectedKind is {Kind:DatumConstructionKind.NormalToCurve or DatumConstructionKind.OnCurve,References.Length:1};
    public bool ShowsDistance=>ShowsPosition&&SelectedPosition?.Position is DatumCurvePosition.DistanceFromStart or DatumCurvePosition.DistanceFromEnd;
    public bool ShowsRatio=>ShowsPosition&&SelectedPosition?.Position==DatumCurvePosition.Ratio;
    public bool ShowsCount=>SelectedKind?.Kind==DatumConstructionKind.OnCurve&&(ShowsDistance||ShowsRatio);
    public void RefreshLanguage()
    {
        loading=true;
        try{var kind=SelectedKind?.Kind;var position=SelectedPosition?.Position;LoadPositions(position);LoadSources();Refresh(kind);}
        finally{loading=false;}
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void StartPlane()=>Start(DatumConstructionTarget.Plane);
    [RelayCommand] private void StartAxis()=>Start(DatumConstructionTarget.Axis);
    [RelayCommand] private void StartPoint()=>Start(DatumConstructionTarget.Point);
    /// <summary>Starts the tool for a plane, an axis or a point. Started again for another kind, it keeps its references.</summary>
    public void Start(DatumConstructionTarget value)
    {
        if(document.IsReadOnly||document.IsClosingRequested)return;
        if(IsActive){if(Target!=value){Target=value;OnPropertyChanged(nameof(Title));Refresh();}return;}
        if(document.RefuseEdit())return;
        document.DeactivateOtherPanelTools(this);
        if(document.Session.IsRolledBack){document.ToolStatus=Strings.HistoryEditRequiresEnd;return;}
        loading=true;
        try
        {
            Target=value;References.Clear();clicked=null;Name="";Offset=0;Angle=0;Distance=10;Ratio=.5;Count=1;Reverse=false;Alternate=false;Status="";
            LoadPositions(null);LoadSources();
        }
        finally{loading=false;}
        IsActive=true;Refresh();
        Running=RunGuardedAsync();
    }
    private async Task RunGuardedAsync()
    {
        try{await RunAsync();}
        catch(Exception ex){Close();document.Report(ex);}
        finally{Close();}
    }
    private async Task RunAsync()
    {
        while(IsActive&&!document.IsDetached)
        {
            var pick=await document.PickModelAnyAsync(PickHint);
            // Esc, Enter, or another command that took the view: the tool ends.
            if(pick is null||!IsActive)break;
            await AddPickAsync(pick);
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
        IsActive=false;previewCancel?.Cancel();
        PreviewGlyphs=[];previewed=[];previewedOffsetPlane=null;
        if(document.IsModelPickPending)document.CancelModelPick();
    }
    partial void OnIsActiveChanged(bool value)=>document.RaiseDatumTool();
    /// <summary>Esc ends the tool, Enter makes the datum (the main window hands both keys over wherever the keyboard is).</summary>
    public bool HandleKey(bool enter)
    {
        if(!IsActive)return false;
        if(enter)_=ConfirmAsync();else Stop();
        return true;
    }

    private async Task AddPickAsync(ModelPick pick)
    {
        try
        {
            var model=await document.ResolveDatumReferenceAsync(pick);
            if(!IsActive)return;
            var reference=DatumGeometryRef.OfModel(model);
            var body=document.Session.Snapshot.Bodies[pick.Body];
            if(reference.IsRoundFace&&pick.LocalPoint is {} at)clicked=at;
            Add(new(reference,body.PartId,ModelText(model,body.Name)));
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);}
    }
    [RelayCommand] private void AddSource()
    {
        if(!IsActive||ChosenSource is not {} source)return;
        Add(new(source.Reference,source.Part,source.Text));
        ChosenSource=null;
    }
    [RelayCommand] private void RemoveReference(DatumToolReference? reference)
    {
        if(reference is null||!References.Remove(reference))return;
        if(!References.Any(r=>r.Reference.IsRoundFace))clicked=null;
        LoadSources();
    }
    [RelayCommand] private void ClearReferences(){References.Clear();clicked=null;LoadSources();}
    private void Add(DatumToolReference reference)
    {
        if(References.Count>=3){Status=Label("DatumToolTooMany","A datum takes at most three references: remove one first.");return;}
        if(References.Any(r=>r.Reference==reference.Reference)){Status=Label("DatumToolTwice","That reference is taken already.");return;}
        if(reference.Part is {} part&&PartOf() is {} owner&&owner!=part)
        {Status=Label("DatumToolOnePart","The references of a datum must all be in one part.");return;}
        Status="";References.Add(reference);LoadSources();
    }
    /// <summary>The part the datum goes into: that of its references, else the part chosen in the document, else its first part.</summary>
    private DefinitionId? PartOf()=>References.Select(r=>r.Part).FirstOrDefault(p=>p is not null);
    private DefinitionId? TargetPart()
    {
        var snapshot=document.Session.Snapshot;
        return PartOf()??(document.SelectedTargetPart is {} chosen&&snapshot.Definitions.ContainsKey(chosen)?chosen:
            snapshot.Definitions.Values.OfType<PartDefinition>().OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).FirstOrDefault()?.Id);
    }

    /// <summary>What the references can make (in every order they can be taken in), the first one chosen unless the one chosen still fits.</summary>
    private void Refresh(DatumConstructionKind? keep=null)
    {
        if(!IsActive&&!loading){Kinds.Clear();return;}
        var wanted=keep??SelectedKind?.Kind;bool keepOffset=SelectedKind?.IsPlaneOffset==true&&keep is null;
        var refs=References.Select(r=>r.Reference).ToArray();
        var found=new Dictionary<DatumConstructionKind,ImmutableArray<DatumGeometryRef>>();
        void Try(IReadOnlyList<DatumGeometryRef> order){foreach(var kind in DatumReferences.Infer(Target,order))found.TryAdd(kind,[..order]);}
        if(refs.Length>0)foreach(var order in Orders(refs))Try(order);
        // A round face alone: the plane tangent to it where it was clicked.
        if(Target==DatumConstructionTarget.Plane&&refs.Length==1&&refs[0].IsRoundFace&&clicked is {} at)Try([refs[0],DatumGeometryRef.At(at)]);
        var was=loading;loading=true;
        try
        {
            Kinds.Clear();
            foreach(var kind in Preferred(Target))if(found.TryGetValue(kind,out var order))Kinds.Add(new(kind,order,KindText(kind)));
            // A single plane (base plane, datum plane or planar model face): offset along its normal by Offset (2027-01-01).
            if(Target==DatumConstructionTarget.Plane&&refs.Length==1&&refs[0].IsPlane)
                Kinds.Add(new(DatumConstructionKind.ParallelPoint,[refs[0]],Label("DatumKindOffsetPlane","Offset from plane"),IsPlaneOffset:true));
            SelectedKind=(keepOffset?Kinds.FirstOrDefault(k=>k.IsPlaneOffset):null)??Kinds.FirstOrDefault(k=>!k.IsPlaneOffset&&k.Kind==wanted)??Kinds.FirstOrDefault();
        }
        finally{loading=was;}
        if(IsActive&&refs.Length>0&&Kinds.Count==0)Status=Label("DatumToolNoKind","These references make no datum of this kind; pick others, or remove one.");
        else if(Status==Label("DatumToolNoKind","These references make no datum of this kind; pick others, or remove one."))Status="";
        NotifyShown();Preview();
    }
    private static IEnumerable<DatumGeometryRef[]> Orders(DatumGeometryRef[] refs)
    {
        if(refs.Length<=1){yield return refs;yield break;}
        for(int i=0;i<refs.Length;i++)
            foreach(var rest in Orders([..refs.Take(i),..refs.Skip(i+1)]))yield return [refs[i],..rest];
    }
    private static IEnumerable<DatumConstructionKind> Preferred(DatumConstructionTarget target)=>target switch
    {
        DatumConstructionTarget.Plane=>[DatumConstructionKind.ThreePoints,DatumConstructionKind.LinePoint,DatumConstructionKind.ParallelPoint,DatumConstructionKind.TangentAtPoint,
            DatumConstructionKind.TangentParallel,DatumConstructionKind.TangentAngle,DatumConstructionKind.NormalToCurve,DatumConstructionKind.NormalToLine],
        DatumConstructionTarget.Axis=>[DatumConstructionKind.AlongLine,DatumConstructionKind.PointNormal],
        _=>[DatumConstructionKind.Projection,DatumConstructionKind.Intersection,DatumConstructionKind.FaceCenter,DatumConstructionKind.OnCurve]
    };
    private void NotifyShown()
    {
        foreach(var property in new[]{nameof(ShowsKinds),nameof(ShowsOffset),nameof(ShowsReverse),nameof(ShowsAngle),nameof(ShowsAlternate),nameof(ShowsPosition),
                    nameof(ShowsDistance),nameof(ShowsRatio),nameof(ShowsCount)})OnPropertyChanged(property);
    }
    partial void OnSelectedKindChanged(DatumToolKind? value){if(!loading){NotifyShown();Preview();}}
    partial void OnSelectedPositionChanged(DatumToolPosition? value){if(!loading){NotifyShown();Preview();}}
    partial void OnTargetChanged(DatumConstructionTarget value)=>OnPropertyChanged(nameof(Title));
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(!loading&&IsActive&&e.PropertyName is nameof(Offset) or nameof(Angle) or nameof(Distance) or nameof(Ratio) or nameof(Count) or nameof(Reverse) or nameof(Alternate))Preview();
    }

    /// <summary>The datums the references and values make now, without names or places; null with no kind to make.</summary>
    private ImmutableArray<DatumConstruction> Constructions()
    {
        if(SelectedKind is not {} kind)return [];
        var position=kind.Kind is DatumConstructionKind.NormalToCurve or DatumConstructionKind.OnCurve?
            kind.References.Length==2?DatumCurvePosition.Point:SelectedPosition?.Position??DatumCurvePosition.Start:DatumCurvePosition.Start;
        double value=kind.Kind==DatumConstructionKind.TangentAngle?Angle*Math.PI/180:
            position is DatumCurvePosition.DistanceFromStart or DatumCurvePosition.DistanceFromEnd?Distance:position==DatumCurvePosition.Ratio?Ratio:0;
        bool plane=Target==DatumConstructionTarget.Plane;
        int count=kind.Kind==DatumConstructionKind.OnCurve&&position is DatumCurvePosition.DistanceFromStart or DatumCurvePosition.DistanceFromEnd or DatumCurvePosition.Ratio?
            Math.Clamp(Count,1,100):1;
        if(!double.IsFinite(value)||!double.IsFinite(Offset))throw new CadValidationException(Label("DatumToolBadValue","A value is not a number."));
        return [..Enumerable.Range(1,count).Select(k=>new DatumConstruction(kind.Kind,kind.References,value*k,position,plane&&Reverse,
            kind.Kind==DatumConstructionKind.TangentParallel&&Alternate))];
    }
    /// <summary>Works out the preview again: what Enter would make, drawn in the view, or why there is nothing to make.</summary>
    private void Preview()
    {
        if(!IsActive)return;
        previewCancel?.Cancel();var cancel=new CancellationTokenSource();previewCancel=cancel;
        int version=++previewVersion;
        Previewing=PreviewAsync(version,cancel.Token);
    }
    private async Task PreviewAsync(int version,CancellationToken token)
    {
        ImmutableArray<DatumConstruction> made=[];DatumGeometryRef? offsetPlane=null;ImmutableArray<DatumGlyph> glyphs=[];string? failure=null;var part=TargetPart();
        try
        {
            if(SelectedKind is {IsPlaneOffset:true} kind)
            {
                if(!double.IsFinite(Offset)||Math.Abs(Offset)>1_000_000)throw new CadValidationException(Label("DatumToolBadValue","A value is not a number."));
                if(part is {} owner)
                {
                    offsetPlane=kind.References[0];
                    var snapshot=document.Session.Snapshot;var book=WithOffsetPlane(snapshot.Datums,owner,offsetPlane,preview:true);
                    glyphs=[..DatumGlyphs.Of(snapshot with{Datums=book},book.Planes.Values.Where(p=>!snapshot.Datums.Planes.ContainsKey(p.Id)).Select(p=>p.Id).ToHashSet(),DatumGlyphState.Preview)];
                }
            }
            else
            {
                var constructions=Constructions();
                if(!constructions.IsEmpty&&part is {} owner)
                {
                    var builder=ImmutableArray.CreateBuilder<DatumConstruction>();
                    foreach(var c in constructions)builder.Add(await document.CompleteDatumConstructionAsync(c,token));
                    made=builder.ToImmutable();
                    token.ThrowIfCancellationRequested();
                    var snapshot=document.Session.Snapshot;var book=With(snapshot.Datums,owner,made,preview:true);
                    glyphs=[..DatumGlyphs.Of(snapshot with{Datums=book},book.Planes.Values.Where(p=>!snapshot.Datums.Planes.ContainsKey(p.Id)).Select(p=>p.Id)
                        .Concat(book.Axes.Values.Where(a=>!snapshot.Datums.Axes.ContainsKey(a.Id)).Select(a=>a.Id))
                        .Concat(book.Points.Values.Where(p=>!snapshot.Datums.Points.ContainsKey(p.Id)).Select(p=>p.Id)).ToHashSet(),DatumGlyphState.Preview)];
                }
            }
        }
        catch(OperationCanceledException){return;}
        catch(Exception ex){failure=CadMessageText.Of(ex);made=[];offsetPlane=null;glyphs=[];}
        if(version!=previewVersion||!IsActive)return;
        previewed=made;previewedOffsetPlane=offsetPlane;previewedPart=part;PreviewGlyphs=glyphs;
        if(failure is not null)Status=failure;
        else if(!made.IsEmpty||offsetPlane is not null)Status="";
    }
    /// <summary>A single-plane offset datum (base plane, datum plane, or planar face + distance along its normal).</summary>
    private DatumBook WithOffsetPlane(DatumBook book,DefinitionId part,DatumGeometryRef reference,bool preview)
    {
        var snapshot=document.Session.Snapshot;var id=Guid.NewGuid();var name=NameFor(book,1,1);
        DatumPlaneSource source;double value;
        if(reference.Kind==DatumRefKind.BasisPlane){source=DatumPlaneSource.Base(reference.Basis);value=Reverse?-Offset:Offset;}
        else if(reference.Kind==DatumRefKind.DatumPlane){source=DatumPlaneSource.Named(reference.Datum!.Value);value=Reverse?-Offset:Offset;}
        else if(reference.Kind==DatumRefKind.ModelFace&&reference.Model is {Kind:ExactDatumKind.Plane} model)
        {
            var exact=model with{Reference=false,Start=default,Length=0,Angle=0};
            var normal=Reverse?exact.Direction*-1:exact.Direction;
            source=DatumPlaneSource.Face(exact,PickedFrames.OnPlane(exact.Point,normal));value=Offset;
        }
        else throw new CadValidationException(Label("DatumToolNoKind","These references make no datum of this kind; pick others, or remove one."));
        var plane=new CadDatumPlane(id,part,name,DatumPlaneKind.Offset,source,Value:value);
        if(preview){var (frame,revisions)=DatumPlanes.Resolve(snapshot with{Datums=book},plane);plane=plane with{Frame=frame,SourceRevisions=revisions};}
        return book with{Planes=book.Planes.Add(id,plane)};
    }
    /// <summary>
    /// The datums made from the constructions, added to the book with their places worked out (a preview's datums are only worked out,
    /// a kept one is worked out again by the command that adds it).
    /// </summary>
    private DatumBook With(DatumBook book,DefinitionId part,ImmutableArray<DatumConstruction> constructions,bool preview)
    {
        var snapshot=document.Session.Snapshot;int index=0;
        foreach(var c in constructions)
        {
            index++;var id=Guid.NewGuid();var name=NameFor(book,index,constructions.Length);
            switch(Target)
            {
                case DatumConstructionTarget.Plane:
                {
                    var plane=new CadDatumPlane(id,part,name,DatumPlaneKind.Offset,DatumPlaneSource.Constructed(c),Value:Offset);
                    if(preview){var (frame,revisions)=DatumPlanes.Resolve(snapshot with{Datums=book},plane);plane=plane with{Frame=frame,SourceRevisions=revisions};}
                    book=book with{Planes=book.Planes.Add(id,plane)};break;
                }
                case DatumConstructionTarget.Axis:
                {
                    var axis=new CadDatumAxis(id,part,name,DatumAxisKind.Construction){Construction=c};
                    if(preview){var (frame,revisions)=DatumConstructions.Resolve(snapshot with{Datums=book},axis);axis=axis with{Frame=frame,SourceRevisions=revisions};}
                    book=book with{Axes=book.Axes.Add(id,axis)};break;
                }
                default:
                {
                    var point=new CadDatumPoint(id,part,name,DatumPointKind.Construction){Construction=c};
                    if(preview){var (position,revisions)=DatumConstructions.Resolve(snapshot with{Datums=book},point);point=point with{Position=position,SourceRevisions=revisions};}
                    book=book with{Points=book.Points.Add(id,point)};break;
                }
            }
        }
        return book;
    }
    private string NameFor(DatumBook book,int index,int count)
    {
        var typed=Name.Trim();
        if(typed.Length>0)return count==1?typed:typed+" "+index;
        int existing=Target switch{DatumConstructionTarget.Plane=>book.Planes.Count,DatumConstructionTarget.Axis=>book.Axes.Count,_=>book.Points.Count};
        var format=Target switch
        {
            DatumConstructionTarget.Plane=>Label("DatumToolPlaneNameFormat","Plane {0}"),DatumConstructionTarget.Axis=>Label("DatumToolAxisNameFormat","Axis {0}"),
            _=>Label("DatumToolPointNameFormat","Point {0}")
        };
        var names=book.Planes.Values.Select(p=>p.Name).Concat(book.Axes.Values.Select(a=>a.Name)).Concat(book.Points.Values.Select(p=>p.Name)).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        for(int n=existing+1;;n++){var candidate=string.Format(System.Globalization.CultureInfo.CurrentCulture,format,n);if(!names.Contains(candidate))return candidate;}
    }

    /// <summary>Enter: the datum (or the row of points) shown is made, one undo step, and the tool ends.</summary>
    [RelayCommand] private async Task ConfirmAsync()
    {
        if(!IsActive)return;
        await Previewing;
        if(!IsActive)return;
        if((previewed.IsEmpty&&previewedOffsetPlane is null)||previewedPart is not {} part)
        {
            if(Status.Length==0)Status=References.Count==0?PickHint:Label("DatumToolNoKind","These references make no datum of this kind; pick others, or remove one.");
            return;
        }
        if(document.IsReadOnly||document.IsClosingRequested||document.RefuseEdit())return;
        try
        {
            var book=previewedOffsetPlane is {} offsetRef?WithOffsetPlane(document.Session.Snapshot.Datums,part,offsetRef,preview:false):
                With(document.Session.Snapshot.Datums,part,previewed,preview:false);
            var names=book.Planes.Values.Select(p=>(p.Id,p.Name)).Concat(book.Axes.Values.Select(a=>(a.Id,a.Name))).Concat(book.Points.Values.Select(p=>(p.Id,p.Name)))
                .Where(n=>!document.Session.Snapshot.Datums.Planes.ContainsKey(n.Id)&&!document.Session.Snapshot.Datums.Axes.ContainsKey(n.Id)&&!document.Session.Snapshot.Datums.Points.ContainsKey(n.Id))
                .Select(n=>n.Name).ToArray();
            await document.Session.ExecuteAsync(new SetDatumsCommand(book));
            // The tool ends first: what is said while it waits is its prompt and goes with it.
            Close();document.ToolStatus=string.Format(Label("DatumToolMadeFormat","{0} made."),string.Join(", ",names));
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);}
    }

    private void LoadPositions(DatumCurvePosition? keep)
    {
        var position=keep??SelectedPosition?.Position??DatumCurvePosition.Start;
        Positions.Clear();
        foreach(var (p,key,text) in new[]{(DatumCurvePosition.Start,"DatumToolAtStart","At the start"),(DatumCurvePosition.End,"DatumToolAtEnd","At the end"),
                    (DatumCurvePosition.DistanceFromStart,"DatumToolFromStart","A distance from the start"),(DatumCurvePosition.DistanceFromEnd,"DatumToolFromEnd","A distance from the end"),
                    (DatumCurvePosition.Ratio,"DatumToolAtRatio","A ratio of the length")})
            Positions.Add(new(p,Label(key,text)));
        SelectedPosition=Positions.FirstOrDefault(p=>p.Position==position)??Positions[0];
    }
    /// <summary>The base planes, then the datums and the sketch points and curves of the references' part (of every part before the first reference).</summary>
    private void LoadSources()
    {
        var snapshot=document.Session.Snapshot;var part=PartOf();
        Sources.Clear();
        foreach(var basis in new[]{DocumentWorkPlaneKind.XY,DocumentWorkPlaneKind.XZ,DocumentWorkPlaneKind.YZ})
            Sources.Add(new(DatumGeometryRef.OfBasis(basis),null,string.Format(Label("DatumToolBasisFormat","{0} plane"),basis)));
        bool many=snapshot.Definitions.Values.OfType<PartDefinition>().Count()>1;
        string In(DefinitionId owner,string text)=>many&&snapshot.Definitions.TryGetValue(owner,out var d)?text+" · "+d.Name:text;
        bool Fits(DefinitionId owner)=>part is null||part==owner;
        foreach(var p in snapshot.Datums.Planes.Values.Where(p=>Fits(p.PartId)).OrderBy(p=>p.Name))
            Sources.Add(new(DatumGeometryRef.OfDatum(DatumRefKind.DatumPlane,p.Id),p.PartId,In(p.PartId,p.Name)));
        foreach(var a in snapshot.Datums.Axes.Values.Where(a=>Fits(a.PartId)).OrderBy(a=>a.Name))
            Sources.Add(new(DatumGeometryRef.OfDatum(DatumRefKind.DatumAxis,a.Id),a.PartId,In(a.PartId,a.Name)));
        foreach(var p in snapshot.Datums.Points.Values.Where(p=>Fits(p.PartId)).OrderBy(p=>p.Name))
            Sources.Add(new(DatumGeometryRef.OfDatum(DatumRefKind.DatumPoint,p.Id),p.PartId,In(p.PartId,p.Name)));
        foreach(var sketch in snapshot.Sketches.Values.Where(s=>Fits(s.PartId)).OrderBy(s=>s.Name))
        {
            int n=0;foreach(var point in sketch.Points)Sources.Add(new(DatumGeometryRef.OfSketch(DatumRefKind.SketchPoint,sketch.Id,point.Id),sketch.PartId,
                In(sketch.PartId,sketch.Name+" · "+string.Format(Label("DatumToolSketchPointFormat","point {0}"),++n))));
            n=0;foreach(var line in sketch.Lines)Sources.Add(new(DatumGeometryRef.OfSketch(DatumRefKind.SketchCurve,sketch.Id,line.Id),sketch.PartId,
                In(sketch.PartId,sketch.Name+" · "+string.Format(Label("DatumToolSketchLineFormat","line {0}"),++n))));
            n=0;foreach(var arc in sketch.Arcs)Sources.Add(new(DatumGeometryRef.OfSketch(DatumRefKind.SketchCurve,sketch.Id,arc.Id),sketch.PartId,
                In(sketch.PartId,sketch.Name+" · "+string.Format(Label("DatumToolSketchArcFormat","arc {0}"),++n))));
            n=0;foreach(var circle in sketch.Circles)Sources.Add(new(DatumGeometryRef.OfSketch(DatumRefKind.SketchCurve,sketch.Id,circle.Id),sketch.PartId,
                In(sketch.PartId,sketch.Name+" · "+string.Format(Label("DatumToolSketchCircleFormat","circle {0}"),++n))));
        }
        // The references taken already are not offered again.
        foreach(var taken in Sources.Where(s=>References.Any(r=>r.Reference==s.Reference)).ToArray())Sources.Remove(taken);
    }
    private static string ModelText(ExactDatumGeometry model,string body)=>(model.Kind switch
    {
        ExactDatumKind.Vertex=>Label("DatumToolVertex","Vertex"),ExactDatumKind.Line=>Label("DatumToolStraightEdge","Straight edge"),
        ExactDatumKind.Circle=>Label("DatumToolRoundEdge","Round edge"),ExactDatumKind.Curve=>Label("DatumToolEdge","Edge"),
        ExactDatumKind.Plane=>Label("DatumToolPlanarFace","Planar face"),ExactDatumKind.Cylinder=>Label("DatumToolCylinderFace","Cylindrical face"),
        ExactDatumKind.Cone=>Label("DatumToolConeFace","Conical face"),_=>Label("DatumToolFace","Face")
    })+" · "+body;
    public static string KindText(DatumConstructionKind kind)=>kind switch
    {
        DatumConstructionKind.ThreePoints=>Label("DatumKindThreePoints","Through three points"),
        DatumConstructionKind.LinePoint=>Label("DatumKindLinePoint","Through a line and a point"),
        DatumConstructionKind.ParallelPoint=>Label("DatumKindParallelPoint","Parallel to a plane, through a point"),
        DatumConstructionKind.NormalToLine=>Label("DatumKindNormalToLine","Normal to a line, through a point"),
        DatumConstructionKind.TangentAtPoint=>Label("DatumKindTangentAtPoint","Tangent to a round face at a point"),
        DatumConstructionKind.TangentParallel=>Label("DatumKindTangentParallel","Tangent to a round face, parallel to a plane"),
        DatumConstructionKind.TangentAngle=>Label("DatumKindTangentAngle","Tangent to a round face, at an angle from a plane"),
        DatumConstructionKind.NormalToCurve=>Label("DatumKindNormalToCurve","Normal to a curve"),
        DatumConstructionKind.AlongLine=>Label("DatumKindAlongLine","Along a line or edge"),
        DatumConstructionKind.PointNormal=>Label("DatumKindPointNormal","Through a point, normal to a plane or face"),
        DatumConstructionKind.OnCurve=>Label("DatumKindOnCurve","On a curve"),
        DatumConstructionKind.FaceCenter=>Label("DatumKindFaceCenter","At the centre of a face"),
        DatumConstructionKind.Projection=>Label("DatumKindProjection","A point projected on a plane or face"),
        _=>Label("DatumKindIntersection","Where a line or edge meets a plane or face")
    };
    private void OnDocumentProperty(object? sender,PropertyChangedEventArgs e)
    {
        // A tool, an editor or a sketch drawn in the view takes the view's clicks: the datum tool ends (as Insert component does). A close
        // that asks about saving does not end it: Cancel there keeps it (audit of 2026-12-14); a close that goes ahead stops it.
        if(IsActive&&e.PropertyName is nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsLockedByEditor) or
               nameof(CadDocumentViewModel.IsViewportConstructing) or nameof(CadDocumentViewModel.IsReadOnly) or
               nameof(CadDocumentViewModel.IsInsertingComponent)&&
           (document.ModelingMode!=CadModelingMode.None||document.IsLockedByEditor||document.IsViewportConstructing||document.IsReadOnly||document.IsInsertingComponent))Stop();
    }
}
