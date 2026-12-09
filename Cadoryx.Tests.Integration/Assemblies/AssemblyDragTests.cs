using System.Collections.Immutable;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Assemblies;

/// <summary>
/// 2026-12-09, A4 of docs/CAD_WORKFLOW_COMPARISON.md: a part held by mates is dragged within the freedom they leave it (before, it had no
/// gizmo at all). A block on a plate slides on it and turns about its normal; a pin in a hole slides along the axis and turns about it;
/// the parts the dragged one's relations carry follow it; a part its relations hold still is not dragged and says so; the poses reached
/// are kept as one step of the history, and a drag begun again starts from the document.
/// </summary>
public sealed class AssemblyDragTests
{
    private static readonly Vector3d X=new(1,0,0),Y=new(0,1,0),Z=new(0,0,1);

    /// <summary>Instances of one empty part at the given places in the root assembly: the solve needs only their poses.</summary>
    private static (DocumentSnapshot Document,OccurrencePath[] Paths) Parts(params Vector3d[] places)
    {
        var doc=DocumentSnapshot.Create("Drag");var part=DefinitionId.New();var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        var slots=places.Select((p,i)=>new ComponentSlot(ComponentSlotId.New(),part,"Part "+i,new RigidTransform3d(p,Quaterniond.Identity))).ToImmutableArray();
        doc=doc with{Definitions=doc.Definitions.Add(part,new PartDefinition(part,"Part",[],[])).SetItem(root.Id,root with{Children=slots})};
        return (doc,[..slots.Select(s=>new OccurrencePath(doc.Id,[s.Id]))]);
    }
    private static DocumentSnapshot Fix(DocumentSnapshot doc,OccurrencePath path)
    {
        var occurrence=doc.EnumerateOccurrences().Single(o=>o.Path.Equals(path));var id=AssemblyConstraintId.New();
        return doc with{AssemblyConstraints=doc.AssemblyConstraints.Add(id,new(id,"Fixed",AssemblyConstraintKind.Fixed,path,occurrence.DefinitionId,FixedWorld:occurrence.WorldTransform))};
    }
    /// <summary>A mate of the face or axis through <paramref name="pointA"/> along <paramref name="axisA"/> of a and the one of b.</summary>
    private static DocumentSnapshot Mate(DocumentSnapshot doc,AssemblyConstraintKind kind,OccurrencePath a,Vector3d pointA,Vector3d axisA,OccurrencePath b,Vector3d pointB,Vector3d axisB)
    {
        var occurrences=doc.EnumerateOccurrences().ToDictionary(o=>o.Path);var id=AssemblyConstraintId.New();
        var mate=new AssemblyConstraint(id,kind+" "+doc.AssemblyConstraints.Count,kind,a,occurrences[a].DefinitionId,b,occurrences[b].DefinitionId,
            pointA,pointB,PrimaryLocalAxis:axisA,SecondaryLocalAxis:axisB);
        doc=doc with{AssemblyConstraints=doc.AssemblyConstraints.Add(id,mate)};
        Assert.Equal(AssemblyConstraintStatus.Satisfied,mate.Evaluate(doc).Status);
        return doc;
    }
    /// <summary>A turn by <paramref name="degrees"/> about the axis through <paramref name="center"/>, as a world motion.</summary>
    private static RigidTransform3d Turn(Vector3d axis,double degrees,Vector3d center)
    {
        var rotation=Quaterniond.FromAxisAngle(axis,degrees*Math.PI/180);
        return new(center-rotation.Rotate(center),rotation);
    }
    private static RigidTransform3d Slide(double x,double y,double z)=>RigidTransform3d.Translate(x,y,z);
    private static void Same(RigidTransform3d expected,RigidTransform3d actual,string what)
    {
        var turn=actual.Rotation*expected.Rotation.Inverse();
        Assert.True((expected.Translation-actual.Translation).Length<1e-5&&Math.Abs(Math.Abs(turn.W)-1)<1e-9,
            $"{what}: expected {expected.Translation} {expected.Rotation}, moved {actual.Translation} {actual.Rotation}.");
    }
    private static RigidTransform3d World(DocumentSnapshot doc,OccurrencePath path)=>doc.EnumerateOccurrences().Single(o=>o.Path.Equals(path)).WorldTransform;
    private static async Task<CadDocumentSession> Open(DocumentSnapshot doc)=>
        await Task.FromResult(new CadDocumentSession(doc,new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher()));

    /// <summary>A plate fixed in place and a block standing on its top (z = 10), its bottom mated face to face with it.</summary>
    private static (DocumentSnapshot Document,OccurrencePath Plate,OccurrencePath Block) BlockOnPlate()
    {
        var (doc,paths)=Parts(Vector3d.Zero,new(5,5,10));
        doc=Mate(Fix(doc,paths[0]),AssemblyConstraintKind.PlanarMate,paths[0],new(0,0,10),Z,paths[1],Vector3d.Zero,new(0,0,-1));
        return (doc,paths[0],paths[1]);
    }

    [Fact]
    public async Task ABlockMatedFaceToFaceSlidesOnThePlateAndTurnsAboutItsNormal()
    {
        var (doc,plate,block)=BlockOnPlate();
        var drag=AssemblyDragSession.Start(doc,block,20,out var reason);
        Assert.NotNull(drag);Assert.Null(reason);Assert.Equal(3,drag!.Freedom);Assert.Equal([block],drag.Moved);
        // Its handles: the arrows in the plane and the arc about the normal.
        var center=new Vector3d(15,15,20);
        Assert.True(drag.Allows(X,null));Assert.True(drag.Allows(Y,null));Assert.False(drag.Allows(Z,null));
        Assert.True(drag.Allows(Z,center));Assert.False(drag.Allows(X,center));Assert.False(drag.Allows(Y,center));
        var start=World(doc,block);

        // A slide asked up and across: across it goes, not up off the plate.
        drag.Begin();Same(Slide(7,-3,0),drag.Drag(Slide(7,-3,4))[block],"A slide");
        // A quarter turn about the normal through the gizmo's center, all of it; a turn about X does not tilt it off the plate.
        Same(Turn(Z,90,center),drag.Drag(Turn(Z,90,center))[block],"A quarter turn");
        var off=drag.Drag(Turn(X,30,center))[block]*start;
        Assert.Equal(1,off.Rotation.Rotate(Z).Z,9);Assert.Equal(10,off.Translation.Z,6);
        // A turn both ways at once: the part about the normal.
        var tilted=Quaterniond.FromAxisAngle(new Vector3d(0.2,0,1),40*Math.PI/180);
        var reached=drag.Drag(new(center-tilted.Rotate(center),tilted))[block];
        Assert.Equal(1,Math.Abs(reached.Rotation.Rotate(Z).Z),9);Assert.True(Math.Abs(reached.Rotation.W)<Math.Cos(10*Math.PI/180));
        Assert.Equal(start.Translation.Z,(reached*start).Translation.Z,6);

        // Kept as one step; the mate holds; Undo puts the block back.
        drag.Begin();drag.Drag(Slide(12,8,0));
        await using var session=await Open(doc);int steps=session.UndoNames.Count;
        await session.ExecuteAsync(drag.Commit()!);
        Assert.Equal(steps+1,session.UndoNames.Count);Assert.Equal(Strings.AssemblyDragStep,session.UndoNames[0]);
        Same(Slide(12,8,0)*start,World(session.Snapshot,block),"The kept block");Same(World(doc,plate),World(session.Snapshot,plate),"The plate");
        Assert.All(session.Snapshot.AssemblyConstraints.Values,c=>Assert.Equal(AssemblyConstraintStatus.Satisfied,c.Evaluate(session.Snapshot).Status));
        // The drag was of the document as it was: kept again on the moved document, it is refused.
        Assert.Equal("Ui.DocumentChangedDuringManipulation",Key(await Assert.ThrowsAnyAsync<Exception>(()=>session.ExecuteAsync(drag.Commit()!))));
        await session.UndoAsync();Same(start,World(session.Snapshot,block),"After Undo");

        // A drag begun again (Esc ends a drag this way) starts from the document: nothing to keep.
        drag.Begin();Assert.Null(drag.Commit());
    }

    [Fact]
    public async Task APinConcentricInAHoleSlidesAlongTheAxisAndTurnsAboutIt()
    {
        var (doc,paths)=Parts(Vector3d.Zero,new(30,20,-5));var plate=paths[0];var pin=paths[1];
        doc=Mate(Fix(doc,plate),AssemblyConstraintKind.Coaxial,plate,new(30,20,0),Z,pin,Vector3d.Zero,Z);
        var drag=AssemblyDragSession.Start(doc,pin,30,out _)!;
        Assert.Equal(2,drag.Freedom);
        var onAxis=new Vector3d(30,20,10);
        Assert.True(drag.Allows(Z,null));Assert.False(drag.Allows(X,null));Assert.False(drag.Allows(Y,null));
        Assert.True(drag.Allows(Z,onAxis));Assert.False(drag.Allows(X,onAxis));Assert.False(drag.Allows(Y,onAxis));
        var start=World(doc,pin);

        drag.Begin();Same(Slide(0,0,6),drag.Drag(Slide(3,4,6))[pin],"A slide");
        drag.Begin();Same(Turn(Z,45,onAxis),drag.Drag(Turn(Z,45,onAxis))[pin],"A turn about the axis");
        // A turn about a line beside the axis: the turn is taken, the step off the axis is not.
        drag.Begin();var beside=drag.Drag(Turn(Z,45,new(35,20,0)))[pin]*start;
        Same(Turn(Z,45,onAxis)*start,beside,"A turn about a line beside the axis");

        drag.Begin();drag.Drag(Slide(0,0,4)*Turn(Z,30,onAxis));
        await using var session=await Open(doc);
        await session.ExecuteAsync(drag.Commit()!);
        Same(Slide(0,0,4)*Turn(Z,30,onAxis)*start,World(session.Snapshot,pin),"The kept pin");
        Assert.Equal(AssemblyConstraintStatus.Satisfied,session.Snapshot.AssemblyConstraints.Values.Single(c=>c.Kind==AssemblyConstraintKind.Coaxial).Evaluate(session.Snapshot).Status);
    }

    [Fact]
    public void APartItsRelationsHoldStillIsNotDraggedAndSaysSo()
    {
        // Fixed in place.
        var (doc,plate,block)=BlockOnPlate();
        Assert.Null(AssemblyDragSession.Start(doc,plate,40,out var reason));Assert.Equal(Strings.GizmoWhyFullyConstrained,reason);
        // In a corner: on the plate, against a wall across X and one across Y.
        doc=Mate(doc,AssemblyConstraintKind.PlanarMate,plate,new(5,0,0),X,block,Vector3d.Zero,new(-1,0,0));
        Assert.NotNull(AssemblyDragSession.Start(doc,block,20,out _));
        doc=Mate(doc,AssemblyConstraintKind.PlanarMate,plate,new(0,5,0),Y,block,Vector3d.Zero,new(0,-1,0));
        Assert.Null(AssemblyDragSession.Start(doc,block,20,out reason));Assert.Equal(Strings.GizmoWhyFullyConstrained,reason);
        // Nothing holds it: not a held drag (the plain gizmo moves it).
        var (free,paths)=Parts(Vector3d.Zero);
        Assert.Null(AssemblyDragSession.Start(free,paths[0],20,out reason));Assert.Null(reason);
    }

    [Fact]
    public async Task ThePartsTheDraggedOnesRelationsCarryFollowIt()
    {
        // A block on a fixed plate, and a pin in a hole of the block (its axis 10 mm in from the block's corner).
        var (doc,plate,block)=BlockOnPlate();
        var pinSlot=new ComponentSlot(ComponentSlotId.New(),doc.EnumerateOccurrences().Single(o=>o.Path.Equals(block)).DefinitionId,"Pin",RigidTransform3d.Translate(15,15,10));
        var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc=doc with{Definitions=doc.Definitions.SetItem(root.Id,root with{Children=root.Children.Add(pinSlot)})};
        var pin=new OccurrencePath(doc.Id,[pinSlot.Id]);
        doc=Mate(doc,AssemblyConstraintKind.Coaxial,block,new(10,10,0),Z,pin,Vector3d.Zero,Z);

        // The block slid: the pin goes with it, and nothing else of it moves.
        var drag=AssemblyDragSession.Start(doc,block,20,out _)!;
        Assert.Equal(new[]{block,pin}.OrderBy(p=>p.ToString()),drag.Moved.OrderBy(p=>p.ToString()));
        drag.Begin();var moved=drag.Drag(Slide(7,-2,0));
        Same(Slide(7,-2,0),moved[block],"The block");Same(Slide(7,-2,0),moved[pin],"The pin");
        // The pin dragged across: the block carries it, so the block goes too; up, it slides alone.
        var pinDrag=AssemblyDragSession.Start(doc,pin,20,out _)!;
        Assert.Equal(4,pinDrag.Freedom);Assert.True(pinDrag.Allows(X,null));Assert.True(pinDrag.Allows(Z,null));
        pinDrag.Begin();moved=pinDrag.Drag(Slide(5,0,0));
        Same(Slide(5,0,0),moved[pin],"The dragged pin");Same(Slide(5,0,0),moved[block],"The block it is in");
        moved=pinDrag.Drag(Slide(0,0,3));
        Same(Slide(0,0,3),moved[pin],"The pin up");Same(RigidTransform3d.Identity,moved[block],"The block below it");

        // Both are kept in the one step.
        pinDrag.Begin();pinDrag.Drag(Slide(5,0,3));
        await using var session=await Open(doc);int steps=session.UndoNames.Count;
        await session.ExecuteAsync(pinDrag.Commit()!);
        Assert.Equal(steps+1,session.UndoNames.Count);
        Same(Slide(5,0,0)*World(doc,block),World(session.Snapshot,block),"The kept block");
        Same(Slide(5,0,3)*World(doc,pin),World(session.Snapshot,pin),"The kept pin");
        Assert.All(session.Snapshot.AssemblyConstraints.Values,c=>Assert.Equal(AssemblyConstraintStatus.Satisfied,c.Evaluate(session.Snapshot).Status));
    }

    [Fact]
    public void WithNothingFixedTheOtherPartHoldsStill()
    {
        var (doc,paths)=Parts(Vector3d.Zero,new(5,5,10));
        doc=Mate(doc,AssemblyConstraintKind.PlanarMate,paths[0],new(0,0,10),Z,paths[1],Vector3d.Zero,new(0,0,-1));
        // The moving part of the mate: the reference holds still.
        var drag=AssemblyDragSession.Start(doc,paths[1],20,out _)!;Assert.Equal([paths[1]],drag.Moved);
        drag.Begin();Same(Slide(3,0,0),drag.Drag(Slide(3,0,5))[paths[1]],"The moving part");
        // The reference: the other holds still, and the reference slides under it.
        drag=AssemblyDragSession.Start(doc,paths[0],20,out _)!;Assert.Equal([paths[0]],drag.Moved);
        drag.Begin();Same(Slide(3,0,0),drag.Drag(Slide(3,0,5))[paths[0]],"The reference");
    }

    private static string? Key(Exception error)=>(error.Data[CadMessage.DataKey] as CadMessage)?.Key;
}
