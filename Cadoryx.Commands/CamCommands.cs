using Cadoryx.Db;
using Cadoryx.Db.Cam;

namespace Cadoryx.Commands;

/// <summary>Replaces the machining setups and the tool table as one undoable edit; geometry is untouched.</summary>
public sealed class SetCamCommand(CamBook book,string name="Machining"):ICadDocumentCommand
{
    public string Name=>name;
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var next=context.Snapshot with{Cam=book};next.Validate();
        return Task.FromResult(new PreparedDocumentEdit(next.WithNewState()));
    }
}
