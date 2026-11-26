using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel:IFiniteSurfaceExtrusionResolver
{
    public Task<IReadOnlyList<ExactSurfaceLimit>> EnumerateSurfaceLimitsAsync(Cadoryx.Db.DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token=default)=>
        Run<IReadOnlyList<ExactSurfaceLimit>>(()=>
        {
            var result=new List<ExactSurfaceLimit>();
            foreach(var feature in snapshot.Features.Values.Where(f=>!f.IsStale&&!f.IsSuppressed&&f.Result.Kind!=BodyKind.Empty))
            {
                using var shape=OcctGeometryBridge.ReadShape(feature.Result,assets);using var map=TopologySnapshot.Create(shape);
                foreach(var item in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
                {
                    token.ThrowIfCancellationRequested();using var face=map.CopySubshape(item.Selection);
                    var type=face.GetFaceSurfaceSnapshot().SurfaceType;
                    if(type is not (global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or
                        global::OCCT.GeomAbs_SurfaceType.GeomAbs_BezierSurface or global::OCCT.GeomAbs_SurfaceType.GeomAbs_BSplineSurface))continue;
                    var kind=type switch{global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere=>ExtrusionSurfaceKind.Sphere,global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder=>ExtrusionSurfaceKind.Cylinder,
                        global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane=>ExtrusionSurfaceKind.Plane,_=>ExtrusionSurfaceKind.General};
                    result.Add(new(new(snapshot.Id,feature.Id,feature.Result.Revision,feature.Result.AssetId,map.Fingerprint,item.Selection.Index,
                        HistoryShapeKind.Face,HistoryAdapterVersion),feature.Result,kind));
                    if(result.Count>10000)throw CadMessage.Failure("Kernel.FiniteSurfaceInventoryTooLarge","Finite surface inventory is too large; isolate the modeling part.");
                }
            }
            return result;
        },token);
    public Task ConfirmFiniteSurfaceExtrusionAsync(ExtrudeRecipe recipe,GeometryAssetRef result,IAssetStore assets,CancellationToken token=default)
    {
        recipe.Validate();result.Validate();
        if(recipe.Options?.Termination!=ExtrusionTermination.FiniteSurface)throw CadMessage.Failure("Kernel.ExpectedFiniteSurfaceExtrusion","Expected a finite surface extrusion recipe.");
        RequireSupportedFiniteSurfaceAuthor(recipe.Options);
        return Run(()=>
        {
            using var source=recipe.Options.Source is {} input?OcctGeometryBridge.ReadShape(input,assets):null;
            using var replay=recipe.Options.Operation==ExtrusionOperation.NewBody?EvaluateFiniteSurfaceNewBody(recipe,assets,token):
                EvaluateFiniteSurfaceExtrusion(recipe,source!,assets,token);
            if(result.Kind==BodyKind.Empty)return true; // Suppressed result has no material to compare.
            using var expected=OcctGeometryBridge.ReadShape(replay.Geometry,assets);
            using var actual=OcctGeometryBridge.ReadShape(result,assets);using var valid=recipe.Options.Operation==ExtrusionOperation.NewBody?
                CopyFiniteSurfaceMaterial(actual,token):CopyOffsetSolid(actual,token);
            using var intersection=expected.Common(actual);
            double expectedVolume=FiniteSurfaceMeasure(expected,MassPropertyKind.Volume),actualVolume=FiniteSurfaceMeasure(actual,MassPropertyKind.Volume);
            double tolerance=Math.Max(1e-6,expectedVolume*1e-9);
            if(Math.Abs(actualVolume-expectedVolume)>tolerance||Math.Abs(FiniteSurfaceMeasure(intersection,MassPropertyKind.Volume)-expectedVolume)>tolerance||
                expected.GetTopologySummary().UniqueCounts!=actual.GetTopologySummary().UniqueCounts)
                throw CadMessage.Failure("Kernel.FiniteSurfaceReplayDiffers","Stored finite surface result differs from its exact author replay.");
            return true;
        },token);
    }
    private GeometryResult EvaluateFiniteSurfaceExtrusion(ExtrudeRecipe recipe,Shape source,IAssetStore assets,CancellationToken token,bool extractNewBody=false)
    {
        var options=recipe.Options!;
        RequireSupportedFiniteSurfaceAuthor(options);
        if(options.FromSurface is not null)return EvaluateFiniteSpanExtrusion(recipe,source,assets,token,extractNewBody);
        using var accepted=CopyOffsetSolid(source,token);
        using var sourceMap=TopologySnapshot.Create(source);
        ConfirmFaceFeatureMap(sourceMap,[options.SupportFace!]);
        using var stopSource=OcctGeometryBridge.ReadShape(options.LimitGeometry!,assets);
        var sourceFaces=source.GetFaces();var stopFaces=stopSource.GetFaces();
        try
        {
            var support=ExactFaceMember(source,sourceFaces,options.SupportFace!.FullTopologyIndex);
            var stop=ExactFaceMember(stopSource,stopFaces,options.LimitFace!.FullTopologyIndex);
            var surface=stop.GetFaceSurfaceSnapshot();
            bool general=surface.SurfaceType is global::OCCT.GeomAbs_SurfaceType.GeomAbs_BezierSurface or global::OCCT.GeomAbs_SurfaceType.GeomAbs_BSplineSurface;
            if(!general&&surface.SurfaceType is not (global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder))
                throw CadMessage.Failure("Kernel.FiniteSurfaceFamilyUnproved","The selected finite surface family has no complete directional domain proof.");
            // GetFaces retains the original TShape; the type-only BRepAdaptor
            // snapshot above does not copy geometry. Inspect that retained face
            // before the stop map or any frame transform can copy its geometry.
            if(general)
            {
                var original=FreeformAuthoring.InspectOriginalSurfaceRepresentation(stop);
                if(original.HasAlternateEvaluator)
                    throw CadMessage.Failure("Kernel.FiniteStopAlternateEvaluator","The original finite stop uses an alternate surface evaluator.");
                _=FreeformAuthoring.InspectOriginalFacePCurveRepresentations(stop);
            }
            using var stopMap=TopologySnapshot.Create(stopSource);
            ConfirmFaceFeatureMap(stopMap,[options.LimitFace!]);
            var normal=recipe.Placement.Rotation.Rotate(Vector3d.UnitZ);
            if(Math.Abs(NativePlanarNormal(support).Dot(normal))<1-1e-10)
                throw CadMessage.Failure("Kernel.StartProfileNotOnSupport","The complete starting profile must lie in the exact planar support face.");
            var direction=normal*(options.Side==ExtrusionSide.Negative?-1:1);
            var frame=new RigidTransform3d(recipe.Placement.Translation,NormalRotation(direction));
            // Extract every material face, including holes and recursive islands, from
            // the already validated exact profile builder. No boundary sampling is used.
            using var shortPrism=BuildCompleteFiniteSurfaceStartPrism(recipe.Profile,recipe.Placement,
                (outer,holes)=>NativePlanarFaces.Create(outer,holes),token);
            var shortFaces=shortPrism.GetFaces();
            try
            {
                var starts=shortFaces.Where(f=>FiniteSurfaceIsProfilePlane(f,recipe.Placement,0)).ToArray();
                if(starts.Length==0)throw CadMessage.Failure("Kernel.NoExactStartProfile","No complete exact starting profile was found.");
                Shape construction108_1Result;
                if(starts.Length==1)construction108_1Result=starts[0].Clone();
                else
                {
                    IReadOnlyList<Shape> construction108_1Inputs=starts;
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
                    construction108_1Result=new global::OCCT.TopoDS_Shape(construction108_1Value);
                    construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
                }
                var profile = construction108_1Result;
                double area=FiniteSurfaceArea(profile);
                if(Math.Abs(area-FiniteSurfaceMeasure(shortPrism,MassPropertyKind.Volume))>Math.Max(1e-7,area*1e-9))
                    throw CadMessage.Failure("Kernel.StartFacesMissPrism",$"Starting material faces do not account for the complete exact unit prism, including every hole and island: area={area:R}, volume={FiniteSurfaceMeasure(shortPrism,MassPropertyKind.Volume):R}, starts={starts.Length}.",area,FiniteSurfaceMeasure(shortPrism,MassPropertyKind.Volume),starts.Length);
                using var onSupport=profile.Common(support);
                if(area<=1e-8||Math.Abs(FiniteSurfaceArea(onSupport)-area)>Math.Max(1e-7,area*1e-9))
                    throw CadMessage.Failure("Kernel.SupportMissesStartProfile","The exact finite support does not cover the entire starting material profile.");
                var limitBounds=SurfaceFrameBounds(stop,frame);
                if(limitBounds.Min.Z<=1e-6||limitBounds.Max.Z>1_000_000)
                    throw CadMessage.Failure("Kernel.FiniteStopNotAhead","The selected finite stop must be entirely ahead of the starting plane within modeling bounds.");
                if(general)ConfirmGeneralFiniteSurface(stop,direction,options.SurfaceBranch);
                var branch=general?null:FiniteSurfaceAnalyticBranch(stop,surface.SurfaceType,direction);
                if(branch is {} startProof)
                {
                    var startRange=SurfaceFrameBounds(profile,startProof.Frame);
                    if(startRange.Max.Z>=-startProof.Radius-1e-6)
                        throw CadMessage.Failure("Kernel.StartProfileMustPrecedeEntry","The complete starting profile must precede the analytic surface entry; crossing and inside starts need a separate branch contract.");
                }
                else if(options.SurfaceBranch!=ExtrusionSurfaceBranch.Near)
                    throw CadMessage.Failure("Kernel.SingleBranchChooseNear","This directionally single-valued surface has exactly one branch; choose Near.");
                // Keep the original finite face as author identity and coverage
                // evidence; use only its private exact half-domain for construction.
                using var effectiveStop=CopyFiniteSurfaceBranchDomain(stop,branch,
                    options.SurfaceBranch??throw CadMessage.Failure("Kernel.AnalyticBranchRequired","An explicit analytic branch is required."),token);
                using var coverageSnapshot=TopologySnapshot.Create(stop);
                using var coverageStop=coverageSnapshot.CopyShape();
                token.ThrowIfCancellationRequested();
                using var plan=LimitedFeaturePlan.Create(source,profile,support,new()
                {
                    Limit=LocalFeatureLimit.Until,AddMaterial=options.Operation==ExtrusionOperation.Fuse,
                    Direction=new(direction.X,direction.Y,direction.Z)
                },until:effectiveStop);
                using var built=plan.Build();
                if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.ShapeIsValid)
                    throw CadMessage.Failure("Kernel.NativeFiniteSurfaceExtrusionFailed","Native finite surface extrusion failed: "+built.Diagnostics.Message,built.Diagnostics.Message);
                using var result=CopyOffsetSolid(built.RequireShape(),token);
                double before=FiniteSurfaceMeasure(source,MassPropertyKind.Volume),after=FiniteSurfaceMeasure(result,MassPropertyKind.Volume);
                double volumeTolerance=Math.Max(1e-6,before*1e-9);
                using var nested=source.Common(result);
                if(Math.Abs(FiniteSurfaceMeasure(nested,MassPropertyKind.Volume)-Math.Min(before,after))>volumeTolerance||
                    (options.Operation==ExtrusionOperation.Fuse?after-before:before-after)<=volumeTolerance)
                    throw CadMessage.Failure("Kernel.FiniteSurfaceExtrusionNoChange","Finite surface extrusion did not change nested material in the authored operation.");
                using var delta=options.Operation==ExtrusionOperation.Fuse?result.Cut(source):source.Cut(result);
                double length=limitBounds.Max.Z+Math.Max(1,limitBounds.Max.Z*.01);
                using var vector=new global::OCCT.gp_Vec(direction.X*length,direction.Y*length,direction.Z*length);
                using var envelope=profile.Extrude(vector);
                using var outside=delta.Cut(envelope);
                if(FiniteSurfaceMeasure(outside,MassPropertyKind.Volume)>volumeTolerance)
                    throw CadMessage.Failure("Kernel.NativeChangedOutsideProfile","Native changed material outside the complete authored directional profile.");
                using var completeStart=profile.Common(delta);
                if(Math.Abs(FiniteSurfaceArea(completeStart)-area)>Math.Max(1e-7,area*1e-9))
                    throw CadMessage.Failure("Kernel.NativeExtrusionLostStartDomain","Native extrusion did not preserve the complete starting material domain.");
                var envelopeFaces=envelope.GetFaces();var deltaFaces=delta.GetFaces();
                try
                {
                    var sides=envelopeFaces.Where(f=>!FiniteSurfaceIsProfilePlane(f,frame,length)).ToArray();
                    Shape[] permitted=[..sides,coverageStop];
                    double capArea=0;
                    foreach(var face in deltaFaces)
                    {
                        token.ThrowIfCancellationRequested();double faceArea=FiniteSurfaceArea(face);
                        double tolerance=Math.Max(1e-7,faceArea*1e-9);
                        double uncovered=FiniteSurfaceUncoveredBoundary(face,permitted,tolerance,token);
                        if(uncovered>tolerance)
                            throw CadMessage.Failure("Kernel.NativeBoundaryUncovered",$"A native boundary is neither an authored prism side/start nor completely covered by the original finite stop face: area={faceArea:R}, uncovered={uncovered:R}, budget={tolerance:R}, surface={face.GetFaceSurfaceSnapshot().SurfaceType}.",faceArea,uncovered,tolerance,face.GetFaceSurfaceSnapshot().SurfaceType);
                        using var cap=face.Common(coverageStop);double covered=FiniteSurfaceArea(cap);
                        if(covered<=tolerance)continue;
                        if(Math.Abs(covered-faceArea)>tolerance)
                            throw CadMessage.Failure("Kernel.FiniteStopPartialCap","The original finite stop only partially covers a native terminal cap.");
                        if(branch is {} capProof)
                        {
                            var bounds=SurfaceFrameBounds(face,capProof.Frame);
                            if(options.SurfaceBranch==ExtrusionSurfaceBranch.Near?bounds.Max.Z>=-1e-6:bounds.Min.Z<=1e-6)
                                throw CadMessage.Failure("Kernel.TerminalCapBranchMismatch","Native terminal cap differs from the explicitly selected analytic entry/exit branch or contains a directional tangency.");
                        }
                        capArea+=covered;
                    }
                    if(capArea<=1e-8)throw CadMessage.Failure("Kernel.NoTerminalCapProved","No complete native terminal cap was proved on the original finite stop.");
                }
                finally{foreach(var face in envelopeFaces)face?.Dispose();foreach(var face in deltaFaces)face?.Dispose();}
                using(var check=TopologySnapshot.Create(source))if(check.Fingerprint!=sourceMap.Fingerprint)
                    throw CadMessage.Failure("Kernel.SurfaceExtrusionChangedSource","Native surface extrusion changed its exact source representation.");
                using(var check=TopologySnapshot.Create(stopSource))if(check.Fingerprint!=stopMap.Fingerprint)
                    throw CadMessage.Failure("Kernel.SurfaceExtrusionChangedStop","Native surface extrusion changed its original finite stop representation.");
                token.ThrowIfCancellationRequested();using var material=extractNewBody?CopyFiniteSurfaceMaterial(delta,token):null;
                using var stored=OcctGeometryBridge.StoreShape(material??result,assets,adaptiveVolume:true);
                return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                    [new("HISTORY.UNSUPPORTED","Limited prism aggregate argument history does not prove a complete original-to-final topology map; reselect final topology explicitly."),
                     new("STYLE.UNSUPPORTED","New surface extrusion faces have no proved per-face style correspondence.")]);
            }
            finally{foreach(var face in shortFaces)face?.Dispose();}
        }
        finally{foreach(var face in sourceFaces)face?.Dispose();foreach(var face in stopFaces)face?.Dispose();}
    }
    private sealed record FiniteSurfaceBranchProof(RigidTransform3d Frame,double Radius);
    private static FiniteSurfaceBranchProof? FiniteSurfaceAnalyticBranch(Shape face,global::OCCT.GeomAbs_SurfaceType kind,Vector3d direction)
    {
        if(kind==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return null;
        // Recover the recognized analytic coefficients at an interior UV point.
        // A finite half-face need not include u=0 or u=pi. Raw parametric
        // derivatives avoid applying the selected face's reversed orientation.
        var domain=face.GetFaceSurfaceSnapshot();
        CadGuard.Finite(domain.FirstUParameter,domain.LastUParameter,
            domain.FirstVParameter,domain.LastVParameter);
        if(domain.LastUParameter-domain.FirstUParameter<=1e-8||
            domain.LastVParameter-domain.FirstVParameter<=1e-8)
            throw CadMessage.Failure("Kernel.AnalyticStopDegenerateUV","The analytic stop has a degenerate UV domain.");
        var at=face.EvaluateFaceDerivatives(
            domain.FirstUParameter+(domain.LastUParameter-domain.FirstUParameter)*.5,
            domain.FirstVParameter+(domain.LastVParameter-domain.FirstVParameter)*.5);
        var point=new Vector3d(at.Point.X,at.Point.Y,at.Point.Z);
        var du=new Vector3d(at.UDerivative.X,at.UDerivative.Y,at.UDerivative.Z);
        var dv=new Vector3d(at.VDerivative.X,at.VDerivative.Y,at.VDerivative.Z);
        double radius=kind==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere?dv.Length:du.Length;
        if(!double.IsFinite(radius)||radius<=1e-6)throw CadMessage.Failure("Kernel.AnalyticStopDegenerateRadius","The analytic stop has a degenerate radius.");
        var radial=du.Cross(dv);
        if(radial.Length<=1e-8)throw CadMessage.Failure("Kernel.AnalyticStopDegenerateDerivatives","The analytic stop has degenerate derivatives.");
        var center=point-radial.Normalized()*radius;
        var projection=direction;
        if(kind==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)
        {
            var axis=dv.Normalized();
            projection=direction-axis*axis.Dot(direction);
            if(projection.Length<=1e-8)throw CadMessage.Failure("Kernel.ExtrusionParallelToStopAxis","The extrusion direction is parallel to the cylindrical stop axis.");
            projection=projection.Normalized();
        }
        return new(new(center,NormalRotation(projection)),radius);
    }
    private static Bounds3d SurfaceFrameBounds(Shape shape,RigidTransform3d frame)
    {
        using var transform=OcctGeometryBridge.ToNative(frame.Inverse());using var local=shape.Transformed(transform);
        var bounds=local.GetBoundingBox();
        return new(new(bounds.Minimum.X,bounds.Minimum.Y,bounds.Minimum.Z),new(bounds.Maximum.X,bounds.Maximum.Y,bounds.Maximum.Z));
    }
    private static double FiniteSurfaceMeasure(Shape shape,MassPropertyKind property)
    {
        var parts=shape.GetSubShapes(property==MassPropertyKind.Area?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        try{return parts.Sum(p=>Math.Abs(p.InspectAdaptiveProperties(property,1e-11).Properties.Mass));}
        finally{foreach(var part in parts)part?.Dispose();}
    }
    private static double FiniteSurfaceArea(Shape shape)
    {
        var faces=shape.GetFaces();
        try{return faces.Sum(f=>FiniteSurfaceMeasure(f,MassPropertyKind.Area));}
        finally{foreach(var face in faces)face?.Dispose();}
    }
    private static bool FiniteSurfaceIsProfilePlane(Shape face,RigidTransform3d frame,double z)
    {
        var surface=face.GetFaceSurfaceSnapshot();
        if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return false;
        var value=face.EvaluateFace(0,0);
        var normal=new Vector3d(value.Normal.X,value.Normal.Y,value.Normal.Z);
        var point=frame.Inverse().Apply(new(value.Point.X,value.Point.Y,value.Point.Z));
        return Math.Abs(Math.Abs(normal.Dot(frame.Rotation.Rotate(Vector3d.UnitZ)))-1)<=1e-10&&Math.Abs(point.Z-z)<=1e-8;
    }
}
