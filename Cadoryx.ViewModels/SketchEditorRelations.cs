using System.Collections.ObjectModel;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>A relation or dimension that fits the selected entities, as a button.</summary>
public sealed record SketchRelationChoice(string Key,string Label)
{
    public string AutomationId=>"Relation"+Key;
}

/// <summary>
/// P3 and P4 (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md). The relations were 31 kinds in one drop-down, chosen and then added with a
/// button; now the selected entities show, as buttons, only the relations and dimensions that fit them (SOLIDWORKS lists the relations of
/// the selection, FreeCAD has a button for each constraint), and one click adds it. A dimension takes the value the geometry has, so
/// nothing moves, and its value opens beside it on the canvas to be typed (<see cref="DimensionEditRequested"/>), as a dimension placed
/// with the dimension tool does; double-clicking a dimension on the canvas opens its value there too. The drop-down stays for every kind.
/// </summary>
public partial class SketchEditorViewModel
{
    private static readonly string[] ValuedRelations=["Length","Radius","Diameter","Distance","OffsetX","OffsetY","Angle","PointLineDistance","EllipseMajorAxis","EllipseMinorAxis"];
    public ObservableCollection<SketchRelationChoice> RelationChoices {get;}=[];
    public bool HasRelationChoices=>RelationChoices.Count>0;
    public string RelationChoicesHint=>SelectedEntities.Count==0?Strings.SketchRelationsSelectHint:RelationChoices.Count==0?Strings.SketchRelationsNone:"";
    /// <summary>The value of a dimension is to be typed beside it on the canvas.</summary>
    public event EventHandler<SketchConstraintId>? DimensionEditRequested;

    private void RefreshRelationChoices()
    {
        var keys=FittingRelations(Sketch,SelectedEntities.ToArray());
        if(!keys.SequenceEqual(RelationChoices.Select(c=>c.Key)))
        {
            RelationChoices.Clear();
            foreach(var key in keys)RelationChoices.Add(new(key,ConstraintLabel(key)));
        }
        OnPropertyChanged(nameof(HasRelationChoices));OnPropertyChanged(nameof(RelationChoicesHint));
    }

    /// <summary>The relations and dimensions that fit these entities, in the order the buttons show them.</summary>
    public static IReadOnlyList<string> FittingRelations(CadSketch sketch,IReadOnlyList<SketchEntityId> selected)
    {
        if(selected.Count is 0 or >3||selected.Distinct().Count()!=selected.Count)return [];
        bool Point(SketchEntityId id)=>sketch.Points.Any(p=>p.Id==id);
        bool Line(SketchEntityId id)=>sketch.Lines.Any(l=>l.Id==id);
        bool Circle(SketchEntityId id)=>sketch.Circles.Any(c=>c.Id==id);
        bool Arc(SketchEntityId id)=>sketch.Arcs.Any(a=>a.Id==id);
        bool Ellipse(SketchEntityId id)=>sketch.Ellipses.Any(e=>e.Id==id);
        bool Smooth(SketchEntityId id)=>sketch.Beziers.Any(b=>b.Id==id)||sketch.Splines.Any(s=>s.Id==id);
        bool Curve(SketchEntityId id)=>!Point(id)&&(Line(id)||Circle(id)||Arc(id)||Ellipse(id)||Smooth(id)||sketch.Freeforms.Any(f=>f.Id==id)||sketch.ExpressionCurves.Any(x=>x.Id==id));
        bool Round(SketchEntityId id)=>Circle(id)||Arc(id);
        bool ShareEnd(SketchEntityId a,SketchEntityId b)
        {
            try{SketchEndpointTangency.CommonEndpoint(sketch,a,b);return true;}
            catch(Exception e)when(e is not OutOfMemoryException){return false;}
        }
        var result=new List<string>();
        switch(selected)
        {
            case [var a]:
                if(Point(a))result.Add("FixPoint");
                else if(Line(a))result.AddRange(["Horizontal","Vertical","Length"]);
                else if(Round(a))result.AddRange(["Radius","Diameter"]);
                else if(Ellipse(a))result.AddRange(["EllipseMajorAxis","EllipseMinorAxis"]);
                break;
            case [var a,var b] when Point(a)&&Point(b):
                result.AddRange(["Coincident","Distance","OffsetX","OffsetY"]);break;
            case [var a,var b] when Point(a)&&Curve(b)||Point(b)&&Curve(a):
            {
                var curve=Point(a)?b:a;
                result.Add("PointOnCurve");
                if(Line(curve))result.AddRange(["PointLineDistance","Midpoint"]);
                if(Arc(curve))result.Add("Concentric");
                break;
            }
            case [var a,var b] when Curve(a)&&Curve(b):
                if(Line(a)&&Line(b))
                {
                    result.AddRange(["Parallel","Perpendicular","Collinear","EqualLength"]);
                    if(LineAngle(sketch,a,b) is not null)result.Add("Angle");
                }
                if(Line(a)&&Circle(b)||Line(b)&&Circle(a))result.Add("Tangent");
                if(Round(a)&&Round(b))result.AddRange(["EqualRadius","Concentric","CircularContact"]);
                if(Arc(a)&&(Arc(b)||Line(b))||Arc(b)&&Line(a))result.Add("EqualArcLength");
                if(!(Line(a)&&Line(b))&&ShareEnd(a,b))
                {
                    result.AddRange(["EndpointTangent","EndpointCurvature"]);
                    if(Smooth(a)||Smooth(b))result.Add("EndpointCurvatureRate");
                }
                break;
            case [var a,var b,var c]:
            {
                var lines=selected.Where(Line).ToArray();var points=selected.Where(Point).ToArray();
                if(points.Length==2&&lines.Length==1)result.Add("Symmetry");
                // Two curves of one kind and the axis line, picked last.
                else if(Line(c)&&Curve(a)&&Curve(b)&&!Point(a)&&!Point(b))result.Add("CurveSymmetry");
                break;
            }
        }
        return result;
    }

    private static double? LineAngle(CadSketch sketch,SketchEntityId a,SketchEntityId b)
    {
        Point2d P(SketchEntityId id)=>sketch.Points.Single(p=>p.Id==id).Position;
        var first=sketch.Lines.Single(l=>l.Id==a);var second=sketch.Lines.Single(l=>l.Id==b);
        return LineAngle(P(first.Start),P(first.End),P(second.Start),P(second.End));
    }

    /// <summary>The value the geometry has now, for a dimension added from the buttons: lengths in millimetres, angles in degrees.</summary>
    private double? MeasuredValue(string key,IReadOnlyList<SketchEntityId> ids)
    {
        var s=Sketch;
        Point2d P(SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;
        double? Radius(SketchEntityId id)=>s.Circles.FirstOrDefault(c=>c.Id==id) is {} circle?circle.Radius:
            s.Arcs.FirstOrDefault(c=>c.Id==id) is {} arc?Circumradius(P(arc.Start),P(arc.Middle),P(arc.End)):null;
        switch(key,ids)
        {
            case ("Length",[var line]):{var l=s.Lines.Single(x=>x.Id==line);return Distance(P(l.Start),P(l.End));}
            case ("Radius",[var round]):return Radius(round);
            case ("Diameter",[var round]):return Radius(round)*2;
            case ("Distance",[var a,var b]):return Distance(P(a),P(b));
            case ("OffsetX",[var a,var b]):return P(b).X-P(a).X;
            case ("OffsetY",[var a,var b]):return P(b).Y-P(a).Y;
            case ("Angle",[var a,var b]):return LineAngle(s,a,b) is {} angle?angle*180/Math.PI:null;
            case ("PointLineDistance" or "EllipseMajorAxis" or "EllipseMinorAxis",_):
                return SketchConstraintEditing.Value(SketchRelationAuthoring.Create(s,key,ids,null));
            default:return null;
        }
    }

    /// <summary>Adds the relation or dimension of a button to the selected entities; a dimension then opens its value on the canvas.</summary>
    [RelayCommand] private void AddRelation(string? key)
    {
        if(key is null||!CanEdit||!FittingRelations(Sketch,SelectedEntities.ToArray()).Contains(key))return;
        var ids=SelectedEntities.ToArray();
        bool valued=ValuedRelations.Contains(key);
        try
        {
            if(valued)
            {
                if(MeasuredValue(key,ids) is not {} measured){Status=ConstraintSelectionHint.Length>0?ConstraintSelectionHint:string.Format(Strings.SketchTargets,ids.Length);return;}
                // The measured value goes in quietly: it is not an edit of the selected dimension.
                loadingInputs=true;
                try{SelectedConstraint=null;DimensionValue=measured;}
                finally{loadingInputs=false;}
            }
            var before=Sketch.Constraints.Select(c=>c.Id).ToHashSet();
            ConstraintKind=key;AddConstraint();
            var added=Sketch.Constraints.FirstOrDefault(c=>!before.Contains(c.Id));
            if(added is null||!valued)return;
            SelectedConstraint=Constraints.FirstOrDefault(c=>c.Id==added.Id);
            DimensionEditRequested?.Invoke(this,added.Id);
        }
        catch(Exception e)when(e is not OutOfMemoryException){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
    }

    /// <summary>A dimension clicked on the canvas becomes the selected one, whose value the panel shows.</summary>
    public void SelectDimension(SketchConstraintId id){if(Constraints.FirstOrDefault(c=>c.Id==id) is {} item)SelectedConstraint=item;}
    /// <summary>The value typed beside a dimension is taken back: the panel shows the dimension's own value again.</summary>
    public void RevertDimensionInput()
    {
        if(SelectedConstraint is not {} item||Sketch.Constraints.FirstOrDefault(c=>c.Id==item.Id) is not {} constraint)return;
        loadingInputs=true;
        try{DimensionValue=SketchConstraintEditing.Value(constraint)??DimensionValue;}
        finally{loadingInputs=false;}
        LoadDimensionLink(constraint);
        pendingDimension=false;
    }
    /// <summary>A dimension double-clicked on the canvas: it is selected and its value opens beside it.</summary>
    public void EditDimension(SketchConstraintId id)
    {
        if(!CanEdit||Constraints.FirstOrDefault(c=>c.Id==id) is not {} item||SketchConstraintEditing.Value(Sketch.Constraints.First(c=>c.Id==id)) is null)return;
        SelectedConstraint=item;
        // A reference dimension shows what the geometry measures; it is made driving before a value is typed (2026-12-09).
        if(Sketch.Constraints.First(c=>c.Id==id).IsReference){Status=Strings.SketchReferenceNotEditable;return;}
        DimensionEditRequested?.Invoke(this,id);
    }
}
