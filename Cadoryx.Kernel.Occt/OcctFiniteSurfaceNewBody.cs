using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateFiniteSurfaceNewBody(ExtrudeRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();var options=recipe.Options!;
        RequireSupportedFiniteSurfaceAuthor(options);
        if(options.Operation!=ExtrusionOperation.NewBody||options.Termination!=ExtrusionTermination.FiniteSurface)
            throw CadMessage.Failure("Kernel.ExpectedIndependentFiniteExtrusion","Expected an independent finite surface extrusion.");
        // The existing native Until builder needs a base and a member support.
        // Use one private exact box strictly behind the authored starting plane.
        // Only its proved added material becomes the independent output. Native
        // failure or any finite-domain proof failure has no alternate path.
        using var unit=Create(new ExtrudeRecipe(recipe.Profile,1,recipe.Placement),assets,token);
        var bounds=SurfaceFrameBounds(unit,recipe.Placement);
        var placement=recipe.Placement*RigidTransform3d.Translate(bounds.Min.X-1,bounds.Min.Y-1,
            options.Side==ExtrusionSide.Positive?-1:0);
        using var seed=Create(new BoxRecipe(bounds.Max.X-bounds.Min.X+2,bounds.Max.Y-bounds.Min.Y+2,1,placement),assets,token);
        using var staged=OcctGeometryBridge.StoreShape(seed,assets);using var map=TopologySnapshot.Create(seed);
        var faces=seed.GetFaces();
        try
        {
            var support=faces.Single(f=>FiniteSurfaceIsProfilePlane(f,recipe.Placement,0));
            int index=NativeTopologyEditing.FindTopologyIndex(seed,support);
            var selection=new ExactTopologySelection(options.LimitFace!.DocumentId,FeatureId.New(),staged.Geometry.Revision,
                staged.Geometry.AssetId,map.Fingerprint,index,HistoryShapeKind.Face,HistoryAdapterVersion);
            var internalRecipe=recipe with{Options=options with{Operation=ExtrusionOperation.Fuse,Source=staged.Geometry,SupportFace=selection}};
            internalRecipe.Validate();token.ThrowIfCancellationRequested();
            return EvaluateFiniteSurfaceExtrusion(internalRecipe,seed,assets,token,extractNewBody:true);
        }
        finally{foreach(var face in faces)face?.Dispose();}
    }

    private static Shape CopyFiniteSurfaceMaterial(Shape shape,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(shape.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID){RequireFaceFeatureSolid(shape,token);return shape.Clone();}
        var summary=shape.GetTopologySummary();
        if(shape.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPOUND||summary.UniqueCounts.SolidCount<1||
            summary.UniqueCounts.SolidCount!=summary.OccurrenceCounts.SolidCount||summary.UniqueCounts.CompSolidCount!=0||
            !shape.GetValidationReport(true,true).IsValid||!shape.GetSelfInterferenceReport().IsClear)
            throw CadMessage.Failure("Kernel.IndependentMaterialNotSolids","Independent finite surface material must contain complete noninterfering exact solids.");
        var solids=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        try
        {
            foreach(var solid in solids){token.ThrowIfCancellationRequested();RequireFaceFeatureSolid(solid,token);}
            IReadOnlyList<Shape> construction108_1Inputs=solids;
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
            using var covered=new global::OCCT.TopoDS_Shape(construction108_1Value);
            construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
            var cover=covered.GetTopologySummary();
            if(summary.UniqueCounts with{CompoundCount=0}!=cover.UniqueCounts with{CompoundCount=0}||
                summary.OccurrenceCounts with{CompoundCount=0}!=cover.OccurrenceCounts with{CompoundCount=0})
                throw CadMessage.Failure("Kernel.IndependentMaterialLooseTopology","Independent finite surface material has repeated or loose topology outside its complete solids.");
            return shape.Clone();
        }
        finally{foreach(var solid in solids)solid?.Dispose();}
    }
}
