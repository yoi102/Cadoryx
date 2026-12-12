using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;

namespace Cadoryx.ViewModels;

public interface IWeldmentEditorHost {Task ShowAsync(WeldmentEditorViewModel editor);}
public enum WeldmentMode { Member=0, FilletWeld=1, Sketch3D=2, Pipe=3 }

/// <summary>Structural members along a 3D path and fillet welds between two bodies. Preview prepares; Confirm commits that exact state.</summary>
public partial class WeldmentEditorViewModel:ObservableObject,IAsyncDisposable
{
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly DocumentCapture baseline;
    private readonly long generation;
    private readonly FeatureId? editing;
    private PreparedDocumentEdit? prepared;
    private CancellationTokenSource? cancellation;
    private Task? disposal;
    private bool disposed,committing,loading;
    public IReadOnlyList<ExtrusionChoice<WeldmentMode>> Modes {get;}=
        [new(WeldmentMode.Member,L("WeldmentMember","Structural member")),new(WeldmentMode.FilletWeld,L("FilletWeld","Fillet weld")),
         new(WeldmentMode.Sketch3D,L("Sketch3D","3D sketch")),new(WeldmentMode.Pipe,L("Pipe","Pipe"))];
    public IReadOnlyList<ExtrusionChoice<Sketch3DCurve>> Curves {get;}=
        [new(Sketch3DCurve.Polyline,L("Sketch3DPolyline","Lines (with bends)")),new(Sketch3DCurve.Spline,L("Sketch3DSpline","Spline through points"))];
    public IReadOnlyList<ExtrusionChoice<BodyId>> Paths {get;}
    public IReadOnlyList<ExtrusionChoice<StructuralProfileKind>> ProfileKinds {get;}=
    [
        new(StructuralProfileKind.RectangularTube,L("WeldmentRectangularTube","Rectangular tube")),new(StructuralProfileKind.RoundTube,L("WeldmentRoundTube","Round tube")),
        new(StructuralProfileKind.Angle,L("WeldmentAngle","Angle")),new(StructuralProfileKind.Channel,L("WeldmentChannel","Channel")),
        new(StructuralProfileKind.IBeam,L("WeldmentIBeam","I-beam")),new(StructuralProfileKind.FlatBar,L("WeldmentFlatBar","Flat bar")),
        new(StructuralProfileKind.RoundBar,L("WeldmentRoundBar","Round bar"))
    ];
    public IReadOnlyList<ExtrusionChoice<BodyId>> Bodies {get;}
    [ObservableProperty] private WeldmentMode mode;
    [ObservableProperty] private StructuralProfileKind profileKind;
    [ObservableProperty] private double width=40,height=40,wall=3,leg=5,sectionRotation;
    [ObservableProperty] private string path="0,0,0; 1000,0,0; 1000,0,600";
    [ObservableProperty] private string constraints="";
    [ObservableProperty] private bool closed;
    [ObservableProperty] private ExtrusionChoice<BodyId>? firstBody;
    [ObservableProperty] private ExtrusionChoice<BodyId>? secondBody;
    [ObservableProperty] private ExtrusionChoice<BodyId>? selectedPath;
    [ObservableProperty] private Sketch3DCurve curve;
    [ObservableProperty] private double bendRadius=50,pipeDiameter=20,pipeWall=2;
    [ObservableProperty] private string objectName=L("WeldmentMember","Structural member");
    [ObservableProperty] private string status=L("WeldmentHint","Path points are x,y,z separated by semicolons; corners are mitred.");
    [ObservableProperty] private string report="";
    [ObservableProperty] private bool isWorking,isStale;
    public event EventHandler? CloseRequested;
    public bool IsEditing=>editing is not null;
    public bool IsMember=>Mode==WeldmentMode.Member;
    public bool IsWeld=>Mode==WeldmentMode.FilletWeld;
    public bool IsSketch3D=>Mode==WeldmentMode.Sketch3D;
    public bool IsPipe=>Mode==WeldmentMode.Pipe;
    public bool UsesPath=>IsMember||IsSketch3D;
    public bool CanChoosePath=>IsPipe&&!IsEditing;
    public bool CanSetBendRadius=>IsSketch3D&&Curve==Sketch3DCurve.Polyline;
    public bool CanChooseMode=>!IsEditing;
    public bool CanChooseBodies=>IsWeld&&!IsEditing;
    public bool UsesHeight=>ProfileKind is not (StructuralProfileKind.RoundTube or StructuralProfileKind.RoundBar);
    public bool UsesWall=>ProfileKind is not (StructuralProfileKind.FlatBar or StructuralProfileKind.RoundBar);
    public bool CanEdit=>!disposed&&!IsWorking&&!IsStale;
    public bool CanConfirm=>CanEdit&&prepared is not null;

    public WeldmentEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,WeldmentMode initial=WeldmentMode.Member,FeatureId? feature=null)
    {
        if(!Enum.IsDefined(initial))throw new ArgumentOutOfRangeException(nameof(initial));
        this.document=document;this.kernel=kernel;editing=feature;baseline=document.Session.Capture();generation=document.Session.Generation;loading=true;
        try
        {
            var doc=baseline.Snapshot;
            Bodies=doc.Bodies.Values.Where(b=>b.Geometry.Kind==BodyKind.Solid&&b.Producer is {} p&&doc.Features.TryGetValue(p,out var f)&&!f.IsStale&&!f.IsSuppressed&&f.Result==b.Geometry)
                .Select(b=>new ExtrusionChoice<BodyId>(b.Id,doc.Definitions[b.PartId].Name+" · "+b.Name)).ToArray();
            Paths=doc.Bodies.Values.Where(b=>b.Geometry.Kind==BodyKind.Wire&&b.Producer is {} p&&doc.Features.TryGetValue(p,out var f)&&!f.IsStale&&!f.IsSuppressed&&f.Result==b.Geometry)
                .Select(b=>new ExtrusionChoice<BodyId>(b.Id,doc.Definitions[b.PartId].Name+" · "+b.Name)).ToArray();
            Mode=initial;
            if(feature is {} id)
            {
                var existing=doc.Features[id];ObjectName=existing.Name;
                switch(existing.Recipe)
                {
                    case StructuralMemberRecipe member:
                        Mode=WeldmentMode.Member;ProfileKind=member.Kind;SectionRotation=member.RotationDegrees;Width=member.Width;Height=member.Height;Wall=member.Wall;Closed=member.Closed;
                        Path=FormatPath(member.Path);break;
                    case FilletWeldRecipe weld:
                        Mode=WeldmentMode.FilletWeld;Leg=weld.Leg;break;
                    case Sketch3DRecipe sketch:
                        Mode=WeldmentMode.Sketch3D;Curve=sketch.Curve;BendRadius=sketch.BendRadius;Closed=sketch.Closed;Path=FormatPath(sketch.Points);Constraints=FormatConstraints(sketch.Constraints);break;
                    case PipeRecipe pipe:
                        Mode=WeldmentMode.Pipe;PipeDiameter=pipe.OuterDiameter;PipeWall=pipe.Wall;break;
                    default:throw new CadValidationException(Strings.UnsupportedFeatureEdit);
                }
            }
            else
            {
                ObjectName=Modes.Single(m=>m.Value==Mode).Label;
                FirstBody=Bodies.FirstOrDefault();SecondBody=Bodies.Skip(1).FirstOrDefault();SelectedPath=Paths.LastOrDefault();
                if(Mode==WeldmentMode.Sketch3D){Path="0,0,0; 300,0,0; 300,200,0; 300,200,150";BendRadius=40;}
            }
            PathTable.Load(Path);LoadConstraintRows(Constraints);RefreshConstraintChoices();PathPoints.CollectionChanged+=(_,_)=>NotifyPathPointCommands();
            document.Session.Changed+=OnDocumentChanged;document.Detaching+=OnDetached;
        }
        catch{baseline.Dispose();throw;}
        finally{loading=false;}
    }
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.PropertyName is nameof(Status) or nameof(Report) or nameof(CanEdit) or nameof(CanConfirm) or nameof(IsMember) or nameof(IsWeld) or
            nameof(CanChooseBodies) or nameof(UsesHeight) or nameof(UsesWall) or nameof(IsSketch3D) or nameof(IsPipe) or nameof(UsesPath) or nameof(CanChoosePath) or nameof(CanSetBendRadius) or
            // Choosing a row or the next constraint to add changes nothing yet.
            nameof(SelectedPathPoint) or nameof(SelectedConstraintRow) or nameof(NewConstraintKind) or nameof(NewConstraintFirst) or nameof(NewConstraintSecond) or
            nameof(NewConstraintValue) or nameof(FirstReferences) or nameof(SecondReferences) or nameof(NewConstraintHasSecond) or nameof(NewConstraintHasValue) or nameof(NewConstraintValueLabel))return;
        if(e.PropertyName is nameof(IsWorking) or nameof(IsStale)){Notify();return;}
        if(e.PropertyName is nameof(Mode) or nameof(Curve)){foreach(var name in new[]{nameof(IsMember),nameof(IsWeld),nameof(IsSketch3D),nameof(IsPipe),nameof(UsesPath),nameof(CanChoosePath),nameof(CanSetBendRadius),nameof(CanChooseBodies)})OnPropertyChanged(name);
            Status=Mode switch{WeldmentMode.FilletWeld=>L("FilletWeldHint","Choose two touching solids; a bead is laid in every open corner along their straight contact edges."),
                WeldmentMode.Sketch3D=>L("Sketch3DHint","Points are x,y,z separated by semicolons; lines get tangent bends of the bend radius at their corners."),
                WeldmentMode.Pipe=>L("PipeHint","Choose a 3D sketch or other wire path with bends (tangent-continuous)."),
                _=>L("WeldmentHint","Path points are x,y,z separated by semicolons; corners are mitred.")};}
        if(e.PropertyName is nameof(ProfileKind)){OnPropertyChanged(nameof(UsesHeight));OnPropertyChanged(nameof(UsesWall));}
        if(!loading){Invalidate();Report="";Notify();}
    }
    private void Notify()
    {
        OnPropertyChanged(nameof(CanEdit));OnPropertyChanged(nameof(CanConfirm));
        PreviewCommand.NotifyCanExecuteChanged();ConfirmCommand.NotifyCanExecuteChanged();
    }
    private void Invalidate(){cancellation?.Cancel();var previous=prepared;prepared=null;document.SetSketchPreview(null);previous?.Dispose();}

    public static string FormatPath(ImmutableArray<Vector3d> points)=>string.Join("; ",points.Select(p=>string.Create(CultureInfo.InvariantCulture,$"{p.X:0.######},{p.Y:0.######},{p.Z:0.######}")));
    public static ImmutableArray<Vector3d> ParsePath(string text)
    {
        var points=ImmutableArray.CreateBuilder<Vector3d>();
        foreach(var item in CoordinateText.Normalize(text).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var values=item.Split(',',StringSplitOptions.TrimEntries)
                .Select(v=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out var x)?x:double.NaN).ToArray();
            if(values.Length!=3||values.Any(double.IsNaN))throw new CadValidationException(L("WeldmentPathError","Write the path as x,y,z points separated by semicolons."));
            points.Add(new(values[0],values[1],values[2]));
        }
        return points.ToImmutable();
    }
    public StructuralMemberRecipe BuildMember()
    {
        var recipe=new StructuralMemberRecipe(ProfileKind,Width,UsesHeight?Height:0,UsesWall?Wall:0,ParsePath(Path),Closed){RotationDegrees=SectionRotation};
        recipe.Validate();return recipe;
    }
    /// <summary>The sketch as entered, with its points moved onto the solved constraint positions (so the stored sketch is already solved).</summary>
    public Sketch3DRecipe BuildSketch3D()
    {
        var recipe=new Sketch3DRecipe(ParsePath(Path),Curve,Curve==Sketch3DCurve.Polyline?BendRadius:0,Closed){Constraints=ParseConstraints(Constraints)};
        recipe.Validate();
        var solved=recipe.Solved(out var solution);
        FreeDegrees=recipe.Constraints.IsEmpty?null:solution.FreeDegrees;
        (solved with{Constraints=[]}).Validate();
        return solved;
    }
    private string DegreesText()=>FreeDegrees is not {} free?"":" "+(free==0?L("Sketch3DFullyConstrained","Fully constrained."):
        string.Format(CultureInfo.CurrentCulture,L("Sketch3DFreeDegrees","{0} degrees of freedom remain."),free));
    /// <summary>Degrees of freedom left by the constraints after the last build (null without constraints).</summary>
    public int? FreeDegrees {get;private set;}
    private static readonly (string Word,Sketch3DConstraintKind Kind,int References)[] ConstraintWords=
    [
        ("fix",Sketch3DConstraintKind.Fix,1),("length",Sketch3DConstraintKind.Length,1),("x",Sketch3DConstraintKind.AlongX,1),
        ("y",Sketch3DConstraintKind.AlongY,1),("z",Sketch3DConstraintKind.AlongZ,1),("angle",Sketch3DConstraintKind.Angle,2),
        ("perp",Sketch3DConstraintKind.Perpendicular,2),("parallel",Sketch3DConstraintKind.Parallel,2),("coincident",Sketch3DConstraintKind.Coincident,2),
        ("planex",Sketch3DConstraintKind.PlaneX,1),("planey",Sketch3DConstraintKind.PlaneY,1),("planez",Sketch3DConstraintKind.PlaneZ,1),("distance",Sketch3DConstraintKind.Distance,2),
        ("equal",Sketch3DConstraintKind.EqualLength,2),("online",Sketch3DConstraintKind.PointOnLine,2),("coplanar",Sketch3DConstraintKind.Coplanar,2),
        ("tangentx",Sketch3DConstraintKind.TangentX,1),("tangenty",Sketch3DConstraintKind.TangentY,1),("tangentz",Sketch3DConstraintKind.TangentZ,1)
    ];
    /// <summary>Constraints separated by semicolons: fix P; length S L; x S; y S; z S; angle S T deg; perp S T; parallel S T; coincident P Q; planex/planey/planez P v; distance P Q v; equal S T; online P S; coplanar S T; tangentx/tangenty/tangentz P (an end of an open spline).</summary>
    public static ImmutableArray<Sketch3DConstraint> ParseConstraints(string text)
    {
        var result=ImmutableArray.CreateBuilder<Sketch3DConstraint>();
        foreach(var item in CoordinateText.Normalize(text).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var parts=item.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            var word=ConstraintWords.FirstOrDefault(w=>string.Equals(w.Word,parts[0],StringComparison.OrdinalIgnoreCase));
            bool hasValue=new Sketch3DConstraint(word.Kind,0).HasValue;
            var numbers=parts.Skip(1).Select(p=>double.TryParse(p,NumberStyles.Float,CultureInfo.InvariantCulture,out var v)?v:double.NaN).ToArray();
            if(word.Word is null||numbers.Length!=word.References+(hasValue?1:0)||numbers.Any(double.IsNaN)||numbers.Take(word.References).Any(v=>v!=Math.Floor(v)))
                throw new CadValidationException(string.Format(CultureInfo.CurrentCulture,L("Sketch3DConstraintError",
                    "Cannot read constraint \"{0}\"."),item));
            result.Add(new(word.Kind,(int)numbers[0],word.References==2?(int)numbers[1]:-1,hasValue?numbers[^1]:0));
        }
        return result.ToImmutable();
    }
    public static string FormatConstraints(ImmutableArray<Sketch3DConstraint> constraints)=>string.Join("; ",constraints.Select(c=>
    {
        var word=ConstraintWords.First(w=>w.Kind==c.Kind);
        var parts=new List<string>{word.Word,c.A.ToString(CultureInfo.InvariantCulture)};
        if(word.References==2)parts.Add(c.B.ToString(CultureInfo.InvariantCulture));
        if(c.HasValue)parts.Add(c.Value.ToString("0.#########",CultureInfo.InvariantCulture));
        return string.Join(' ',parts);
    }));
    private ICadDocumentCommand BuildCommand()
    {
        var name=ObjectName.Trim();
        if(editing is {} id)
        {
            GeometryRecipe recipe=baseline.Snapshot.Features[id].Recipe switch{FilletWeldRecipe weld=>weld with{Leg=Leg},
                PipeRecipe pipe=>pipe with{OuterDiameter=PipeDiameter,Wall=PipeWall},Sketch3DRecipe=>BuildSketch3D(),_=>BuildMember()};
            recipe.Validate();return new RecomputeCommand(id,recipe);
        }
        if(IsMember)return new AddBodyCommand(BuildMember(),name,document.SelectedTargetPart);
        if(IsSketch3D)return new AddBodyCommand(BuildSketch3D(),name,document.SelectedTargetPart);
        if(IsPipe)return new AddPipeCommand(SelectedPath?.Value??throw new CadValidationException(L("PipeChoosePath","Choose the wire path for the pipe.")),PipeDiameter,PipeWall,name);
        if(FirstBody is not {} a||SecondBody is not {} b)throw new CadValidationException(L("FilletWeldChooseBodies","Choose the two bodies to weld."));
        return new AddFilletWeldCommand(a.Value,b.Value,Leg,name);
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();Report="";
        if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var command=BuildCommand();
            var candidate=await UpdateAssociatedSections.PrepareCommandAsync(command,new(baseline.Snapshot,generation,document.Session.Assets,kernel,document.Session.DeferDrawingUpdates,document.Session.AutoRematchTopology),cancel.Token);
            if(cancel.IsCancellationRequested||disposed||IsStale||document.Session.Generation!=generation){candidate.Dispose();return;}
            try
            {
                candidate.Snapshot.Validate();
                var result=editing is {} target?candidate.Snapshot.Features[target]:candidate.Snapshot.Features.Values.Single(f=>!baseline.Snapshot.Features.ContainsKey(f.Id));
                if(result.IsStale)throw new CadValidationException(Strings.ReferenceStale);
                document.SetSketchPreview(candidate.Snapshot);
                Report=command is AddFilletWeldCommand weld?string.Join(Environment.NewLine,weld.Diagnostics.Where(d=>d.Code=="WELD.FILLET").Select(d=>d.Message)):
                    command is AddPipeCommand pipeCommand?string.Join(Environment.NewLine,pipeCommand.Diagnostics.Where(d=>d.Code=="PIPE.SWEEP").Select(d=>d.Message)):
                    result.Recipe is Sketch3DRecipe sketch3D?(sketch3D.Curve==Sketch3DCurve.Polyline?
                        string.Format(CultureInfo.CurrentCulture,L("Sketch3DReport","{0} points, length {1:0.###} mm."),sketch3D.Points.Length,sketch3D.PolylineLength)+DegreesText():
                        string.Format(CultureInfo.CurrentCulture,L("Sketch3DSplineReport","Spline through {0} points."),sketch3D.Points.Length)+DegreesText()):
                    result.Recipe is StructuralMemberRecipe member?string.Format(CultureInfo.CurrentCulture,
                        L("WeldmentMemberReport","{0} pieces, centre-line length {1:0.###} mm, section {2:0.###} mm²."),member.Segments().Length,member.Length,member.SectionArea):
                    result.Recipe is FilletWeldRecipe edited?edited.Symbol(false):"";
                Status=string.Format(CultureInfo.CurrentCulture,L("WeldmentPreview","Preview ready: {0:0.###} mm³."),result.Result.VolumeMm3);
            }
            catch{candidate.Dispose();throw;}
            prepared=candidate;
        }
        catch(OperationCanceledException){}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;Notify();}
    }
    [RelayCommand(CanExecute=nameof(CanConfirm))] private async Task ConfirmAsync()
    {
        if(prepared is null)return;IsWorking=true;committing=true;
        var cursor=document.Session.FeatureCursor;
        bool keepsCursor=cursor is not null&&prepared.Snapshot.Features.Count==baseline.Snapshot.Features.Count;
        try{await document.Session.ExecuteAsync(new CommitPreparedDocumentCommand(prepared.Snapshot,generation,ObjectName.Trim(),cursor,keepsCursor));document.RevealResult();CloseRequested?.Invoke(this,EventArgs.Empty);}
        catch(Exception e){Invalidate();IsStale=true;Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{committing=false;IsWorking=false;}
    }
    [RelayCommand] private void Cancel(){Invalidate();Notify();CloseRequested?.Invoke(this,EventArgs.Empty);}
    private void OnDocumentChanged(object? sender,DocumentChangeSet e){if(!committing){IsStale=true;Invalidate();Status=Strings.Stale;}}
    private void OnDetached(object? sender,EventArgs e){IsStale=true;Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()=>new(disposal??=DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        Invalidate();disposed=true;if(IsPickingPoints)document.CancelModelPick();Notify();document.Session.Changed-=OnDocumentChanged;document.Detaching-=OnDetached;
        try{await Task.WhenAll(new[]{PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask}.OfType<Task>());}finally{baseline.Dispose();}
    }
}
