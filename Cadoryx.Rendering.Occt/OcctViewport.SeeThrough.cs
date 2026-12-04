using Cadoryx.Db;
using Cadoryx.Rendering;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// Bodies drawn see-through one by one (2026-12-04, FreeCAD's "Toggle transparency"): while the view is shaded they take the
/// appearance every body takes in the X-ray display, so what is behind or inside them shows. A matter of the view only.
/// </summary>
public sealed partial class OcctViewport
{
    private HashSet<(OccurrencePath,BodyId)> seeThrough=[];

    /// <summary>The bodies asked to be see-through (whether they are shown now or not).</summary>
    public IReadOnlyCollection<(OccurrencePath Path,BodyId Body)> SeeThroughBodies=>seeThrough;

    // The display a body is drawn in: a see-through body of the shaded display is drawn as in the X-ray display.
    private CadDisplayMode ModeFor(SceneItem item,CadDisplayMode displayMode)=>
        displayMode==CadDisplayMode.Shaded&&seeThrough.Contains((item.Path,item.BodyId))?CadDisplayMode.XRay:displayMode;

    /// <summary>
    /// Says which bodies are see-through. The presentations of those that change are made anew, as a change of the highlight
    /// makes them; the caller refreshes what stands on a presentation (the handles).
    /// </summary>
    public void SetSeeThroughBodies(IEnumerable<(OccurrencePath Path,BodyId Body)> bodies)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var next=bodies.ToHashSet();
        var changed=next.Where(key=>!seeThrough.Contains(key)).Concat(seeThrough.Where(key=>!next.Contains(key))).ToHashSet();
        if(changed.Count==0)return;
        var previous=seeThrough;seeThrough=next;
        RemakePresentations(changed,()=>seeThrough=previous);
        viewer.Redraw();
    }

    // Makes the presentations of the given bodies anew in their present display; nothing is replaced when one cannot be made.
    private void RemakePresentations(IReadOnlySet<(OccurrencePath,BodyId)> keys,Action? undo=null)
    {
        if(mode==CadDisplayMode.Wireframe)return; // No faces are drawn: the next change of the display makes them as they must be.
        var replacements=new Dictionary<(OccurrencePath,BodyId),Entry>();
        try
        {
            foreach(var (key,entry) in entries)
                if(keys.Contains(key))replacements.Add(key,new(entry.Item,CreatePresentation(entry.Item,entry.Geometry,highlighted.Contains(key)),entry.Geometry));
        }
        catch{foreach(var entry in replacements.Values)entry.Presentation.Dispose();undo?.Invoke();throw;}
        foreach(var (key,entry) in replacements){entries[key].Presentation.Dispose();entries[key]=entry;}
    }
}
