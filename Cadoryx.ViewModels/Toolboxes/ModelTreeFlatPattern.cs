using Cadoryx.Commands.Drawings;

namespace Cadoryx.ViewModels.Toolboxes;

public partial class ModelTreeToolboxViewModel
{
    /// <summary>2026-12-10: whether the row is a sheet-metal body, whose right-click menu then offers its flat DXF.</summary>
    public bool IsSheetMetalRow(ModelTreeItemViewModel row)=>
        row.Target is {} target&&document is {} doc&&SheetMetalFlatViewCommands.IsSheetMetal(doc.Session.Snapshot,target.BodyId);
}
