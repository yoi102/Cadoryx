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

/// <summary>Writes a configuration's expressions into the parameter book and recomputes every driven feature in one commit.</summary>
public sealed class ActivateConfigurationCommand(Guid configuration,ISketchConstraintSolver? solver=null):IParameterEditCommand
{
    public string Name=>Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("ConfigurationActivate",Cadoryx.Lang.Strings.Strings.Culture)??"Activate configuration";
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var book=context.Snapshot.Configurations;
        var row=book.Configurations.FirstOrDefault(c=>c.Id==configuration)??throw CadMessage.Failure("Commands.ConfigurationLongerExists","The configuration no longer exists.");
        var next=context.Snapshot with{Parameters=ConfigurationBook.Apply(context.Snapshot.Parameters,row),Configurations=book with{Active=row.Id}};
        return ParameterRecompute.PrepareAsync(context,next,token,true,solver);
    }
}
