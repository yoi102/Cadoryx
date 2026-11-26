using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateSolidOffset(SolidOffsetRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var input=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var source=CopyOffsetSolid(input,token);
        using var candidate=recipe.SharpCorners?OffsetSolid(source,recipe.Distance,true,[],[],token):source.Offset(recipe.Distance);using var result=CopyOffsetSolid(candidate,token);
        double before=AuthoringMeasure(source,MassPropertyKind.Volume),after=AuthoringMeasure(result,MassPropertyKind.Volume);
        using var common=source.Common(result);double overlap=AuthoringMeasure(common,MassPropertyKind.Volume);
        double tolerance=Math.Max(1e-6,Math.Max(before,after)*1e-7);
        if(Math.Abs(after-before)<=tolerance||Math.Abs(overlap-Math.Min(before,after))>tolerance||
            recipe.Distance>0&&after<=before||recipe.Distance<0&&after>=before)
            throw CadMessage.Failure("Kernel.SolidOffsetNotNested","Solid offset did not produce nested material in its authored direction.");
        token.ThrowIfCancellationRequested();
        if(!recipe.Hollow)
        {
            using var map=TopologySnapshot.Create(input);
            var traced=OffsetHistoryModeling.Build(map,recipe.Distance,recipe.SharpCorners,[],[]);
            if(SameOffsetResult(traced,result,token)&&FinishTraced(recipe.Source,map,traced,assets,token,null,
                new CadDiagnostic("STYLE.UNSUPPORTED","Body appearance and material are retained; source per-face styles cannot be proven across solid offset.")) is {} finished)return finished;
        }
        using var wall=recipe.Hollow?HollowWall(recipe.Distance>0?result:source,recipe.Distance>0?source:result,token):null;
        using var stored=OcctGeometryBridge.StoreShape(wall??result,assets);
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [new("HISTORY.UNSUPPORTED","Solid offset original-to-final topology history is unavailable; select final topology explicitly."),
             new("STYLE.UNSUPPORTED","Body appearance and material are retained; source per-face styles cannot be proven across solid offset.")]);
    }
    /// <summary>The outer solid with the inner one as a closed cavity.</summary>
    private static Shape HollowWall(Shape outer,Shape inner,CancellationToken token)
    {
        using var cut=outer.Cut(inner);var wall=CopyOffsetSolid(cut,token);
        double expected=AuthoringMeasure(outer,MassPropertyKind.Volume)-AuthoringMeasure(inner,MassPropertyKind.Volume);
        if(Math.Abs(AuthoringMeasure(wall,MassPropertyKind.Volume)-expected)>Math.Max(1e-6,expected*1e-7)||wall.GetTopologySummary().UniqueCounts.ShellCount!=2)
        {wall.Dispose();throw CadMessage.Failure("Kernel.HollowBodyNotOneWall","The hollow body is not one wall around one closed cavity.");}
        return wall;
    }
    private static Shape CopyOffsetSolid(Shape shape,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(shape.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID){RequireFaceFeatureSolid(shape,token);return shape.Clone();}
        var summary=shape.GetTopologySummary();
        if(shape.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPOUND||summary.UniqueCounts.SolidCount!=1||summary.OccurrenceCounts.SolidCount!=1||
            summary.UniqueCounts.CompSolidCount!=0||!shape.GetValidationReport(true,true).IsValid||!shape.GetSelfInterferenceReport().IsClear)
            throw CadMessage.Failure("Kernel.SolidOffsetNeedsSingleSolid","Solid offset requires a single exact solid, optionally inside compound wrappers.");
        using var map=TopologySnapshot.Create(shape);var member=map.Topology.Single(p=>p.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        var solid=map.CopySubshape(member.Selection);
        try
        {
            var child=solid.GetTopologySummary();
            // Removing only compound containers must preserve every lower topology kind and its occurrence count.
            // SDK occurrence summaries count the root a second time; source solid occurrence==1 is checked above.
            // This rejects loose faces/edges/vertices and repeated members instead of silently discarding them.
            if(summary.UniqueCounts with{CompoundCount=0}!=child.UniqueCounts with{CompoundCount=0}||
                summary.OccurrenceCounts with{CompoundCount=0,SolidCount=0}!=child.OccurrenceCounts with{CompoundCount=0,SolidCount=0})
                throw CadMessage.Failure("Kernel.SolidOffsetExtraTopology",$"Solid offset source contains topology outside its sole solid. SourceUnique={summary.UniqueCounts}; childUnique={child.UniqueCounts}; sourceOccurrences={summary.OccurrenceCounts}; childOccurrences={child.OccurrenceCounts}.",summary.UniqueCounts,child.UniqueCounts,summary.OccurrenceCounts,child.OccurrenceCounts);
            RequireFaceFeatureSolid(solid,token);return solid;
        }
        catch{solid?.Dispose();throw;}
    }
}
