using Cadoryx.Db;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Commands.Assemblies;

/// <summary>Replaces the document's saved exploded view definitions.</summary>
public sealed class SetExplodedViewsCommand(ExplodedViewBook views):ICadDocumentCommand
{
    public string Name=>CommandText.Of("ExplodedViewEditStep","Edit exploded views");
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        views.Validate();
        var next=context.Snapshot with{ExplodedViews=views};
        next.Validate();
        return Task.FromResult(new PreparedDocumentEdit(next.WithNewState()));
    }
}
