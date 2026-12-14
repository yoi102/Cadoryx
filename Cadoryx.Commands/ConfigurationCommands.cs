using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Sketching;

namespace Cadoryx.Commands;

/// <summary>Replaces the part family (configuration) table. The model is unchanged until a configuration is activated.</summary>
public sealed class SetConfigurationsCommand(ConfigurationBook configurations):ICadDocumentCommand
{
    public string Name=>Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("Configurations",Cadoryx.Lang.Strings.Strings.Culture)??"Configurations";
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        configurations.Validate(context.Snapshot.Parameters);
        var next=context.Snapshot with{Configurations=configurations};
        next.Validate();
        return Task.FromResult(new PreparedDocumentEdit(next.WithNewState()));
    }
}

/// <summary>
/// Writes a configuration's expressions, feature suppression and component suppression into the document and recomputes in one commit.
/// A suppression list the configuration never captured leaves that suppression as it is; a captured one, also an empty one, sets it whole
/// (2026-12-14: an empty list restored everything only when another row had a list, and component "suppression" only hid the instance).
/// </summary>
public sealed class ActivateConfigurationCommand(Guid configuration,ISketchConstraintSolver? solver=null):IParameterEditCommand
{
    public string Name=>Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("ConfigurationActivate",Cadoryx.Lang.Strings.Strings.Culture)??"Activate configuration";
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var book=context.Snapshot.Configurations;
        var row=book.Configurations.FirstOrDefault(c=>c.Id==configuration)??throw CadMessage.Failure("Commands.ConfigurationLongerExists","The configuration no longer exists.");
        var next=context.Snapshot with{Parameters=ConfigurationBook.Apply(context.Snapshot.Parameters,row),Configurations=book with{Active=row.Id}};
        var changedFeatures=new List<FeatureId>();
        if(row.SetsFeatureSuppression)
        {
            var suppressed=row.EffectiveSuppressedFeatures.ToHashSet();
            var features=next.Features.ToBuilder();
            foreach(var feature in next.Features.Values)
            {
                bool targetSuppressed=suppressed.Contains(feature.Id);
                if(feature.IsSuppressed!=targetSuppressed)
                {
                    features[feature.Id]=feature with{IsSuppressed=targetSuppressed};
                    changedFeatures.Add(feature.Id);
                }
            }
            if(changedFeatures.Count>0)next=next with{Features=features.ToImmutable()};
        }
        if(row.SetsSlotSuppression)
        {
            var suppressedSlots=row.EffectiveSuppressedSlots.ToHashSet();
            var defs=next.Definitions.ToBuilder();bool changedSlots=false;
            foreach(var assembly in next.Definitions.Values.OfType<AssemblyDefinition>())
            {
                bool modified=false;
                var children=assembly.Children.Select(slot=>
                {
                    bool suppressed=suppressedSlots.Contains(slot.Id);
                    if(slot.IsSuppressed!=suppressed){modified=true;return slot with{IsSuppressed=suppressed};}
                    return slot;
                }).ToImmutableArray();
                if(modified){defs[assembly.Id]=assembly with{Children=children};changedSlots=true;}
            }
            if(changedSlots)next=next with{Definitions=defs.ToImmutable()};
        }
        return ParameterRecompute.PrepareAsync(context,next,token,true,solver,
            extraRoots:changedFeatures.Count>0?changedFeatures:null,
            reconcileOutputs:changedFeatures.Count>0);
    }
}
