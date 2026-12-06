using System.Text.Json;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Sketching;
using static Cadoryx.ViewModels.Toolboxes.CadAgentParameterTools;
using Cadoryx.Editor.Sketches;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Sketches;

namespace Cadoryx.ViewModels.Toolboxes;

internal static class CadSketchOffsetAuthoring
{
    internal static async Task<string> ApplyAsync(CadDocumentViewModel document,JsonElement args,string action,
        CancellationToken token,DocumentCommandExpectation? expectation=null)
    {
        token.ThrowIfCancellationRequested();
        if(document.IsReadOnly||document.IsClosingRequested)throw new InvalidOperationException("The active document cannot be edited.");
        if(action is not ("offset_sketch_loop" or "offset_sketch_regions"))throw new ArgumentException("Unknown sketch offset action.");
        RequireFields(args,["action",..expectation is null?new[]{"documentId","stateId"}:[],"sketchId","revision","seeds","distanceMm","join","corners"]);
        var before=document.Session.Snapshot;
        var expected=expectation??new DocumentCommandExpectation(new(RequiredGuid(args,"documentId")),new(RequiredGuid(args,"stateId")));
        expected.Validate(before);
        var sketch=before.Sketches.GetValueOrDefault(new(RequiredGuid(args,"sketchId")))??throw new ArgumentException("Exact sketch is missing.");
        if(sketch.Revision!=RequiredGuid(args,"revision"))throw new StaleDocumentException();
        if(!args.TryGetProperty("seeds",out var input)||input.ValueKind!=JsonValueKind.Array||input.GetArrayLength() is <1 or >256)
            throw new ArgumentException("Seeds must contain 1 to 256 exact source author IDs.");
        if(action=="offset_sketch_loop"&&input.GetArrayLength()!=1)throw new ArgumentException("A single-loop offset requires exactly one seed.");
        var seeds=input.EnumerateArray().Select(item=>item.ValueKind==JsonValueKind.String&&Guid.TryParse(item.GetString(),out var value)&&value!=Guid.Empty?
            new SketchEntityId(value):throw new ArgumentException("Each seed must be an exact nonempty author GUID.")).ToArray();
        if(!args.TryGetProperty("distanceMm",out var distance)||distance.ValueKind!=JsonValueKind.Number||
           !distance.TryGetDouble(out var mm)||!double.IsFinite(mm))throw new ArgumentException("Distance must be a finite number in mm.");
        static SketchOffsetJoin Join(JsonElement value)=>value.ValueKind==JsonValueKind.String?value.GetString() switch
            {"Miter"=>SketchOffsetJoin.Miter,"Round"=>SketchOffsetJoin.Round,"Bevel"=>SketchOffsetJoin.Bevel,
                _=>throw new ArgumentException("Join must be Miter, Round or Bevel.")}:throw new ArgumentException("Join must be a string.");
        var join=args.TryGetProperty("join",out var selected)?Join(selected):SketchOffsetJoin.Miter;
        var corners=new Dictionary<SketchEntityId,SketchOffsetJoin>();
        if(args.TryGetProperty("corners",out var list))
        {
            if(list.ValueKind!=JsonValueKind.Array||list.GetArrayLength()>256)throw new ArgumentException("Corners must be an array of at most 256 {point,join}.");
            foreach(var item in list.EnumerateArray())
            {
                if(item.ValueKind!=JsonValueKind.Object||item.EnumerateObject().Count()!=2||!item.TryGetProperty("join",out var own)||!item.TryGetProperty("point",out var at)||
                   at.ValueKind!=JsonValueKind.String||!Guid.TryParse(at.GetString(),out var point)||!corners.TryAdd(new(point),Join(own)))
                    throw new ArgumentException("Each corner needs exactly one point GUID, named once, and its join.");
            }
        }
        // Loops with curves other than lines, arcs and circles need the exact expression operation and stay associated.
        if(SketchExpressionRegionSelection.Select(sketch,seeds).SelectMany(l=>l).Any(s=>!sketch.Lines.Any(c=>c.Id==s.Id)&&!sketch.Arcs.Any(c=>c.Id==s.Id)&&!sketch.Circles.Any(c=>c.Id==s.Id)))
        {
            var kernel=document.GeometryKernel as IExactSketchExpressionRegions??throw new NotSupportedException("Exact region offsets are unavailable.");
            var authored=await Task.Run(()=>SketchRegionOffsetAuthoring.Create(sketch,seeds,mm,(SketchRegionAuthorJoin)join,kernel,
                corners.ToDictionary(c=>c.Key,c=>(SketchRegionAuthorJoin)c.Value)),token);
            token.ThrowIfCancellationRequested();
            await document.Session.ExecuteAsync(new UpsertSketchCommand(authored.Sketch,new ManagedSketchConstraintSolver(kernel,document.GeometryKernel as ISketchExpressionRegionVerifier)),token,expected);
            var done=document.Session.Snapshot;var stored=done.Sketches[sketch.Id];var group=stored.RegionOffsets.Single(g=>g.Id==authored.Group);
            return JsonSerializer.Serialize(new RegionOffsetReply(success:true,action:action,changed:true,sketchId:sketch.Id.ToString(),revision:stored.Revision,
                documentId:done.Id.ToString(),stateId:done.StateId.ToString(),distanceMm:mm,join:join.ToString(),associated:true,regionGroupId:group.Id,
                boundaries:group.Loops.Select((l,index)=>new RegionBoundaryItem(index:index,depth:l.Depth,parent:l.Parent,source:group.Sources[index].Select(v=>v.Entity.ToString()),created:l.Outputs.Select(o=>o.Curve.ToString()))),
                roots:SketchRegionAuthorModel.Roots(stored,group.Id).Select(Describe)),CadAgentJson.Plain);
        }
        var result=SketchRegionOffset.Create(sketch,seeds,mm,join,corners);
        token.ThrowIfCancellationRequested();
        await document.Session.ExecuteAsync(new UpsertSketchCommand(result.Sketch,new ManagedSketchConstraintSolver()),token,expected);
        var after=document.Session.Snapshot;var current=after.Sketches[sketch.Id];
        return JsonSerializer.Serialize(new LoopOffsetReply(success:true,action:action,changed:true,sketchId:sketch.Id.ToString(),revision:current.Revision,
            documentId:after.Id.ToString(),stateId:after.StateId.ToString(),distanceMm:mm,join:join.ToString(),associated:false,
            boundaries:result.Boundaries.Select((b,index)=>new LoopBoundaryItem(index:index,depth:b.Depth,parent:b.Parent,source:Describe(b.Source),created:Describe(b.Created))),
            roots:result.Roots.Select(Describe)),CadAgentJson.Plain);
    }
    private static object Describe(SketchRegionReference reference)=>new OffsetTreeNode
(
        circleId:reference.CircleId?.ToString(),polygonLineIds:reference.PolygonLineIds.Select(id=>id.ToString()),
        mixedCurveIds:reference.MixedCurveIds.Select(id=>id.ToString()),children:reference.Children.Select(Describe)
);
    internal sealed record RegionOffsetReply(bool success,string action,bool changed,string sketchId,Guid revision,string documentId,string stateId,double distanceMm,string join,bool associated,Guid regionGroupId,IEnumerable<RegionBoundaryItem> boundaries,IEnumerable<object> roots);
    internal sealed record RegionBoundaryItem(int index,int depth,int? parent,IEnumerable<string> source,IEnumerable<string> created);
    internal sealed record LoopOffsetReply(bool success,string action,bool changed,string sketchId,Guid revision,string documentId,string stateId,double distanceMm,string join,bool associated,IEnumerable<LoopBoundaryItem> boundaries,IEnumerable<object> roots);
    internal sealed record LoopBoundaryItem(int index,int depth,int? parent,object source,object created);
    internal sealed record OffsetTreeNode(string? circleId,IEnumerable<string> polygonLineIds,IEnumerable<string> mixedCurveIds,IEnumerable<object> children);
}
