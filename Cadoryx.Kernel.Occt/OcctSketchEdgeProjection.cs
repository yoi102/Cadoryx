using Cadoryx.NativeOcct;
using Cadoryx.Db;
using System.Collections.Immutable;
using Cadoryx.Kernel.Abstractions;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel:ISketchEdgeProjector
{
    public async Task<ExactSketchEdgeProjection> ProjectEdgeAsync(DocumentSnapshot document,DefinitionId part,ExactTopologySelection selection,
        RigidTransform3d targetPlane,IAssetStore assets,CancellationToken token=default)
    {
        selection.Validate();targetPlane.Validate();
        if(selection.Kind!=HistoryShapeKind.Edge||selection.DocumentId!=document.Id||
           !document.Definitions.TryGetValue(part,out var owner)||owner is not PartDefinition||
           !document.Features.TryGetValue(selection.FeatureId,out var feature)||feature.PartId!=part||feature.IsStale||feature.IsSuppressed||
           feature.Result.AssetId!=selection.Asset||feature.Result.Revision!=selection.Revision)
            throw CadMessage.Failure("Kernel.SelectCurrentNativeEdgeInPart","Select a current native edge in the sketch's owning part.");
        using var hold=assets.Acquire(feature.Result.AssetId);
        return await Run(()=>CopyEdgeProjection(part,selection,feature.Result,targetPlane,assets,token),token).ConfigureAwait(false);
    }
    public async Task ConfirmEdgeProjectionAsync(ExactSketchEdgeProjection evidence,IAssetStore assets,CancellationToken token=default)
    {
        evidence.Validate();using var hold=assets.Acquire(evidence.Source.AssetId);
        await Run(()=>
        {
            var actual=CopyEdgeProjection(evidence.Part,evidence.Selection,evidence.Source,evidence.TargetPlane,assets,token);
            static bool Near(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y)<=1e-8;
            bool same=Near(actual.Curve.Start,evidence.Curve.Start)&&Near(actual.Curve.End,evidence.Curve.End);
            if(actual.Curve.Freeform is {} freeform)
                same&=SketchFreeformGeometry.Same(freeform,evidence.Curve.Freeform)&&evidence.Curve.Ellipse is null&&
                    evidence.Curve.Arc is null&&evidence.Curve.Spline is null&&evidence.Curve.Bezier is null;
            else if(actual.Curve.Ellipse is {} a&&evidence.Curve.Ellipse is {} b)
                same&=Near(a.Center,b.Center)&&Near(a.Cosine,b.Cosine)&&Near(a.Sine,b.Sine)&&
                    Math.Abs(a.StartAngle-b.StartAngle)<=1e-10&&Math.Abs(a.SweepAngle-b.SweepAngle)<=1e-10&&evidence.Curve.Freeform is null;
            else same&=actual.Curve.Ellipse is null&&evidence.Curve.Ellipse is null&&evidence.Curve.Arc is null&&
                evidence.Curve.Spline is null&&evidence.Curve.Bezier is null&&evidence.Curve.Freeform is null;
            if(!same)throw CadMessage.Failure("Kernel.ProjectedCurveDiffersFromEdge","Stored projected curve differs from its exact native edge.");
            return true;
        },token).ConfigureAwait(false);
    }
    private static ExactSketchEdgeProjection CopyEdgeProjection(DefinitionId part,ExactTopologySelection selection,
        GeometryAssetRef source,RigidTransform3d plane,IAssetStore assets,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!IsTopologySelectionAdapter(selection.AdapterVersion))throw CadMessage.Failure("Kernel.EdgeProjectionAdapterUnsupported","Unsupported edge projection adapter.");
        using var shape=OcctGeometryBridge.ReadShape(source,assets);using var map=TopologySnapshot.Create(shape);
        if(map.Fingerprint!=selection.Fingerprint||selection.FullTopologyIndex>=map.Topology.Count||
           map.Topology[selection.FullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)
            throw CadMessage.Failure("Kernel.EdgeSelectionNoLongerMatchesBRep","Exact edge selection no longer matches its BRep.");
        using var edge=map.CopySubshape(map.Select(selection.FullTopologyIndex));var info=edge.GetEdgeCurveSnapshot();
        double start=info.FirstParameter,sweep=info.LastParameter-start;
        if(!double.IsFinite(start)||!double.IsFinite(sweep)||sweep<=1e-12)
            throw CadMessage.Failure("Kernel.NativeEdgeIntervalInvalid","Native edge has an invalid or unbounded interval.");
        var inverse=plane.Inverse();
        Point2d Point(ModelPoint p){var value=inverse.Apply(new(p.X,p.Y,p.Z));return new(value.X,value.Y);}
        ExactSketchCurve curve;
        if(info.CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Line)curve=new(Point(info.StartPoint),Point(info.EndPoint));
        else if(info.CurveType is global::OCCT.GeomAbs_CurveType.GeomAbs_Circle or global::OCCT.GeomAbs_CurveType.GeomAbs_Ellipse)
        {
            if(sweep>Math.Tau+1e-10)throw CadMessage.Failure("Kernel.NativeConicEdgeExceedsRevolution","Native conic edge exceeds one revolution.");
            // These are exact coefficients of a proven analytical conic, not a fit to sampled points.
            var value=edge.EvaluateEdgeDerivatives(start);var center=new Vector3d(value.Point.X+value.SecondDerivative.X,
                value.Point.Y+value.SecondDerivative.Y,value.Point.Z+value.SecondDerivative.Z);
            var radial=new Vector3d(-value.SecondDerivative.X,-value.SecondDerivative.Y,-value.SecondDerivative.Z);
            var derivative=new Vector3d(value.FirstDerivative.X,value.FirstDerivative.Y,value.FirstDerivative.Z);
            var cosine=inverse.Rotation.Rotate(radial*Math.Cos(start)-derivative*Math.Sin(start));
            var sine=inverse.Rotation.Rotate(radial*Math.Sin(start)+derivative*Math.Cos(start));var projected=inverse.Apply(center);
            var ellipse=new SketchEllipseGeometry(new(projected.X,projected.Y),new(cosine.X,cosine.Y),new(sine.X,sine.Y),start,sweep);
            curve=new(ellipse.At(0),ellipse.At(1),Ellipse:ellipse);
        }
        else if(info.CurveType is global::OCCT.GeomAbs_CurveType.GeomAbs_BezierCurve or global::OCCT.GeomAbs_CurveType.GeomAbs_BSplineCurve)
        {
            var definition=FreeformAuthoring.GetCurveDefinition(edge);
            var interval=definition.ParameterRange??throw CadMessage.Failure("Kernel.CopiedCurveIntervalMissing","Missing copied native curve interval.");
            var freeform=new SketchFreeformGeometry((SketchFreeformKind)definition.Kind,definition.Poles.Select(Point).ToImmutableArray(),
                definition.Weights.ToImmutableArray(),definition.Knots.ToImmutableArray(),definition.Multiplicities.ToImmutableArray(),
                definition.Degree,definition.Periodic,interval.First,interval.Last);
            curve=new(freeform.At(0),freeform.At(1),Freeform:freeform);
        }
        else throw CadMessage.Failure("Kernel.CurveFamilyUnsupported","Unsupported exact curve family; unknown native edges are not sampled.");
        var result=new ExactSketchEdgeProjection(part,selection,source,plane,curve);result.Validate();return result;
    }

    public async Task<ImmutableArray<SketchUnderlayEdge>> ReadUnderlayEdgesAsync(DocumentSnapshot document,DefinitionId part,
        RigidTransform3d targetPlane,IAssetStore assets,CancellationToken token=default)
    {
        targetPlane.Validate();
        if(!document.Definitions.TryGetValue(part,out var def)||def is not PartDefinition)return [];
        var bodies=document.Bodies.Values.Where(b=>b.PartId==part&&b.IsVisible&&b.Producer is {} p&&
            document.Features.TryGetValue(p,out var feat)&&!feat.IsStale&&!feat.IsSuppressed&&b.Geometry.Kind!=BodyKind.Empty).ToArray();
        if(bodies.Length==0)return [];
        return await Run(()=>
        {
            var result=ImmutableArray.CreateBuilder<SketchUnderlayEdge>();
            var inverse=targetPlane.Inverse();
            const int maxEdges=500;
            foreach(var body in bodies)
            {
                if(result.Count>=maxEdges)break;
                token.ThrowIfCancellationRequested();
                using var hold=assets.Acquire(body.Geometry.AssetId);
                using var shape=OcctGeometryBridge.ReadShape(body.Geometry,assets);
                using var map=TopologySnapshot.Create(shape);
                for(int index=0;index<map.Topology.Count&&result.Count<maxEdges;index++)
                {
                    if(map.Topology[index].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)continue;
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var edge=map.CopySubshape(map.Select(index));
                        var info=edge.GetEdgeCurveSnapshot();
                        double start=info.FirstParameter,sweep=info.LastParameter-start;
                        if(!double.IsFinite(start)||!double.IsFinite(sweep)||sweep<=1e-12)continue;
                        int samples=info.CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Line?1:24;
                        var pts=ImmutableArray.CreateBuilder<Point2d>(samples+1);
                        bool coplanar=true;
                        for(int i=0;i<=samples;i++)
                        {
                            double t=start+sweep*i/samples;
                            var d=edge.EvaluateEdgeDerivatives(t);
                            var local=inverse.Apply(new(d.Point.X,d.Point.Y,d.Point.Z));
                            if(Math.Abs(local.Z)>1e-2)coplanar=false;
                            pts.Add(new(local.X,local.Y));
                        }
                        if(pts.Count<2)continue;
                        var sel=new ExactTopologySelection(document.Id,body.Producer!.Value,body.Geometry.Revision,
                            body.Geometry.AssetId,map.Fingerprint,index,HistoryShapeKind.Edge,HistoryAdapterVersion);
                        result.Add(new(sel,pts.ToImmutable(),coplanar));
                    }
                    catch(Exception ex) when(ex is not OperationCanceledException){}
                }
            }
            return result.ToImmutable();
        },token).ConfigureAwait(false);
    }
}
