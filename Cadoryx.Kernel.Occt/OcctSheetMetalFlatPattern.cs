using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.NativeOcct;
using Shape=global::OCCT.TopoDS_Shape;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the developed blank of a sheet-metal body for flat-pattern views and
/// the flat DXF. A sheet-metal feature is evaluated flat from its recipe (the model keeps its folded state); its bend lines come from
/// the recipe, at the middle of each bend region (BA/2 from the edge, BA = θ(R + K·T); a conical bend's bisector about the apex of its
/// sector). A body unfolded by the surface Unfold operation is unfolded again from its input, and its bend lines are the middles of the
/// strips and sectors that unfolding lays down. The contours are read exactly from the blank's top face: lines, arcs and circles, any
/// other curve as the B-spline OCCT converts it to exactly; what cannot be read so is refused.
/// </summary>
public sealed partial class OcctGeometryKernel : ISheetMetalFlatPatternKernel
{
    public Task<SheetMetalFlatPattern> DevelopFlatPatternAsync(DocumentSnapshot document,BodyId body,IAssetStore assets,CancellationToken token=default)
    {
        var recipe=FlatPatternRecipe(document,body);
        return Run(()=>
        {
            token.ThrowIfCancellationRequested();
            var blank=recipe switch
            {
                SheetMetalRecipe sheet=>DevelopSheetMetal(sheet,token),
                SurfaceEditRecipe unfold=>DevelopUnfolded(unfold,assets,token),
                // 2026-12-10 (step 4): a body with forms is developed with them taken out and laid down on the blank.
                ISheetMetalFeatureRecipe feature when FormsOf(document,body) is {Count:>0} forms=>DevelopFormed(document.Bodies[body].Geometry,feature.KFactor,forms,assets,token),
                ISheetMetalFeatureRecipe feature=>DevelopBody(document.Bodies[body].Geometry,feature.KFactor,assets,token),
                _=>throw NotSheetMetal()
            };
            blank.Validate();return blank;
        },token);
    }

    public Task<GeometryResult> DevelopFlatBodyAsync(DocumentSnapshot document,BodyId body,IAssetStore assets,CancellationToken token=default)
    {
        var recipe=FlatPatternRecipe(document,body);
        return Run(()=>
        {
            token.ThrowIfCancellationRequested();
            Shape flat;
            if(recipe is SheetMetalRecipe sheet)flat=SheetMetalShape(sheet with{Flat=true},token);
            else if(recipe is SurfaceEditRecipe unfold)
            {
                if(unfold.Inputs.IsDefaultOrEmpty)throw NotSheetMetal();
                using var input=OcctGeometryBridge.ReadShape(unfold.Inputs[0],assets);
                flat=Unfold(input,unfold.Value,unfold.Option,[],token);
            }
            else if(recipe is ISheetMetalFeatureRecipe feature)
            {
                using var input=OcctGeometryBridge.ReadShape(document.Bodies[body].Geometry,assets);
                flat=Unfold(input,feature.KFactor,0,[],token);
            }
            else throw NotSheetMetal();
            using(flat)return OcctGeometryBridge.StoreShape(flat,assets);
        },token);
    }

    private static CadValidationException NotSheetMetal()=>
        CadMessage.Failure("Kernel.FlatPatternNotSheetMetal","The body is not sheet metal: it is made neither by a sheet-metal feature nor by Unfold.");
    private static CadValidationException NotExactBlank()=>
        CadMessage.Failure("Kernel.FlatPatternCurveNotExact","A contour of the developed blank cannot be written exactly.");

    private static GeometryRecipe FlatPatternRecipe(DocumentSnapshot document,BodyId body)
    {
        if(!document.Bodies.TryGetValue(body,out var value)||value.Producer is not {} producer||!document.Features.TryGetValue(producer,out var feature)||
           feature.Recipe is not (SheetMetalRecipe or ISheetMetalFeatureRecipe or SurfaceEditRecipe{Operation:SurfaceEditOperation.Unfold}))throw NotSheetMetal();
        if(feature.IsStale||feature.IsSuppressed)
            throw CadMessage.Failure("Kernel.FlatPatternFeatureStale","The sheet-metal feature of the body is not current; rebuild the model first.");
        if(feature.Recipe is SheetMetalRecipe sheet)
        {
            sheet.Validate();
            if(sheet.Flanges.Any(f=>sheet.Arc(f.Edge) is not null))
                throw CadMessage.Failure("Kernel.FlatPatternCurvedFlange","A flange on a curved edge is flattened only approximately, so no flat pattern is given for it.");
        }
        return feature.Recipe;
    }

    private SheetMetalFlatPattern DevelopSheetMetal(SheetMetalRecipe recipe,CancellationToken token)
    {
        using var flat=SheetMetalShape(recipe with{Flat=true},token);
        var loops=BlankLoops(flat,recipe.Thickness,true,token);
        return new(recipe.Thickness,recipe.KFactor,[..loops.Select(l=>RoundCutout(recipe,l)??l)],RecipeBendLines(recipe));
    }

    /// <summary>How far the plate's cut of a round cut-out may stray from the recipe's circle and still be that circle.</summary>
    internal const double RoundCutoutToleranceMm=1e-4;

    /// <summary>
    /// The recipe's circle for a hole of the blank that is one of its round cut-outs. The plate is cut by the extruded circle, and the
    /// cut's edge comes back as a B-spline approximating it; the blank shows the circle the recipe gives once every point of that edge
    /// is checked to lie on it within <see cref="RoundCutoutToleranceMm"/>. Any other hole keeps the edges the kernel made.
    /// </summary>
    private static FlatPatternLoop? RoundCutout(SheetMetalRecipe recipe,FlatPatternLoop loop)
    {
        if(loop.Outer||recipe.RoundCutouts.IsDefaultOrEmpty)return null;
        // 2026-12-10: a hole the blank already reads as a circle (OcctSheetMetalBlankCircles.cs) takes the recipe's circle it lies on.
        if(loop.Curves is [{Kind:FlatPatternCurveKind.Circle} read])
            return recipe.RoundCutouts.FirstOrDefault(c=>double.Hypot(c.Center.X-read.Center.X,c.Center.Y-read.Center.Y)<=RoundCutoutToleranceMm&&
                Math.Abs(c.Radius-read.Radius)<=RoundCutoutToleranceMm) is {} same?loop with{Curves=[FlatPatternCurve.Circle(same.Center,same.Radius)]}:null;
        foreach(var cutout in recipe.RoundCutouts)
        {
            var c=cutout.Center;
            bool On(Point2d p)=>Math.Abs(double.Hypot(p.X-c.X,p.Y-c.Y)-cutout.Radius)<=RoundCutoutToleranceMm;
            bool closed=double.Hypot(loop.Curves[0].Start.X-loop.Curves[^1].End.X,loop.Curves[0].Start.Y-loop.Curves[^1].End.Y)<=RoundCutoutToleranceMm;
            if(!closed||!loop.Curves.All(curve=>curve.Points(RoundCutoutToleranceMm/10).All(On)))continue;
            // The loop goes once around the circle: its turn about the centre is a whole turn.
            double turn=0;Point2d? previous=null;
            foreach(var p in loop.Curves.SelectMany(curve=>curve.Points(RoundCutoutToleranceMm/10)))
            {
                if(previous is {} q)turn+=Math.IEEERemainder(Math.Atan2(p.Y-c.Y,p.X-c.X)-Math.Atan2(q.Y-c.Y,q.X-c.X),Math.Tau);
                previous=p;
            }
            if(Math.Abs(Math.Abs(turn)-Math.Tau)>1e-6)continue;
            return loop with{Curves=[FlatPatternCurve.Circle(c,cutout.Radius)]};
        }
        return null;
    }

    /// <summary>The centre line of each flange's bend region in the plate's frame, as <see cref="SheetMetalShape"/> lays the flat strip out.</summary>
    internal static ImmutableArray<FlatPatternBend> RecipeBendLines(SheetMetalRecipe recipe)
    {
        bool ccw=recipe.OutlineSignedArea>0;int n=recipe.Profile.Length;var result=ImmutableArray.CreateBuilder<FlatPatternBend>();
        foreach(var (flange,bend) in recipe.Flanges.Zip(recipe.BendTable()))
        {
            var a=recipe.Profile[flange.Edge];var b=recipe.Profile[(flange.Edge+1)%n];double start=flange.StartInset;
            if(!ccw){(a,b)=(b,a);start=flange.EndInset;}
            double turn=Math.Atan2(b.Y-a.Y,b.X-a.X),c=Math.Cos(turn),s=Math.Sin(turn),length=recipe.FlangeSpan(flange);
            // The edge frame: x along the edge from its start inset, y into the plate; the flat strip lies at y < 0.
            Point2d Frame(double x,double y)=>new(a.X+(start+x)*c-y*s,a.Y+(start+x)*s+y*c);
            var cone=recipe.Bend(flange);Point2d p,q;
            if(flange.HasRadii&&cone.IsConical)
            {
                double apex=cone.FlatApex,half=(apex<length/2?-1:1)*Math.Abs(cone.FlatTurn)/2;
                Point2d Turned(double x)=>Frame(apex+(x-apex)*Math.Cos(half),(x-apex)*Math.Sin(half));
                p=Turned(0);q=Turned(length);
            }
            else
            {
                double allowance=flange.HasRadii?cone.AllowanceAt(0):bend.Allowance;
                p=Frame(0,-allowance/2);q=Frame(length,-allowance/2);
            }
            result.Add(new(p,q,flange.Direction,flange.AngleDegrees,bend.InnerRadius,bend.EndRadius,bend.Allowance,recipe.KFactor));
        }
        return result.ToImmutable();
    }

    /// <summary>Collects what the surface Unfold lays down besides the solid: the blank face in flat space and its bend lines.</summary>
    private sealed class UnfoldDevelopment
    {
        public double Thickness;
        public Shape? Blank;
        public readonly List<FlatPatternBend> Bends=[];
        /// <summary>2026-12-10 (step 4): points on a skin of the sheet, with that skin's outward normal (the centres of formed features),
        /// and the map the walk lays the face holding each down with (see OcctSheetMetalForms.cs).</summary>
        public readonly List<(Vector3d Point,Vector3d Normal)> Marks=[];
        public RigidTransform3d?[] Maps=[];
    }

    /// <summary>
    /// The bisector of a conical bend's sector in flat space: the tangent line turned about the apex by half the sector, from its
    /// near end to its far end, with the inner radius at each end.
    /// </summary>
    private static FlatPatternBend ConeBendLine(OpenedCone opened,UnfoldFace plane,UnfoldFace bend,RigidTransform3d map,Vector3d a1,Vector3d a2,double k)
    {
        var spin=Quaterniond.FromAxisAngle(plane.Normal*Math.Sign(opened.Turn),Math.Abs(opened.Turn)/2);
        Vector3d Turned(Vector3d p)=>opened.Apex+spin.Rotate(p-opened.Apex);
        var (near,far)=(a1-opened.Apex).Length<=(a2-opened.Apex).Length?(a1,a2):(a2,a1);
        var p=map.Apply(Turned(near));var q=map.Apply(Turned(far));
        return new(new(p.X,p.Y),new(q.X,q.Y),(bend.Point-a1).Dot(plane.Normal)>0?SheetMetalBendDirection.Up:SheetMetalBendDirection.Down,
            opened.Angle*180/Math.PI,Math.Max(0,opened.NearRadius),Math.Max(0,opened.FarRadius),Math.Abs(opened.Turn)*(near-opened.Apex).Length,k);
    }

    private static SheetMetalFlatPattern DevelopUnfolded(SurfaceEditRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        if(recipe.Inputs.IsDefaultOrEmpty)throw NotSheetMetal();
        using var input=OcctGeometryBridge.ReadShape(recipe.Inputs[0],assets);
        return DevelopShape(input,recipe.Value,recipe.Option,token);
    }

    /// <summary>2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the blank of a body made by a sheet-metal feature
    /// (<see cref="ISheetMetalFeatureRecipe"/>), the body itself unfolded from its largest planar face.</summary>
    private static SheetMetalFlatPattern DevelopBody(GeometryAssetRef geometry,double kFactor,IAssetStore assets,CancellationToken token)
    {
        using var body=OcctGeometryBridge.ReadShape(geometry,assets);
        return DevelopShape(body,kFactor,0,token);
    }

    /// <summary>The blank of a sheet-metal solid unfolded by the general skin walk from its planar face of rank <paramref name="baseRank"/>
    /// (0 = the largest), with the middles of the strips and sectors unfolding lays down as its bend lines.</summary>
    internal static SheetMetalFlatPattern DevelopShape(Shape input,double kFactor,int baseRank,CancellationToken token)
    {
        var development=new UnfoldDevelopment();
        try
        {
            using(Unfold(input,kFactor,baseRank,[],token,development)){}
            if(development.Blank is not {} blank)throw CadMessage.Failure("Kernel.FlatPatternTopFace","The developed blank has no single top face to draw.");
            return new(development.Thickness,kFactor,BlankLoops(blank,0,false,token),[..development.Bends]);
        }
        finally{development.Blank?.Dispose();}
    }

    /// <summary>The loops of the one planar face of <paramref name="blank"/> at height <paramref name="z"/> (facing +z when <paramref name="upward"/>), the outline first.</summary>
    private static ImmutableArray<FlatPatternLoop> BlankLoops(Shape blank,double z,bool upward,CancellationToken token)
    {
        var faces=blank.GetFaces();
        try
        {
            var top=faces.Where(f=>
            {
                var surface=f.GetFaceSurfaceSnapshot();if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return false;
                var at=f.EvaluateFace((surface.FirstUParameter+surface.LastUParameter)/2,(surface.FirstVParameter+surface.LastVParameter)/2);
                return Math.Abs(at.Point.Z-z)<=1e-6&&(upward?at.Normal.Z>1-1e-9:Math.Abs(at.Normal.Z)>1-1e-9);
            }).ToArray();
            if(top.Length!=1)throw CadMessage.Failure("Kernel.FlatPatternTopFace","The developed blank has no single top face to draw.");
            using var face=global::OCCT.TopoDSFunctions.Face(top[0]);
            using var outer=global::OCCT.BRepTools.OuterWire(face);
            if(outer.IsNull())throw CadMessage.Failure("Kernel.FlatPatternTopFace","The developed blank has no single top face to draw.");
            var loops=new List<FlatPatternLoop>();
            using var wires=new global::OCCT.TopExp_Explorer(face,global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE);
            for(;wires.More();wires.Next())
            {
                using var current=wires.Current();using var wire=global::OCCT.TopoDSFunctions.Wire(current);
                var curves=ImmutableArray.CreateBuilder<FlatPatternCurve>();
                using(var traversal=new global::OCCT.BRepTools_WireExplorer(wire,face))
                    for(;traversal.More();traversal.Next())
                    {
                        token.ThrowIfCancellationRequested();using var edge=traversal.Current();
                        if(global::OCCT.BRep_Tool.Degenerated(edge))throw NotExactBlank();
                        curves.Add(BlankCurve(edge,z));
                        if(curves.Count>SheetMetalFlatPattern.MaximumCurves)throw CadMessage.Failure("Kernel.FlatPatternTooManyCurves","The developed blank has too many contour curves to draw.");
                    }
                int count=0;using(var children=new global::OCCT.TopoDS_Iterator(wire))for(;children.More();children.Next())count++;
                if(count!=curves.Count||count==0)throw CadMessage.Failure("Kernel.FlatPatternLoopUnreadable","A contour of the developed blank could not be read completely.");
                var loop=new FlatPatternLoop(wire.IsSame(outer),BlankLoopCircle(curves.ToImmutable()));
                if(loop.Outer)loops.Insert(0,loop);else loops.Add(loop);
            }
            return [..loops];
        }
        finally{foreach(var f in faces)f.Dispose();}
    }

    /// <summary>One edge of the blank in the direction its wire runs: a line, an arc or circle, or the exact B-spline of any other curve.</summary>
    private static FlatPatternCurve BlankCurve(global::OCCT.TopoDS_Edge edge,double z)
    {
        using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);double first=curve.FirstParameter(),last=curve.LastParameter();
        if(!double.IsFinite(first)||!double.IsFinite(last)||last<=first)throw NotExactBlank();
        bool reversed=edge.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED;
        Point2d At(double u){using var p=curve.Value(u);if(Math.Abs(p.Z()-z)>1e-6)throw NotExactBlank();return new(p.X(),p.Y());}
        var (from,to)=reversed?(At(last),At(first)):(At(first),At(last));
        static double Gap(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
        switch(curve.GetType())
        {
            case global::OCCT.GeomAbs_CurveType.GeomAbs_Line:return FlatPatternCurve.Line(from,to);
            case global::OCCT.GeomAbs_CurveType.GeomAbs_Circle:
            {
                using var circle=curve.Circle();using var center=circle.Location();using var axis=circle.Axis();using var direction=axis.Direction();
                if(Math.Abs(Math.Abs(direction.Z())-1)>1e-9)throw NotExactBlank();
                var c=new Point2d(center.X(),center.Y());double radius=circle.Radius();
                if(Math.Abs(last-first-Math.Tau)<1e-9)return FlatPatternCurve.Circle(c,radius);
                // The circle turns counter-clockwise seen from +z when its axis points up.
                double sweep=Math.Sign(direction.Z())*(last-first)*(reversed?-1:1);
                var arc=FlatPatternCurve.Arc(c,radius,Math.Atan2(from.Y-c.Y,from.X-c.X),sweep);
                if(Gap(arc.Start,from)>1e-6||Gap(arc.End,to)>1e-6)throw NotExactBlank();
                return arc;
            }
        }
        // 2026-12-10: a curve on a line or a circle within 0.1 µm is that line, circle or arc (see OcctSheetMetalBlankCircles.cs).
        var samples=Enumerable.Range(0,BlankCircleSteps+1).Select(i=>At(reversed?last-(last-first)*i/BlankCircleSteps:first+(last-first)*i/BlankCircleSteps)).ToArray();
        if(BlankLine(samples,from,to) is {} straight)return straight;
        if(BlankCircle(samples,from,to) is {} round)return round;
        try
        {
            double f=0,l=0;using var geometric=global::OCCT.BRep_Tool.Curve(edge,ref f,ref l);
            if(geometric.IsNull())throw NotExactBlank();
            using var trimmed=global::OCCT.Handle_Geom_TrimmedCurve.Create(geometric,f,l);using var general=trimmed.AsGeom_Curve();
            using var spline=global::OCCT.GeomConvert.CurveToBSplineCurve(general);
            if(spline.IsNull())throw NotExactBlank();
            if(spline.IsPeriodic())spline.SetNotPeriodic();if(reversed)spline.Reverse();
            int count=spline.NbPoles(),degree=spline.Degree();
            if(count<2||count>FlatPatternCurve.MaximumPoles)throw NotExactBlank();
            var poles=ImmutableArray.CreateBuilder<Point2d>(count);var weights=ImmutableArray.CreateBuilder<double>(count);
            for(int i=1;i<=count;i++){using var p=spline.Pole(i);if(Math.Abs(p.Z()-z)>1e-6)throw NotExactBlank();poles.Add(new(p.X(),p.Y()));weights.Add(spline.Weight(i));}
            var knots=ImmutableArray.CreateBuilder<double>();
            for(int i=1;i<=spline.NbKnots();i++)for(int m=0;m<spline.Multiplicity(i);m++)knots.Add(spline.Knot(i));
            var result=FlatPatternCurve.Spline(degree,knots.ToImmutable(),poles.MoveToImmutable(),weights.MoveToImmutable());
            result.Validate();
            // The conversion is exact: the spline starts, passes and ends where the edge does.
            if(Gap(result.Start,from)>1e-6||Gap(result.End,to)>1e-6)throw NotExactBlank();
            var middle=At((first+last)/2);
            if(result.Points(.001).Min(p=>Gap(p,middle))>1e-3)throw NotExactBlank();
            return result;
        }
        catch(CadValidationException){throw;}
        catch(Exception error) when(error is not OperationCanceledException){throw NotExactBlank();}
    }
}
