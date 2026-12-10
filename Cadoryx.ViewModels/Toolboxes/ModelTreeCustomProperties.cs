using Cadoryx.Db;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.ViewModels.Toolboxes;

public partial class ModelTreeToolboxViewModel
{
    /// <summary>
    /// 2026-12-10: the part or assembly an instance row places, whose custom properties its right-click menu opens (both interfaces);
    /// null for any other row.
    /// </summary>
    public DefinitionId? DefinitionOf(ModelTreeItemViewModel row)
    {
        if(document is not {} doc||!IsInstanceRow(row)||row.Path is not {} path)return null;
        try{return OccurrencePlacement.Resolve(doc.Session.Snapshot,path).Slot.DefinitionId;}
        catch(Exception error) when(error is CadValidationException or KeyNotFoundException){return null;}
    }
}
