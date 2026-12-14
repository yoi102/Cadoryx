using Cadoryx.Db;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Commands.Assemblies;

/// <summary>
/// A component put into an assembly where it was clicked (2026-12-09, A1 of the comparison with other CAD): before, an instance was
/// inserted only through the closed placement section of the Properties panel, with an assembly selected first, at the assembly's
/// origin, and moved by typing coordinates. Each placement is one step of the history.
/// </summary>
public static class AssemblyComponentCommands
{
    /// <summary>An instance of a definition of the document, put into <paramref name="parent"/> with its origin at <paramref name="local"/>.</summary>
    public static ICadDocumentCommand Place(OccurrencePath parent,DefinitionId definition,ComponentSlotId slot,string name,RigidTransform3d local,bool fixPlaced=false)
    {
        var steps=new List<ICadDocumentCommand>{AssemblyOccurrenceCommands.Insert(parent,definition,slot,name,local)};
        if(fixPlaced)steps.Add(AssemblyConstraintCommands.AddFixed(AssemblyConstraintId.New(),FixedName(name),new OccurrencePath(parent.DocumentId,parent.Slots.Add(slot))));
        return new Sequence(CommandText.Of("InsertComponentStep","Insert component"),steps);
    }

    /// <summary>A part of another file, linked (a frozen copy of its bodies, as the placement section's link makes) and put at <paramref name="local"/>, as one step.</summary>
    public static ICadDocumentCommand PlaceLinked(ExternalPartCommands.LinkExternalPartCommand link,RigidTransform3d local,bool fixPlaced=false,string? fixedName=null)
    {
        var steps=new List<ICadDocumentCommand>{link,DocumentEdits.MoveOccurrence(link.ResultPath,local)};
        if(fixPlaced)steps.Add(AssemblyConstraintCommands.AddFixed(AssemblyConstraintId.New(),FixedName(fixedName??link.InstanceName),link.ResultPath));
        return new Sequence(CommandText.Of("InsertComponentStep","Insert component"),steps);
    }

    /// <summary>
    /// The name of the fixed mate an inserted first component gets, as the mates list names one (2026-12-14: always the English "Fixed …",
    /// written so into the document whatever the interface language).
    /// </summary>
    public static string FixedName(string component)=>CommandText.Of("AssemblyFixedName","Fixed")+" "+component;

    /// <summary>The world transform of an assembly instance (the identity for the document's top assembly, the empty path).</summary>
    public static RigidTransform3d WorldOf(DocumentSnapshot document,OccurrencePath assembly)=>assembly.Slots.IsEmpty?RigidTransform3d.Identity:
        document.EnumerateOccurrences().SingleOrDefault(o=>o.Path.Equals(assembly))?.WorldTransform??
            throw CadMessage.Failure("Commands.ExactInstancePathLonger","Exact instance path no longer exists.");

    /// <summary>
    /// Whether an instance of <paramref name="definition"/> can go into the assembly instance <paramref name="assembly"/>: not the top
    /// assembly itself, and not an assembly that holds the target (it would hold itself).
    /// </summary>
    public static bool CanGoInto(DocumentSnapshot document,DefinitionId definition,OccurrencePath assembly)
    {
        if(definition==document.RootAssemblyId||!document.Definitions.ContainsKey(definition))return false;
        var owners=new HashSet<DefinitionId>{document.RootAssemblyId};
        var prefix=new OccurrencePath(document.Id,[]);
        foreach(var slot in assembly.Slots)
        {
            prefix=prefix.Append(slot);
            owners.Add(OccurrencePlacement.Resolve(document,prefix).Slot.DefinitionId);
        }
        return !owners.Contains(definition);
    }

    /// <summary>Several commands as one step of the history: each prepared on what the one before left; nothing changes if one fails.</summary>
    internal sealed class Sequence(string name,IReadOnlyList<ICadDocumentCommand> steps) : ICadDocumentCommand
    {
        public string Name=>name;
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
        {
            var done=new List<PreparedDocumentEdit>();
            try
            {
                var snapshot=context.Snapshot;
                foreach(var step in steps)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var prepared=await step.PrepareAsync(context with{Snapshot=snapshot},cancellationToken).ConfigureAwait(false);
                    done.Add(prepared);snapshot=prepared.Snapshot;
                }
                return PreparedDocumentEdit.Combine(snapshot,done);
            }
            catch{foreach(var step in done)step.Dispose();throw;}
        }
    }
}
