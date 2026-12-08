using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Shape=global::OCCT.TopoDS_Shape;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel : IFaceOriginResolver
{
    /// <summary>
    /// The point picked in the view lies on the meshed body, near its exact face: the face of the body nearest to it (within a hundredth of
    /// the body's size) gives the exact point and the way the face looks. The features that led to the body are then visited oldest first
    /// (the inputs of a feature before the feature); the first whose own result has a face through that point, facing the same way, made the
    /// face. A face that a later feature only trimmed keeps its first feature; one it moved, turned or rounded is that feature's.
    /// </summary>
    public Task<FeatureId?> FindFaceOriginAsync(DocumentSnapshot document,BodyId bodyId,Vector3d localPoint,IAssetStore assets,CancellationToken token=default)
        =>Run<FeatureId?>(()=>
        {
            if(!document.Bodies.TryGetValue(bodyId,out var body)||body.Producer is not {} producer||!document.Features.ContainsKey(producer))return null;
            Vector3d point,normal;double tolerance;
            using(var shape=OcctGeometryBridge.ReadShape(body.Geometry,assets))
            {
                var box=shape.GetBoundingBox();
                double size=Math.Max(1e-6,new Vector3d(box.Maximum.X-box.Minimum.X,box.Maximum.Y-box.Minimum.Y,box.Maximum.Z-box.Minimum.Z).Length);
                if(NearestFace(shape,localPoint,size*1e-2,token) is not {} nearest)return null;
                (point,normal)=nearest;tolerance=Math.Max(1e-7,size*1e-7);
            }
            foreach(var id in OldestFirst(document,producer))
            {
                token.ThrowIfCancellationRequested();
                if(id==producer)return producer;
                var feature=document.Features[id];
                if(feature.Result.Kind is not (BodyKind.Solid or BodyKind.Sheet or BodyKind.Compound))continue;
                using var result=OcctGeometryBridge.ReadShape(feature.Result,assets);
                if(FacesThrough(result,point,tolerance,token).Any(n=>n.Dot(normal)>0.999))return id;
            }
            return producer;
        },token);

    // The ancestors of a feature through its inputs, each after its own inputs, ending with the feature.
    private static List<FeatureId> OldestFirst(DocumentSnapshot document,FeatureId last)
    {
        var order=new List<FeatureId>();var seen=new HashSet<FeatureId>();
        var stack=new Stack<(FeatureId Id,bool Expanded)>();stack.Push((last,false));
        while(stack.Count>0)
        {
            var (id,expanded)=stack.Pop();
            if(expanded){order.Add(id);continue;}
            if(!seen.Add(id)||!document.Features.TryGetValue(id,out var feature))continue;
            stack.Push((id,true));
            for(int index=feature.Inputs.Length-1;index>=0;index--)if(!seen.Contains(feature.Inputs[index]))stack.Push((feature.Inputs[index],false));
        }
        return order;
    }

    private static (Vector3d Point,Vector3d Normal)? NearestFace(Shape shape,Vector3d near,double reach,CancellationToken token)
    {
        (Vector3d Point,Vector3d Normal,double Distance)? best=null;
        var faces=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            foreach(var face in faces)
            {
                token.ThrowIfCancellationRequested();
                if(OnFace(face,near,reach) is {} hit&&(best is null||hit.Distance<best.Value.Distance))best=hit;
            }
        }
        finally{foreach(var face in faces)face?.Dispose();}
        return best is {} found?(found.Point,found.Normal):null;
    }

    private static IEnumerable<Vector3d> FacesThrough(Shape shape,Vector3d point,double tolerance,CancellationToken token)
    {
        var normals=new List<Vector3d>();
        var faces=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            foreach(var face in faces)
            {
                token.ThrowIfCancellationRequested();
                if(OnFace(face,point,tolerance) is {} hit)normals.Add(hit.Normal);
            }
        }
        finally{foreach(var face in faces)face?.Dispose();}
        return normals;
    }

    /// <summary>The point of the face nearest to the given one, within reach, with the outward normal of the face there.</summary>
    private static (Vector3d Point,Vector3d Normal,double Distance)? OnFace(Shape faceShape,Vector3d near,double reach)
    {
        var box=faceShape.GetBoundingBox();
        if(near.X<box.Minimum.X-reach||near.X>box.Maximum.X+reach||near.Y<box.Minimum.Y-reach||near.Y>box.Maximum.Y+reach||
           near.Z<box.Minimum.Z-reach||near.Z>box.Maximum.Z+reach)return null;
        using var face=global::OCCT.TopoDSFunctions.Face(faceShape);
        using var adaptor=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,false);
        using var surface=adaptor.GeomSurfaceTransformed();
        using var at=new global::OCCT.gp_Pnt(near.X,near.Y,near.Z);
        using var projection=new global::OCCT.GeomAPI_ProjectPointOnSurf(at,surface);
        if(projection.NbPoints()==0)return null;
        double distance=projection.LowerDistance();
        if(!(distance<=reach))return null;
        double u=0,v=0;projection.LowerDistanceParameters(ref u,ref v);
        using var uv=new global::OCCT.gp_Pnt2d(u,v);
        using var classifier=new global::OCCT.BRepClass_FaceClassifier(face,uv,global::OCCT.Precision.PConfusion());
        if(classifier.State() is not (global::OCCT.TopAbs_State.TopAbs_IN or global::OCCT.TopAbs_State.TopAbs_ON))return null;
        using var point=new global::OCCT.gp_Pnt();using var du=new global::OCCT.gp_Vec();using var dv=new global::OCCT.gp_Vec();
        surface.D1(u,v,point,du,dv);
        using var cross=du.Crossed(dv);
        if(cross.SquareMagnitude()<=0)return null;
        cross.Normalize();
        var normal=new Vector3d(cross.X(),cross.Y(),cross.Z());
        if(faceShape.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED)normal=new(-normal.X,-normal.Y,-normal.Z);
        return (new(point.X(),point.Y(),point.Z()),normal,distance);
    }
}
