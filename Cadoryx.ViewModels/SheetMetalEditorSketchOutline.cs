using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// G8 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): the base plate's outline and cut-outs are taken from a sketch of the part instead of
/// typed as x,y pairs: the sketch's largest closed loop of straight lines is the outline (counter-clockwise, so edge N runs from point N to
/// point N+1 as before), its other loops and its circles inside that are the cut-outs, and the plate lies on the sketch's plane. The table
/// and the text stay and can be typed.
/// </summary>
public partial class SheetMetalEditorViewModel
{
    private Quaterniond? sketchRotation;
    private ExtrusionChoice<SketchId>[]? outlineSketches;
    private DefinitionId? OutlinePart=>editing is {} id?baseline.Snapshot.Features[id].PartId:document.SelectedTargetPart;
    /// <summary>The sketches of the part the sheet is made in.</summary>
    public IReadOnlyList<ExtrusionChoice<SketchId>> OutlineSketches=>outlineSketches??=
        [..baseline.Snapshot.Sketches.Values.Where(s=>OutlinePart is null||s.PartId==OutlinePart).OrderBy(s=>s.Name).Select(s=>new ExtrusionChoice<SketchId>(s.Id,s.Name))];
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(UseSketchOutlineCommand))] private ExtrusionChoice<SketchId>? selectedOutlineSketch;
    private bool CanUseSketchOutline=>CanEdit&&SelectedOutlineSketch is not null;

    [RelayCommand(CanExecute=nameof(CanUseSketchOutline))] private void UseSketchOutline()
    {
        if(SelectedOutlineSketch is not {} choice||!baseline.Snapshot.Sketches.TryGetValue(choice.Value,out var sketch))return;
        var loops=SketchLoops.Find(sketch).Select(loop=>SketchProfileOutline.Outer(SketchProfileBuilder.Polygon(sketch,loop))).Where(o=>o.Length>=3).ToArray();
        if(loops.Length==0){Status=L("SheetMetalSketchNoOutline","The sketch has no closed outline of straight lines.");return;}
        int outer=Enumerable.Range(0,loops.Length).MaxBy(i=>SketchProfileOutline.Area(loops[i]));
        var outline=CounterClockwise(loops[outer]);
        var holes=loops.Where((loop,i)=>i!=outer&&loop.All(p=>SketchProfileOutline.Contains(outline,p))).Select(Points).ToList();
        foreach(var circle in sketch.Circles.Where(c=>!c.IsConstruction))
        {
            var centre=sketch.Points.Single(p=>p.Id==circle.Center).Position;
            if(SketchProfileOutline.Contains(outline,centre))holes.Add(string.Create(CultureInfo.InvariantCulture,$"{centre.X:0.######},{centre.Y:0.######},{circle.Radius:0.######}"));
        }
        sketchRotation=sketch.Plane.Rotation;
        PositionX=sketch.Plane.Translation.X;PositionY=sketch.Plane.Translation.Y;PositionZ=sketch.Plane.Translation.Z;
        Cutouts=string.Join(" | ",holes);Outline=Points(outline);
        Status=string.Format(CultureInfo.CurrentCulture,L("SheetMetalSketchOutlineFormat","The outline ({0} points) and {1} cut-outs are those of sketch {2}; the sheet lies on its plane."),
            outline.Length,holes.Count,sketch.Name);
    }
    private static string Points(ImmutableArray<Point2d> points)=>string.Join("; ",points.Select(p=>string.Create(CultureInfo.InvariantCulture,$"{p.X:0.######},{p.Y:0.######}")));
    private static ImmutableArray<Point2d> CounterClockwise(ImmutableArray<Point2d> points)
    {
        double twice=0;
        for(int i=0;i<points.Length;i++){var a=points[i];var b=points[(i+1)%points.Length];twice+=a.X*b.Y-b.X*a.Y;}
        return twice<0?[..points.Reverse()]:points;
    }
}
