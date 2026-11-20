using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.BoundaryProjection;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt.SurfaceProof;
using Vector3d=Cadoryx.Db.Vector3d;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateFiniteSpanExtrusion(ExtrudeRecipe recipe,Shape source,IAssetStore assets,
        CancellationToken token,bool extractNewBody)
    {
        try{return EvaluateFiniteSpanExtrusionCore(recipe,source,assets,token,extractNewBody);}
        catch(InvalidDataException error)
        {
            throw new CadValidationException("Finite FromUntil material proof rejected the selected limits: "+error.Message);
        }
    }

    private GeometryResult EvaluateFiniteSpanExtrusionCore(ExtrudeRecipe recipe,Shape source,IAssetStore assets,
        CancellationToken token,bool extractNewBody)
    {
        var options=recipe.Options!;var first=options.FromSurface!;
        using var accepted=CopyOffsetSolid(source,token);
        using var sourceMap=TopologySnapshot.Create(source);
        ConfirmFaceFeatureMap(sourceMap,[options.SupportFace!]);
        using var fromRoot=OcctGeometryBridge.ReadShape(first.Geometry,assets);
        using var untilRoot=OcctGeometryBridge.ReadShape(options.LimitGeometry!,assets);
        var sourceFaces=source.GetFaces();var fromFaces=fromRoot.GetFaces();var untilFaces=untilRoot.GetFaces();
        try
        {
            var support=ExactFaceMember(source,sourceFaces,options.SupportFace!.FullTopologyIndex);
            var from=ExactFaceMember(fromRoot,fromFaces,first.Selection.FullTopologyIndex);
            var until=ExactFaceMember(untilRoot,untilFaces,options.LimitFace!.FullTopologyIndex);
            // Inspect retained originals before any copied map can clear an
            // alternate evaluator. Contextual projection later retains each
            // complete root and its exact member, including dormant supports.
            foreach(var item in new[]{(Graph:fromRoot,Limit:from),(Graph:untilRoot,Limit:until)})
            {
                var limit=item.Limit;
                if(!limit.GetValidationReport(true,true).IsValid||!limit.GetSelfInterferenceReport().IsClear)
                    throw new CadValidationException("An original finite FromUntil limit is invalid or self-interfering.");
                ConfirmOriginalFiniteSpanLimit(item.Graph,limit,token);
            }
            using var fromMap=TopologySnapshot.Create(fromRoot);ConfirmFaceFeatureMap(fromMap,[first.Selection]);
            using var untilMap=TopologySnapshot.Create(untilRoot);ConfirmFaceFeatureMap(untilMap,[options.LimitFace!]);
            var normal=recipe.Placement.Rotation.Rotate(Vector3d.UnitZ);
            if(Math.Abs(NativePlanarNormal(support).Dot(normal))<1-1e-10)
                throw new CadValidationException("The complete FromUntil profile must lie in its exact planar support.");
            var direction=normal*(options.Side==ExtrusionSide.Negative?-1:1);
            using var shortPrism=BuildCompleteFiniteSurfaceStartPrism(recipe.Profile,recipe.Placement,
                (outer,holes)=>NativePlanarFaces.Create(outer,holes),token);
            var startFaces=shortPrism.GetFaces();
            try
            {
                var starts=startFaces.Where(f=>FiniteSurfaceIsProfilePlane(f,recipe.Placement,0)).ToArray();
                if(starts.Length==0)throw new CadValidationException("No complete FromUntil starting material profile.");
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
                double area=FiniteSurfaceArea(profile),budget=Math.Max(1e-7,area*1e-9);
                if(area<=1e-8||Math.Abs(area-FiniteSurfaceMeasure(shortPrism,MassPropertyKind.Volume))>budget)
                    throw new CadValidationException("FromUntil starting material omits an authored hole or island.");
                var x=recipe.Placement.Rotation.Rotate(new Vector3d(1,0,0));var y=recipe.Placement.Rotation.Rotate(new Vector3d(0,1,0));
                var origin=recipe.Placement.Translation;
                var plane=new Axis3(new(origin.X,origin.Y,origin.Z),new(normal.X,normal.Y,normal.Z),new(x.X,x.Y,x.Z),new(y.X,y.Y,y.Z));
                using var built=FiniteFromUntilNativeCandidate91.Build(source,profile,support,from,until,plane,
                    new(direction.X,direction.Y,direction.Z),options.Operation==ExtrusionOperation.Fuse,token,
                    fromGraph:fromRoot,untilGraph:untilRoot);
                using var result=extractNewBody?CopyFiniteSurfaceMaterial(built.Material,token):CopyOffsetSolid(built.Result,token);
                foreach(var item in new[]{(Shape:source,Map:sourceMap),(Shape:fromRoot,Map:fromMap),(Shape:untilRoot,Map:untilMap)})
                {
                    using var check=TopologySnapshot.Create(item.Shape);
                    if(check.Fingerprint!=item.Map.Fingerprint)
                        throw new CadValidationException("FromUntil construction changed an original source or complete limit graph.");
                }
                token.ThrowIfCancellationRequested();using var stored=OcctGeometryBridge.StoreShape(result,assets,adaptiveVolume:true);
                return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                    [new("HISTORY.UNSUPPORTED","Native FromUntil aggregate history does not prove a complete original-to-final map; reselect final topology explicitly."),
                     new("STYLE.UNSUPPORTED","FromUntil result faces have no proved per-face style correspondence.")]);
            }
            finally{foreach(var face in startFaces)face?.Dispose();}
        }
        finally
        {
            foreach(var face in sourceFaces)face?.Dispose();foreach(var face in fromFaces)face?.Dispose();foreach(var face in untilFaces)face?.Dispose();
        }
    }

    private static void ConfirmOriginalFiniteSpanLimit(Shape originalGraph,Shape exactMember,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool handled=false;
        TryConfirmOriginalAnalyticSpanLimit(originalGraph,exactMember,token,ref handled);
        if(handled)return;
        if(FreeformAuthoring.InspectOriginalSurfaceRepresentation(exactMember).HasAlternateEvaluator)
            throw new CadValidationException("An original FromUntil surface uses an alternate evaluator.");
        _=FreeformAuthoring.InspectOriginalFacePCurveRepresentations(exactMember);
    }

    // Source-only integration seam. With qualified91 this optional method has
    // no implementation, so all prior original coefficient guards still run.
    static partial void TryConfirmOriginalAnalyticSpanLimit(Shape originalGraph,Shape exactMember,
        CancellationToken token,ref bool handled);
}
