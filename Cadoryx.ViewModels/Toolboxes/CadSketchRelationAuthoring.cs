using System.Text.Json;
using Cadoryx.Commands;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Sketching;
using static Cadoryx.ViewModels.Toolboxes.CadAgentParameterTools;
using static Cadoryx.ViewModels.Toolboxes.CadAgentJsonShapes;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>Sets or deletes one of the relations of <see cref="SketchRelationAuthoring"/>; the solve is part of the edit.</summary>
internal static class CadSketchRelationAuthoring
{
    internal static async Task<string> ApplyAsync(CadDocumentViewModel document,JsonElement args,string action,CancellationToken token,DocumentCommandExpectation? expectation=null)
    {
        token.ThrowIfCancellationRequested();
        if(action is not ("set_relation" or "delete_relation"))throw new ArgumentException("Unknown sketch relation action.");
        RequireFields(args,["action",..expectation is null?new[]{"documentId","stateId"}:[],"id","revision","constraintId",..action=="set_relation"?new[]{"relation","seeds","distanceMm","enabled"}:[]]);
        var before=document.Session.Snapshot;var expected=expectation??new DocumentCommandExpectation(new(RequiredGuid(args,"documentId")),new(RequiredGuid(args,"stateId")));
        expected.Validate(before);var sketch=before.Sketches.GetValueOrDefault(new(RequiredGuid(args,"id")))??throw new ArgumentException("Exact sketch is missing.");
        if(sketch.Revision!=RequiredGuid(args,"revision"))throw new StaleDocumentException();
        SketchConstraint? old=null;
        if(args.TryGetProperty("constraintId",out _))
            old=sketch.Constraints.SingleOrDefault(c=>c.Id.Value==RequiredGuid(args,"constraintId")&&SketchGeometricRelations.Is(c))??throw new ArgumentException("Exact sketch relation is missing.");
        var constraints=sketch.Constraints;SketchConstraintId resultId;
        if(action=="delete_relation")
        {
            if(old is null)throw new ArgumentException("Deleting a relation requires constraintId.");
            resultId=old.Id;constraints=constraints.Remove(old);
        }
        else
        {
            string kind=RequiredString(args,"relation",32);
            if(!SketchRelationAuthoring.Kinds.Contains(kind))throw new ArgumentException("Unknown relation; use "+string.Join(", ",SketchRelationAuthoring.Kinds)+".");
            if(!args.TryGetProperty("seeds",out var input)||input.ValueKind!=JsonValueKind.Array||input.GetArrayLength()!=SketchRelationAuthoring.Targets(kind))
                throw new ArgumentException($"{kind} needs seeds with {SketchRelationAuthoring.Targets(kind)} exact entity IDs.");
            var targets=input.EnumerateArray().Select(item=>item.ValueKind==JsonValueKind.String&&Guid.TryParse(item.GetString(),out var value)&&value!=Guid.Empty?
                new SketchEntityId(value):throw new ArgumentException("Each target must be an exact entity GUID.")).ToArray();
            double? dimension=null;
            if(args.TryGetProperty("distanceMm",out var d))
            {
                if(!SketchRelationAuthoring.HasValue(kind)||d.ValueKind!=JsonValueKind.Number||!d.TryGetDouble(out var mm)||!double.IsFinite(mm)||mm<=0)
                    throw new ArgumentException("distanceMm must be a positive number and belongs to PointLineDistance and the ellipse axes only.");
                dimension=mm;
            }
            bool enabled=true;
            if(args.TryGetProperty("enabled",out var e))
            {if(e.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new ArgumentException("Expected boolean enabled.");enabled=e.GetBoolean();}
            var relation=SketchRelationAuthoring.Create(sketch,kind,targets,dimension,old?.Id) with{IsEnabled=enabled};
            resultId=relation.Id;constraints=old is null?constraints.Add(relation):constraints.Replace(old,relation);
        }
        bool changed=!sketch.Constraints.SequenceEqual(constraints);
        if(changed)await document.Session.ExecuteAsync(new UpsertSketchCommand(sketch with{Constraints=constraints},
            new ManagedSketchConstraintSolver(document.GeometryKernel as IExactSketchExpressionRegions,document.GeometryKernel as ISketchExpressionRegionVerifier)),token,expected);
        var after=document.Session.Snapshot;var current=after.Sketches[sketch.Id];
        return JsonSerializer.Serialize(new SketchConstraintReply(success:true,action:action,changed:changed,id:sketch.Id.ToString(),constraintId:resultId.ToString(),revision:current.Revision,
            documentId:after.Id.ToString(),stateId:after.StateId.ToString()),CadAgentJson.Plain);
    }
}
