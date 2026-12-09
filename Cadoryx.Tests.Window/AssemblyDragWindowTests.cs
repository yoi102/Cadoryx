using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-09, A4 of docs/CAD_WORKFLOW_COMPARISON.md in the real main window: a part held by mates had no gizmo. Now its gizmo has the
/// handles of what the mates leave free; a drag moves it there and shows the part mated to it following, release keeps both as one
/// step, Esc puts both back; a fixed part has no gizmo and the status bar says why.
/// </summary>
public sealed partial class EditorWindowTests
{
    /// <summary>Presses the gizmo arrow along <paramref name="axis"/> and drags it the given pixels along it, without releasing.</summary>
    private static (int X,int Y) PressAndDragArrow(OcctViewport viewport,int axis,int pixels)
    {
        var grab=GizmoPoint(viewport,new(ViewerManipulatorMode.Translation,axis));
        var state=viewport.OccurrenceGizmoState!.Position;var origin=V(state.Origin);
        var direction=axis switch{0=>V(state.XDirection),2=>V(state.Direction),_=>V(state.Direction).Cross(V(state.XDirection))};
        var a=viewport.WorldToScreen(origin);var b=viewport.WorldToScreen(origin+direction*10);
        double dx=b.X-a.X,dy=b.Y-a.Y,length=Math.Sqrt(dx*dx+dy*dy);
        viewport.PointerPressed(0,grab.X,grab.Y,0);
        viewport.PointerMoved(grab.X+(int)Math.Round(dx/length*pixels/2),grab.Y+(int)Math.Round(dy/length*pixels/2),1,0);
        var end=(X:grab.X+(int)Math.Round(dx/length*pixels),Y:grab.Y+(int)Math.Round(dy/length*pixels));
        viewport.PointerMoved(end.X,end.Y,1,0);
        return end;
    }

    [ViewportFact]
    public Task AMatedPartIsDraggedWithinItsMatesAndThePartOnItFollows()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        // A fixed block, a second against its right side (a plane mate), a third standing on the second (its corner on the second's).
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var snapshot=document.Session.Snapshot;var body=snapshot.Bodies.Values.Single().Id;var part=snapshot.Bodies[body].PartId;
        var first=snapshot.EnumerateOccurrences().Single().Path;var root=new OccurrencePath(snapshot.Id,[]);
        var secondSlot=ComponentSlotId.New();var thirdSlot=ComponentSlotId.New();
        await document.Session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(root,part,secondSlot,"Second",RigidTransform3d.Translate(40,0,0)));
        await document.Session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(root,part,thirdSlot,"Third",RigidTransform3d.Translate(40,0,20)));
        var second=new OccurrencePath(snapshot.Id,[secondSlot]);var third=new OccurrencePath(snapshot.Id,[thirdSlot]);
        await document.Session.ExecuteAsync(AssemblyConstraintCommands.AddFixed(AssemblyConstraintId.New(),"Fixed",first));
        await document.Session.ExecuteAsync(AssemblyConstraintCommands.AddAxisPair(AssemblyConstraintId.New(),"Side",AssemblyConstraintKind.PlanarMate,
            first,second,new(40,15,10),new(0,15,10),new(1,0,0),new(-1,0,0)));
        await document.Session.ExecuteAsync(AssemblyConstraintCommands.AddPair(AssemblyConstraintId.New(),"On top",AssemblyConstraintKind.Coincident,
            second,third,new(0,0,20),Vector3d.Zero,0));
        await Until(()=>viewport.VisibleBodyCount==3);
        main.FitViewCommand.Execute(null);await HiddenDesktop.Settle(600);
        RigidTransform3d World(OccurrencePath path)=>document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(path)).WorldTransform;
        int steps=document.Session.UndoNames.Count;var state=document.Session.Snapshot.StateId;

        // The second: it slides along its side of the first (Y and Z) and turns about the side's normal (X); it does not come off it.
        document.Selection.SelectOccurrence(second);await HiddenDesktop.Settle(300);
        Assert.NotNull(viewport.OccurrenceGizmoState);
        Assert.Equal(TransformGizmoParts.ArrowY|TransformGizmoParts.ArrowZ|TransformGizmoParts.ArcX|TransformGizmoParts.Center,viewport.OccurrenceGizmoParts);
        Assert.False(viewport.CanKeyTransform);

        // Dragged along Y: the third goes with it, shown there before the release.
        var secondBefore=viewport.DisplayedPlacement(second,body)!;var thirdBefore=viewport.DisplayedPlacement(third,body)!;
        var end=PressAndDragArrow(viewport,1,60);
        var secondDragged=viewport.DisplayedPlacement(second,body)!;var thirdDragged=viewport.DisplayedPlacement(third,body)!;
        double moved=secondDragged[7]-secondBefore[7];
        Assert.True(Math.Abs(moved)>2,$"The drag moved the second {moved:G4} mm along Y.");
        Assert.Equal(secondBefore[3],secondDragged[3],6);Assert.Equal(moved,thirdDragged[7]-thirdBefore[7],6);Assert.Equal(thirdBefore[11],thirdDragged[11],6);
        // Esc: both back, nothing kept.
        viewport.CancelInput();await HiddenDesktop.Settle(200);
        SamePlacement(secondBefore,viewport.DisplayedPlacement(second,body),"Esc put the second back.");
        SamePlacement(thirdBefore,viewport.DisplayedPlacement(third,body),"Esc put the third back.");
        Assert.Equal(state,document.Session.Snapshot.StateId);Assert.Equal(steps,document.Session.UndoNames.Count);

        // Dragged again and released: one step keeps both, every relation holds.
        end=PressAndDragArrow(viewport,1,60);moved=viewport.DisplayedPlacement(second,body)![7]-secondBefore[7];
        viewport.PointerReleased(0,end.X,end.Y,0);
        await Until(()=>document.Session.UndoNames.Count==steps+1&&!document.IsWorking,()=>main.StatusText);await HiddenDesktop.Settle(300);
        Assert.Equal(Strings.AssemblyDragStep,document.Session.UndoNames[0]);
        Assert.Equal(moved,World(second).Translation.Y,4);Assert.Equal(40,World(second).Translation.X,6);
        Assert.Equal(moved,World(third).Translation.Y,4);Assert.Equal(20,World(third).Translation.Z,6);
        Assert.Equal(Vector3d.Zero,World(first).Translation);
        Assert.All(document.Session.Snapshot.AssemblyConstraints.Values,c=>Assert.Equal(AssemblyConstraintStatus.Satisfied,c.Evaluate(document.Session.Snapshot).Status));
        SamePlacement(viewport.DisplayedPlacement(third,body)!,Cadoryx.Rendering.Occt.OccurrenceGizmoMath.Matrix(World(third)),"The third is shown where it was kept.");
        Assert.NotNull(viewport.OccurrenceGizmoState);
        await document.Session.UndoAsync();Assert.Equal(0,World(second).Translation.Y,9);Assert.Equal(0,World(third).Translation.Y,9);

        // The fixed first: no gizmo, and the status bar says why.
        document.Selection.SelectOccurrence(first);await HiddenDesktop.Settle(300);
        Assert.Null(viewport.OccurrenceGizmoState);Assert.Equal(Strings.GizmoWhyFullyConstrained,main.StatusText);
    });
}
