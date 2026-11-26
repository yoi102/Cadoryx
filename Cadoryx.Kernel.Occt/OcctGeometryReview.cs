using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel : IGeometryReviewKernel
{
    public Task<GeometryResult> SectionAsync(IReadOnlyList<GeometryInstance> instances,CuttingPlane plane,IAssetStore assets,CancellationToken token=default)
        =>BuildSectionAsync(instances,plane,assets,false,token);
    public Task<GeometryResult> SectionFacesAsync(IReadOnlyList<GeometryInstance> instances,CuttingPlane plane,IAssetStore assets,CancellationToken token=default)
        =>BuildSectionAsync(instances,plane,assets,true,token);
    private Task<GeometryResult> BuildSectionAsync(IReadOnlyList<GeometryInstance> instances,CuttingPlane plane,IAssetStore assets,bool cap,CancellationToken token)
    {
        plane.Validate();var inputs=ReviewInputs(instances,1,256);
        return Run(()=>
        {
            var curves=new List<Shape>();
            try
            {
                foreach(var input in inputs)
                {
                    token.ThrowIfCancellationRequested();using var shape=WorldShape(input,assets);
                    var b=shape.GetBoundingBox();var n=plane.Normal;
                    var helper=Math.Abs(n.Z)<.9?Vector3d.UnitZ:new Vector3d(1,0,0);
                    var u=n.Cross(helper).Normalized();var v=n.Cross(u).Normalized();var origin=n*plane.OffsetMm;
                    var projected=new List<(double U,double V)>();
                    foreach(double x in new[]{b.Minimum.X,b.Maximum.X})
                    foreach(double y in new[]{b.Minimum.Y,b.Maximum.Y})
                    foreach(double z in new[]{b.Minimum.Z,b.Maximum.Z})
                    {var p=new Vector3d(x,y,z)-origin;projected.Add((p.Dot(u),p.Dot(v)));}
                    double minU=projected.Min(p=>p.U),maxU=projected.Max(p=>p.U),minV=projected.Min(p=>p.V),maxV=projected.Max(p=>p.V);
                    double margin=Math.Max(1,Math.Max(maxU-minU,maxV-minV)*.01);
                    ModelPoint P(double a,double c){var p=origin+u*a+v*c;return new(p.X,p.Y,p.Z);}
                    using var sectionWireMaker=new global::OCCT.BRepBuilderAPI_MakePolygon();
                    foreach(var point in new[]{P(minU-margin,minV-margin),P(maxU+margin,minV-margin),P(maxU+margin,maxV+margin),P(minU-margin,maxV+margin)})
                    {
                        using var nativePoint = new global::OCCT.gp_Pnt(point.X, point.Y, point.Z);
                        sectionWireMaker.Add(nativePoint);
                    }
                    sectionWireMaker.Close();using var wire=sectionWireMaker.Wire();
                    using var sectionFaceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,false);
                    using var face=sectionFaceMaker.Face();
                    if(cap&&input.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.SectionFacesNeedClosedSolid","Section faces require a single closed solid body.");
                    curves.Add(cap?shape.Common(face):shape.Section(face));
                }
                token.ThrowIfCancellationRequested();
                IReadOnlyList<Shape> construction108_1Inputs=curves;
                ArgumentNullException.ThrowIfNull(construction108_1Inputs);
                if(construction108_1Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");
                using var construction108_1Value=new global::OCCT.TopoDS_Compound();
                using var construction108_1Builder=new global::OCCT.TopoDS_Builder();
                construction108_1Builder.MakeCompound(construction108_1Value);
                using var construction108_1Alias=new global::OCCT.TopoDS_Shape(construction108_1Value);
                foreach(var construction108_1Child in construction108_1Inputs)
                {
                    if(construction108_1Child is null)throw new ArgumentException("A shape collection contains null.","shapes");
                    construction108_1Builder.Add(construction108_1Alias,construction108_1Child);
                }
                using var result=new global::OCCT.TopoDS_Shape(construction108_1Value);
                construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
                return OcctGeometryBridge.StoreShape(result,assets);
            }
            finally{foreach(var curve in curves)curve?.Dispose();}
        },token);
    }
    public Task<InterferenceReport> CheckInterferenceAsync(IReadOnlyList<GeometryInstance> instances,double toleranceMm,IAssetStore assets,CancellationToken token=default)
        =>InspectPairsAsync(instances,toleranceMm,assets,false,token);
    public Task<InterferenceReport> CheckInterferenceCandidatesAsync(IReadOnlyList<GeometryInstance> instances,double toleranceMm,IAssetStore assets,CancellationToken token=default)
        =>InspectPairsAsync(instances,toleranceMm,assets,true,token);
    private Task<InterferenceReport> InspectPairsAsync(IReadOnlyList<GeometryInstance> instances,double toleranceMm,IAssetStore assets,bool broadPhase,CancellationToken token)
    {
        var inputs=ReviewInputs(instances,2,broadPhase?512:32);
        if(!double.IsFinite(toleranceMm)||toleranceMm<=0||toleranceMm>1)
            throw CadMessage.Failure("Kernel.ContactToleranceRange","Contact tolerance must be greater than zero and at most 1 mm.");
        if(inputs.Any(i=>i.Geometry.Kind is not (BodyKind.Solid or BodyKind.Compound)))throw CadMessage.Failure("Kernel.InterferenceNeedsSolidBodies",SolidBodiesOnly);
        return Run(()=>
        {
            var shapes=new List<Shape>();
            try
            {
                foreach(var input in inputs)
                {
                    token.ThrowIfCancellationRequested();shapes.Add(WorldShape(input,assets));
                    if(input.Geometry.Kind==BodyKind.Compound)RequireOnlySolids(shapes[^1]);
                }
                var results=ImmutableArray.CreateBuilder<BodyPairFinding>();
                int skipped=0;var bounds=shapes.Select(s=>s.GetBoundingBox()).ToArray();
                for(int i=0;i<inputs.Length;i++)for(int j=i+1;j<inputs.Length;j++)
                {
                    token.ThrowIfCancellationRequested();
                    var a=bounds[i];var b=bounds[j];
                    if(broadPhase&&(a.Maximum.X+toleranceMm<b.Minimum.X||b.Maximum.X+toleranceMm<a.Minimum.X||
                        a.Maximum.Y+toleranceMm<b.Minimum.Y||b.Maximum.Y+toleranceMm<a.Minimum.Y||
                        a.Maximum.Z+toleranceMm<b.Minimum.Z||b.Maximum.Z+toleranceMm<a.Minimum.Z)){skipped++;continue;}
                    token.ThrowIfCancellationRequested();
                    if(inputs[i].Geometry.Kind==BodyKind.Compound||inputs[j].Geometry.Kind==BodyKind.Compound)
                    {
                        results.Add(InspectCompoundPair(inputs[i],inputs[j],shapes[i],shapes[j],toleranceMm,token));continue;
                    }
                    using var pair=shapes[i].InspectPair(shapes[j],toleranceMm);
                    var relation=Relation(pair.Classification);
                    results.Add(new(inputs[i],inputs[j],relation,pair.Distance,pair.OverlapVolume));
                }
                token.ThrowIfCancellationRequested();return new InterferenceReport(results.ToImmutable(),toleranceMm,skipped);
            }
            finally{foreach(var shape in shapes)shape?.Dispose();}
        },token);
    }
    private const string SolidBodiesOnly="Interference inspection requires solid bodies; sheets, meshes and bodies mixing solids with loose faces or edges are not supported.";
    private static BodyPairRelation Relation(ModelPairClassification value)=>value switch
    {
        ModelPairClassification.Separated=>BodyPairRelation.Separated,
        ModelPairClassification.Touching=>BodyPairRelation.Touching,
        ModelPairClassification.Contained=>BodyPairRelation.Contained,
        ModelPairClassification.Interfering=>BodyPairRelation.Interfering,
        _=>throw CadMessage.Failure("Kernel.UnknownNativePairClass","Unknown native pair classification.")
    };
    private static void RequireOnlySolids(Shape compound)
    {
        foreach(var (kind,inside) in new[]{(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID),
            (global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE),
            (global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)})
        {
            using var loose=new global::OCCT.TopExp_Explorer(compound,kind,inside);
            if(loose.More())throw CadMessage.Failure("Kernel.InterferenceNeedsSolidBodies",SolidBodiesOnly);
        }
    }
    /// <summary>
    /// Bodies of several solids, compared solid by solid: a Boolean of whole compounds is not defined when their own solids touch.
    /// The overlap is the sum over the pairs of solids, so a region where two solids of one body overlap each other counts twice.
    /// Contained means the whole of the smaller body lies inside the other.
    /// </summary>
    private static BodyPairFinding InspectCompoundPair(GeometryInstance firstInput,GeometryInstance secondInput,Shape first,Shape second,double toleranceMm,CancellationToken token)
    {
        double distance=first.DistanceTo(second).Distance;
        if(distance>toleranceMm)return new(firstInput,secondInput,BodyPairRelation.Separated,distance,0);
        Shape[] firstSolids=[],secondSolids=[];
        try
        {
            firstSolids=first.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);secondSolids=second.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
            bool overlapping=false;double overlap=0;
            foreach(var a in firstSolids)foreach(var b in secondSolids)
            {
                token.ThrowIfCancellationRequested();
                using var pair=a.InspectPair(b,toleranceMm);
                if(pair.Classification is not (ModelPairClassification.Interfering or ModelPairClassification.Contained))continue;
                overlapping=true;overlap+=pair.OverlapVolume;
            }
            double smaller=Math.Min(firstSolids.Sum(SolidVolume),secondSolids.Sum(SolidVolume));
            var relation=!overlapping?BodyPairRelation.Touching:
                Math.Abs(overlap-smaller)<=smaller*1e-9?BodyPairRelation.Contained:BodyPairRelation.Interfering;
            return new(firstInput,secondInput,relation,distance,overlap);
        }
        finally{foreach(var solid in firstSolids)solid?.Dispose();foreach(var solid in secondSolids)solid?.Dispose();}
    }
    private static double SolidVolume(Shape solid)
    {
        using var properties=new global::OCCT.GProp_GProps();
        global::OCCT.BRepGProp.VolumeProperties(solid,properties,true);return Math.Abs(properties.Mass());
    }
    private static GeometryInstance[] ReviewInputs(IReadOnlyList<GeometryInstance> inputs,int minimum,int maximum)
    {
        var copy=inputs.ToArray();
        if(copy.Length<minimum||copy.Length>maximum)throw CadMessage.Failure("Kernel.ReviewInstanceCount",$"Select {minimum}–{maximum} body instances.",minimum,maximum);
        if(copy.Select(i=>(i.Path,i.BodyId)).Distinct().Count()!=copy.Length)throw CadMessage.Failure("Kernel.DuplicateReviewInstance","Duplicate review instance.");
        foreach(var input in copy){input.Geometry.Validate();input.WorldTransform.Validate();if(input.Geometry.Kind==BodyKind.Empty)throw CadMessage.Failure("Kernel.EmptyGeometryCannotReview","Empty geometry cannot be reviewed.");}
        return copy;
    }
    private static Shape WorldShape(GeometryInstance input,IAssetStore assets)
    {
        using var local=OcctGeometryBridge.ReadShape(input.Geometry,assets);
        using var transform=OcctGeometryBridge.ToNative(input.WorldTransform);return local.Transformed(transform);
    }
}
