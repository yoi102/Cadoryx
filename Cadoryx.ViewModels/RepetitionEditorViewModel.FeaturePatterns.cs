using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public sealed record FeaturePatternKindChoice(FeaturePatternKind Value,string Label);
public sealed record PatternReferenceChoice(PatternReferenceKind Value,string Label);
public sealed record PatternSitesChoice(PatternSketchSites Value,string Label);
public sealed record PatternGridChoice(PatternFillGrid Value,string Label);
public sealed record PatternShapeChoice(PatternFillShape Value,string Label);
public sealed record PatternSketchChoice(SketchId Sketch,string Label);
/// <summary>What the X and Y of a table are measured in: the origin and rotation inputs (both null), a datum plane or a sketch's plane.</summary>
public sealed record PatternFrameChoice(Guid? Datum,SketchId? Sketch,string Label);
/// <summary>The region a fill covers: the face picked in the view (<see cref="Region"/> null) or a closed region of a sketch.</summary>
public sealed record PatternRegionChoice(SketchProfileReference? Region,string Label);

/// <summary>A feature of the body that can be ticked to be repeated.</summary>
public sealed partial class FeaturePatternSeedChoice(FeatureId id,string label):ObservableObject
{
    public FeatureId Id {get;}=id;
    public string Label {get;}=label;
    [ObservableProperty] private bool isChosen;
}

/// <summary>A copy the pattern makes, ticked to be left out; its place is in the coordinates of the part.</summary>
public sealed partial class FeaturePatternCopyChoice(Guid id,string label,Vector3d position):ObservableObject
{
    public Guid Id {get;}=id;
    public string Label {get;}=label;
    public Vector3d Position {get;}=position;
    [ObservableProperty] private bool isSkipped;
}

/// <summary>A row of a table-driven pattern: X and Y in mm, the angle in degrees (the loaded angle is kept exact while it is shown unchanged).</summary>
public sealed partial class FeaturePatternRowChoice:ObservableObject
{
    private readonly double loadedRadians,loadedDegrees;
    public Guid Id {get;}
    [ObservableProperty] private double x;
    [ObservableProperty] private double y;
    [ObservableProperty] private double angle;
    public IRelayCommand RemoveCommand {get;}
    public FeaturePatternRowChoice(Guid id,double x,double y,double angleRadians,Action<FeaturePatternRowChoice> remove)
    {
        Id=id;X=x;Y=y;loadedRadians=angleRadians;loadedDegrees=angleRadians*180/Math.PI;Angle=loadedDegrees;
        RemoveCommand=new RelayCommand(()=>remove(this));
    }
    public double AngleRadians=>Angle==loadedDegrees?loadedRadians:Angle*Math.PI/180;
}

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09): "Repeat features" in the pattern editor. The features ticked are repeated on
/// their body as their own add or cut (<see cref="FeaturePatternRecipe"/>): along one or two directions, around an axis, mirrored, at the
/// points of a sketch, at the rows of a table or over a face or sketch region. The copies are listed after each preview and are left out by
/// ticking them or by clicking them in the view; they are kept by identity, so a changed count keeps the choice.
/// </summary>
public partial class RepetitionEditorViewModel
{
    private FeaturePatternRecipe? loadedPattern;
    private ImmutableArray<Guid> secondIds=[];
    /// <summary>The second direction picked in the view; null for the Y of the layout's frame.</summary>
    private Vector3d? secondDirection;
    /// <summary>The picked reference point, in the coordinates of the part.</summary>
    private Vector3d? referenceWorld;
    /// <summary>The face picked to be filled: its plane, through the picked point, and that point.</summary>
    private (RigidTransform3d Plane,Vector3d Inside)? pickedFace;
    private Guid fillIdBase=Guid.NewGuid();
    private double loadedFillAngleRadians=double.NaN,loadedFillAngleDegrees=double.NaN;
    private readonly List<Guid> skipped=[];
    private bool listing;
    private Vector3d? copiesAnchor;

    public IReadOnlyList<FeaturePatternKindChoice> PatternKinds {get;}=[new(FeaturePatternKind.Linear,Strings.FeaturePatternLinear),
        new(FeaturePatternKind.Circular,Strings.FeaturePatternCircular),new(FeaturePatternKind.Mirror,Strings.FeaturePatternMirror),
        new(FeaturePatternKind.Sketch,Strings.FeaturePatternSketch),new(FeaturePatternKind.Table,Strings.FeaturePatternTable),new(FeaturePatternKind.Fill,Strings.FeaturePatternFill)];
    public IReadOnlyList<PatternReferenceChoice> References {get;}=[new(PatternReferenceKind.Centroid,Strings.FeaturePatternCentroid),new(PatternReferenceKind.Vertex,Strings.FeaturePatternVertex)];
    public IReadOnlyList<PatternSitesChoice> SiteChoices {get;}=[new(PatternSketchSites.Both,Strings.FeaturePatternSitesBoth),
        new(PatternSketchSites.Points,Strings.FeaturePatternSitesPoints),new(PatternSketchSites.Centres,Strings.FeaturePatternSitesCentres)];
    public IReadOnlyList<PatternGridChoice> Grids {get;}=[new(PatternFillGrid.Square,Strings.FeaturePatternGridSquare),
        new(PatternFillGrid.Staggered,Strings.FeaturePatternGridStaggered),new(PatternFillGrid.Circular,Strings.FeaturePatternGridCircular)];
    public IReadOnlyList<PatternShapeChoice> Shapes {get;}=[new(PatternFillShape.Seeds,Strings.FeaturePatternShapeSeeds),new(PatternFillShape.Circle,Strings.FeaturePatternShapeCircle),
        new(PatternFillShape.Square,Strings.FeaturePatternShapeSquare),new(PatternFillShape.Polygon,Strings.FeaturePatternShapePolygon)];
    public ObservableCollection<FeaturePatternSeedChoice> Seeds {get;}=[];
    public ObservableCollection<FeaturePatternCopyChoice> Copies {get;}=[];
    public ObservableCollection<FeaturePatternRowChoice> TableRows {get;}=[];
    public ObservableCollection<PatternSketchChoice> PatternSketches {get;}=[];
    public ObservableCollection<PatternFrameChoice> TableFrames {get;}=[];
    public ObservableCollection<PatternRegionChoice> FillRegions {get;}=[];
    /// <summary>Reads the clipboard's text for <see cref="PasteRowsCommand"/>; set by the window.</summary>
    public Func<Task<string?>>? ReadClipboardText {get;set;}

    [ObservableProperty] private bool repeatFeatures;
    [ObservableProperty] private FeaturePatternKind patternKind=FeaturePatternKind.Linear;
    [ObservableProperty] private PatternReferenceKind reference;
    [ObservableProperty] private bool secondSymmetric;
    [ObservableProperty] private bool secondSeedOnly;
    [ObservableProperty] private PatternSketchChoice? selectedPatternSketch;
    [ObservableProperty] private PatternSketchSites sketchSites=PatternSketchSites.Both;
    [ObservableProperty] private PatternFrameChoice? selectedTableFrame;
    [ObservableProperty] private PatternRegionChoice? selectedFillRegion;
    [ObservableProperty] private PatternFillGrid fillGrid;
    [ObservableProperty] private double fillSpacing=10;
    [ObservableProperty] private double fillMargin=1;
    [ObservableProperty] private double fillAngle;
    [ObservableProperty] private PatternFillShape fillShape=PatternFillShape.Seeds;
    [ObservableProperty] private double fillSize=4;
    [ObservableProperty] private int fillSides=6;

    /// <summary>How many copies are left out by hand; raised when one is ticked so that the change is previewed.</summary>
    public int SkippedCount=>skipped.Count;
    public int ChosenSeedCount=>Seeds.Count(s=>s.IsChosen);
    public IReadOnlyList<Guid> SkippedCopies=>skipped;
    /// <summary>The reference point of the seeds as the kernel placed the copies listed (a fill of standard shapes: its grid's origin).</summary>
    public Vector3d? CopiesAnchor=>copiesAnchor;
    /// <summary>A sketch, table or fill pattern: the layout's frame, count, spacing and pick are not used.</summary>
    public bool UsesOwnLayout=>RepeatFeatures&&PatternKind is FeaturePatternKind.Sketch or FeaturePatternKind.Table or FeaturePatternKind.Fill;
    public bool ShowsLayoutFrame=>!UsesOwnLayout;
    public bool ShowsBodyKinds=>!RepeatFeatures;
    public bool ShowsSecondDirectionExtras=>RepeatFeatures&&PatternKind==FeaturePatternKind.Linear;
    public bool IsSketchPattern=>RepeatFeatures&&PatternKind==FeaturePatternKind.Sketch;
    public bool IsTablePattern=>RepeatFeatures&&PatternKind==FeaturePatternKind.Table;
    public bool IsFillPattern=>RepeatFeatures&&PatternKind==FeaturePatternKind.Fill;
    public bool UsesSeeds=>PatternKind!=FeaturePatternKind.Fill||FillShape==PatternFillShape.Seeds;
    public bool ShowsSeeds=>RepeatFeatures&&UsesSeeds;
    /// <summary>The reference point moves the copies of a sketch, table or fill pattern; a linear, circular or mirror one does not depend on it.</summary>
    public bool ShowsReference=>UsesOwnLayout&&UsesSeeds;
    public bool ShowsFillSize=>FillShape!=PatternFillShape.Seeds;
    public bool ShowsFillSides=>FillShape==PatternFillShape.Polygon;
    public bool CanChooseSeeds=>IsNew&&CanEdit;
    public bool CanSetRepeatFeatures=>IsNew&&CanEdit;
    public bool IsTableFrameFixed=>SelectedTableFrame is {Datum:null,Sketch:null};
    public string CopiesHint=>IsFillPattern?Strings.FeaturePatternFillCopiesHint:"";
    public string FillFaceDescription=>pickedFace is {} face&&SelectedFillRegion is {Region:null}?string.Format(CultureInfo.CurrentCulture,Strings.FeaturePatternFaceDescription,
        Math.Round(face.Inside.X,3),Math.Round(face.Inside.Y,3),Math.Round(face.Inside.Z,3)):"";

    private DefinitionId? PatternPart=>SelectedFeature?.Feature is {} id?baseline.Snapshot.Features[id].PartId:
        SelectedSource is {} source&&baseline.Snapshot.Bodies.TryGetValue(source.Body,out var body)?body.PartId:null;

    private static bool IsFeaturePatternInput(string? name)=>name is nameof(RepeatFeatures) or nameof(PatternKind) or nameof(Reference) or nameof(SecondSymmetric)
        or nameof(SecondSeedOnly) or nameof(SelectedPatternSketch) or nameof(SketchSites) or nameof(SelectedTableFrame) or nameof(SelectedFillRegion) or nameof(FillGrid)
        or nameof(FillSpacing) or nameof(FillMargin) or nameof(FillAngle) or nameof(FillShape) or nameof(FillSize) or nameof(FillSides) or nameof(SkippedCount)
        or nameof(ChosenSeedCount) or nameof(TableRows);

    private void NotifyFeaturePattern()
    {
        foreach(string name in new[]{nameof(UsesOwnLayout),nameof(ShowsLayoutFrame),nameof(ShowsBodyKinds),nameof(ShowsSecondDirectionExtras),nameof(IsSketchPattern),
            nameof(IsTablePattern),nameof(IsFillPattern),nameof(UsesSeeds),nameof(ShowsSeeds),nameof(ShowsReference),nameof(ShowsFillSize),nameof(ShowsFillSides),
            nameof(CanChooseSeeds),nameof(CanSetRepeatFeatures),nameof(IsTableFrameFixed),nameof(CopiesHint),nameof(FillFaceDescription)})OnPropertyChanged(name);
        PickReferencePointCommand.NotifyCanExecuteChanged();PickSecondDirectionCommand.NotifyCanExecuteChanged();PickFillFaceCommand.NotifyCanExecuteChanged();
        PickCopiesCommand.NotifyCanExecuteChanged();AddRowCommand.NotifyCanExecuteChanged();PasteRowsCommand.NotifyCanExecuteChanged();
    }
    private IEnumerable<Task?> FeaturePatternTasks()=>[PickReferencePointCommand.ExecutionTask,PickSecondDirectionCommand.ExecutionTask,
        PickFillFaceCommand.ExecutionTask,PickCopiesCommand.ExecutionTask,PasteRowsCommand.ExecutionTask];

    partial void OnRepeatFeaturesChanged(bool value)
    {
        if(loading)return;
        if(value){ReplayHole=false;ReplayExtrusion=false;Output=RepetitionOutput.Fused;StylePolicy=RepetitionStylePolicy.VerifiedInheritance;SyncLayoutKind();}
        ClearCopies();
    }
    partial void OnPatternKindChanged(FeaturePatternKind value)
    {
        if(loading)return;
        SyncLayoutKind();ClearCopies();
        if(value==FeaturePatternKind.Sketch&&SelectedPatternSketch is null)SelectedPatternSketch=PatternSketches.FirstOrDefault();
        if(value==FeaturePatternKind.Table)
        {
            SelectedTableFrame??=TableFrames.FirstOrDefault();
            if(TableRows.Count==0)AddRow();
        }
        if(value==FeaturePatternKind.Fill)SelectedFillRegion??=FillRegions.FirstOrDefault();
    }
    partial void OnFillShapeChanged(PatternFillShape value){if(!loading)ClearCopies();}
    /// <summary>A linear, circular or mirror pattern of features uses the layout fields of a body repetition of that kind.</summary>
    private void SyncLayoutKind()
    {
        if(PatternKind is FeaturePatternKind.Linear or FeaturePatternKind.Circular or FeaturePatternKind.Mirror)
        {
            var kind=FeaturePatternRecipe.LayoutKind(PatternKind);
            if(Kind!=kind)Kind=kind;
            if(kind==RepetitionKind.Mirror){IncludeSource=true;Count=2;}
        }
    }

    /// <summary>The editor for a new pattern: nothing of a pattern loaded before is kept.</summary>
    private void ResetFeaturePattern()
    {
        loadedPattern=null;skipped.Clear();secondIds=[];secondDirection=null;referenceWorld=null;pickedFace=null;fillIdBase=Guid.NewGuid();
        loadedFillAngleRadians=loadedFillAngleDegrees=double.NaN;Reference=PatternReferenceKind.Centroid;SecondSymmetric=false;SecondSeedOnly=false;
        foreach(var row in TableRows)row.PropertyChanged-=OnRowChanged;
        TableRows.Clear();ClearCopies();
        foreach(var seed in Seeds)seed.IsChosen=false;
        ListPatternChoices();
    }

    /// <summary>Loads a pattern of features to be edited: its layout, its copies left out, its sketch, table or region.</summary>
    private void LoadFeaturePattern(FeatureDefinition feature,FeaturePatternRecipe pattern)
    {
        loadedPattern=pattern;ReplayHole=false;ReplayExtrusion=false;RepeatFeatures=true;SelectedSource=null;ObjectName=feature.Name;PatternKind=pattern.Kind;
        Output=RepetitionOutput.Fused;StylePolicy=RepetitionStylePolicy.VerifiedInheritance;
        skipped.Clear();skipped.AddRange(pattern.Skipped);
        if(pattern.Layout is {} layout)
        {
            loadedLayout=layout;Kind=layout.Kind;Count=layout.Count;Step=layout.Kind==RepetitionKind.Circular?layout.Step*180/Math.PI:layout.Step;loadedStepInput=Step;
            IncludeSource=true;FullCircle=layout.FullCircle;copyIds=layout.CopyIds;SelectedDatum=Datums.FirstOrDefault(d=>d.Datum==layout.Datum)??Datums[0];
            OriginX=layout.Frame.Translation.X;OriginY=layout.Frame.Translation.Y;OriginZ=layout.Frame.Translation.Z;
            var e=layout.Frame.Rotation.ToEulerDegrees();RotationX=e.X;RotationY=e.Y;RotationZ=e.Z;
            loadedFrameInputs=(OriginX,OriginY,OriginZ,RotationX,RotationY,RotationZ);
        }
        else{loadedLayout=null;copyIds=[];}
        if(pattern.Second is {} second)
        {SecondCount=second.Count;SecondStep=second.Spacing;secondIds=second.CopyIds;secondDirection=second.Direction;SecondSymmetric=second.Symmetric;SecondSeedOnly=second.SeedOnly;}
        else{SecondCount=1;secondIds=[];secondDirection=null;SecondSymmetric=false;SecondSeedOnly=false;}
        Reference=pattern.Reference;referenceWorld=pattern.ReferenceWorld;
        foreach(var row in TableRows)row.PropertyChanged-=OnRowChanged;
        TableRows.Clear();
        ListPatternChoices();
        if(pattern.Sketch is {} sketch){SketchSites=sketch.Use;SelectedPatternSketch=PatternSketches.FirstOrDefault(s=>s.Sketch==sketch.Sketch);}
        if(pattern.Table is {} table)
        {
            foreach(var row in table.Rows)AddRowChoice(new(row.Id,row.X,row.Y,row.AngleRadians,RemoveRow));
            SelectedTableFrame=TableFrames.FirstOrDefault(f=>f.Datum==table.Datum&&f.Sketch==table.Sketch)??TableFrames[0];
            if(table.Datum is null&&table.Sketch is null)SetFrame(table.Frame);
        }
        if(pattern.Fill is {} fill)
        {
            FillGrid=fill.Grid;FillSpacing=fill.Spacing;FillMargin=fill.Margin;FillShape=fill.Shape;FillSize=fill.Shape==PatternFillShape.Seeds?FillSize:fill.Size;
            FillSides=fill.Shape==PatternFillShape.Polygon?fill.Sides:FillSides;fillIdBase=fill.IdBase;
            loadedFillAngleRadians=fill.AngleRadians;loadedFillAngleDegrees=FillAngle=fill.AngleRadians*180/Math.PI;
            if(fill.Region is {} region)
            {
                pickedFace=null;
                var choice=FillRegions.FirstOrDefault(r=>r.Region is {} listed&&SameRegion(listed,region));
                if(choice is null){choice=new(region,baseline.Snapshot.Sketches.TryGetValue(region.SketchId,out var s)?s.Name:"?");FillRegions.Add(choice);}
                SelectedFillRegion=choice;
            }
            else{pickedFace=(fill.Plane,fill.Inside);SelectedFillRegion=FillRegions[0];}
        }
        ClearCopies();
        EditorParameterLinks.Reset(baseline.Snapshot,feature.Id,FeaturePatternLinkPairs);
    }
    private static bool SameRegion(SketchProfileReference a,SketchProfileReference b)=>a.SketchId==b.SketchId&&a.CircleId==b.CircleId&&a.Lines.SequenceEqual(b.Lines)&&
        a.MixedBoundaryIds.SequenceEqual(b.MixedBoundaryIds);

    /// <summary>
    /// The features of the body that can be ticked, in the order of the part's history (a fillet, chamfer, shell or draft among them is
    /// listed too, and refused with the reason when it is previewed), the part's sketches, the table frames and the fill regions.
    /// </summary>
    private void ListPatternChoices()
    {
        var doc=baseline.Snapshot;var part=PatternPart;
        listing=true;
        try
        {
            var chosen=loadedPattern is {} loaded&&!IsNew?loaded.Seeds.ToHashSet():Seeds.Where(s=>s.IsChosen).Select(s=>s.Id).ToHashSet();
            foreach(var seed in Seeds)seed.PropertyChanged-=OnSeedChanged;
            Seeds.Clear();
            FeatureId? last=SelectedFeature?.Feature is {} id?doc.Features[id].Inputs.FirstOrDefault():
                SelectedSource is {} source&&doc.Bodies.TryGetValue(source.Body,out var body)?body.Producer:null;
            if(part is {} owner&&last is {} producer&&doc.Definitions.TryGetValue(owner,out var definition)&&definition is PartDefinition partDefinition)
            {
                var ancestors=AddFeaturePatternCommand.Ancestors(doc,producer);
                if(chosen.Count==0&&IsNew&&doc.Features.TryGetValue(producer,out var made)&&FeaturePatternRecipe.OperationOf(made.Recipe) is not null)chosen.Add(producer);
                foreach(var featureId in partDefinition.Features.Where(ancestors.Contains))
                {
                    var feature=doc.Features[featureId];
                    if(feature.IsStale||feature.IsSuppressed||!Offered(feature.Recipe))continue;
                    var choice=new FeaturePatternSeedChoice(featureId,feature.Name){IsChosen=chosen.Contains(featureId)};
                    choice.PropertyChanged+=OnSeedChanged;Seeds.Add(choice);
                }
            }
            var sketchChoice=SelectedPatternSketch?.Sketch;PatternSketches.Clear();
            var frameChoice=SelectedTableFrame;TableFrames.Clear();TableFrames.Add(new(null,null,Strings.FeaturePatternFixedFrame));
            var regionChoice=SelectedFillRegion?.Region;bool hadRegion=SelectedFillRegion is not null;FillRegions.Clear();FillRegions.Add(new(null,Strings.FeaturePatternPickedFace));
            if(part is {} p)
            {
                var sketches=doc.Sketches.Values.Where(s=>s.PartId==p).OrderBy(s=>s.Name,StringComparer.CurrentCulture).ToArray();
                foreach(var sketch in sketches)PatternSketches.Add(new(sketch.Id,sketch.Name));
                foreach(var plane in doc.Datums.Planes.Values.Where(d=>d.PartId==p&&!d.IsStale).OrderBy(d=>d.Name,StringComparer.CurrentCulture))
                    TableFrames.Add(new(plane.Id,null,plane.Name));
                foreach(var sketch in sketches)TableFrames.Add(new(null,sketch.Id,sketch.Name));
                foreach(var sketch in sketches)
                {
                    foreach(var (loop,index) in SketchLoops.Find(sketch).Select((loop,index)=>(loop,index)))
                        FillRegions.Add(new(SketchProfileReference.Create(sketch,loop),$"{sketch.Name} · {index+1} ({loop.Length})"));
                    foreach(var (circle,index) in sketch.Circles.Where(c=>!c.IsConstruction).OrderBy(c=>c.Id.Value).Select((circle,index)=>(circle,index)))
                        FillRegions.Add(new(SketchProfileReference.CreateCircle(sketch,circle.Id),$"{sketch.Name} · ○ {index+1} (R {circle.Radius:G6})"));
                }
            }
            SelectedPatternSketch=PatternSketches.FirstOrDefault(s=>s.Sketch==sketchChoice);
            SelectedTableFrame=frameChoice is null?null:TableFrames.FirstOrDefault(f=>f.Datum==frameChoice.Datum&&f.Sketch==frameChoice.Sketch);
            SelectedFillRegion=regionChoice is null?(hadRegion?FillRegions[0]:null):FillRegions.FirstOrDefault(r=>r.Region is {} listed&&SameRegion(listed,regionChoice));
        }
        finally{listing=false;}
        OnPropertyChanged(nameof(ChosenSeedCount));
    }
    /// <summary>Whether a feature is offered as a seed: one with a tool to repeat, or a change of faces, refused with its reason when chosen.</summary>
    private static bool Offered(GeometryRecipe recipe)
    {
        try{FeaturePatternRecipe.RequireRepeatable(recipe);return true;}
        catch(CadValidationException ex)when(ex.Data[CadMessage.DataKey] is CadMessage {Key:"Db.FeaturePatternLocalFeature"}){return true;}
        catch(CadValidationException){return false;}
    }
    private void OnSeedChanged(object? sender,PropertyChangedEventArgs e)
    {if(!listing&&e.PropertyName==nameof(FeaturePatternSeedChoice.IsChosen))OnPropertyChanged(nameof(ChosenSeedCount));}
    private void OnRowChanged(object? sender,PropertyChangedEventArgs e){if(!listing)OnPropertyChanged(nameof(TableRows));}
    private void OnCopyChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(listing||sender is not FeaturePatternCopyChoice copy||e.PropertyName!=nameof(FeaturePatternCopyChoice.IsSkipped))return;
        if(copy.IsSkipped){if(!skipped.Contains(copy.Id))skipped.Add(copy.Id);}else skipped.Remove(copy.Id);
        OnPropertyChanged(nameof(SkippedCount));
    }
    private void ClearCopies()
    {
        foreach(var copy in Copies)copy.PropertyChanged-=OnCopyChanged;
        Copies.Clear();copiesAnchor=null;PickCopiesCommand.NotifyCanExecuteChanged();
    }

    private void AddRowChoice(FeaturePatternRowChoice row){row.PropertyChanged+=OnRowChanged;TableRows.Add(row);}
    private bool CanEditRows()=>CanEdit&&IsTablePattern;
    /// <summary>A row after the last one, 10 mm further along X; the first at the frame's origin.</summary>
    [RelayCommand(CanExecute=nameof(CanEditRows))] private void AddRow()
    {
        var last=TableRows.LastOrDefault();
        AddRowChoice(new(Guid.NewGuid(),last is null?0:last.X+10,last?.Y??0,0,RemoveRow));
        OnPropertyChanged(nameof(TableRows));
    }
    private void RemoveRow(FeaturePatternRowChoice row)
    {
        if(!CanEditRows()||!TableRows.Remove(row))return;
        row.PropertyChanged-=OnRowChanged;OnPropertyChanged(nameof(TableRows));
        _=PreviewCommand.ExecuteAsync(null);
    }
    /// <summary>
    /// Rows pasted as a spreadsheet copies them: X, Y and an optional angle in degrees per line, separated by tabs (or semicolons); numbers
    /// in the current culture's or in invariant form. A line that does not start with two numbers (a heading) is passed over. Returns how
    /// many rows were added.
    /// </summary>
    public int PasteRows(string? text)
    {
        if(!CanEditRows())return 0;
        int added=0;
        foreach(var line in (text??"").Split('\n'))
        {
            var cells=line.Trim().Split(line.Contains('\t')?'\t':';').Select(c=>c.Trim()).Where(c=>c.Length>0).ToArray();
            if(cells.Length<2||!Number(cells[0],out double x)||!Number(cells[1],out double y))continue;
            double angle=0;
            if(cells.Length>2&&!Number(cells[2],out angle))continue;
            AddRowChoice(new(Guid.NewGuid(),x,y,angle*Math.PI/180,RemoveRow));added++;
        }
        if(added==0){Status=Strings.FeaturePatternPasteNothing;return 0;}
        OnPropertyChanged(nameof(TableRows));
        return added;
        static bool Number(string cell,out double value)=>(double.TryParse(cell,NumberStyles.Float,CultureInfo.CurrentCulture,out value)||
            double.TryParse(cell,NumberStyles.Float,CultureInfo.InvariantCulture,out value))&&double.IsFinite(value);
    }
    [RelayCommand(CanExecute=nameof(CanEditRows))] private async Task PasteRowsAsync()
    {
        if(ReadClipboardText is not {} read)return;
        if(PasteRows(await read())>0&&!disposed)await PreviewCommand.ExecuteAsync(null);
    }

    private ICadDocumentCommand BuildFeaturePatternCommand()
    {
        var doc=baseline.Snapshot;FeatureDefinition? edit=SelectedFeature?.Feature is {} id?doc.Features[id]:null;
        var body=edit is null?doc.Bodies.GetValueOrDefault(SelectedSource?.Body??default)??throw new CadValidationException(Strings.RepetitionSelectSource):null;
        var part=edit?.PartId??body!.PartId;
        var geometry=edit is null?body!.Geometry:doc.Features[edit.Inputs[0]].Result;
        var seeds=!UsesSeeds?ImmutableArray<FeatureId>.Empty:edit?.Recipe is FeaturePatternRecipe loaded?loaded.Seeds:Seeds.Where(s=>s.IsChosen).Select(s=>s.Id).ToImmutableArray();
        if(UsesSeeds&&seeds.IsEmpty)throw new CadValidationException(Strings.FeaturePatternChooseSeeds);
        var templates=seeds.Select(s=>doc.Features[s].Recipe).ToImmutableArray();
        foreach(var template in templates)FeaturePatternRecipe.RequireRepeatable(template);
        RepetitionRecipe? layout=null;PatternSecondDirection? second=null;PatternSketchSource? sketch=null;PatternTable? table=null;PatternFill? fill=null;
        if(PatternKind is FeaturePatternKind.Linear or FeaturePatternKind.Circular or FeaturePatternKind.Mirror)
        {
            var kind=FeaturePatternRecipe.LayoutKind(PatternKind);var datum=SelectedDatum?.Datum;
            int count=kind==RepetitionKind.Mirror?2:Count;
            if(count<2||count>256)throw new CadValidationException(Strings.RepetitionCount);
            // The identities stay from preview to preview, so that a copy left out stays out.
            copyIds=Enumerable.Range(0,count).Select(i=>i<copyIds.Length?copyIds[i]:Guid.NewGuid()).ToImmutableArray();
            var frame=datum is {} did?DatumConstructions.InputFrame(doc,part,did,kind!=RepetitionKind.Mirror):ManualFrame();
            bool circular=kind==RepetitionKind.Circular;
            double step=kind==RepetitionKind.Mirror||circular&&FullCircle?0:loadedLayout is not null&&Step==loadedStepInput?loadedLayout.Step:circular?Step*Math.PI/180:Step;
            layout=new RepetitionRecipe(geometry,kind,frame,count,step,copyIds,RepetitionOutput.Fused,true,circular&&FullCircle,datum,
                datum is {} d?DatumConstructions.Revision(doc.Datums,d):null,RepetitionStylePolicy.VerifiedInheritance);
            if(kind==RepetitionKind.Linear&&SecondCount>1)
            {
                if(SecondCount>256)throw new CadValidationException(Strings.GridSecondCountRange);
                if(Math.Abs(SecondStep)<1e-7)throw new CadValidationException(Strings.GridSecondStepZero);
                secondIds=Enumerable.Range(0,SecondCount).Select(i=>i<secondIds.Length?secondIds[i]:Guid.NewGuid()).ToImmutableArray();
                var direction=secondDirection??frame.Rotation.Rotate(new(0,1,0)).Normalized();
                second=new(direction,SecondCount,SecondStep,secondIds,SecondSymmetric,SecondSeedOnly);
            }
        }
        else if(PatternKind==FeaturePatternKind.Sketch)
        {
            if(SelectedPatternSketch is not {} chosen||!doc.Sketches.TryGetValue(chosen.Sketch,out var drawn))throw new CadValidationException(Strings.FeaturePatternChooseSketch);
            sketch=PatternSketchSource.From(drawn,SketchSites);
        }
        else if(PatternKind==FeaturePatternKind.Table)
        {
            if(TableRows.Count==0)throw new CadValidationException(Strings.FeaturePatternTableEmpty);
            var rows=TableRows.Select(r=>new PatternTableRow(r.Id,r.X,r.Y,r.AngleRadians)).ToImmutableArray();
            var frameChoice=SelectedTableFrame??TableFrames[0];
            table=frameChoice.Datum is {} plane?new PatternTable(DatumConstructions.InputFrame(doc,part,plane),rows,plane,DatumConstructions.Revision(doc.Datums,plane)):
                frameChoice.Sketch is {} sketchId&&doc.Sketches.TryGetValue(sketchId,out var framing)?new PatternTable(framing.Plane,rows,Sketch:sketchId,SketchRevision:framing.Revision):
                new PatternTable(ManualFrame(),rows);
        }
        else
        {
            double angle=FillAngle==loadedFillAngleDegrees?loadedFillAngleRadians:FillAngle*Math.PI/180;
            double size=FillShape==PatternFillShape.Seeds?0:FillSize;int sides=FillShape==PatternFillShape.Polygon?FillSides:0;
            if(SelectedFillRegion?.Region is {} region)
            {
                var resolved=(ExtrudeRecipe)region.Resolve(doc,part,new ExtrudeRecipe(new SketchProfile([]),1,RigidTransform3d.Identity),refresh:true);
                fill=new PatternFill(FillGrid,FillSpacing,FillMargin,angle,FillShape,size,sides,fillIdBase,resolved.Placement,resolved.Placement.Translation,
                    region with{Revision=doc.Sketches[region.SketchId].Revision},resolved.Profile);
            }
            else if(pickedFace is {} face)fill=new PatternFill(FillGrid,FillSpacing,FillMargin,angle,FillShape,size,sides,fillIdBase,face.Plane,face.Inside);
            else throw new CadValidationException(Strings.FeaturePatternChooseRegion);
        }
        bool vertex=UsesSeeds&&Reference==PatternReferenceKind.Vertex;
        if(vertex&&referenceWorld is null)throw new CadValidationException(Strings.FeaturePatternPickVertexHint);
        Vector3d? referencePoint=null;
        if(vertex)referencePoint=loadedPattern is {ReferencePoint:{} kept,ReferenceWorld:{} keptWorld}&&keptWorld==referenceWorld&&loadedPattern.Seeds.SequenceEqual(seeds)?kept:
            FeaturePatternRecipe.SeedFrame(templates[0]).Inverse().Apply(referenceWorld!.Value);
        var recipe=new FeaturePatternRecipe(geometry,PatternKind,seeds,templates,seeds.Select(s=>doc.Features[s].Result).ToImmutableArray())
        {
            Layout=layout,Second=second,Sketch=sketch,Table=table,Fill=fill,Reference=vertex?PatternReferenceKind.Vertex:PatternReferenceKind.Centroid,
            ReferencePoint=referencePoint,Skipped=[..skipped]
        };
        recipe.Validate();
        ICadDocumentCommand cmd=edit is null?new AddFeaturePatternCommand(body!.Id,recipe,ObjectName.Trim()):new RecomputeCommand(edit.Id,recipe);
        return EditorParameterLinks.Wrap(cmd,edit?.Id,FeaturePatternLinkPairs);
    }

    /// <summary>Lists the copies of the previewed pattern as the kernel places them, each ticked when it is left out.</summary>
    private async Task ListCopiesAsync(DocumentSnapshot previewed,CancellationToken token)
    {
        var feature=SelectedFeature?.Feature is {} id?previewed.Features.GetValueOrDefault(id):
            previewed.Features.Values.FirstOrDefault(f=>!baseline.Snapshot.Features.ContainsKey(f.Id)&&f.Recipe is FeaturePatternRecipe);
        if(feature?.Recipe is not FeaturePatternRecipe pattern||kernel is not IFeaturePatternResolver resolver){ClearCopies();return;}
        var placed=await resolver.ResolveFeaturePatternAsync(pattern,document.Session.Assets,token);
        token.ThrowIfCancellationRequested();
        ClearCopies();listing=true;
        try
        {
            int number=0;
            foreach(var copy in placed.Instances)
            {
                var position=Place(pattern,placed.Anchor,copy);var moved=position-placed.Anchor;number++;
                string label=copy.Mirror?Strings.FeaturePatternMirrorCopy:string.Format(CultureInfo.CurrentCulture,Strings.FeaturePatternCopyLabel,number,
                    Math.Round(moved.X,3),Math.Round(moved.Y,3),Math.Round(moved.Z,3));
                var choice=new FeaturePatternCopyChoice(copy.Id,label,position){IsSkipped=skipped.Contains(copy.Id)};
                choice.PropertyChanged+=OnCopyChanged;Copies.Add(choice);
            }
            copiesAnchor=placed.Anchor;
        }
        finally{listing=false;}
        PickCopiesCommand.NotifyCanExecuteChanged();
    }
    private static Vector3d Place(FeaturePatternRecipe pattern,Vector3d anchor,PatternInstance copy)
    {
        if(!copy.Mirror)return copy.Motion.Apply(anchor);
        var frame=pattern.Layout!.Frame;var n=frame.Rotation.Rotate(Vector3d.UnitZ).Normalized();
        return anchor-n*(2*(anchor-frame.Translation).Dot(n));
    }

    private bool CanPickForPattern()=>CanEdit&&RepeatFeatures;
    private bool CanPickCopies()=>CanEdit&&RepeatFeatures&&Copies.Count>0;
    private bool InPatternPart(BodyId body)=>PatternPart is {} part&&baseline.Snapshot.Bodies.TryGetValue(body,out var picked)&&picked.PartId==part;

    /// <summary>Waits for a face or edge picked in the view for one of the pattern's picks; null when it is cancelled or the document changed.</summary>
    private async Task<ModelPick?> PickForPatternAsync(string hint,TopologyKind kind,bool edgesToo=false)
    {
        // The preview stays while the pick waits: the copies to be clicked are seen in it.
        IsPicking=true;Status=hint;ModelPick? pick;
        try{pick=edgesToo?await document.PickModelFaceOrEdgeAsync(hint):await document.PickModelAsync(kind,hint);}
        finally{IsPicking=false;}
        if(disposed)return null;
        if(pick is null){if(Status==hint)Status="";return null;}
        if(IsStale||document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return null;}
        if(!InPatternPart(pick.Body)){Status=Strings.RepetitionPickOtherPart;return null;}
        return pick;
    }

    /// <summary>The reference point of the seeds, picked on an edge: the nearer end of a straight edge or the centre of a round one.</summary>
    [RelayCommand(CanExecute=nameof(CanPickForPattern),AllowConcurrentExecutions=true)] private async Task PickReferencePointAsync()
    {
        var hint=Strings.FeaturePatternPickVertexHint;
        IsPicking=true;Status=hint;PickedModelPoint? point;
        try{point=await document.PickModelPointAsync(hint,closing.Token);}
        catch(Exception ex){if(!disposed)Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));return;}
        finally{IsPicking=false;}
        if(disposed)return;
        if(point is null){if(Status==hint)Status="";return;}
        if(IsStale||document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        if(PatternPart is not {} part){Status=Strings.RepetitionPickOtherPart;return;}
        referenceWorld=point.In(baseline.Snapshot,part);
        if(Reference!=PatternReferenceKind.Vertex)Reference=PatternReferenceKind.Vertex;
        await PreviewCommand.ExecuteAsync(null);
    }

    /// <summary>The second direction of a linear pattern: a straight edge, a planar face's normal or a round face's or edge's axis.</summary>
    [RelayCommand(CanExecute=nameof(CanPickForPattern),AllowConcurrentExecutions=true)] private async Task PickSecondDirectionAsync()
    {
        if(await PickForPatternAsync(Strings.FeaturePatternPickSecondHint,TopologyKind.Edge,edgesToo:true) is not {} pick)return;
        try
        {
            var geometry=await document.ResolveModelPickAsync(pick,closing.Token);
            if(disposed||IsStale)return;
            secondDirection=geometry.Direction.Normalized();
            if(SecondCount<2)SecondCount=2;
            await PreviewCommand.ExecuteAsync(null);
        }
        catch(Exception ex){if(!disposed)Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
    }

    /// <summary>The planar face a fill covers: its plane through the clicked point, by which it is found again at every recompute.</summary>
    [RelayCommand(CanExecute=nameof(CanPickForPattern),AllowConcurrentExecutions=true)] private async Task PickFillFaceAsync()
    {
        if(await PickForPatternAsync(Strings.FeaturePatternPickFaceHint,TopologyKind.Face) is not {} pick)return;
        try
        {
            var geometry=await document.ResolveModelPickAsync(pick,closing.Token);
            if(disposed||IsStale)return;
            if(geometry.Kind!=PickedGeometryKind.Plane||pick.LocalPoint is not {} at){Status=Strings.FeaturePatternFaceNotPlanar;return;}
            var normal=geometry.Direction.Normalized();var inside=at-normal*(at-geometry.Point).Dot(normal);
            pickedFace=(PickedFrames.At(inside,normal),inside);
            if(SelectedFillRegion is not {Region:null})SelectedFillRegion=FillRegions[0];
            OnPropertyChanged(nameof(FillFaceDescription));
            await PreviewCommand.ExecuteAsync(null);
        }
        catch(Exception ex){if(!disposed)Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
    }

    /// <summary>
    /// Leaves out the copy clicked in the view, or brings back one left out, then previews; the picks go on until Esc. The copy clicked is
    /// the one nearest the point; a click nearer the seeds than any copy leaves nothing out.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanPickCopies),AllowConcurrentExecutions=true)] private async Task PickCopiesAsync()
    {
        while(!disposed&&RepeatFeatures)
        {
            if(await PickForPatternAsync(Strings.FeaturePatternPickSkipHint,TopologyKind.Face) is not {} pick)return;
            if(pick.LocalPoint is not {} at||NearestCopy(at) is not {} copy){Status=Strings.FeaturePatternNoCopyThere;continue;}
            copy.IsSkipped=!copy.IsSkipped;
            await PreviewCommand.ExecuteAsync(null);
            if(IsStale)return;
        }
    }
    /// <summary>The listed copy nearest the point, or null when the seeds' reference point is nearer.</summary>
    public FeaturePatternCopyChoice? NearestCopy(Vector3d point)
    {
        if(Copies.Count==0)return null;
        var nearest=Copies.MinBy(c=>(c.Position-point).Length)!;
        return copiesAnchor is {} seed&&IsShownSeed&&(seed-point).Length<(nearest.Position-point).Length?null:nearest;
    }
    /// <summary>Whether the seeds themselves are in the view: a fill of standard shapes has none.</summary>
    private bool IsShownSeed=>UsesSeeds;
}
