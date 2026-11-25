using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Commands.Assemblies;

/// <summary>Replaces the document's joints and relations as one undoable edit; geometry and placements are untouched.</summary>
public sealed class SetMechanismsCommand(MechanismBook mechanisms,string name="Mechanism"):ICadDocumentCommand
{
    public string Name=>name;
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        mechanisms.Validate(context.Snapshot);
        var next=context.Snapshot with{Mechanisms=mechanisms};next.Validate();
        return Task.FromResult(new PreparedDocumentEdit(next.WithNewState()));
    }
}

/// <summary>Writes one simulated pose into the instance placements, so a mechanism position can be kept or drawn.</summary>
public sealed class ApplyMechanismPoseCommand(IReadOnlyDictionary<Guid,double> driverValues,string name="Mechanism pose"):ICadDocumentCommand
{
    public string Name=>name;
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var doc=context.Snapshot;var book=doc.Mechanisms;book.Validate(doc);
        var values=book.Solve(driverValues);
        doc=book.Posed(doc,values,token);
        // Joint axes are stored in assembly space at the home pose; after applying, the pose becomes the new home.
        var next=doc with{Mechanisms=book.Rebased(values)};next.Validate();
        return Task.FromResult(new PreparedDocumentEdit(next.WithNewState()));
    }
}
