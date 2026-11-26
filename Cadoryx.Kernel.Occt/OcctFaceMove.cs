using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    /// <summary>
    /// Moves, turns or resizes picked faces. Planes move by an exact offset and turn by an exact draft; a round face takes a new radius by an exact offset;
    /// a whole pocket or boss is taken out and put back elsewhere. Each result is checked against what was asked, and refused otherwise.
    /// </summary>
    private GeometryResult EvaluateFaceMove(FaceOffsetRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        var move=recipe.Move!;
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var accepted=CopyOffsetSolid(shape,token);
        using var map=TopologySnapshot.Create(shape);ConfirmFaceFeatureMap(map,recipe.Faces);
        var types=recipe.Faces.Select(f=>FaceType(map,f.FullTopologyIndex)).ToArray();
        if(move.Kind==FaceMoveKind.ControlPoint)return MoveControlPoint(recipe,shape,map,assets,token);
        bool planar=types.All(t=>t==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane);
        return move.Kind switch
        {
            FaceMoveKind.Radius=>MoveByOffset(recipe,map,[..recipe.Faces.Select(f=>(f.FullTopologyIndex,RadiusOffset(map,f.FullTopologyIndex,move.Radius)))],
                (index,image,imageMap)=>Math.Abs(FaceRadius(imageMap,image)-move.Radius)<=1e-7,assets,token),
            FaceMoveKind.Translate when planar=>MoveByOffset(recipe,map,[..recipe.Faces.Select(f=>(f.FullTopologyIndex,FacePlane(map,f.FullTopologyIndex).Normal.Dot(move.Vector)))],
                (index,image,imageMap)=>
                {
                    var (n,d)=FacePlane(map,index);var (m,e)=FacePlane(imageMap,image);
                    return (n-m).Length<1e-9&&Math.Abs(e-d-n.Dot(move.Vector))<=1e-7;
                },assets,token),
            FaceMoveKind.Rotate when planar&&recipe.Faces.Length==1&&AxisInPlane(map,recipe.Faces[0].FullTopologyIndex,move)=>TurnPlane(recipe,map,assets,token),
            _=>MoveFeatureFaces(recipe,shape,map,assets,token)
        };
    }
    private static global::OCCT.GeomAbs_SurfaceType FaceType(TopologySnapshot map,int index){using var face=map.CopySubshape(map.Select(index));return face.GetFaceSurfaceSnapshot().SurfaceType;}
    private static (Vector3d Normal,double Offset) FacePlane(TopologySnapshot map,int index)
    {
        using var face=map.CopySubshape(map.Select(index));var s=face.GetFaceSurfaceSnapshot();
        if(s.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return(Vector3d.Zero,double.NaN);
        var p=face.EvaluateFace((s.FirstUParameter+s.LastUParameter)/2,(s.FirstVParameter+s.LastVParameter)/2);
        var n=new Vector3d(p.Normal.X,p.Normal.Y,p.Normal.Z).Normalized();return(n,n.Dot(new(p.Point.X,p.Point.Y,p.Point.Z)));
    }
    private static double FaceRadius(TopologySnapshot map,int index)
    {
        using var member=map.CopySubshape(map.Select(index));using var face=global::OCCT.TopoDSFunctions.Face(member);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
        switch(surface.GetType())
        {
            case global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder:using(var c=surface.Cylinder())return c.Radius();
            case global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere:using(var s=surface.Sphere())return s.Radius();
            default:return double.NaN;
        }
    }
    /// <summary>The signed offset that gives a cylinder or sphere a new radius: outwards for a boss, inwards for a hole.</summary>
    private static double RadiusOffset(TopologySnapshot map,int index,double radius)
    {
        double current=FaceRadius(map,index);
        if(double.IsNaN(current))throw CadMessage.Failure("Kernel.RadiusOnlyCylinderSphere","Only cylinders and spheres have a radius to change.");
        using var member=map.CopySubshape(map.Select(index));using var face=global::OCCT.TopoDSFunctions.Face(member);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
        var s=member.GetFaceSurfaceSnapshot();var p=member.EvaluateFace((s.FirstUParameter+s.LastUParameter)/2,(s.FirstVParameter+s.LastVParameter)/2);
        var point=new Vector3d(p.Point.X,p.Point.Y,p.Point.Z);var normal=new Vector3d(p.Normal.X,p.Normal.Y,p.Normal.Z);Vector3d centre;Vector3d? axis=null;
        if(s.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)
        {
            using var c=surface.Cylinder();using var line=c.Axis();using var at=line.Location();using var d=line.Direction();
            centre=new(at.X(),at.Y(),at.Z());axis=new(d.X(),d.Y(),d.Z());
        }
        else{using var sphere=surface.Sphere();using var at=sphere.Location();centre=new(at.X(),at.Y(),at.Z());}
        var radial=point-centre;if(axis is {} a)radial-=a*radial.Dot(a);
        double change=radius-current;
        if(Math.Abs(change)<=1e-7)throw CadMessage.Failure("Kernel.FaceAlreadyHasRadius","The face already has this radius.");
        return normal.Dot(radial)>0?change:-change;
    }
    private static bool AxisInPlane(TopologySnapshot map,int index,FaceMove move)
    {var (n,d)=FacePlane(map,index);return Math.Abs(n.Dot(move.Direction))<1e-9&&Math.Abs(n.Dot(move.Origin)-d)<1e-7;}

    private GeometryResult MoveByOffset(FaceOffsetRecipe recipe,TopologySnapshot map,(int Index,double Distance)[] distances,Func<int,int,TopologySnapshot,bool> check,IAssetStore assets,CancellationToken token)
    {
        var moving=distances.Where(d=>Math.Abs(d.Distance)>1e-9).Select(d=>(map.Select(d.Index),d.Distance)).ToArray();
        if(moving.Length==0)throw CadMessage.Failure("Kernel.NoFaceMovesInDirection","None of the faces moves in this direction.");
        token.ThrowIfCancellationRequested();
        var traced=OffsetHistoryModeling.Build(map,0,true,[],moving);
        try
        {
            if(!traced.Diagnostics.AlgorithmDone||!traced.Diagnostics.ShapeIsValid)throw CadMessage.Failure("Kernel.NeighbourFacesCannotExtend","The neighbouring faces cannot be extended to meet the moved faces; try a smaller change.");
            using(CopyOffsetSolid(traced.RequireShape(),token)){}
            using var image=TopologySnapshot.Create(traced.RequireShape());
            foreach(var (index,_) in distances)
            {
                var rows=traced.History.Where(h=>h.Source is {} s&&s.TopologyIndex==index&&h.Kind is LocalFeatureHistoryKind.Modified or LocalFeatureHistoryKind.Unchanged&&h.ResultTopologyIndex is not null).ToArray();
                if(rows.Length!=1||!check(index,rows[0].ResultTopologyIndex!.Value,image))throw CadMessage.Failure("Kernel.MovedFacesMisplaced","The moved faces are not where they were asked to be; the change is too large for the neighbouring faces.");
            }
        }
        catch{traced.Dispose();throw;}
        if(traced.Diagnostics.GroupSupport.HasFlag(LocalFeatureGroupSupport.Evolution))return FinishLocal(recipe.Source,map,traced,assets,token,null,null,Moved(recipe));
        using(traced){using var stored=OcctGeometryBridge.StoreShape(traced.RequireShape(),assets);return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),[Moved(recipe),NoHistory]);}
    }
    private static CadDiagnostic Moved(FaceOffsetRecipe recipe)=>new("FACE.MOVE",$"{recipe.Move!.Kind}: {recipe.Faces.Length} faces, checked on the result.");
    private static CadDiagnostic NoHistory=>new("HISTORY.UNSUPPORTED","Moved feature topology history is not composed; reselect final topology explicitly.");

    /// <summary>A plane turned about a line of its own is a draft whose neutral plane stands on that line.</summary>
    private GeometryResult TurnPlane(FaceOffsetRecipe recipe,TopologySnapshot map,IAssetStore assets,CancellationToken token)
    {
        var move=recipe.Move!;int index=recipe.Faces[0].FullTopologyIndex;var (n,_)=FacePlane(map,index);var rotation=Quaterniond.FromAxisAngle(move.Direction,move.Angle);
        var expected=rotation.Rotate(n);var pull=n.Cross(move.Direction).Normalized();string reason="";
        // The sign of a draft angle depends on the side of the face; the turned normal decides which of the two it is.
        foreach(double angle in new[]{move.Angle,-move.Angle})
        {
            token.ThrowIfCancellationRequested();LocalFeatureResult? built=null;
            try
            {
                built=FaceDraftRecipe.Create(map,[new FaceDraftProgram(map.Select(index),angle,new(pull.X,pull.Y,pull.Z),new(move.Origin.X,move.Origin.Y,move.Origin.Z),new(pull.X,pull.Y,pull.Z),DraftPropagation.SelectedFaceOnly)]).Build(map);
                if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.ShapeIsValid){reason=built.Diagnostics.Message;built.Dispose();continue;}
                using(CopyOffsetSolid(built.RequireShape(),token)){}
                using var image=TopologySnapshot.Create(built.RequireShape());double d=expected.Dot(move.Origin);
                bool found=image.Topology.Any(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE&&FacePlane(image,t.Selection.Index) is var (m,e)&&(m-expected).Length<1e-9&&Math.Abs(e-d)<1e-7);
                if(!found){built.Dispose();continue;}
            }
            catch(InvalidOperationException error){reason=error.Message;built?.Dispose();continue;}
            catch{built?.Dispose();throw;}
            return FinishLocal(recipe.Source,map,built,assets,token,null,null,Moved(recipe));
        }
        throw CadMessage.Failure("Kernel.FaceCannotTurnThisFar","The face cannot be turned this far here. "+reason,reason);
    }

    /// <summary>A pocket or boss bounded by the picked faces: removed, moved rigidly and put back with the same volume, walls and opening.</summary>
    private static GeometryResult MoveFeatureFaces(FaceOffsetRecipe recipe,Shape shape,TopologySnapshot map,IAssetStore assets,CancellationToken token)
    {
        var move=recipe.Move!;
        if(move.Kind==FaceMoveKind.Radius)throw CadMessage.Failure("Kernel.RadiusOnlyCylinderSphere","Only cylinders and spheres have a radius to change.");
        using var removed=DefeatureHistoryModeling.Build(map,[..recipe.Faces.Select(f=>map.Select(f.FullTopologyIndex))],false);
        if(!removed.Diagnostics.AlgorithmDone||!removed.Diagnostics.ShapeIsValid)
            throw CadMessage.Failure("Kernel.PickedFacesNotWholeFeature","The picked faces are not a whole pocket or boss that can be taken out: "+removed.Diagnostics.Message,removed.Diagnostics.Message);
        using var healed=CopyOffsetSolid(removed.RequireShape(),token);
        double before=AuthoringMeasure(shape,MassPropertyKind.Volume),without=AuthoringMeasure(healed,MassPropertyKind.Volume),tolerance=Math.Max(1e-6,Math.Max(before,without)*1e-7);
        if(Math.Abs(before-without)<=tolerance)throw CadMessage.Failure("Kernel.RemovingFacesChangesNothing","Taking the picked faces out changes nothing.");
        bool pocket=without>before;
        using var feature=pocket?healed.Cut(shape):shape.Cut(healed);double volume=AuthoringMeasure(feature,MassPropertyKind.Volume);
        if(Math.Abs(volume-Math.Abs(without-before))>tolerance)throw CadMessage.Failure("Kernel.PickedFacesBoundBothSides","The picked faces bound material on both sides and cannot be moved as one feature.");
        using var transform=OcctGeometryBridge.ToNative(move.Transform);using var placed=feature.Transformed(transform);
        token.ThrowIfCancellationRequested();
        using var raw=pocket?healed.Cut(placed):healed.Fuse(placed);using var result=CopyOffsetSolid(raw,token);
        double after=AuthoringMeasure(result,MassPropertyKind.Volume);
        if(Math.Abs(after-before)>tolerance)throw pocket?CadMessage.Failure("Kernel.MovedPocketLeavesBody","The moved pocket would leave the body or run into another opening."):
            CadMessage.Failure("Kernel.MovedBossRunsIntoBody","The moved boss would run into the body.");
        // The walls keep their area and the opening (or foot) stays closed by the same amount of the body's faces.
        double walls=0;foreach(var f in recipe.Faces){using var face=map.CopySubshape(map.Select(f.FullTopologyIndex));walls+=AuthoringMeasure(face,MassPropertyKind.Area);}
        double area=AuthoringMeasure(healed,MassPropertyKind.Area),opening=area+walls-AuthoringMeasure(shape,MassPropertyKind.Area),moved=area+walls-AuthoringMeasure(result,MassPropertyKind.Area);
        if(Math.Abs(opening-moved)>Math.Max(1e-6,area*1e-7))
            throw pocket?CadMessage.Failure("Kernel.MovedPocketOpeningChanges","The moved pocket would no longer open on the body's faces the same way."):
                CadMessage.Failure("Kernel.MovedBossFootChanges","The moved boss would no longer stand on the body's faces the same way.");
        using var stored=OcctGeometryBridge.StoreShape(result,assets);
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),[Moved(recipe),NoHistory]);
    }
}
