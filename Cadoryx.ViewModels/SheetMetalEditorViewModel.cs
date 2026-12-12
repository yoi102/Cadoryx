using System.Collections.Immutable;
using System.Collections.ObjectModel;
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
using Cadoryx.Commands.History;

namespace Cadoryx.ViewModels;

public interface ISheetMetalEditorHost {Task ShowAsync(SheetMetalEditorViewModel editor);}
public sealed partial class SheetMetalFlangeViewModel:ObservableObject
{
    [ObservableProperty] private int edge;
    [ObservableProperty] private double length=20,angleDegrees=90,startInset,endInset;
    /// <summary>Inner radius of the bend at either end of the edge; empty for the radius of the part.</summary>
    [ObservableProperty] private double? startRadius,endRadius;
    [ObservableProperty] private SheetMetalBendDirection direction;
    public SheetMetalFlange Value=>new(Edge,Length,AngleDegrees,Direction,StartInset,EndInset){StartRadius=StartRadius,EndRadius=EndRadius};
}

/// <summary>Base flange, edge flanges, flat pattern and bend table. Preview prepares; Confirm commits that exact state.</summary>
public partial class SheetMetalEditorViewModel:ObservableObject,IAsyncDisposable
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
    public ObservableCollection<SheetMetalFlangeViewModel> Flanges {get;}=[];
    public IReadOnlyList<ExtrusionChoice<SheetMetalBendDirection>> Directions {get;}=
        [new(SheetMetalBendDirection.Up,L("SheetMetalUp","Up")),new(SheetMetalBendDirection.Down,L("SheetMetalDown","Down"))];
    [ObservableProperty] private string outline="0,0; 100,0; 100,60; 0,60";
    [ObservableProperty] private double thickness=2,bendRadius=1,kFactor=0.44;
    [ObservableProperty] private double positionX,positionY,positionZ;
    [ObservableProperty] private bool flat,closeCorners;
    /// <summary>Base cut-outs: polygons as x,y pairs separated by semicolons, or circles as x,y,r; cut-outs are separated by |.</summary>
    [ObservableProperty] private string cutouts="";
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveFlangeCommand))] private SheetMetalFlangeViewModel? selectedFlange;
    [ObservableProperty] private string objectName=L("SheetMetal","Sheet metal");
    [ObservableProperty] private string status=L("SheetMetalHint","Outline points are x,y pairs separated by semicolons; edge N runs from point N to point N+1.");
    [ObservableProperty] private string bendTable="";
    [ObservableProperty] private bool isWorking,isStale;
    public event EventHandler? CloseRequested;
    public bool IsEditing=>editing is not null;
    public bool CanEdit=>!disposed&&!IsWorking&&!IsStale;
    public bool CanConfirm=>CanEdit&&prepared is not null;

    public SheetMetalEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,FeatureId? feature=null)
    {
        this.document=document;this.kernel=kernel;editing=feature;baseline=document.Session.Capture();generation=document.Session.Generation;loading=true;
        try
        {
            if(feature is {} id)
            {
                var existing=baseline.Snapshot.Features[id];
                if(existing.Recipe is not SheetMetalRecipe recipe||existing.IsSuppressed)throw new CadValidationException(Strings.UnsupportedFeatureEdit);
                Outline=FormatOutline(recipe);
                Thickness=recipe.Thickness;BendRadius=recipe.BendRadius;KFactor=recipe.KFactor;Flat=recipe.Flat;ObjectName=existing.Name;
                CloseCorners=recipe.CloseCorners;Cutouts=FormatCutouts(recipe);
                PositionX=recipe.Placement.Translation.X;PositionY=recipe.Placement.Translation.Y;PositionZ=recipe.Placement.Translation.Z;
                foreach(var f in recipe.Flanges)AddRow(new(){Edge=f.Edge,Length=f.Length,AngleDegrees=f.AngleDegrees,Direction=f.Direction,StartInset=f.StartInset,EndInset=f.EndInset,StartRadius=f.StartRadius,EndRadius=f.EndRadius});
            }
            else for(int i=0;i<4;i++)AddRow(new(){Edge=i});
            Flanges.CollectionChanged+=(_,_)=>Edited();Flanges.CollectionChanged+=OnFlangesChanged;OutlinePoints.CollectionChanged+=(_,_)=>NotifyOutlinePointCommands();
            OutlineTable.Load(Outline);
            document.Session.Changed+=OnDocumentChanged;document.Detaching+=OnDetached;
            RefreshTable();
        }
        catch{baseline.Dispose();throw;}
        finally{loading=false;}
        ShowBasePlate();
    }
    private Quaterniond Rotation=>sketchRotation??(editing is {} id&&baseline.Snapshot.Features[id].Recipe is SheetMetalRecipe r?r.Placement.Rotation:Quaterniond.Identity);
    private void AddRow(SheetMetalFlangeViewModel row){row.PropertyChanged+=OnRowChanged;Flanges.Add(row);}
    private void OnRowChanged(object? sender,PropertyChangedEventArgs e){Edited();NotifyPicks();}
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        OnPickPropertyChanged(e.PropertyName);
        if(e.PropertyName is nameof(Status) or nameof(BendTable) or nameof(CanEdit) or nameof(CanConfirm) or nameof(SelectedFlange) or nameof(SelectedOutlinePoint) or nameof(SelectedOutlineSketch)||IsPickNotification(e.PropertyName))return;
        if(e.PropertyName is nameof(IsWorking) or nameof(IsStale)){Notify();return;}
        Edited();
    }
    private void Edited(){if(loading)return;Invalidate();RefreshTable();Notify();}
    private void Notify()
    {
        OnPropertyChanged(nameof(CanEdit));OnPropertyChanged(nameof(CanConfirm));
        foreach(var c in new IRelayCommand[]{PreviewCommand,ConfirmCommand,AddFlangeCommand,RemoveFlangeCommand})c.NotifyCanExecuteChanged();
    }
    private void Invalidate(){cancellation?.Cancel();var previous=prepared;prepared=null;document.SetSketchPreview(null);previous?.Dispose();}
    private void RefreshTable()
    {
        try
        {
            var recipe=BuildRecipe();
            BendTable=string.Join(Environment.NewLine,recipe.BendTable().Select(b=>string.Format(CultureInfo.CurrentCulture,
                L("SheetMetalBendRow","Bend {0} · edge {1} · {2:0.##}° · R {3:0.###} · K {4:0.###} · BA {5:0.###} · BD {6} · flat {7:0.###}"),
                b.Flange,b.Edge,b.AngleDegrees,b.InnerRadius,b.KFactor,b.Allowance,double.IsFinite(b.Deduction)?b.Deduction.ToString("0.###",CultureInfo.CurrentCulture):"—",b.FlatWidth)+(b.IsConical?string.Format(CultureInfo.CurrentCulture,L("SheetMetalConicalBend"," · conical to R {0:0.###}, BA {1:0.###}"),b.EndRadius,b.EndAllowance):"")));
        }
        catch(Exception e){BendTable=CadMessageText.Of(e);}
    }
    public static string FormatCutouts(SheetMetalRecipe recipe)=>string.Join(" | ",
        recipe.Cutouts.Select(c=>string.Join("; ",c.Select(p=>string.Create(CultureInfo.InvariantCulture,$"{p.X:0.######},{p.Y:0.######}")))).Concat(
        recipe.RoundCutouts.Select(c=>string.Create(CultureInfo.InvariantCulture,$"{c.Center.X:0.######},{c.Center.Y:0.######},{c.Radius:0.######}"))));
    /// <summary>Parses <see cref="Cutouts"/>: each |-separated part is a polygon (x,y; x,y; …) or a circle (x,y,r).</summary>
    public static (ImmutableArray<ImmutableArray<Point2d>> Polygons,ImmutableArray<CircularSketchRegion> Circles) ParseCutouts(string text)
    {
        var polygons=ImmutableArray.CreateBuilder<ImmutableArray<Point2d>>();var circles=ImmutableArray.CreateBuilder<CircularSketchRegion>();
        foreach(var part in CoordinateText.Normalize(text).Split('|',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var values=part.Split(',',StringSplitOptions.TrimEntries);
            if(!part.Contains(';')&&values.Length==3)
            {
                var numbers=values.Select(v=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out var x)?x:double.NaN).ToArray();
                if(numbers.Any(double.IsNaN))throw new CadValidationException(L("SheetMetalCutoutError","Write each cut-out as x,y; x,y; … or as a circle x,y,r, separated by |."));
                circles.Add(new(new(numbers[0],numbers[1]),numbers[2]));continue;
            }
            try{polygons.Add(ParseOutline(part));}
            catch(CadValidationException){throw new CadValidationException(L("SheetMetalCutoutError","Write each cut-out as x,y; x,y; … or as a circle x,y,r, separated by |."));}
        }
        return (polygons.ToImmutable(),circles.ToImmutable());
    }
    public static ImmutableArray<Point2d> ParseOutline(string text)
    {
        var points=ImmutableArray.CreateBuilder<Point2d>();
        foreach(var pair in CoordinateText.Normalize(text).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var xy=pair.Split(',',StringSplitOptions.TrimEntries);
            if(xy.Length!=2||!double.TryParse(xy[0],NumberStyles.Float,CultureInfo.InvariantCulture,out var x)||!double.TryParse(xy[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var y))
                throw new CadValidationException(L("SheetMetalOutlineError","Write the outline as x,y pairs separated by semicolons."));
            points.Add(new(x,y));
        }
        return points.ToImmutable();
    }
    /// <summary>Outline text: x,y per point, or x,y,b where b is the bulge of the edge to the next point (a curved edge).</summary>
    public static string FormatOutline(SheetMetalRecipe recipe)=>string.Join("; ",recipe.Profile.Select((p,i)=>recipe.Bulge(i)==0?
        string.Create(CultureInfo.InvariantCulture,$"{p.X:0.######},{p.Y:0.######}"):
        string.Create(CultureInfo.InvariantCulture,$"{p.X:0.######},{p.Y:0.######},{recipe.Bulge(i):0.#########}")));
    public static (ImmutableArray<Point2d> Points,ImmutableArray<double> Bulges) ParseShape(string text)
    {
        var points=ImmutableArray.CreateBuilder<Point2d>();var bulges=ImmutableArray.CreateBuilder<double>();
        foreach(var item in CoordinateText.Normalize(text).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var values=item.Split(',',StringSplitOptions.TrimEntries);
            var numbers=values.Select(v=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out var x)?x:double.NaN).ToArray();
            if(values.Length is not (2 or 3)||numbers.Any(double.IsNaN))
                throw new CadValidationException(L("SheetMetalOutlineError","Write the outline as x,y pairs separated by semicolons."));
            points.Add(new(numbers[0],numbers[1]));bulges.Add(values.Length==3?numbers[2]:0);
        }
        return (points.ToImmutable(),bulges.Any(b=>b!=0)?bulges.ToImmutable():[]);
    }
    public SheetMetalRecipe BuildRecipe()=>BuildRecipe([..Flanges.Select(f=>f.Value)],Flat,CloseCorners);
    /// <summary>The recipe of the outline, cut-outs, thickness and placement with the given flanges; with none, the base plate alone.</summary>
    public SheetMetalRecipe BuildRecipe(ImmutableArray<SheetMetalFlange> flanges,bool flat,bool closeCorners)
    {
        var (outlinePoints,bulges)=ParseShape(Outline);
        var recipe=new SheetMetalRecipe(outlinePoints,Thickness,BendRadius,KFactor,flanges,
            new RigidTransform3d(new(PositionX,PositionY,PositionZ),Rotation),flat);
        var (polygons,circles)=ParseCutouts(Cutouts);
        recipe=recipe with{Cutouts=polygons,RoundCutouts=circles,CloseCorners=closeCorners,Bulges=bulges};
        recipe.Validate();return recipe;
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private void AddFlange()
    {
        int edge=Enumerable.Range(0,int.MaxValue).First(i=>Flanges.All(f=>f.Edge!=i));
        var row=new SheetMetalFlangeViewModel{Edge=edge};AddRow(row);SelectedFlange=row;
    }
    private bool CanRemoveFlange=>CanEdit&&SelectedFlange is not null;
    [RelayCommand(CanExecute=nameof(CanRemoveFlange))] private void RemoveFlange()
    {if(SelectedFlange is {} row){row.PropertyChanged-=OnRowChanged;Flanges.Remove(row);SelectedFlange=Flanges.FirstOrDefault();}}
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();
        if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var recipe=BuildRecipe();
            ICadDocumentCommand command=editing is {} id?new RecomputeCommand(id,recipe):new AddBodyCommand(recipe,ObjectName.Trim(),document.SelectedTargetPart);
            var candidate=await UpdateAssociatedSections.PrepareCommandAsync(command,new(baseline.Snapshot,generation,document.Session.Assets,kernel,document.Session.DeferDrawingUpdates,document.Session.AutoRematchTopology),cancel.Token);
            if(cancel.IsCancellationRequested||disposed||IsStale||document.Session.Generation!=generation){candidate.Dispose();return;}
            try
            {
                candidate.Snapshot.Validate();
                var result=editing is {} target?candidate.Snapshot.Features[target]:candidate.Snapshot.Features.Values.Single(f=>!baseline.Snapshot.Features.ContainsKey(f.Id));
                if(result.IsStale)throw new CadValidationException(Strings.ReferenceStale);
                document.SetSketchPreview(candidate.Snapshot);
                Status=string.Format(CultureInfo.CurrentCulture,L("SheetMetalPreview","Preview ready: {0:0.###} mm³, flat blank {1:0.###} mm²."),result.Result.VolumeMm3,recipe.FlatArea);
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
        Invalidate();disposed=true;StopPicks();Notify();document.Session.Changed-=OnDocumentChanged;document.Detaching-=OnDetached;
        foreach(var row in Flanges)row.PropertyChanged-=OnRowChanged;
        try{await Task.WhenAll(new[]{PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask}.OfType<Task>());}finally{baseline.Dispose();}
    }
}
