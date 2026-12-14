using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Commands.History;

namespace Cadoryx.Commands;

/// <summary>Commits a completely postprocessed preview while its originating editor retains the asset leases.</summary>
/// <remarks>
/// <paramref name="keepsCursor"/>: the preview is an edit above the cursor (<see cref="EditFeatureBeforeCursorCommand"/>).
/// <paramref name="handlesCompletion"/>: the preview is an insertion in series at the cursor (<see cref="InsertFeatureAtCursorCommand"/>
/// with serial set), whose cursor merge and downstream rebuild were done when it was prepared.
/// </remarks>
public sealed class CommitPreparedDocumentCommand(DocumentSnapshot snapshot,long generation,string name,FeatureCursor? cursor=null,bool keepsCursor=false,bool handlesCompletion=false):IFeatureCursorCommand
{
    public FeatureCursor? Cursor=>cursor;
    public bool KeepsCursor=>keepsCursor;
    public bool HandlesCompletion=>handlesCompletion&&!keepsCursor;
    public string Name=>name;
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(context.Generation!=generation||snapshot.Id!=context.Snapshot.Id)throw CadMessage.Failure("Commands.DocumentChangedPreviewPrepare","The document changed after preview. Prepare a new preview before confirming.");
        snapshot.Validate();return Task.FromResult(new PreparedDocumentEdit(snapshot));
    }
}
