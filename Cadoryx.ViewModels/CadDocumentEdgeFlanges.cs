using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.History;

namespace Cadoryx.ViewModels;

/// <summary>
/// The edge flange tool of a document (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): it keeps a state of its own while it
/// runs, as the datum tool does, and its values take the Properties panel meanwhile.
/// </summary>
public partial class CadDocumentViewModel
{
    private SheetMetalEdgeFlangeToolViewModel? edgeFlangeTool;
    /// <summary>Edge flange: made when first asked for.</summary>
    public SheetMetalEdgeFlangeToolViewModel EdgeFlangeTool=>edgeFlangeTool??=new(this);
    /// <summary>The edge flange tool runs: the Properties panel shows its edges and values instead of the selection.</summary>
    public bool IsEdgeFlangeToolActive=>edgeFlangeTool?.IsActive==true;
    internal void RaiseEdgeFlangeTool()=>OnPropertyChanged(nameof(IsEdgeFlangeToolActive));
    /// <summary>
    /// The 3D view's menu offers Edge flange: edges, and nothing but edges, are selected in the view, all on one sheet-metal body. Whether
    /// each is straight and between a face of the sheet and a side face is read when the tool takes it, which says so of one that is not.
    /// </summary>
    public bool CanEdgeFlangeSelectedEdges=>!IsReadOnly&&!IsClosingRequested&&!IsLockedByEditor&&
        PreselectedSubshapes is {IsEmpty:false} subshapes&&subshapes.All(s=>s.Kind==TopologyKind.Edge)&&
        PreselectedBody(TopologyKind.Edge) is {} body&&SheetMetalFlatViewCommands.IsSheetMetal(Session.Snapshot,body);
}
