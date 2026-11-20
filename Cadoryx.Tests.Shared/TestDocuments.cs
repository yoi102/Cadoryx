using Cadoryx.Db;

namespace Cadoryx.Tests;

/// <summary>Small document snapshots shared by tests in every folder.</summary>
internal static class TestDocuments
{
    /// <summary>A new document whose root assembly holds one empty part; returns the snapshot and that part.</summary>
    internal static (DocumentSnapshot,DefinitionId) SinglePart()
    {
        var d=DocumentSnapshot.Create("Sketch document");var part=DefinitionId.New();var root=(AssemblyDefinition)d.Definitions[d.RootAssemblyId];
        return(d with{Definitions=d.Definitions.Add(part,new PartDefinition(part,"Part",[],[])).SetItem(root.Id,root with{Children=[new(ComponentSlotId.New(),part,"Part",RigidTransform3d.Identity)]})},part);
    }
}
