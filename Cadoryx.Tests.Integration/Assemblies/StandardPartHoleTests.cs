using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;
using TopologySnapshot=global::Cadoryx.NativeOcct.Topology.TopologySnapshot;

namespace Cadoryx.Tests.Assemblies;

/// <summary>
/// 2026-12-09, A5 of docs/CAD_WORKFLOW_COMPARISON.md: library parts of the same specification share one definition, and a bolt, a nut or
/// a washer put in a hole is placed on its axis against the face round it and mated there, in one step.
/// </summary>
public sealed class StandardPartHoleTests
{
    private static readonly StandardPartSpec Bolt=new(StandardPartKind.HexBolt,"M8",30);

    private sealed class Scene:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;}public DefinitionId PlatePart;
        public Scene()=>Session=new(DocumentSnapshot.Create("Holes"),Assets,Kernel,new InlineSessionDispatcher());
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
        /// <summary>
        /// A plate 60 × 40 × 10 mm with a ⌀9 mm hole drilled through it at (30, 20) (a cylinder cut out: an extruded circle is a swept face,
        /// which the hole inspection does not take); its instance, its body, and the hole's wall in its exact map.
        /// </summary>
        public async Task<(OccurrencePath Path,BodyId Body,int Wall,string Fingerprint)> PlateAsync()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,40,10,RigidTransform3d.Identity),"Plate"));
            var plate=Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Plate");PlatePart=plate.PartId;
            await Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(4.5,20,RigidTransform3d.Translate(30,20,-5)),"Drill",plate.PartId));
            var drill=Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Drill");
            await Session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[plate.Id,drill.Id]));
            var body=Session.Snapshot.Bodies.Values.Single(b=>b.PartId==plate.PartId);
            var path=Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==body.PartId).Path;
            var (wall,fingerprint)=RoundFace(body);
            return (path,body.Id,wall,fingerprint);
        }
        /// <summary>A round post (⌀10 mm, 20 mm high) at x = 100, and its round side.</summary>
        public async Task<(OccurrencePath Path,BodyId Body,int Side,string Fingerprint)> PostAsync()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(5,20,RigidTransform3d.Translate(100,0,0)),"Post",PlatePart));
            var body=Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Post");
            var (side,fingerprint)=RoundFace(body);
            return (Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==body.PartId).Path,body.Id,side,fingerprint);
        }
        /// <summary>The one cylindrical face of a body in its exact map (of the given radius, when there are several).</summary>
        public (int Index,string Fingerprint) RoundFace(CadBody body,double? radius=null)
        {
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            int index=map.Topology.Single(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;
                using var face=map.CopySubshape(t.Selection);
                if(face.GetFaceSurfaceSnapshot().SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)return false;
                if(radius is not {} r)return true;
                var box=face.GetBoundingBox();return Math.Abs((box.Maximum.X-box.Minimum.X)/2-r)<1e-3;
            }).Selection.Index;
            return (index,map.Fingerprint);
        }
        public IEnumerable<CadOccurrence> Of(DefinitionId definition)=>Session.Snapshot.EnumerateOccurrences().Where(o=>o.DefinitionId==definition);
    }
    private static string? Key(Exception error)=>(error.Data[CadMessage.DataKey] as CadMessage)?.Key;
    private static bool Near(Vector3d a,Vector3d b)=>(a-b).Length<1e-6;

    [Fact]
    public async Task LibraryPartsOfTheSameSpecificationShareOneDefinition()
    {
        await using var s=new Scene();
        var first=new InsertStandardPartCommand(Bolt,RigidTransform3d.Translate(0,0,0));await s.Session.ExecuteAsync(first);
        var second=new InsertStandardPartCommand(Bolt,RigidTransform3d.Translate(20,0,0));await s.Session.ExecuteAsync(second);
        Assert.False(first.Shared);Assert.True(second.Shared);Assert.Equal(first.Definition,second.Definition);
        var bolt=first.Definition!.Value;
        Assert.Single(s.Session.Snapshot.Definitions.Values.OfType<PartDefinition>(),p=>p.Name==Bolt.DisplayName);
        Assert.Equal(2,s.Of(bolt).Count());Assert.Single(s.Session.Snapshot.Bodies.Values);
        // The bill of materials counts them together.
        Assert.Equal(2,Assert.Single(BillOfMaterials.Create(s.Session.Snapshot).Parts,p=>p.Name==Bolt.DisplayName).Quantity);
        // Another length, a nut and a washer are parts of their own; a second nut shares the first.
        var longer=new InsertStandardPartCommand(Bolt with{Length=40},RigidTransform3d.Identity);await s.Session.ExecuteAsync(longer);
        Assert.False(longer.Shared);Assert.NotEqual(bolt,longer.Definition);
        var nut=new InsertStandardPartCommand(Bolt with{Kind=StandardPartKind.HexNut},RigidTransform3d.Identity);await s.Session.ExecuteAsync(nut);
        var nut2=new InsertStandardPartCommand(Bolt with{Kind=StandardPartKind.HexNut},RigidTransform3d.Identity);await s.Session.ExecuteAsync(nut2);
        Assert.False(nut.Shared);Assert.True(nut2.Shared);Assert.Equal(nut.Definition,nut2.Definition);
        // Undo takes the shared instance back and leaves the part.
        await s.Session.UndoAsync();Assert.Single(s.Of(nut.Definition!.Value));
        // After saving and opening again the part is still found and shared.
        using(var files=new TestFiles())
        {
            var storage=new CadDocumentStorage();var file=files.PathFor("shared.cadoryx");await s.Session.SaveAsync(storage,file);
            using var opened=await storage.LoadAsync(file,s.Assets);
            await using var session=new CadDocumentSession(opened.Snapshot,s.Assets,s.Kernel,new InlineSessionDispatcher());
            var again=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity);await session.ExecuteAsync(again);
            Assert.True(again.Shared);Assert.Equal(bolt,again.Definition);
        }
        // A part changed after it was inserted (here: a second body) is not the library part any more: the next one is made anew.
        await s.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5,5,5,RigidTransform3d.Identity),"Extra",bolt));
        var changed=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity);await s.Session.ExecuteAsync(changed);
        Assert.False(changed.Shared);Assert.NotEqual(bolt,changed.Definition);
    }

    [Fact]
    public async Task ABoltPutInAHoleStandsOnItsAxisAgainstTheFaceAndIsMatedInOneStep()
    {
        await using var s=new Scene();var (plate,body,wall,fingerprint)=await s.PlateAsync();
        int steps=s.Session.UndoNames.Count;var before=s.Session.Snapshot;
        // Clicked near the top: the bolt goes in from the top, its head on the plate's top face.
        var command=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,hole:new(plate,body,wall,fingerprint,new(34.5,20,8)),
            coaxialName:"Coaxial 1",seatName:"Plane 2");
        await s.Session.ExecuteAsync(command);
        Assert.Equal(steps+1,s.Session.UndoNames.Count);Assert.Equal(Bolt.DisplayName,s.Session.UndoNames[0]);
        var placed=Assert.Single(s.Of(command.Definition!.Value)).WorldTransform;
        Assert.True(Near(placed.Translation,new(30,20,10)),$"The bolt stands at {placed.Translation}.");
        Assert.True(Near(placed.Rotation.Rotate(new(0,0,1)),new(0,0,1)),"The bolt's axis points out of the top face.");
        var mates=s.Session.Snapshot.AssemblyConstraints.Values.OrderBy(c=>c.Name).ToArray();
        Assert.Equal([AssemblyConstraintKind.Coaxial,AssemblyConstraintKind.PlanarMate],mates.Select(c=>c.Kind));
        Assert.Equal(["Coaxial 1","Plane 2"],mates.Select(c=>c.Name));
        Assert.All(mates,m=>{Assert.Equal(plate,m.PrimaryPath);Assert.Equal(command.Instance,m.SecondaryPath);});
        Assert.All(mates,m=>Assert.Equal(AssemblyConstraintStatus.Satisfied,m.Evaluate(s.Session.Snapshot).Status));
        // One undo takes the bolt, its part and both mates back.
        await s.Session.UndoAsync();
        Assert.Same(before.Definitions,s.Session.Snapshot.Definitions);Assert.Empty(s.Session.Snapshot.AssemblyConstraints);

        // Clicked near the bottom of the through hole: from below, the head on the bottom face, the axis pointing down.
        var below=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,hole:new(plate,body,wall,fingerprint,new(25.5,20,1)));
        await s.Session.ExecuteAsync(below);
        placed=Assert.Single(s.Of(below.Definition!.Value)).WorldTransform;
        Assert.True(Near(placed.Translation,new(30,20,0)),$"The bolt stands at {placed.Translation}.");
        Assert.True(Near(placed.Rotation.Rotate(new(0,0,1)),new(0,0,-1)),"The bolt's axis points out of the bottom face.");
        Assert.Equal(2,s.Session.Snapshot.AssemblyConstraints.Count);

        // A nut on the other end of the same hole shares nothing with the bolt and sits on the top face.
        var nut=new InsertStandardPartCommand(Bolt with{Kind=StandardPartKind.HexNut},RigidTransform3d.Identity,hole:new(plate,body,wall,fingerprint,new(34.5,20,9)));
        await s.Session.ExecuteAsync(nut);
        var nutAt=Assert.Single(s.Of(nut.Definition!.Value)).WorldTransform;
        Assert.True(Near(nutAt.Translation,new(30,20,10)));Assert.True(Near(nutAt.Rotation.Rotate(new(0,0,1)),new(0,0,1)));
        // A washer goes in the same way, by its bore.
        var washer=new InsertStandardPartCommand(Bolt with{Kind=StandardPartKind.Washer},RigidTransform3d.Identity,hole:new(plate,body,wall,fingerprint,new(34.5,20,9)));
        await s.Session.ExecuteAsync(washer);
        Assert.True(Near(Assert.Single(s.Of(washer.Definition!.Value)).WorldTransform.Translation,new(30,20,10)));
        Assert.Equal(6,s.Session.Snapshot.AssemblyConstraints.Count);
        Assert.All(s.Session.Snapshot.AssemblyConstraints.Values,m=>Assert.Equal(AssemblyConstraintStatus.Satisfied,m.Evaluate(s.Session.Snapshot).Status));
    }

    /// <summary>
    /// A through hole counterbored ⌀16 mm 5 mm deep from the top of the plate: a click on the upper half of the shaft seats the bolt on the
    /// counterbore's floor, one on the lower half on the bottom face; the counterbore's wall is refused with the inspection's reason.
    /// </summary>
    [Fact]
    public async Task ABoltInACounterboredHoleSitsOnTheCounterboresFloor()
    {
        await using var s=new Scene();var (plate,body,_,_)=await s.PlateAsync();
        await s.Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(8,10,RigidTransform3d.Translate(30,20,5)),"Counterbore",s.PlatePart));
        var cutter=s.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Counterbore");
        await s.Session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[body,cutter.Id]));
        var cut=s.Session.Snapshot.Bodies.Values.Single(b=>b.PartId==s.PlatePart);
        var (shaft,fingerprint)=s.RoundFace(cut,4.5);var (counterbore,_)=s.RoundFace(cut,8);
        var upper=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,hole:new(plate,cut.Id,shaft,fingerprint,new(34.5,20,4)));
        await s.Session.ExecuteAsync(upper);
        var placed=Assert.Single(s.Of(upper.Definition!.Value)).WorldTransform;
        Assert.True(Near(placed.Translation,new(30,20,5)),$"The bolt stands at {placed.Translation}.");
        Assert.True(Near(placed.Rotation.Rotate(new(0,0,1)),new(0,0,1)));
        Assert.All(s.Session.Snapshot.AssemblyConstraints.Values,m=>Assert.Equal(AssemblyConstraintStatus.Satisfied,m.Evaluate(s.Session.Snapshot).Status));
        var lower=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,hole:new(plate,cut.Id,shaft,fingerprint,new(25.5,20,1)));
        await s.Session.ExecuteAsync(lower);
        placed=s.Of(upper.Definition!.Value).Single(o=>!o.Path.Equals(upper.Instance)).WorldTransform;
        Assert.True(Near(placed.Translation,new(30,20,0)),$"The bolt stands at {placed.Translation}.");
        Assert.True(Near(placed.Rotation.Rotate(new(0,0,1)),new(0,0,-1)));
        var kept=s.Session.Snapshot;
        var wall=await Assert.ThrowsAnyAsync<Exception>(()=>s.Session.ExecuteAsync(new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,
            hole:new(plate,cut.Id,counterbore,fingerprint,new(38,20,8)))));
        Assert.Equal("Kernel.HoleSelectShaftNotCounterbore",Key(wall));Assert.Same(kept,s.Session.Snapshot);
    }

    /// <summary>
    /// A through hole countersunk 90° at the top: a hex head cannot sit in the cone, so the upper half of the shaft is refused with that
    /// reason; from the lower half the bolt goes in from the bottom face.
    /// </summary>
    [Fact]
    public async Task ACountersunkEndIsRefusedAndTheOtherEndTakesTheBolt()
    {
        await using var s=new Scene();var (plate,body,_,_)=await s.PlateAsync();
        await s.Session.ExecuteAsync(new AddBodyCommand(new ConeRecipe(4.5,10.5,6,RigidTransform3d.Translate(30,20,6)),"Countersink",s.PlatePart));
        var cutter=s.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Countersink");
        await s.Session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[body,cutter.Id]));
        var cut=s.Session.Snapshot.Bodies.Values.Single(b=>b.PartId==s.PlatePart);
        var (shaft,fingerprint)=s.RoundFace(cut,4.5);
        var kept=s.Session.Snapshot;
        var sunk=await Assert.ThrowsAnyAsync<Exception>(()=>s.Session.ExecuteAsync(new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,
            hole:new(plate,cut.Id,shaft,fingerprint,new(34.5,20,5)))));
        Assert.Equal("Kernel.AssemblyHoleCountersunk",Key(sunk));Assert.Same(kept,s.Session.Snapshot);
        var lower=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,hole:new(plate,cut.Id,shaft,fingerprint,new(25.5,20,1)));
        await s.Session.ExecuteAsync(lower);
        var placed=Assert.Single(s.Of(lower.Definition!.Value)).WorldTransform;
        Assert.True(Near(placed.Translation,new(30,20,0)),$"The bolt stands at {placed.Translation}.");
        Assert.True(Near(placed.Rotation.Rotate(new(0,0,1)),new(0,0,-1)));
    }

    /// <summary>
    /// The faces of an extruded part are swept faces: the bore of a nut, swept from an exact circle along its axis, is a cylinder datum,
    /// and its flats, swept from exact lines, are plane datums.
    /// </summary>
    [Fact]
    public async Task TheSweptBoreAndFlatsOfAnExtrudedNutAreExactDatums()
    {
        await using var s=new Scene();
        var nut=new InsertStandardPartCommand(Bolt with{Kind=StandardPartKind.HexNut},RigidTransform3d.Identity);await s.Session.ExecuteAsync(nut);
        var doc=s.Session.Snapshot;var body=doc.Bodies[((PartDefinition)doc.Definitions[nut.Definition!.Value]).Bodies.Single()];
        List<int> swept=[];string fingerprint;
        using(var shape=OcctGeometryBridge.ReadShape(body.Geometry,s.Assets))using(var map=TopologySnapshot.Create(shape))
        {
            fingerprint=map.Fingerprint;
            foreach(var item in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
            {
                using var face=map.CopySubshape(item.Selection);
                if(face.GetFaceSurfaceSnapshot().SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion)swept.Add(item.Selection.Index);
            }
        }
        Assert.Equal(7,swept.Count);
        var datums=new List<AssemblyDatumReference>();
        foreach(int index in swept)datums.Add(await s.Kernel.ResolveAssemblyDatumAsync(doc,nut.Instance!,body.Id,index,fingerprint,s.Assets));
        var bore=Assert.Single(datums,d=>d.Geometry==AssemblyDatumGeometry.CylinderFace);
        Assert.Equal(4,bore.RadiusMm,9);Assert.Equal(1,Math.Abs(bore.LocalAxis.Z),9);
        Assert.True(Math.Abs(bore.LocalPoint.X)<1e-9&&Math.Abs(bore.LocalPoint.Y)<1e-9);
        var flats=datums.Where(d=>d.Geometry==AssemblyDatumGeometry.PlaneFace).ToArray();
        Assert.Equal(6,flats.Length);
        // Each flat lies 6.5 mm (half of 13 across flats) from the axis, facing out.
        Assert.All(flats,f=>{Assert.Equal(0,f.LocalAxis.Z,9);Assert.Equal(6.5,f.LocalPoint.Dot(f.LocalAxis),9);});
    }

    [Fact]
    public async Task WhatCannotGoInAHoleIsRefusedWithItsReasonAndChangesNothing()
    {
        await using var s=new Scene();var (plate,body,wall,fingerprint)=await s.PlateAsync();
        var kept=s.Session.Snapshot;
        // A gear does not go in a hole.
        var gear=await Assert.ThrowsAnyAsync<Exception>(()=>s.Session.ExecuteAsync(new InsertStandardPartCommand(new StandardPartSpec(StandardPartKind.SpurGear),
            RigidTransform3d.Identity,hole:new(plate,body,wall,fingerprint,new(34.5,20,8)))));
        Assert.Equal("Commands.StandardPartHoleFastenersOnly",Key(gear));
        Assert.Same(kept,s.Session.Snapshot);
        // The outside of a round post is no hole.
        var (postPath,post,side,postPrint)=await s.PostAsync();
        kept=s.Session.Snapshot;
        var outside=await Assert.ThrowsAnyAsync<Exception>(()=>s.Session.ExecuteAsync(new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,
            hole:new(postPath,post,side,postPrint,new(105,0,10)))));
        Assert.Equal("Kernel.HoleSurfaceIsOuterMaterial",Key(outside));
        Assert.Same(kept,s.Session.Snapshot);
    }

    /// <summary>
    /// The library window's flow: the wall of the hole is clicked in the main view; the position shown is the hole's, and Insert puts the
    /// bolt in it and mates it. A round face that is no hole says why and keeps the clicked point.
    /// </summary>
    [Fact]
    public async Task TheLibraryWindowPutsABoltInAClickedHole()
    {
        await using var s=new Scene();var (plate,body,wall,fingerprint)=await s.PlateAsync();
        var document=new CadDocumentViewModel(s.Session,s.Kernel,new CadMessageLog());
        try
        {
            var library=new StandardPartViewModel(document){Kind=StandardPartKind.HexBolt,Size="M8",Length=30};
            var picking=library.PickPositionCommand.ExecuteAsync(null);
            Assert.True(document.IsModelPickPending);Assert.Equal(Strings.StandardPickHoleHint,document.ToolStatus);
            document.ReceiveModelPick(new ModelPick(plate,body,wall,fingerprint,new(34.5,20,8),new(34.5,20,8)));
            await picking;
            Assert.Equal(string.Format(Strings.StandardPickedHole,9.0),library.Status);
            Assert.Equal((30.0,20.0,10.0),(library.PositionX,library.PositionY,library.PositionZ));
            await library.InsertCommand.ExecuteAsync(null);
            Assert.Equal(string.Format(Strings.StandardInsertedInHole,Bolt.DisplayName),library.Status);
            Assert.Equal(2,s.Session.Snapshot.AssemblyConstraints.Count);
            // The names are those of a mate made with Mate.
            Assert.Contains(s.Session.Snapshot.AssemblyConstraints.Values,c=>c.Name==AssemblyConstraintsViewModel.RelationName(AssemblyConstraintKind.Coaxial)+" 1");
            // Insert again: the hole is used once; the next is one more instance of the same part where the boxes say, unmated.
            await library.InsertCommand.ExecuteAsync(null);
            Assert.Equal(string.Format(Strings.StandardInsertedShared,Bolt.DisplayName),library.Status);
            Assert.Equal(2,s.Session.Snapshot.AssemblyConstraints.Count);

            // The outside of a round post: the reason is said and the clicked point is the position.
            var (postPath,post,side,print)=await s.PostAsync();
            picking=library.PickPositionCommand.ExecuteAsync(null);
            document.ReceiveModelPick(new ModelPick(postPath,post,side,print,new(105,0,10),new(105,0,10)));
            await picking;
            Assert.Equal(string.Format(Strings.StandardHoleRefused,CadMessageText.Of(new CadMessage("Kernel.HoleSurfaceIsOuterMaterial",
                "The selected surface is outer material, not an inward bore wall."))),library.Status);
            Assert.Equal((105.0,0.0,10.0),(library.PositionX,library.PositionY,library.PositionZ));
        }
        finally{document.Detach();}
    }
}
