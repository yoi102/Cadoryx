using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (part basics, 2026-12-09): helix and spiral curves, springs, face fillets and full rounds.
/// OCCT 8.1's evaluated helix and spiral curves (GeomEval_CircularHelixCurve, Geom2dEval_ArchimedeanSpiralCurve) cannot be written to a
/// BRep file and read back ("UNKNOWN CURVE TYPE"), so a helix is laid as a straight line in the parameters of an exact cylinder (a cone
/// with a taper) and a spiral as one on the plane seen as a surface of revolution of a radial line: the edge is that line on that surface,
/// exact, and its 3D curve is checked against the helix's own formula along its length.
/// </summary>
public sealed partial class OcctGeometryKernel
{
    private const double HelixTolerance=1e-7;

    /// <summary>The helix or spiral as one edge in one wire, in the coordinates of its part.</summary>
    internal static Shape HelixWire(HelixRecipe recipe,CancellationToken token)
    {
        recipe.Validate();token.ThrowIfCancellationRequested();
        double turned=Math.Tau*recipe.Revolutions,sign=recipe.LeftHanded?-1:1,v0,dv;
        using var origin=new global::OCCT.gp_Pnt(0,0,0);using var z=new global::OCCT.gp_Dir(0,0,1);using var x=new global::OCCT.gp_Dir(1,0,0);
        using var frame=new global::OCCT.gp_Ax3(origin,z,x);
        global::OCCT.Handle_Geom_Surface surface;
        if(recipe.Kind==HelixKind.Spiral)
        {
            // u turns about the axis, v runs out along the radial line: a straight (u, v) line is an Archimedean spiral.
            using var radial=new global::OCCT.gp_Ax1(origin,x);using var line=global::OCCT.Handle_Geom_Line.Create(radial);using var axis=new global::OCCT.gp_Ax1(origin,z);
            using var curve=line.AsGeom_Curve();using var revolution=global::OCCT.Handle_Geom_SurfaceOfRevolution.Create(curve,axis);
            surface=revolution.AsGeom_Surface();v0=recipe.Radius;dv=recipe.Pitch*recipe.Revolutions;
        }
        else if(recipe.TaperRadians==0)
        {
            using var cylinder=global::OCCT.Handle_Geom_CylindricalSurface.Create(frame,recipe.Radius);
            surface=cylinder.AsGeom_Surface();v0=0;dv=recipe.Height;
        }
        else
        {
            // On a cone v runs along its slant: the height rises by cos(taper) for each unit of v.
            using var cone=global::OCCT.Handle_Geom_ConicalSurface.Create(frame,recipe.TaperRadians,recipe.Radius);
            surface=cone.AsGeom_Surface();v0=0;dv=recipe.Height/Math.Cos(recipe.TaperRadians);
        }
        try
        {
            double du=sign*turned,length=double.Hypot(du,dv);
            using var start=new global::OCCT.gp_Pnt2d(recipe.StartAngleRadians,v0);using var slope=new global::OCCT.gp_Dir2d(du,dv);
            using var line2d=global::OCCT.Handle_Geom2d_Line.Create(start,slope);using var curve2d=line2d.AsGeom2d_Curve();
            using var made=new global::OCCT.BRepBuilderAPI_MakeEdge(curve2d,surface,0,length);
            if(!made.IsDone())throw CadMessage.Failure("Kernel.HelixNotBuilt","The helix could not be built on its exact surface.");
            using var edge=made.Edge();
            if(!global::OCCT.BRepLib.BuildCurve3d(edge,HelixTolerance))throw CadMessage.Failure("Kernel.HelixNotBuilt","The helix could not be built on its exact surface.");
            global::OCCT.BRepLib.SameParameter(edge,HelixTolerance);
            using var wireMaker=new global::OCCT.BRepBuilderAPI_MakeWire(edge);using var wire=wireMaker.Wire();
            var placed=AuthoringPlaced(new Shape(wire),recipe.Placement);
            try{RequireHelixPoints(placed,recipe,length);return placed;}
            catch{placed.Dispose();throw;}
        }
        finally{surface.Dispose();}
    }

    /// <summary>The edge's points along its length are the helix's own, to the kernel's tolerance: the curve is the one asked for.</summary>
    private static void RequireHelixPoints(Shape wire,HelixRecipe recipe,double length)
    {
        var edges=wire.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            if(edges.Length!=1)throw CadMessage.Failure("Kernel.HelixNotBuilt","The helix could not be built on its exact surface.");
            var curve=edges[0].GetEdgeCurveSnapshot();double size=Math.Max(1,Math.Max(recipe.EndRadius,recipe.Radius)+recipe.Height);
            for(int i=0;i<=128;i++)
            {
                double t=i/128.0;var actual=edges[0].EvaluateEdge(curve.FirstParameter+(curve.LastParameter-curve.FirstParameter)*t).Point;
                var expected=recipe.PointAt(t*Math.Tau*recipe.Revolutions);
                if((new Vector3d(actual.X,actual.Y,actual.Z)-expected).Length>1e-6*size)
                    throw CadMessage.Failure("Kernel.HelixDiffersFromDefinition","The helix built by the kernel differs from its definition.");
            }
            if(!NativeBrep.IsValid(wire,true,true))throw CadMessage.Failure("Kernel.HelixNotBuilt","The helix could not be built on its exact surface.");
        }
        finally{foreach(var edge in edges)edge.Dispose();}
    }

    private GeometryResult EvaluateHelix(HelixRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var wire=HelixWire(recipe,token);
        double length=wire.InspectProperties(MassPropertyKind.Length).Mass;
        using var stored=OcctGeometryBridge.StoreShape(wire,assets);
        if(stored.Geometry.Kind!=BodyKind.Wire)throw CadMessage.Failure("Kernel.HelixNotBuilt","The helix could not be built on its exact surface.");
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [new("HELIX.CURVE",FormattableString.Invariant($"{(recipe.Kind==HelixKind.Spiral?"Spiral":"Helix")} of {recipe.Revolutions:0.###} turns, pitch {recipe.Pitch:0.###} mm, length {length:0.###} mm.")),
             new("HISTORY.UNSUPPORTED","Helix topology history is not composed; reselect final topology explicitly.")]);
    }

    /// <summary>
    /// The spring: the profile carried along the helix with the axis as its fixed binormal, so it does not twist about the curve. A round
    /// wire sweeps a tube of area × length exactly; a sketch profile follows only a cylindrical helix, whose sweep is a screw motion of the
    /// profile and whose volume is then 2π·turns·area·|s·(axis × centroid)·n + (pitch/2π)·(axis·n)|; a result off that is refused.
    /// </summary>
    private GeometryResult EvaluateSpring(SpringRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();var helix=recipe.Helix;
        using var spine=HelixWire(helix,token);
        var edges=spine.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        Shape profile;double expected;
        var axis=helix.Placement.Rotation.Rotate(Vector3d.UnitZ).Normalized();
        try
        {
            var curve=edges[0].GetEdgeCurveSnapshot();var at=edges[0].EvaluateEdge(curve.FirstParameter);
            var start=new Vector3d(at.Point.X,at.Point.Y,at.Point.Z);var tangent=new Vector3d(at.Tangent.X,at.Tangent.Y,at.Tangent.Z).Normalized();
            if(edges[0].Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED)throw CadMessage.Failure("Kernel.HelixNotBuilt","The helix could not be built on its exact surface.");
            if(recipe.Profile is null)
            {
                double length=spine.InspectProperties(MassPropertyKind.Length).Mass,radius=recipe.WireDiameter/2;
                profile=CircleWire(start,tangent,radius);expected=Math.PI*radius*radius*length;
            }
            else
            {
                if(helix.Kind!=HelixKind.Helix||helix.TaperRadians!=0)
                    throw CadMessage.Failure("Kernel.SpringProfileNeedsCylinder","A sketch profile follows a helix without a taper only; a tapered helix or a spiral takes a round wire.");
                var normal=recipe.ProfilePlacement.Rotation.Rotate(Vector3d.UnitZ).Normalized();
                if(Math.Abs(normal.Dot(start-recipe.ProfilePlacement.Translation))>1e-6)
                    throw CadMessage.Failure("Kernel.SpringProfileOffHelixStart","The helix must start in the plane of the profile's sketch: place the helix or the sketch so they meet.");
                if(Math.Abs(normal.Dot(tangent))<1e-3)
                    throw CadMessage.Failure("Kernel.SpringProfileAlongHelix","The profile's sketch plane lies along the helix: draw the profile across it.");
                using var local=OcctSketchProfileGeometry.CreateFace(recipe.Profile,false);
                using var face=AuthoringPlaced(CopyAuthoringShape(local),recipe.ProfilePlacement);
                var area=face.InspectAreaProperties();var centroid=new Vector3d(area.CenterOfMass.X,area.CenterOfMass.Y,area.CenterOfMass.Z);
                // The screw motion about the axis: each radian turns by s and rises by pitch/2π.
                var arm=centroid-helix.Placement.Translation;double s=helix.LeftHanded?-1:1;
                expected=Math.Tau*helix.Revolutions*area.Mass*Math.Abs(s*axis.Cross(arm).Dot(normal)+helix.Pitch/Math.Tau*axis.Dot(normal));
                using var nativeFace=global::OCCT.TopoDSFunctions.Face(face);
                using var outerWire=global::OCCT.BRepTools.OuterWire(nativeFace);
                profile=new Shape(outerWire);
            }
        }
        finally{foreach(var edge in edges)edge.Dispose();}
        try
        {
            token.ThrowIfCancellationRequested();
            using var plan=GuidedSweepPlan.Create(spine,[new(profile)],new(){Frame=GuidedSweepFrame.FixedBinormal,FrameDirection=new(axis.X,axis.Y,axis.Z),
                SolidPolicy=SweepSolidPolicy.RequireSolid,Tolerance3d=1e-6,ToleranceBoundary=1e-6,ToleranceAngular=1e-6,MaximumSegments=256});
            using var built=plan.Build();
            Shape solid;
            try{solid=built.RequireShape().Clone();}
            catch(InvalidOperationException error){throw CadMessage.Failure("Kernel.SpringSweepFailed","The profile cannot be swept along the helix here: "+error.Message,error.Message);}
            using(solid)
            {
                token.ThrowIfCancellationRequested();
                if(solid.GetTopologySummary().UniqueCounts.SolidCount!=1||!solid.GetValidationReport(geometryChecks:true,exact:true).IsValid||!solid.GetSelfInterferenceReport().IsClear)
                    throw CadMessage.Failure("Kernel.SpringInvalidGeometry","The spring's turns run into each other or its solid is not valid: make the pitch larger or the profile smaller.");
                double volume=AuthoringMeasure(solid,MassPropertyKind.Volume);
                // The swept faces keep within the sweep's 1e-6 mm of the exact surface, so the volume may differ by up to their area times that
                // distance (ten times, for the B-spline's own wobble); a profile running into itself along the helix loses far more.
                double allowed=Math.Max(1e-6,AuthoringMeasure(solid,MassPropertyKind.Area)*1e-5);
                if(!(Math.Abs(volume-expected)<=allowed))
                    throw CadMessage.Failure("Kernel.SpringVolumeDiffers",FormattableString.Invariant($"The swept spring holds {volume:0.######} mm³ where its profile and helix give {expected:0.######} mm³: the profile overlaps itself along the helix."),volume,expected);
                using var stored=OcctGeometryBridge.StoreShape(solid,assets);
                if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.SpringInvalidGeometry","The spring's turns run into each other or its solid is not valid: make the pitch larger or the profile smaller.");
                return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                    [new("SPRING.SOLID",FormattableString.Invariant($"Spring of {helix.Revolutions:0.###} turns; volume {volume:0.###} mm³ checked against {expected:0.###} mm³.")),
                     new("HISTORY.UNSUPPORTED","Spring topology history is not composed; reselect final topology explicitly.")]);
            }
        }
        finally{profile.Dispose();}
    }

    /// <summary>The faces of a face fillet or full round, as native members of the exact source, by set.</summary>
    private static Shape[][] BlendFaceSets(Shape source,IReadOnlyList<Shape> members,TopologySnapshot map,params IReadOnlyList<ExactTopologySelection>[] sets)
    {
        ConfirmFaceFeatureMap(map,sets.SelectMany(s=>s));
        return sets.Select(set=>set.Select(face=>ExactFaceMember(source,members,face.FullTopologyIndex)).ToArray()).ToArray();
    }
    private static List<Shape> SharedEdges(IEnumerable<Shape> first,IEnumerable<Shape> second)
    {
        var shared=new List<Shape>();var others=second.SelectMany(f=>f.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)).ToArray();
        try
        {
            foreach(var face in first)
                foreach(var edge in face.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
                    if(others.Any(o=>o.IsSame(edge))&&!shared.Any(s=>s.IsSame(edge)))shared.Add(edge);else edge.Dispose();
        }
        finally{foreach(var other in others)other.Dispose();}
        return shared;
    }

    /// <summary>
    /// The face fillet: every edge a face of the first set shares with one of the second is rounded with the radius, by OCCT's exact
    /// rolling-ball fillet along those edges. Faces apart are refused: OCCT blends them only by an approximated walking surface.
    /// </summary>
    private GeometryResult EvaluateFaceFillet(FaceFilletRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var solid=CopyOffsetSolid(source,token);using var map=TopologySnapshot.Create(source);
        var members=source.GetFaces();
        try
        {
            var sets=BlendFaceSets(source,members,map,recipe.FirstFaces,recipe.SecondFaces);
            var edges=SharedEdges(sets[0],sets[1]);
            try
            {
                if(edges.Count==0)throw CadMessage.Failure("Kernel.FaceFilletSetsApart","The two sets of faces share no edge. OCCT rounds faces exactly only where they meet; faces apart would need a blend that it can only approximate.");
                using var fillet=new global::OCCT.BRepFilletAPI_MakeFillet(source,global::OCCT.ChFi3d_FilletShape.ChFi3d_Rational);
                foreach(var edge in edges){using var native=global::OCCT.TopoDSFunctions.Edge(edge);fillet.Add(recipe.Radius,native);}
                token.ThrowIfCancellationRequested();
                try{fillet.Build();}catch(Exception error) when(error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.SEHException){}
                if(!fillet.IsDone())throw CadMessage.Failure("Kernel.FaceFilletFailed",FormattableString.Invariant($"The faces cannot be rounded with a radius of {recipe.Radius:0.###} mm here: try a smaller radius."),recipe.Radius);
                using var raw=fillet.Shape();
                return FinishBlend(source,raw,recipe.Source,assets,token,new("FACE.FILLET",FormattableString.Invariant($"Rounded {edges.Count} edges between {recipe.FirstFaces.Length} and {recipe.SecondFaces.Length} faces with R {recipe.Radius:0.###} mm.")),null);
            }
            finally{foreach(var edge in edges)edge.Dispose();}
        }
        finally{foreach(var member in members)member?.Dispose();}
    }

    private static GeometryResult FinishBlend(Shape source,Shape raw,GeometryAssetRef input,IAssetStore assets,CancellationToken token,CadDiagnostic made,double? removed)
    {
        token.ThrowIfCancellationRequested();
        using var unified=NativeHistoryOperations.Unify(raw,true,true,out var step);step.Dispose();
        using var valid=CopyOffsetSolid(unified,token);
        double before=AuthoringMeasure(source,MassPropertyKind.Volume),after=AuthoringMeasure(valid,MassPropertyKind.Volume);
        if(removed is {} expected&&!(Math.Abs(before-after-expected)<=Math.Max(1e-6,before*1e-7)))
            throw CadMessage.Failure("Kernel.FullRoundVolumeDiffers",FormattableString.Invariant($"The full round removed {before-after:0.######} mm³ where the rib's width and length give {expected:0.######} mm³: the side faces do not reach down by the radius along the whole rib."),before-after,expected);
        if(Math.Abs(before-after)<=Math.Max(1e-9,before*1e-12))throw CadMessage.Failure("Kernel.FaceFilletNoChange","The fillet did not change the body.");
        using var stored=OcctGeometryBridge.StoreShape(valid,assets);
        if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.FaceFilletNotOneSolid","The fillet did not leave one solid.");
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [made,new("HISTORY.UNSUPPORTED","Face fillet topology history is not composed; reselect final topology explicitly.")]);
    }

    private static (Vector3d Point,Vector3d Normal) PlanarFace(Shape face)
    {
        var surface=face.GetFaceSurfaceSnapshot();
        if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            throw CadMessage.Failure("Kernel.FullRoundNeedsFlatFaces","A full round is made here only between two parallel flat side faces across a flat rectangular centre face; other shapes have no exact full round.");
        var at=face.EvaluateFace((surface.FirstUParameter+surface.LastUParameter)/2,(surface.FirstVParameter+surface.LastVParameter)/2);
        return (new(at.Point.X,at.Point.Y,at.Point.Z),new Vector3d(at.Normal.X,at.Normal.Y,at.Normal.Z).Normalized());
    }

    /// <summary>
    /// The full round where it is exact: one flat side face each side, parallel and facing away from each other, and one flat rectangular
    /// centre face square to them meeting both along its long edges. The round is the half cylinder of half the width tangent to both sides
    /// and to the centre face's plane; the corners it leaves out are cut away along the centre face's length, and the volume they hold
    /// (2·r²·(1 − π/4)·length) must be what the body loses.
    /// </summary>
    private GeometryResult EvaluateFullRound(FullRoundFilletRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var solid=CopyOffsetSolid(source,token);using var map=TopologySnapshot.Create(source);
        var members=source.GetFaces();
        try
        {
            if(recipe.FirstSide.Length!=1||recipe.Centre.Length!=1||recipe.SecondSide.Length!=1)
                throw CadMessage.Failure("Kernel.FullRoundOneFaceEach","A full round is made here from one side face, one centre face and one other side face.");
            var sets=BlendFaceSets(source,members,map,recipe.FirstSide,recipe.Centre,recipe.SecondSide);
            var (p1,n1)=PlanarFace(sets[0][0]);var (pc,nc)=PlanarFace(sets[1][0]);var (p2,n2)=PlanarFace(sets[2][0]);
            double width=(p1-p2).Dot(n1);
            if((n1+n2).Length>1e-9||Math.Abs(nc.Dot(n1))>1e-9||width<=1e-6)
                throw CadMessage.Failure("Kernel.FullRoundSidesNotParallel","The side faces must be flat, parallel and face away from each other, with the centre face square to them between them.");
            using(var first=SharedEdges(sets[1],sets[0]).AsDisposable())using(var second=SharedEdges(sets[1],sets[2]).AsDisposable())
                if(first.Items.Count==0||second.Items.Count==0)throw CadMessage.Failure("Kernel.FullRoundCentreNotBetween","The centre face must meet both side faces along its edges.");
            var direction=nc.Cross(n1).Normalized();double radius=width/2;
            // The centre face is a rectangle: its corners lie on the two side planes and at two places along the rib.
            double low,high;
            using(var corners=sets[1][0].GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX).AsDisposable())
            using(var centreEdges=sets[1][0].GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE).AsDisposable())
            {
                var points=Distinct(corners.Items.Select(VertexPoint));
                var along=points.Select(p=>p.Dot(direction)).ToArray();low=along.Min();high=along.Max();
                bool rectangle=points.Length==4&&centreEdges.Items.Count==4&&centreEdges.Items.All(e=>e.GetEdgeCurveSnapshot().CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Line)&&
                    points.All(p=>Math.Abs((p-pc).Dot(nc))<=1e-7&&(Math.Abs((p-p1).Dot(n1))<=1e-7||Math.Abs((p-p2).Dot(n1))<=1e-7))&&
                    along.All(a=>Math.Abs(a-low)<=1e-7||Math.Abs(a-high)<=1e-7)&&high-low>1e-6;
                if(!rectangle)throw CadMessage.Failure("Kernel.FullRoundCentreNotRectangle","The centre face must be a flat rectangle square to the sides, so the round runs straight along it.");
            }
            double length=high-low;
            // The tool: a box across the rib from side to side, from the round's axis up past the centre face, less the round's cylinder. In
            // the box's frame X runs across the rib from the first side (-n1), Y = Z × X up out of the centre face (nc) and Z along the rib.
            double a1=p1.Dot(n1),a2=p2.Dot(n1),level=pc.Dot(nc);
            var axisAt=n1*((a1+a2)/2)+nc*(level-radius)+direction*low;var corner0=n1*a1+nc*(level-radius)+direction*low;
            var across=n1*-1;
            if((direction.Cross(across)-nc).Length>1e-9)throw CadMessage.Failure("Kernel.FullRoundSidesNotParallel","The side faces must be flat, parallel and face away from each other, with the centre face square to them between them.");
            using var boxFrameOrigin=new global::OCCT.gp_Pnt(corner0.X,corner0.Y,corner0.Z);
            using var boxZ=new global::OCCT.gp_Dir(direction.X,direction.Y,direction.Z);using var boxX=new global::OCCT.gp_Dir(across.X,across.Y,across.Z);
            using var boxFrame=new global::OCCT.gp_Ax2(boxFrameOrigin,boxZ,boxX);
            using var boxMaker=new global::OCCT.BRepPrimAPI_MakeBox(boxFrame,width,2*radius,length);using var box=boxMaker.Shape();
            using var cylinderOrigin=new global::OCCT.gp_Pnt(axisAt.X,axisAt.Y,axisAt.Z);using var cylinderFrame=new global::OCCT.gp_Ax2(cylinderOrigin,boxZ,boxX);
            using var cylinderMaker=new global::OCCT.BRepPrimAPI_MakeCylinder(cylinderFrame,radius,length);using var cylinder=cylinderMaker.Shape();
            using var tool=box.Cut(cylinder);
            token.ThrowIfCancellationRequested();
            using var raw=source.Cut(tool);
            double removed=2*radius*radius*(1-Math.PI/4)*length;
            return FinishBlend(source,raw,recipe.Source,assets,token,new("FACE.FULL_ROUND",FormattableString.Invariant($"Full round of R {radius:0.###} mm over {length:0.###} mm.")),removed);
        }
        finally{foreach(var member in members)member?.Dispose();}
    }
    // The explorer meets each corner once per edge.
    private static Vector3d[] Distinct(IEnumerable<Vector3d> points)
    {
        var kept=new List<Vector3d>();foreach(var p in points)if(!kept.Any(k=>(k-p).Length<=1e-7))kept.Add(p);return kept.ToArray();
    }
    private static Vector3d VertexPoint(Shape vertex)
    {
        using var native=global::OCCT.TopoDSFunctions.Vertex(vertex);using var p=global::OCCT.BRep_Tool.Pnt(native);return new(p.X(),p.Y(),p.Z());
    }
}

/// <summary>A list of native shapes disposed together.</summary>
internal sealed class DisposableShapes(IReadOnlyList<Shape> items):IDisposable
{
    public IReadOnlyList<Shape> Items=>items;
    public void Dispose(){foreach(var item in items)item?.Dispose();}
}
internal static class DisposableShapesExtensions
{
    public static DisposableShapes AsDisposable(this IReadOnlyList<Shape> items)=>new(items);
    public static DisposableShapes AsDisposable(this Shape[] items)=>new(items);
}
