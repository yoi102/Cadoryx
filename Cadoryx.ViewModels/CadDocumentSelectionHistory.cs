using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Editor;

namespace Cadoryx.ViewModels;

/// <summary>
/// The selections of a document one after another (2026-12-04, FreeCAD's "Selection back" and "Selection forward"): going back
/// selects what was selected before, going forward what was selected after it. Only selections of bodies are kept, not the
/// moments when nothing was selected; a body that is gone is left out, and a selection of which nothing is left is passed over.
/// The history belongs to the session and is not saved.
/// </summary>
public partial class CadDocumentViewModel
{
    /// <summary>How many selections are kept.</summary>
    public const int SelectionHistoryLimit=30;
    private readonly List<ImmutableArray<SelectionTarget>> selectionHistory=[];
    private int selectionAt=-1;
    private bool walkingSelection;

    // Called for every change of the selection.
    private void RecordSelection(object? sender,EventArgs e)
    {
        if(walkingSelection||Selection.Items.IsEmpty)return;
        var items=Selection.Items;
        if(selectionAt>=0&&SameBodies(selectionHistory[selectionAt],items)){selectionHistory[selectionAt]=items;return;}
        // A new selection after going back: what lay ahead is forgotten.
        if(selectionAt<selectionHistory.Count-1)selectionHistory.RemoveRange(selectionAt+1,selectionHistory.Count-selectionAt-1);
        selectionHistory.Add(items);
        if(selectionHistory.Count>SelectionHistoryLimit)selectionHistory.RemoveAt(0);
        selectionAt=selectionHistory.Count-1;
    }

    /// <summary>
    /// Whether there is an earlier selection to go back to, and a later one to go forward to: the view's menu offers the two
    /// only then (2026-12-06). A remembered selection whose bodies are all gone still counts here; going to it finds that out.
    /// </summary>
    public bool CanSelectionBack=>selectionAt>=0&&(selectionAt>0||!SameBodies(selectionHistory[selectionAt],Selection.Items));
    public bool CanSelectionForward=>selectionAt>=0&&selectionAt<selectionHistory.Count-1;
    /// <summary>Selects what was selected before the present selection. False when there is nothing earlier.</summary>
    public bool SelectionBack()
    {
        if(selectionAt<0)return false;
        // With nothing (or something not recorded) selected now, the last selection is the one to go back to.
        return WalkSelection(SameBodies(selectionHistory[selectionAt],Selection.Items)?selectionAt-1:selectionAt,-1);
    }
    /// <summary>Selects what was selected after the selection gone back to. False when there is nothing later.</summary>
    public bool SelectionForward()=>selectionAt>=0&&WalkSelection(selectionAt+1,1);

    private bool WalkSelection(int at,int step)
    {
        for(;at>=0&&at<selectionHistory.Count;at+=step)
        {
            var live=LiveSelection(selectionHistory[at]);
            if(live.Length==0)continue;
            walkingSelection=true;
            try{Selection.Replace(live);}finally{walkingSelection=false;}
            selectionAt=at;return true;
        }
        return false;
    }

    // The bodies of a remembered selection that are still in the document, as they are now.
    private SelectionTarget[] LiveSelection(ImmutableArray<SelectionTarget> remembered)
    {
        var snapshot=Session.Snapshot;
        var paths=snapshot.EnumerateOccurrences().Select(o=>o.Path).ToHashSet();
        return remembered.Where(item=>paths.Contains(item.Path)&&snapshot.Bodies.ContainsKey(item.BodyId))
            .Select(item=>new SelectionTarget(item.Path,item.BodyId,snapshot.Bodies[item.BodyId].Geometry.Revision)).ToArray();
    }

    // The same bodies in the same instances; an edit gives a body a new revision without making it another selection.
    private static bool SameBodies(ImmutableArray<SelectionTarget> first,ImmutableArray<SelectionTarget> second)=>
        first.Length==second.Length&&first.Select(i=>(i.Path,i.BodyId)).ToHashSet().SetEquals(second.Select(i=>(i.Path,i.BodyId)));
}
