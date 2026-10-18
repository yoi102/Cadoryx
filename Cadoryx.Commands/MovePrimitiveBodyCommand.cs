using Cadoryx.Db;

namespace Cadoryx.Commands;

/// <summary>Moves a uniquely instanced primitive in its part, leaving the component placement intact.</summary>
public sealed class MovePrimitiveBodyCommand(OccurrencePath path,BodyId bodyId,GeometryRevisionId revision,
    RigidTransform3d worldDelta,double? snapSpacing=null):ICadDocumentCommand
{
    public string Name=>Cadoryx.Lang.Strings.Strings.MoveBody;
    public static bool CanMove(DocumentSnapshot snapshot,OccurrencePath path,BodyId bodyId)
    {
        if(!snapshot.Bodies.TryGetValue(bodyId,out var body)||snapshot.Layers[body.LayerId].IsLocked||
            snapshot.ExternalParts.ContainsKey(body.PartId)||body.Producer is not {} producer||
            !snapshot.Features.TryGetValue(producer,out var feature)||feature.IsStale||
            feature.Recipe is not (BoxRecipe or CylinderRecipe))return false;
        var occurrences=snapshot.EnumerateOccurrences().Where(item=>item.DefinitionId==body.PartId).ToArray();
        return occurrences.Length==1&&occurrences[0].Path.Equals(path)&&
            !snapshot.AssemblyConstraints.Values.Any(c=>c.IsEnabled&&
                (Related(c.PrimaryPath,path)||c.SecondaryPath is {} other&&Related(other,path)))&&
            !AssemblyRepetitions.ControlsPose(snapshot,path);
    }
    private static bool Related(OccurrencePath a,OccurrencePath b)=>a.DocumentId==b.DocumentId&&
        a.Slots.Take(Math.Min(a.Slots.Length,b.Slots.Length)).SequenceEqual(b.Slots.Take(Math.Min(a.Slots.Length,b.Slots.Length)));
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        var snapshot=context.Snapshot;worldDelta.Validate();
        if(!CanMove(snapshot,path,bodyId)||snapshot.Bodies[bodyId].Geometry.Revision!=revision)
            throw new CadValidationException("Select a current, unlocked, uniquely instanced Box or Cylinder body.");
        if(snapSpacing is {} spacing&&(!double.IsFinite(spacing)||spacing<=0))throw new CadValidationException("Invalid movement grid spacing.");
        var body=snapshot.Bodies[bodyId];var feature=snapshot.Features[body.Producer!.Value];
        var world=snapshot.EnumerateOccurrences().Single(item=>item.Path.Equals(path)).WorldTransform;
        var localDelta=world.Inverse()*worldDelta*world;
        var placement=feature.Recipe switch{BoxRecipe box=>box.Placement,CylinderRecipe cylinder=>cylinder.Placement,_=>throw new CadValidationException("Unsupported body placement.")};
        var next=localDelta*placement;
        if(snapSpacing is {} step)
        {
            var t=next.Translation;next=next with{Translation=new(Math.Round(t.X/step)*step,Math.Round(t.Y/step)*step,Math.Round(t.Z/step)*step)};
        }
        GeometryRecipe recipe=feature.Recipe switch{BoxRecipe box=>box with{Placement=next},CylinderRecipe cylinder=>cylinder with{Placement=next},_=>throw new CadValidationException("Unsupported body placement.")};
        return await new RecomputeCommand(feature.Id,recipe).PrepareAsync(context,cancellationToken).ConfigureAwait(false);
    }
}
