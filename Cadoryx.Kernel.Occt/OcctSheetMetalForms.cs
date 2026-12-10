using System.Collections.Immutable;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Forming tools on sheet metal (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5). The face is found again on every evaluation
/// as the planar face of the source in the recipe's plane, facing the same way, that holds every point; the sheet thickness T is measured
/// there, from the face to the antiparallel face opposite it. Each instance's footprint is cut through the sheet and replaced by the formed
/// material (<see cref="SheetMetalForms"/>: lines and arcs revolved about the instance's axis or extruded, so every face is a plane,
/// cylinder, cone, torus or sphere); the result is proved by its volume: the cut takes exactly footprint × T, each formed solid has the
/// volume its section gives (Pappus, or area × length), and the joined body holds the sum, so nothing overlaps. A flat pattern of a body
/// with forms takes the forms out again, newest first (each footprint's material away, the flat sheet put back with the hole pierced
/// before an extruded hole is formed), unfolds the plain sheet and lays each form's outline, centre and cuts down where the walk lays the
/// face its centre is on. No topology history is composed (HISTORY.UNSUPPORTED).
/// </summary>
public sealed partial class OcctGeometryKernel : ISheetMetalFormFaceReader
{
    private const double FormPlaneTolerance=1e-6;

    public Task<SheetMetalFormFace> ReadFormFaceAsync(GeometryAssetRef geometry,int fullTopologyIndex,string fingerprint,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();geometry.Validate();
        using var shape=OcctGeometryBridge.ReadShape(geometry,assets);using var map=TopologySnapshot.Create(shape);
        if(map.Fingerprint!=fingerprint||fullTopologyIndex<0||fullTopologyIndex>=map.Topology.Count||
            map.Topology[fullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
            throw CadMessage.Failure("Kernel.SheetMetalFormPickedFaceChanged","The picked face changed; pick it again.");
        if(Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
            throw CadMessage.Failure("Kernel.SheetMetalFormNeedsOneSolid","A forming tool is placed on one solid sheet-metal body.");
        using var face=map.CopySubshape(map.Topology[fullTopologyIndex].Selection);
        var plane=FormPlaneOf(face)??throw CadMessage.Failure("Kernel.SheetMetalFormFaceNotPlanar","Pick a planar face of a sheet-metal body.");
        double t=FormThickness(shape,face,plane.Point,plane.Normal,token)??
            throw CadMessage.Failure("Kernel.SheetMetalFormNoThickness","No face of the sheet lies opposite the picked face, so the sheet has no thickness there.");
        return new SheetMetalFormFace(FormFrame(plane.Point,plane.Normal),t);
    },token);

    public Task<bool> HasFormFaceAsync(SheetMetalFormRecipe recipe,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();recipe.Validate();
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        using var toLocal=OcctGeometryBridge.ToNative(recipe.Plane.Inverse());using var local=source.Transformed(toLocal);
        using var face=FindFormFace(local,recipe.Points,token);
        return face is not null;
    },token);

    /// <summary>The frame of a form's face: its origin where the body's origin projects onto the plane, Z the outward normal, X the
    /// body's X laid onto the plane (its Y when X is within about 26° of the normal).</summary>
    internal static RigidTransform3d FormFrame(Vector3d point,Vector3d normal)
    {
        var n=normal.Normalized();var origin=n*point.Dot(n);
        var x=new Vector3d(1,0,0)-n*n.X;if(x.Length<.9)x=new Vector3d(0,1,0)-n*n.Y;x=x.Normalized();
        var turn=NormalRotation(n);var turned=turn.Rotate(new Vector3d(1,0,0));
        double angle=Math.Atan2(turned.Cross(x).Dot(n),turned.Dot(x));
        return new RigidTransform3d(origin,Quaterniond.FromAxisAngle(n,angle)*turn);
    }

    private static (Vector3d Point,Vector3d Normal)? FormPlaneOf(Shape face)
    {
        var surface=face.GetFaceSurfaceSnapshot();
        if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return null;
        var at=face.EvaluateFace((surface.FirstUParameter+surface.LastUParameter)/2,(surface.FirstVParameter+surface.LastVParameter)/2);
        return (V(at.Point),V(at.Normal).Normalized());
    }

    private static double ShapeDistance(Shape a,Shape b)
    {
        using var query=new global::OCCT.BRepExtrema_DistShapeShape(a,b);
        return query.IsDone()&&query.NbSolution()>0?query.Value():double.PositiveInfinity;
    }
    private static double PointDistance(Shape shape,Vector3d point)
    {
        using var at=new global::OCCT.gp_Pnt(point.X,point.Y,point.Z);using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(at);using var vertex=maker.Shape();
        return ShapeDistance(vertex,shape);
    }

    /// <summary>The sheet thickness at a planar face: the distance to the nearest antiparallel planar face behind it that faces it.</summary>
    private static double? FormThickness(Shape body,Shape face,Vector3d point,Vector3d normal,CancellationToken token)
    {
        var faces=body.GetFaces();
        try
        {
            double? best=null;
            foreach(var other in faces)
            {
                token.ThrowIfCancellationRequested();
                if(FormPlaneOf(other) is not {} plane||plane.Normal.Dot(normal)>-1+1e-9)continue;
                double d=(point-plane.Point).Dot(normal);
                if(d<=1e-6||best is {} b&&d>=b)continue;
                if(Math.Abs(ShapeDistance(face,other)-d)<=1e-6*Math.Max(1,d))best=d;
            }
            return best;
        }
        finally{foreach(var f in faces)f.Dispose();}
    }

    /// <summary>The planar face of <paramref name="local"/> (in the form's plane frame) at z = 0 facing +z that holds every point, or null.</summary>
    private static Shape? FindFormFace(Shape local,IReadOnlyList<Point2d> points,CancellationToken token)
    {
        var faces=local.GetFaces();
        try
        {
            foreach(var face in faces)
            {
                token.ThrowIfCancellationRequested();
                if(FormPlaneOf(face) is not {} plane||plane.Normal.Z<1-1e-9||Math.Abs(plane.Point.Z)>FormPlaneTolerance)continue;
                if(points.All(p=>PointDistance(face,new(p.X,p.Y,0))<=FormPlaneTolerance))return face.Clone();
            }
            return null;
        }
        finally{foreach(var f in faces)f.Dispose();}
    }

    private GeometryResult EvaluateSheetMetalForm(SheetMetalFormRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        if(Count(source,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
            throw CadMessage.Failure("Kernel.SheetMetalFormNeedsOneSolid","A forming tool is placed on one solid sheet-metal body.");
        // Built and measured in the face's own frame: the face at z = 0 facing +z, the sheet below it.
        using var toLocal=OcctGeometryBridge.ToNative(recipe.Plane.Inverse());using var local=source.Transformed(toLocal);
        using var face=FindFormFace(local,recipe.Points,token)??throw FormFaceMissing();
        double t=FormThickness(local,face,Vector3d.Zero,Vector3d.UnitZ,token)??
            throw CadMessage.Failure("Kernel.SheetMetalFormNoThickness","No face of the sheet lies opposite the picked face, so the sheet has no thickness there.");
        var shape=SheetMetalForms.Shape(recipe,t);
        var frames=recipe.Points.Select(p=>InstanceFrame(recipe,p)).ToArray();
        CheckFormClearance(local,face,recipe,shape,frames,token);
        int n=frames.Length;double before=local.InspectVolumeProperties().Mass;
        var cut=CutFootprints(local,shape,frames,0,t,token);
        try
        {
            double afterCut=cut.InspectVolumeProperties().Mass,expectedCut=before-n*shape.FootprintArea*t;
            if(Math.Abs(afterCut-expectedCut)>Math.Max(1e-6,before*1e-6))
                throw CadMessage.Failure("Kernel.SheetMetalFormSheetNotUniform",$"The sheet under the form is not a flat sheet {t:0.###} mm thick (volume {afterCut:0.###} vs {expectedCut:0.###} mm³); move the form.",t,afterCut,expectedCut);
            using var form=FormSolid(shape,token);
            var result=cut.Clone();
            try
            {
                foreach(var frame in frames)
                {
                    token.ThrowIfCancellationRequested();
                    using var placed=Placed(form,frame);var fused=result.Fuse(placed);result.Dispose();result=fused;
                }
                using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(result,true,true))
                {
                    unify.Build();var unified=unify.Shape();
                    if(!unified.IsNull()){result.Dispose();result=unified;}else unified.Dispose();
                }
                double actual=result.InspectVolumeProperties().Mass,expected=afterCut+n*shape.Volume;
                if(Math.Abs(actual-expected)>Math.Max(1e-6,expected*1e-6))
                    throw CadMessage.Failure("Kernel.SheetMetalFormCollides",$"The form runs into other material of the body (volume {actual:0.###} vs {expected:0.###} mm³); move it or make it smaller.",actual,expected);
                if(Count(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1||!result.GetValidationReport(geometryChecks:true,exact:true).IsValid)
                    throw CadMessage.Failure("Kernel.SheetMetalFormInvalidSolid","The formed body is not one valid solid.");
                using var back=OcctGeometryBridge.ToNative(recipe.Plane);using var placedResult=result.Transformed(back);
                using var stored=OcctGeometryBridge.StoreShape(placedResult,assets);
                return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                    [new("SHEETMETAL.FORMS",$"{n} {recipe.Tool} form{(n==1?"":"s")} on a {t:0.###} mm sheet: footprint {shape.FootprintArea:0.###} mm², formed material {shape.Volume:0.###} mm³ each."),
                     new("HISTORY.UNSUPPORTED","Forming tool topology history is not composed; reselect final topology explicitly.")]);
            }
            finally{result.Dispose();}
        }
        finally{cut.Dispose();}
    }

    private static CadValidationException FormFaceMissing()=>CadMessage.Failure("Kernel.SheetMetalFormFaceMissing",
        "The planar face the form is placed on is not there, or not every point of the form is on it; pick the face and the points again.");

    /// <summary>An instance's frame within the face's frame: at its point, turned by the recipe's angle.</summary>
    private static RigidTransform3d InstanceFrame(SheetMetalFormRecipe recipe,Point2d point)=>
        RigidTransform3d.Translate(point.X,point.Y,0)*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,recipe.AngleRadians));

    /// <summary>The footprint (grown by <paramref name="grow"/>) as a face at z = 0 of the instance frame.</summary>
    private static Shape FootprintFace(FormShape shape,double grow,double radius=-1)
    {
        if(shape.Round||radius>=0)
        {
            double r=radius>=0?radius:shape.HalfX+grow;
            using var center=new global::OCCT.gp_Pnt(0,0,0);using var axis=new global::OCCT.gp_Dir(0,0,1);using var start=new global::OCCT.gp_Dir(1,0,0);
            using var frame=new global::OCCT.gp_Ax2(center,axis,start);using var circle=new global::OCCT.gp_Circ(frame,r);
            using var edgeMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(circle,0,Math.Tau);using var edgeShape=edgeMaker.Edge();
            using var edge=global::OCCT.TopoDSFunctions.Edge(edgeShape);
            using var wireMaker=new global::OCCT.BRepBuilderAPI_MakeWire();wireMaker.Add(edge);using var wire=wireMaker.Wire();
            using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);return faceMaker.Face();
        }
        double x=shape.HalfX+grow,y=shape.HalfY+grow;
        return Quad([new(-x,-y,0),new(x,-y,0),new(x,y,0),new(-x,y,0)]);
    }

    private static Shape PrismOf(Shape face,double bottom,double top)
    {
        using var vector=new global::OCCT.gp_Vec(0,0,top-bottom);using var prism=new global::OCCT.BRepPrimAPI_MakePrism(face,vector,false,true);using var swept=prism.Shape();
        using var made=Elementary(swept);
        return Placed(made,RigidTransform3d.Translate(0,0,bottom));
    }

    /// <summary>The shape with each swept surface whose curve is a line or circle made the plane, cylinder, cone, sphere or torus it is:
    /// this OCCT build leaves a circle extruded along its axis a surface of linear extrusion.</summary>
    private static Shape Elementary(Shape shape)
    {
        var converted=global::OCCT.ShapeCustom.SweptToElementary(shape);
        if(converted.IsNull()){converted.Dispose();return shape.Clone();}
        return converted;
    }

    /// <summary><paramref name="body"/> with each instance's footprint (grown by <paramref name="grow"/>) cut from z = <paramref name="bottom"/> to <paramref name="top"/>.</summary>
    private static Shape CutFootprints(Shape body,FormShape shape,IReadOnlyList<RigidTransform3d> frames,double grow,double t,CancellationToken token,double? bottom=null,double? top=null)
    {
        using var footprint=FootprintFace(shape,grow);using var prism=PrismOf(footprint,bottom??-t,top??0);
        var result=body.Clone();
        try
        {
            foreach(var frame in frames)
            {
                token.ThrowIfCancellationRequested();
                using var placed=Placed(prism,frame);var next=result.Cut(placed);result.Dispose();result=next;
            }
            return result;
        }
        catch{result.Dispose();throw;}
    }

    /// <summary>One instance's formed material in its own frame: its pieces joined and proved by their exact volume.</summary>
    private static Shape FormSolid(FormShape shape,CancellationToken token)
    {
        Shape? result=null;
        try
        {
            foreach(var piece in shape.Pieces)
            {
                token.ThrowIfCancellationRequested();
                var solid=FormPiece(piece);
                if(result is null){result=solid;continue;}
                using(solid){var fused=result.Fuse(solid);result.Dispose();result=fused;}
            }
            if(result is null)throw CadMessage.Failure("Kernel.SheetMetalFormInvalidSolid","The formed body is not one valid solid.");
            using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(result,true,true))
            {
                unify.Build();var unified=unify.Shape();
                if(!unified.IsNull()){result.Dispose();result=unified;}else unified.Dispose();
            }
            double actual=result.InspectVolumeProperties().Mass,expected=shape.Volume;
            if(Count(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1||Math.Abs(actual-expected)>Math.Max(1e-6,expected*1e-6))
                throw CadMessage.Failure("Kernel.SheetMetalFormBuildFailed",$"The form could not be built exactly (volume {actual:0.###} vs {expected:0.###} mm³).",actual,expected);
            return result;
        }
        catch{result?.Dispose();throw;}
    }

    /// <summary>A closed section revolved a whole turn about z or extruded along x or y, as <see cref="FormPiece"/> says.</summary>
    private static Shape FormPiece(FormPiece piece)
    {
        Vector3d At(Point2d p)=>piece.Kind switch{FormPieceKind.AlongX=>new(piece.From,p.X,p.Y),FormPieceKind.AlongY=>new(p.X,piece.From,p.Y),_=>new(p.X,0,p.Y)};
        // Counter-clockwise in (u, z) turns u toward z: about +x when u runs along y, about −y when u runs along x.
        var axis=piece.Kind==FormPieceKind.AlongX?new Vector3d(1,0,0):new Vector3d(0,-1,0);
        var edges=new List<Shape>();
        try
        {
            foreach(var s in piece.Loop)
            {
                if(double.Hypot(s.End.X-s.Start.X,s.End.Y-s.Start.Y)<=1e-9)continue;
                edges.Add(s.IsArc?ArcEdge(At(s.Center!.Value),s.Ccw?axis:axis*-1,At(s.Start),At(s.End),s.Radius):LineEdge(At(s.Start),At(s.End)));
            }
            using var wireMaker=new global::OCCT.BRepBuilderAPI_MakeWire();
            foreach(var edge in edges)
            {
                using var native=global::OCCT.TopoDSFunctions.Edge(edge);wireMaker.Add(native);
                if(!wireMaker.IsDone())throw CadMessage.Failure("Kernel.SheetMetalFormInvalidSolid","The formed body is not one valid solid.");
            }
            using var wire=wireMaker.Wire();using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
            if(!faceMaker.IsDone())throw CadMessage.Failure("Kernel.SheetMetalFormInvalidSolid","The formed body is not one valid solid.");
            using var face=faceMaker.Face();
            Shape Sweep(Shape section)
            {
                if(piece.Kind==FormPieceKind.Revolved)
                {
                    using var origin=new global::OCCT.gp_Pnt(0,0,0);using var direction=new global::OCCT.gp_Dir(0,0,1);using var line=new global::OCCT.gp_Ax1(origin,direction);
                    using var revol=new global::OCCT.BRepPrimAPI_MakeRevol(section,line,Math.Tau);return revol.Shape();
                }
                double length=piece.To-piece.From;
                using var vector=piece.Kind==FormPieceKind.AlongX?new global::OCCT.gp_Vec(length,0,0):new global::OCCT.gp_Vec(0,length,0);
                using var prism=new global::OCCT.BRepPrimAPI_MakePrism(section,vector,false,true);using var swept=prism.Shape();return Elementary(swept);
            }
            var solid=Sweep(face);
            // A section whose face came out facing the other way sweeps into a solid inside out: sweep the face turned over instead.
            if(solid.InspectVolumeProperties().Mass<0){solid.Dispose();using var turned=face.Reversed();solid=Sweep(turned);}
            return solid;
        }
        finally{foreach(var e in edges)e.Dispose();}
    }

    /// <summary>
    /// Refuses an instance closer than the form's clearance (<see cref="SheetMetalForms.ClearanceOf"/>) to another instance or to the
    /// face's boundary, saying whether that is its outline, a bend (an outer edge a cylindrical or conical face meets) or a hole.
    /// </summary>
    private static void CheckFormClearance(Shape local,Shape face,SheetMetalFormRecipe recipe,FormShape shape,RigidTransform3d[] frames,CancellationToken token)
    {
        double clearance=shape.Clearance;
        for(int i=0;i<frames.Length;i++)
            for(int j=i+1;j<frames.Length;j++)
            {
                var d=frames[j].Translation-frames[i].Translation;double gap;
                if(shape.Round)gap=d.Length-2*shape.HalfX;
                else
                {
                    double c=Math.Cos(recipe.AngleRadians),s=Math.Sin(recipe.AngleRadians);
                    double along=Math.Abs(d.X*c+d.Y*s)-2*shape.HalfX,across=Math.Abs(-d.X*s+d.Y*c)-2*shape.HalfY;
                    gap=along<0&&across<0?Math.Max(along,across):double.Hypot(Math.Max(0,along),Math.Max(0,across));
                }
                if(gap<clearance-1e-9)
                    throw CadMessage.Failure("Kernel.SheetMetalFormNearInstance",
                        $"Instances {i+1} and {j+1} of the form are {Math.Max(0,gap):0.###} mm apart; keep them at least {clearance:0.###} mm apart (twice the thickness and a tenth of their size).",
                        i+1,j+1,Math.Max(0,gap),clearance);
            }
        using var adjacency=local.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        using var native=global::OCCT.TopoDSFunctions.Face(face);using var outer=global::OCCT.BRepTools.OuterWire(native);
        var outerEdges=outer.IsNull()?[]:outer.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        var edges=face.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            using var footprint=FootprintFace(shape,0);
            for(int i=0;i<frames.Length;i++)
            {
                using var placed=Placed(footprint,frames[i]);
                double nearest=double.PositiveInfinity;Shape? closest=null;
                foreach(var edge in edges)
                {
                    token.ThrowIfCancellationRequested();
                    double d=ShapeDistance(placed,edge);
                    if(d<nearest){nearest=d;closest=edge;}
                }
                if(closest is null||nearest>=clearance-1e-9)continue;
                object[] arguments=[i+1,nearest,clearance];
                if(!outerEdges.Any(e=>e.IsSame(closest)))
                    throw CadMessage.Failure("Kernel.SheetMetalFormNearHole",
                        $"Instance {i+1} of the form is {nearest:0.###} mm from a hole or cutout in the face; keep it at least {clearance:0.###} mm away (twice the thickness and a tenth of its size).",arguments);
                bool bend=false;
                for(int e=0;e<adjacency.Items.Count&&!bend;e++)
                {
                    if(!adjacency.Items[e].IsSame(closest))continue;
                    foreach(int f in adjacency.GetAncestorIndices(e).Span)
                    {
                        var neighbour=adjacency.Ancestors[f];if(neighbour.IsSame(face))continue;
                        var type=neighbour.GetFaceSurfaceSnapshot().SurfaceType;
                        bend|=type is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone;
                    }
                }
                if(bend)throw CadMessage.Failure("Kernel.SheetMetalFormNearBend",
                    $"Instance {i+1} of the form is {nearest:0.###} mm from a bend; keep it at least {clearance:0.###} mm away (twice the thickness and a tenth of its size).",arguments);
                throw CadMessage.Failure("Kernel.SheetMetalFormNearOutline",
                    $"Instance {i+1} of the form is {nearest:0.###} mm from the edge of the face; keep it at least {clearance:0.###} mm away (twice the thickness and a tenth of its size).",arguments);
            }
        }
        finally{foreach(var e in edges)e.Dispose();foreach(var e in outerEdges)e.Dispose();}
    }

    /// <summary>The forming tools along the history of <paramref name="body"/>'s sheet-metal features, newest first, with their names.</summary>
    internal static IReadOnlyList<(SheetMetalFormRecipe Recipe,string Name)> FormsOf(DocumentSnapshot document,BodyId body)
    {
        var forms=new List<(SheetMetalFormRecipe,string)>();
        var producer=document.Bodies.TryGetValue(body,out var value)?value.Producer:null;
        for(int guard=0;guard<100000&&producer is {} id&&document.Features.TryGetValue(id,out var feature)&&feature.Recipe is ISheetMetalFeatureRecipe;guard++)
        {
            if(feature.Recipe is SheetMetalFormRecipe form)forms.Add((form,feature.Name));
            producer=feature.Inputs.Length>0?feature.Inputs[0]:null;
        }
        return forms;
    }

    /// <summary>The sheet thickness of a sheet-metal body, measured from its largest planar face as the unfold walk measures it.</summary>
    private static double SheetThickness(Shape body,CancellationToken token)
    {
        var faces=body.GetFaces();
        try
        {
            var largest=faces.Select(f=>(Face:f,Plane:FormPlaneOf(f))).Where(f=>f.Plane is not null).MaxBy(f=>FaceArea(f.Face));
            if(largest.Plane is not {} plane)throw CadMessage.Failure("Kernel.UnfoldNoOppositeFace","No face lies opposite the fixed face, so the body has no sheet thickness.");
            return FormThickness(body,largest.Face,plane.Point,plane.Normal,token)??
                throw CadMessage.Failure("Kernel.UnfoldNoOppositeFace","No face lies opposite the fixed face, so the body has no sheet thickness.");
        }
        finally{foreach(var f in faces)f.Dispose();}
    }

    /// <summary>
    /// The blank of a sheet-metal body with forms: the forms are taken out again, newest first, the body unfolded as a plain sheet, and
    /// each form laid down where the walk lays the face its centre is on. Each form must still be where it was placed: a later feature
    /// that moved or changed its face is refused with the form's name.
    /// </summary>
    private static SheetMetalFlatPattern DevelopFormed(GeometryAssetRef geometry,double kFactor,IReadOnlyList<(SheetMetalFormRecipe Recipe,string Name)> forms,
        IAssetStore assets,CancellationToken token)
    {
        using var body=OcctGeometryBridge.ReadShape(geometry,assets);
        double t=SheetThickness(body,token);
        var placed=new List<(FormShape Shape,RigidTransform3d Frame)>();
        var current=body.Clone();
        try
        {
            foreach(var (recipe,name) in forms)
            {
                token.ThrowIfCancellationRequested();
                var shape=SheetMetalForms.Shape(recipe,t);
                CadValidationException Moved()=>CadMessage.Failure("Kernel.FlatPatternFormMoved",
                    $"The form \"{name}\" is not where it was placed: a later feature moved or changed the face it is on, so the flat pattern cannot be made.",name);
                // In the form's plane frame: each instance's material within its footprint grown by T/2 is taken away, and the flat
                // sheet put back there, with the hole an extruded hole is pierced with before forming.
                using var toLocal=OcctGeometryBridge.ToNative(recipe.Plane.Inverse());using var local=current.Transformed(toLocal);
                var frames=recipe.Points.Select(p=>InstanceFrame(recipe,p)).ToArray();
                double grow=t/2,n=frames.Length,before=local.InspectVolumeProperties().Mass;
                bool down=recipe.Direction==SheetMetalBendDirection.Down;
                double grownArea=shape.Round?Math.PI*(shape.HalfX+grow)*(shape.HalfX+grow):4*(shape.HalfX+grow)*(shape.HalfY+grow);
                using var emptied=CutFootprints(local,shape,frames,grow,t,token,down?-recipe.Height-2*t:-1.5*t,down?t/2:recipe.Height+t/2);
                double removed=before-emptied.InspectVolumeProperties().Mass,expectedRemoved=n*(shape.Volume+(grownArea-shape.FootprintArea)*t);
                if(Math.Abs(removed-expectedRemoved)>Math.Max(1e-6,before*1e-6))throw Moved();
                using var grown=FootprintFace(shape,grow);using var sheet=PrismOf(grown,-t,0);
                Shape? pierce=null;
                if(shape.PierceRadius>0){using var disk=FootprintFace(shape,0,shape.PierceRadius);pierce=PrismOf(disk,-2*t,t);}
                using var patch=pierce is null?sheet.Clone():sheet.Cut(pierce);
                pierce?.Dispose();
                var restored=emptied.Clone();
                try
                {
                    foreach(var frame in frames)
                    {
                        using var at=Placed(patch,frame);var fused=restored.Fuse(at);restored.Dispose();restored=fused;
                    }
                    using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(restored,true,true))
                    {
                        unify.Build();var unified=unify.Shape();
                        if(!unified.IsNull()){restored.Dispose();restored=unified;}else unified.Dispose();
                    }
                    double expected=before-removed+n*(grownArea-Math.PI*shape.PierceRadius*shape.PierceRadius)*t;
                    if(Math.Abs(restored.InspectVolumeProperties().Mass-expected)>Math.Max(1e-6,before*1e-6)||Count(restored,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw Moved();
                    using var back=OcctGeometryBridge.ToNative(recipe.Plane);
                    current.Dispose();current=restored.Transformed(back);
                }
                finally{restored.Dispose();}
                // Listed oldest first, as the model tree lists the forms.
                placed.InsertRange(0,frames.Select(f=>(shape,recipe.Plane*f)));
            }
            // Each form is found by a point of its footprint on the sheet: its centre, or for an extruded hole the middle of the ring
            // between the pierced hole and the footprint's edge, the centre being in the hole.
            var development=new UnfoldDevelopment();
            development.Marks.AddRange(placed.Select(p=>(p.Frame.Apply(new Vector3d(p.Shape.PierceRadius>0?(p.Shape.PierceRadius+p.Shape.HalfX)/2:0,0,0)),
                p.Frame.Rotation.Rotate(Vector3d.UnitZ))));
            try
            {
                using(Unfold(current,kFactor,FixedFaceRank(current,forms[^1].Recipe.Plane.Rotation.Rotate(Vector3d.UnitZ)),[],token,development)){}
                if(development.Blank is not {} blank)throw CadMessage.Failure("Kernel.FlatPatternTopFace","The developed blank has no single top face to draw.");
                var loops=BlankLoops(blank,0,false,token);
                var flat=ImmutableArray.CreateBuilder<FlatPatternForm>(placed.Count);
                for(int i=0;i<placed.Count;i++)
                {
                    var map=development.Maps.Length>i&&development.Maps[i] is {} found?found:
                        throw CadMessage.Failure("Kernel.FlatPatternFormNotPlaced","A form could not be found on the developed blank.");
                    flat.Add(FlatForm(placed[i].Shape,map*placed[i].Frame));
                }
                return new(development.Thickness,kFactor,loops,[..development.Bends]){Forms=flat.MoveToImmutable()};
            }
            finally{development.Blank?.Dispose();}
        }
        finally{current.Dispose();}
    }

    /// <summary>
    /// The rank of the face the unfold walk keeps fixed, among the planar faces as it orders them (largest first, then in the body's
    /// order): of the largest faces, the one facing as the face the first form was placed on. Taking the forms out leaves both skins
    /// of a plain plate the same size, and the body's order of faces after the booleans would decide which one the blank is seen
    /// from; this way the blank is seen from the face the forms were placed on, and its bends are up or down as seen from there,
    /// unless the walk cannot start there and starts from the other skin, as it does for the same body without its forms.
    /// </summary>
    private static int FixedFaceRank(Shape body,Vector3d facing)
    {
        using var adjacency=body.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var planes=new List<(int Index,double Area,Vector3d Normal)>();
        for(int f=0;f<adjacency.Ancestors.Count;f++)
            if(FormPlaneOf(adjacency.Ancestors[f]) is {} plane)planes.Add((f,FaceArea(adjacency.Ancestors[f]),plane.Normal));
        var ordered=planes.OrderByDescending(p=>p.Area).ThenBy(p=>p.Index).ToArray();
        if(ordered.Length==0)return 0;
        double largest=ordered[0].Area;
        // Areas the same to a millionth (the two skins' areas are integrated over different faces).
        for(int rank=0;rank<ordered.Length&&ordered[rank].Area>=largest*(1-1e-6);rank++)
            if(ordered[rank].Normal.Dot(facing)>1-1e-9)return rank;
        return 0;
    }

    /// <summary>A form's outline, cuts and centre mark in flat space, <paramref name="toFlat"/> taking its instance frame there.</summary>
    private static FlatPatternForm FlatForm(FormShape shape,RigidTransform3d toFlat)
    {
        Point2d F(Point2d q){var p=toFlat.Apply(new Vector3d(q.X,q.Y,0));return new(p.X,p.Y);}
        FlatPatternCurve C(FlatPatternCurve c)=>c.Kind==FlatPatternCurveKind.Circle?FlatPatternCurve.Circle(F(c.Center),c.Radius):FlatPatternCurve.Line(F(c.Start),F(c.End));
        return new(shape.Tool,F(new(0,0)),[..shape.Outline().Select(C)],[..shape.Cuts.Select(c=>FlatPatternCurve.Line(F(c.From),F(c.To)))],[..shape.Mark().Select(C)]);
    }

    /// <summary>Called by the unfold walk for each planar face it lays down: the marks on that face, or on the skin T behind it, take its map.</summary>
    private static void LocateMarks(UnfoldDevelopment development,Shape face,Vector3d point,Vector3d normal,RigidTransform3d map,double t)
    {
        for(int i=0;i<development.Marks.Count;i++)
        {
            if(development.Maps[i] is not null)continue;
            var (mark,facing)=development.Marks[i];
            double along=(mark-point).Dot(normal),agree=facing.Dot(normal);Vector3d onFace;
            if(agree>1-1e-9&&Math.Abs(along)<=1e-5)onFace=mark;
            else if(agree<-1+1e-9&&Math.Abs(along+t)<=1e-5)onFace=mark+normal*t;
            else continue;
            if(PointDistance(face,onFace)<=1e-5)development.Maps[i]=map;
        }
    }
}
