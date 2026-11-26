using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    private static void RequireFaceFeatureSolid(Shape shape,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var topology=shape.GetTopologySummary();var validation=shape.GetValidationReport(geometryChecks:true,exact:true);
        var interference=shape.GetSelfInterferenceReport();double volume=AuthoringMeasure(shape,MassPropertyKind.Volume);
        if(shape.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID||!validation.IsValid||!interference.IsClear||topology.UniqueCounts.SolidCount!=1||volume<=1e-9)
            throw CadMessage.Failure("Kernel.OffsetNeedsValidSolid",$"Face or solid offset authoring requires one exact valid solid without native self-interference. Kind={shape.ShapeType()}; solids={topology.UniqueCounts.SolidCount}; exactValid={validation.IsValid}; selfClear={interference.IsClear}; volume={volume:R}.",shape.ShapeType(),topology.UniqueCounts.SolidCount,validation.IsValid,interference.IsClear,volume);
        token.ThrowIfCancellationRequested();
    }
    /// <summary>The one solid of a shape that holds nothing else; booleans leave it inside a compound. Its faces stay members of the shape.</summary>
    private static Shape OnlySolid(Shape shape,CancellationToken token)
    {
        using(CopyOffsetSolid(shape,token)){}
        using var solids=new global::OCCT.TopExp_Explorer(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,global::OCCT.TopAbs_ShapeEnum.TopAbs_SHAPE);
        using var current=solids.Current();return new Shape(current);
    }
    private static void ConfirmFaceFeatureMap(TopologySnapshot map,IEnumerable<ExactTopologySelection> faces)
    {
        foreach(var face in faces)
            if(!IsTopologySelectionAdapter(face.AdapterVersion)||face.Fingerprint!=map.Fingerprint||
                face.FullTopologyIndex>=map.Topology.Count||map.Topology[face.FullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
                throw CadMessage.Failure("Kernel.StudyFaceSourceDiffers","Selected face differs from its exact native source map. Reselect explicitly.");
    }
    private GeometryResult EvaluateShell(ShellRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var solid=OnlySolid(shape,token);
        using var map=TopologySnapshot.Create(shape);ConfirmFaceFeatureMap(map,FaceFeatureRecipes.Faces(recipe));
        var faces=shape.GetFaces();
        try
        {
            var members=faces.ToDictionary(f=>NativeTopologyEditing.FindTopologyIndex(shape,f));
            var closing=recipe.ClosingFaces.Select(f=>members.GetValueOrDefault(f.FullTopologyIndex)??throw CadMessage.Failure("Kernel.ClosingFaceNotInSource","Closing face is not a native member of its selected source.")).ToArray();
            using var result=recipe.FaceThicknesses.IsEmpty&&!recipe.SharpCorners?solid.MakeThickSolid(closing,recipe.Outward?recipe.Thickness:-recipe.Thickness):
                OffsetSolid(solid,recipe.Outward?recipe.Thickness:-recipe.Thickness,recipe.SharpCorners,closing,recipe.FaceThicknesses.Select(t=>
                    (members.GetValueOrDefault(t.Face.FullTopologyIndex)??throw CadMessage.Failure("Kernel.WallFaceNotInSource","A wall face is not a native member of its selected source."),recipe.Outward?t.Thickness:-t.Thickness)),token);
            RequireFaceFeatureSolid(result,token);
            using var common=shape.Common(result);double overlap=AuthoringMeasure(common,MassPropertyKind.Volume),before=AuthoringMeasure(shape,MassPropertyKind.Volume),after=AuthoringMeasure(result,MassPropertyKind.Volume);
            double tolerance=Math.Max(1e-6,before*1e-7);
            if(before-overlap<=tolerance||(!recipe.Outward&&Math.Abs(after-overlap)>tolerance)||(recipe.Outward&&after-overlap<=tolerance))
                throw CadMessage.Failure("Kernel.ShellDirectionMismatch","Shell did not remove source material or differs from its authored offset direction.");
            double direction=recipe.Outward?1:-1;
            var traced=OffsetHistoryModeling.Build(map,direction*recipe.Thickness,recipe.SharpCorners,recipe.ClosingFaces.Select(f=>map.Select(f.FullTopologyIndex)).ToArray(),
                recipe.FaceThicknesses.Select(t=>(map.Select(t.Face.FullTopologyIndex),direction*t.Thickness)).ToArray());
            if(SameOffsetResult(traced,result,token)&&FinishTraced(recipe.Source,map,traced,assets,token) is {} finished)return finished;
            token.ThrowIfCancellationRequested();using var stored=OcctGeometryBridge.StoreShape(result,assets);
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),[new("HISTORY.UNSUPPORTED","Shell original-to-final topology history is unavailable; select final topology explicitly.")]);
        }
        finally{foreach(var face in faces)face?.Dispose();}
    }
    /// <summary>The traced operation is the accepted one: one valid solid of the same volume and topology. Disposes it otherwise.</summary>
    private static bool SameOffsetResult(LocalFeatureResult traced,Shape accepted,CancellationToken token,bool compound=false)
    {
        bool same=false;
        try
        {
            if(!traced.Diagnostics.AlgorithmDone||!traced.Diagnostics.ShapeIsValid)return false;
            var shape=traced.RequireShape();
            if(!compound&&shape.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)return false;
            double a=AuthoringMeasure(shape,MassPropertyKind.Volume),b=AuthoringMeasure(accepted,MassPropertyKind.Volume);
            token.ThrowIfCancellationRequested();
            return same=Math.Abs(a-b)<=Math.Max(1e-6,b*1e-7)&&shape.GetTopologySummary().UniqueCounts.FaceCount==accepted.GetTopologySummary().UniqueCounts.FaceCount&&
                shape.GetValidationReport(geometryChecks:true,exact:true).IsValid&&shape.GetSelfInterferenceReport().IsClear;
        }
        finally{if(!same)traced.Dispose();}
    }
    /// <summary>Offset of a solid, or the wall it leaves behind when some faces are opened; single faces may move by their own distance.</summary>
    private static Shape OffsetSolid(Shape shape,double distance,bool sharp,IReadOnlyList<Shape> open,IEnumerable<(Shape Face,double Distance)> own,CancellationToken token)
    {
        using var offset=new global::OCCT.BRepOffset_MakeOffset();
        offset.Initialize(shape,distance,1e-7,global::OCCT.BRepOffset_Mode.BRepOffset_Skin,false,false,sharp?global::OCCT.GeomAbs_JoinType.GeomAbs_Intersection:global::OCCT.GeomAbs_JoinType.GeomAbs_Arc,open.Count>0,false);
        foreach(var f in open){using var face=global::OCCT.TopoDSFunctions.Face(f);offset.AddFace(face);}
        foreach(var (f,d) in own){using var face=global::OCCT.TopoDSFunctions.Face(f);offset.SetOffsetOnFace(face,d);}
        token.ThrowIfCancellationRequested();
        using(var progress=new global::OCCT.Message_ProgressRange()){if(open.Count>0)offset.MakeThickSolid(progress);else offset.MakeOffsetShape(progress);}
        if(!offset.IsDone())throw CadMessage.Failure("Kernel.OffsetCannotBuild",$"The offset cannot be built here (OCCT offset error {offset.Error()}); try a smaller distance.",offset.Error());
        using var built=offset.Shape();return new Shape(built);
    }
    private GeometryResult EvaluateDraft(DraftRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var accepted=CopyOffsetSolid(shape,token);using var map=TopologySnapshot.Create(shape);ConfirmFaceFeatureMap(map,recipe.Programs.Select(p=>p.Face));
        var native=FaceDraftRecipe.Create(map,recipe.Programs.Select(p=>
        {
            var origin=p.NeutralPlane.Translation;var normal=p.NeutralPlane.Rotation.Rotate(Vector3d.UnitZ);var pull=p.PullDirection;
            return new FaceDraftProgram(map.Select(p.Face.FullTopologyIndex),p.Angle,new(pull.X,pull.Y,pull.Z),new(origin.X,origin.Y,origin.Z),new(normal.X,normal.Y,normal.Z),
                p.Propagation==FaceDraftPropagation.SelectedFaceOnly?DraftPropagation.SelectedFaceOnly:DraftPropagation.NativeTangentChain);
        }));
        using(var preflight=native.Preflight(map)){if(!preflight.Diagnostics.Ready)throw CadMessage.Failure("Kernel.DraftPreflightFailed","Draft preflight failed: "+preflight.Diagnostics.Message,preflight.Diagnostics.Message);}
        var result=native.Build(map);
        try
        {
            if(!result.Diagnostics.AlgorithmDone||!result.Diagnostics.ShapeIsValid)throw CadMessage.Failure("Kernel.DraftIncomplete","Draft did not complete: "+result.Diagnostics.Message,result.Diagnostics.Message);
            using(CopyOffsetSolid(result.RequireShape(),token)){}return FinishLocal(recipe.Source,map,result,assets,token);
        }
        catch{result?.Dispose();throw;}
    }
}
