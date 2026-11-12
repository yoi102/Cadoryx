using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using OcctSharp;

internal static class MulticopyHistoryCapabilityProbe
{
    internal static int Run(string[] args)
    {
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        var results=new List<object>();bool passed=true;
        void Probe(string name,Func<object> run)
        {try{results.Add(new{name,passed=true,detail=run()});}catch(Exception error){passed=false;results.Add(new{name,passed=false,error=error.ToString()});}}
        var modeling=typeof(BooleanHistoryModeling).Assembly;
        var historyApi=modeling.GetType("global::Cadoryx.NativeOcct.ShapeHistoryModeling");
        bool transformAvailable=historyApi?.GetMethods(BindingFlags.Public|BindingFlags.Static).Any(m=>m.Name=="Transform"&&m.ReturnType==typeof(LocalFeatureResult))==true;
        bool compoundAvailable=historyApi?.GetMethods(BindingFlags.Public|BindingFlags.Static).Any(m=>m.Name=="Compound"&&m.ReturnType==typeof(LocalFeatureResult))==true;
        Probe("locked-public-contract-inventory",()=>new{
            assembly=modeling.FullName,transformAvailable,compoundAvailable,
            shapeTransformReturn=typeof(Shape).GetMethod("Transformed",[typeof(global::OCCT.gp_Trsf)])!.ReturnType.FullName,
            compoundReturn=typeof(global::OCCT.TopoDS_Compound).GetMethod("ToShape")!.ReturnType.FullName,
            limitation="Shape-only transforms and compounds do not publish complete source/result correspondence. CopyTransformedDefinition publishes a label, not full topology history."});
        foreach(bool reflected in new[]{false,true})Probe("actual-compound-membership-"+(reflected?"reflection":"rigid"),()=>
        {
            using var source=NativePrimitiveFixtures.CreateBox(4,3,2);using var before=TopologySnapshot.Create(source);
            using var native=reflected?global::Cadoryx.NativeOcct.NativePlacement.PlaneMirror(0,0,0,0,0,1):global::Cadoryx.NativeOcct.NativePlacement.TranslationAndRotation(7,0,0);
            using var copy=source.Transformed(native);using var compound=NativeConstructionFixtures.CreateCompound([source,copy]);
            using var map=TopologySnapshot.Create(compound);var members=new HashSet<int>();int independentCopiesRejected=0;
            foreach(var kind in new[]{global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX})
            {
                var items=compound.GetSubShapes(kind);
                try{foreach(var item in items){int index=NativeTopologyEditing.FindTopologyIndex(compound,item);Require(index>=0&&map.Topology[index].Kind==kind,"Actual native member missing.");members.Add(index);}}
                finally{foreach(var item in items)item.Dispose();}
            }
            foreach(var slot in map.Topology.Where(t=>t.Kind is global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE or global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX))
            {using var detached=map.CopySubshape(slot.Selection);Require(NativeTopologyEditing.FindTopologyIndex(compound,detached)<0,"Independent repaired shape mistaken for compound membership.");independentCopiesRejected++;}
            Require(members.Count==map.Topology.Count(t=>t.Kind is global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE or global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX),"Incomplete member graph.");
            using var after=TopologySnapshot.Create(source);Require(before.Fingerprint==after.Fingerprint,"Compound mutated source.");
            return new{members=members.Count,independentCopiesRejected,sourceUnchanged=true,transformHistoryAvailable=transformAvailable};
        });
        foreach(double spacing in new[]{2d,7d})Probe("owned-boolean-complete-source-graph-"+spacing,()=>
        {
            using var box=NativePrimitiveFixtures.CreateBox(4,3,2);using var source=TopologySnapshot.Create(box);
            using var moved=box.Transformed(ShapeTransform.CreateTranslation(spacing,0,0));using var tool=TopologySnapshot.Create(moved);
            using var operation=BooleanHistoryModeling.Build(TopologyBooleanOperation.Fuse,[source,tool]);
            var shape=operation.RequireShape();Require(operation.Diagnostics.GroupSupport.HasFlag(LocalFeatureGroupSupport.Evolution),"Native history unavailable.");
            using var result=TopologySnapshot.Create(shape);
            for(int argument=0;argument<2;argument++)
            foreach(var slot in (argument==0?source:tool).Topology.Where(t=>t.Kind is global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE or global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX))
            {
                var rows=operation.History.Where(h=>h.Source is {} s&&s.PlanId==operation.PlanId&&s.ArgumentIndex==argument&&s.TopologyIndex==slot.Selection.Index&&s.Kind==slot.Kind).ToArray();
                Require(rows.Length>0,"Missing complete input history slot.");
                foreach(var row in rows.Where(h=>h.ResultTopologyIndex.HasValue))Require(result.Topology[row.ResultTopologyIndex!.Value].Kind==row.Shape!.Kind,"Wrong result topology kind.");
            }
            double expected=spacing<4?(4+spacing)*3*2:48;
            Require(Math.Abs(shape.InspectAdaptiveVolumeProperties(1e-10).Properties.Mass-expected)<1e-6,"Wrong fused volume.");
            using var after=TopologySnapshot.Create(box);Require(source.Fingerprint==after.Fingerprint,"Boolean mutated source.");
            return new{historyRows=operation.History.Count,volume=expected,completeInputs=true,transformOriginStillUnproven=!transformAvailable};
        });
        var loaded=Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Where(m=>Path.GetDirectoryName(m.FileName)?.EndsWith(Path.DirectorySeparatorChar+"occt",StringComparison.OrdinalIgnoreCase)==true)
            .Select(m=>new{path=m.FileName,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(m.FileName)))}).OrderBy(m=>m.path).ToArray();
        File.WriteAllText(Path.Combine(folder,"result.json"),JsonSerializer.Serialize(new{passed,total=results.Count,results,nativeModules=loaded,
            transformAvailable,compoundAvailable,multicopyHistoryReady=transformAvailable&&compoundAvailable,
            scope="Locked public SDK inventory and exact membership/Boolean prerequisites only; no application or style inheritance completion claim."},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("MULTICOPY_CAPABILITY_COMPLETE passed="+passed+" transform="+transformAvailable+" compound="+compoundAvailable);return passed?0:1;
    }
    private static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
}
