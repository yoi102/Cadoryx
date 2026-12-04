using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private MeasurementFace? measurementFace;
    private ViewerDetectionItem? measurementDetection;
    private sealed record MeasurementFace(Entry Entry,Shape LocalFace,Shape WorldFace,Vector3d[] Vertices,Vector3d? Normal):IDisposable
    {
        public void Dispose(){try{WorldFace.Dispose();}finally{LocalFace.Dispose();}}
    }
    private void ClearMeasurementFace()
    {
        try{measurementFace?.Dispose();}
        finally{measurementFace=null;measurementDetection?.Dispose();measurementDetection=null;}
    }
    private MeasurementFace PrepareMeasurementFace(Entry entry,Shape picked)
    {
        if(measurementFace is {} cached&&ReferenceEquals(cached.Entry,entry)&&measurementDetection is {} detection&&detection.Shape.IsSame(picked))return cached;
        ClearMeasurementFace();
        var binding=entry.Geometry.GetBindingShape();
        using var map=TopologySnapshot.Create(binding);
        int index=NativeTopologyEditing.FindTopologyIndex(binding,picked);
        if(index<0)index=NativeTopologyEditing.FindTopologyPartnerIndex(binding,picked);
        if(index<0||index>=map.Topology.Count||map.Topology[index].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
            throw new CadValidationException("MeasurePickOneFace");
        var local=map.CopySubshape(map.Select(index));Shape? world=null;
        try
        {
            using var transform=OcctGeometryBridge.ToNative(entry.Item.WorldTransform);
            world=local.Transformed(transform);
            var surface=world.GetFaceSurfaceSnapshot();Vector3d? normal=null;
            if(surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            {
                static double Middle(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)&&Math.Abs(a)<1e10&&Math.Abs(b)<1e10?a+(b-a)/2:0;
                var evaluation=world.EvaluateFace(Middle(surface.FirstUParameter,surface.LastUParameter),Middle(surface.FirstVParameter,surface.LastVParameter));
                normal=new Vector3d(evaluation.Normal.X,evaluation.Normal.Y,evaluation.Normal.Z).Normalized();
            }
            var vertices=world.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);
            try
            {
                var points=vertices.Select(vertex=>
                {
                    // Exact located vertex coordinates from the maintained readonly SDK API.
                    using var at=global::OCCT.BRep_Tool.Pnt(global::OCCT.TopoDSFunctions.Vertex(vertex));return new Vector3d(at.X(),at.Y(),at.Z());
                }).Distinct().ToArray();
                return measurementFace=new(entry,local,world,points,normal);
            }
            finally{foreach(var vertex in vertices)vertex?.Dispose();}
        }
        catch{world?.Dispose();local?.Dispose();throw;}
    }
    private ViewportMeasurementPick ResolveMeasurementPoint(Entry entry,Shape picked,int x,int y)
    {
        var face=PrepareMeasurementFace(entry,picked);
        if(pointMeasurementMode==ViewportMeasurementMode.AlignView&&face.Normal is null)throw new CadValidationException("AlignViewPlanarOnly");
        if(pointMeasurementMode==ViewportMeasurementMode.PlaneAngle&&face.Normal is null)
            throw new CadValidationException("MeasurePlanarFacesOnly");
        Vector3d? snapped=null;double best=12*12;
        foreach(var point in face.Vertices)
        {
            var pixel=WorldToScreen(point);double distance=Math.Pow(pixel.X-x,2)+Math.Pow(pixel.Y-y,2);
            if(distance<best){best=distance;snapped=point;}
        }
        if(snapped is {} vertexPoint)return new(vertexPoint,face.Normal);
        var ray=viewer.GetPickRay(x,y);var origin=new Vector3d(ray.Origin.X,ray.Origin.Y,ray.Origin.Z);
        var envelope=SceneEnvelope.Measure([entry.Item])??throw new CadValidationException("MeasurePickOneFace");
        double far=((envelope.Min+envelope.Max)/2-origin).Length+(envelope.Max-envelope.Min).Length+1;
        if(!double.IsFinite(far)||far>1e6)throw new CadValidationException("MeasureRayRangeLimit");
        var hit=NativeMeasurementRay.FirstHit(face.WorldFace,origin,new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z),Math.Max(1,far));
        if(hit is null)throw new CadValidationException("MeasurePickOneFace");
        return new(hit.Value,face.Normal);
    }
    /// <summary>An edge or a face was clicked while its dimensions are measured: its length or area and radii.</summary>
    public event EventHandler<ViewportGeometryMeasurement>? MeasurementGeometryPicked;
    private void PickMeasurementGeometry(IReadOnlyList<ViewerPresentation> selected)
    {
        var picked=viewer.GetSelectedItems();
        try
        {
            var matches=entries.Values.Where(entry=>selected.Contains(entry.Presentation)).ToArray();
            if(picked.Count!=1||matches.Length!=1)throw new CadValidationException("MeasurePickEdgeOrFace");
            // The picked subshape is in the part's coordinates; a rigid placement changes none of its dimensions.
            var size=picked[0].Shape.MeasureDimensions();
            var measured=new ViewportGeometryMeasurement((MeasuredShapeKind)(int)size.Kind,size.IsEdge,size.Size,size.Radius,size.SecondRadius,size.AngleDegrees);
            measured.Validate();
            MeasurementGeometryPicked?.Invoke(this,measured);
        }
        catch(CadValidationException error){MeasurementPointRejected?.Invoke(this,error.Message);}
        catch(Exception error) when(error is ArgumentException or NotSupportedException or GeometryInspectionException || error.Data["OCCT.Native.StandardFailure"] is true)
        {MeasurementPointRejected?.Invoke(this,"MeasurePickEdgeOrFace");}
        finally{foreach(var item in picked)item?.Dispose();}
    }
    private void PickMeasurementPoint(IReadOnlyList<ViewerPresentation> selected,int x,int y)
    {
        var picked=viewer.GetSelectedItems();
        try
        {
            var matches=entries.Values.Where(entry=>selected.Contains(entry.Presentation)).ToArray();
            if(picked.Count!=1||matches.Length!=1)throw new CadValidationException("MeasurePickOneFace");
            MeasurementPointPicked?.Invoke(this,ResolveMeasurementPoint(matches[0],picked[0].Shape,x,y));
        }
        catch(CadValidationException error){MeasurementPointRejected?.Invoke(this,error.Message);}
        catch(Exception error) when(error is ArgumentException or NotSupportedException or GeometryInspectionException || error.Data["OCCT.Native.StandardFailure"] is true)
        {MeasurementPointRejected?.Invoke(this,error.Message);}
        finally{foreach(var item in picked)item?.Dispose();}
    }
}
