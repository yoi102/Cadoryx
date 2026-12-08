using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using CommunityToolkit.Mvvm.Input;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>A line drawn over the model in the 3D view: a sketch region the tool can take, or a sketch line a revolve can turn about.</summary>
public sealed record ProfileOverlayLine(ImmutableArray<Vector3d> Points,bool Closed,bool Emphasized);

/// <summary>
/// Picking the profile and the revolve axis in the 3D view (2026-12-09, from the comparison with other CAD). Extrude and revolve took
/// their profile from a list of names ("Sketch 1 · 2 (4)") and turned about the sketch's Z axis or a datum axis made beforehand. Now,
/// while the tool waits for its first click, the sketches of the part are drawn over the model (the profile in use in orange); a click
/// inside a region takes that region (the smallest one under the pointer), and for a revolve a click on a sketch line takes that line
/// as the axis. A model edge is taken as the axis with <see cref="PickRevolveAxisEdgeCommand"/>.
/// </summary>
public partial class CadDocumentViewModel
{
    private sealed record ProfileCandidate(SketchProfileChoice Choice,ImmutableArray<Point2d> Outline,double Area,RigidTransform3d Plane);
    private sealed record AxisCandidate(Point2d Start,Point2d End,RigidTransform3d Plane,RigidTransform3d Local);
    private ImmutableArray<ProfileCandidate> profileCandidates=[];
    private ImmutableArray<AxisCandidate> axisCandidates=[];
    private (Point2d Start,Point2d End,RigidTransform3d Plane)? pickedAxisLine;
    /// <summary>The sketch regions (and, for a revolve, the sketch lines) shown in the view while the tool waits for its first click.</summary>
    public IReadOnlyList<ProfileOverlayLine> ProfileOverlay {get;private set;}=[];
    /// <summary>A click in the view now picks a sketch region or a revolve axis before it starts the depth or the angle.</summary>
    public bool WantsProfilePick=>IsViewportConstructing&&UseLinkedSketch&&IsProfileTool&&EditingFeature is null&&constructionStage==0;

    partial void OnIsViewportConstructingChanged(bool value)=>RefreshProfileOverlay();

    /// <summary>Works out the regions and lines of the target part's sketches in view coordinates, and tells the view.</summary>
    private void RefreshProfileOverlay()
    {
        var lines=new List<ProfileOverlayLine>();
        if(WantsProfilePick&&SelectedTargetPart is {} part)
        {
            var occurrence=TargetOccurrenceTransform();var snapshot=Session.Snapshot;
            if(profileCandidates.IsDefaultOrEmpty)profileCandidates=ProfileCandidates(snapshot,part,occurrence);
            if(IsRevolveTool&&axisCandidates.IsDefaultOrEmpty)axisCandidates=AxisCandidates(snapshot,part,occurrence);
            foreach(var candidate in profileCandidates)
                lines.Add(new([..candidate.Outline.Select(p=>candidate.Plane.Apply(new Vector3d(p.X,p.Y,0)))],true,
                    SelectedSketchProfile is {} chosen&&SameProfileSource(chosen.Source,candidate.Choice.Source)));
            if(IsRevolveTool)foreach(var axis in axisCandidates)
                lines.Add(new([axis.Plane.Apply(new(axis.Start.X,axis.Start.Y,0)),axis.Plane.Apply(new(axis.End.X,axis.End.Y,0))],false,
                    pickedAxisLine is {} picked&&picked.Start==axis.Start&&picked.End==axis.End&&picked.Plane==axis.Plane));
        }
        else{profileCandidates=[];axisCandidates=[];}
        if(lines.Count==0&&ProfileOverlay.Count==0)return;
        ProfileOverlay=lines;OnPropertyChanged(nameof(ProfileOverlay));
    }

    private ImmutableArray<ProfileCandidate> ProfileCandidates(DocumentSnapshot snapshot,DefinitionId part,RigidTransform3d occurrence)
    {
        var result=ImmutableArray.CreateBuilder<ProfileCandidate>();
        foreach(var choice in SketchProfiles)
        {
            try
            {
                if(choice.Source.Resolve(snapshot,part,new ExtrudeRecipe(new([]),1,RigidTransform3d.Identity)) is not ExtrudeRecipe resolved)continue;
                var outline=SketchProfileOutline.Outer(resolved.Profile);
                if(outline.IsEmpty)continue;
                result.Add(new(choice,outline,SketchProfileOutline.Area(outline),occurrence*resolved.Placement));
            }
            catch(CadValidationException){}
        }
        return result.ToImmutable();
    }

    private static ImmutableArray<AxisCandidate> AxisCandidates(DocumentSnapshot snapshot,DefinitionId part,RigidTransform3d occurrence)
    {
        var result=ImmutableArray.CreateBuilder<AxisCandidate>();
        foreach(var sketch in snapshot.Sketches.Values.Where(s=>s.PartId==part))
        {
            var points=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
            foreach(var line in sketch.Lines)
                if(points.TryGetValue(line.Start,out var a)&&points.TryGetValue(line.End,out var b)&&double.Hypot(b.X-a.X,b.Y-a.Y)>1e-6)
                    result.Add(new(a,b,occurrence*sketch.Plane,sketch.Plane));
        }
        return result.ToImmutable();
    }

    /// <summary>
    /// The view's first click of extrude or revolve: <paramref name="pointOn"/> gives the point under the pointer on a plane and how many
    /// pixels a millimetre is there. A sketch line of a revolve within a few pixels becomes the axis (true: the click is used up); a
    /// region under the pointer becomes the profile (false: the click goes on to start the depth or the angle).
    /// </summary>
    public bool PickProfileUnder(Func<DocumentWorkPlaneSettings,(Vector3d Point,double PixelsPerMm)?> pointOn)
    {
        ArgumentNullException.ThrowIfNull(pointOn);
        if(!WantsProfilePick)return false;
        static DocumentWorkPlaneSettings PlaneOf(RigidTransform3d frame)=>new(DocumentWorkPlaneKind.Custom){CustomOrigin=frame.Translation,CustomRotation=frame.Rotation};
        if(IsRevolveTool)
        {
            AxisCandidate? nearest=null;double best=double.MaxValue;
            foreach(var axis in axisCandidates)
            {
                if(pointOn(PlaneOf(axis.Plane)) is not {} hit)continue;
                var local=axis.Plane.Inverse().Apply(hit.Point);
                double pixels=SketchProfileOutline.DistanceToSegment(new(local.X,local.Y),axis.Start,axis.End)*hit.PixelsPerMm;
                if(pixels<=6&&pixels<best){best=pixels;nearest=axis;}
            }
            if(nearest is {} line)
            {
                var start=line.Local.Apply(new Vector3d(line.Start.X,line.Start.Y,0));var end=line.Local.Apply(new Vector3d(line.End.X,line.End.Y,0));
                independentRevolveAxis=new(start,(end-start).Normalized());pickedAxisLine=(line.Start,line.End,line.Plane);
                refreshingRevolveAxes=true;SelectedRevolveAxis=null;refreshingRevolveAxes=false;RefreshRevolveAxes();
                ToolStatus=Strings.ResourceManager.GetString("RevolveAxisFromSketchLine",Strings.Culture)??"The sketch line is the axis. Click the region to turn.";
                InvalidatePreview();RefreshProfileOverlay();
                return true;
            }
        }
        ProfileCandidate? inside=null;
        foreach(var candidate in profileCandidates)
        {
            if(pointOn(PlaneOf(candidate.Plane)) is not {} hit)continue;
            var local=candidate.Plane.Inverse().Apply(hit.Point);
            if(SketchProfileOutline.Contains(candidate.Outline,new(local.X,local.Y))&&(inside is null||candidate.Area<inside.Area))inside=candidate;
        }
        if(inside is not null&&!ReferenceEquals(SelectedSketchProfile,inside.Choice)){SelectedSketchProfile=inside.Choice;RefreshProfileOverlay();}
        return false;
    }

    /// <summary>Takes a straight edge (or a round face's or circular edge's axis) clicked on the model as the revolve axis.</summary>
    [RelayCommand] private async Task PickRevolveAxisEdgeAsync()
    {
        if(!IsRevolveTool||IsReadOnly)return;
        UseTypedValues();
        var pick=await PickModelAsync(TopologyKind.Edge,Strings.ResourceManager.GetString("RevolveAxisPickHint",Strings.Culture)??"Click the straight edge to turn about.");
        if(pick is null||IsDetached)return;
        try
        {
            var picked=await ResolveModelPickAsync(pick);
            if(picked.Kind==PickedGeometryKind.Plane)throw new CadValidationException(Strings.ResourceManager.GetString("RevolveAxisNeedsLine",Strings.Culture)??"Pick a straight edge or a round edge: a face has no axis.");
            independentRevolveAxis=new(picked.Point,picked.Direction.Normalized());pickedAxisLine=null;
            refreshingRevolveAxes=true;SelectedRevolveAxis=null;refreshingRevolveAxes=false;RefreshRevolveAxes();
            ToolStatus=Strings.ResourceManager.GetString("RevolveAxisFromEdge",Strings.Culture)??"The picked edge is the axis.";
            InvalidatePreview();await PreviewChangedValuesAsync();
        }
        catch(Exception error){ToolStatus=CadMessageText.Of(error);}
    }
}
