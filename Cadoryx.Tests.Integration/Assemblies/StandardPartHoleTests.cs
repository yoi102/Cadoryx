using Cadoryx.Commands;
using Cadoryx.Commands.Features;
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
        /// <summary>
        /// 2026-12-09: the plate with its hole cut by extruding a sketch circle (⌀9 mm, through) at (30, 20), as a user makes it; the bore is
        /// a face swept from the circle, whose rims are fitted curves. Its instance, its body and the bore in its exact map.
        /// </summary>
        public async Task<(OccurrencePath Path,BodyId Body,int Wall,string Fingerprint)> ExtrudedPlateAsync()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,40,10,RigidTransform3d.Identity),"Plate"));
            PlatePart=Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Plate").PartId;
            var body=await CutAsync(4.5,20,-5);
            var (wall,fingerprint)=SweptFace(body,4.5);
            return (Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==PlatePart).Path,body.Id,wall,fingerprint);
        }
        /// <summary>Cuts the plate by extruding a sketch circle of the radius at (30, 20), from the height and as far as the depth; the plate after it.</summary>
        public async Task<CadBody> CutAsync(double radius,double depth,double z)
        {
            var body=Session.Snapshot.Bodies.Values.Single(b=>b.PartId==PlatePart);
            await Session.ExecuteAsync(new AddExtrusionCommand(new ExtrudeRecipe(SketchProfile.FromCircle(new(0,0),radius),depth,RigidTransform3d.Translate(30,20,z),
                new(Operation:ExtrusionOperation.Cut,Source:body.Geometry)),"Hole",null,body.Id));
            return Session.Snapshot.Bodies.Values.Single(b=>b.PartId==PlatePart);
        }
        /// <summary>The one swept face of the radius (a bore extruded from a circle) of a body in its exact map.</summary>
        public (int Index,string Fingerprint) SweptFace(CadBody body,double radius)
        {
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            int index=map.Topology.Single(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;
                using var face=map.CopySubshape(t.Selection);
                if(face.GetFaceSurfaceSnapshot().SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion)return false;
                var box=face.GetBoundingBox();return Math.Abs((box.Maximum.X-box.Minimum.X)/2-radius)<1e-3;
            }).Selection.Index;
            return (index,map.Fingerprint);
        }
        /// <summary>An edge of the rim of the radius about (30, 20) at the height, in a body's exact map, and whether it is an exact circle.</summary>
        public (int Index,bool Circle) Rim(CadBody body,double radius,double z)
        {
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var rim=map.Topology.First(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)return false;
                using var edge=map.CopySubshape(t.Selection);var box=edge.GetBoundingBox();double near=radius+1e-3;
                // The rim may be one edge or several arcs; an arc of it spans most of its diameter, which a smaller rim inside does not.
                return Math.Abs(box.Minimum.Z-z)<1e-3&&Math.Abs(box.Maximum.Z-z)<1e-3&&box.Minimum.X>30-near&&box.Maximum.X<30+near&&
                    box.Minimum.Y>20-near&&box.Maximum.Y<20+near&&Math.Max(box.Maximum.X-box.Minimum.X,box.Maximum.Y-box.Minimum.Y)>1.8*radius;
            });
            using var picked=map.CopySubshape(rim.Selection);
            return (rim.Selection.Index,picked.GetEdgeCurveSnapshot().CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Circle);
        }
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
    /// 2026-12-09: a hole cut by extruding a sketch circle is a hole as a drilled one is. Its bore, swept from the circle, is proved a
    /// cylinder from that circle and the extrusion's direction, and its fitted rims from the bore and the faces across it; the bolt goes in
    /// from the top and is mated to the bore. A counterbore cut the same way seats it on its floor.
    /// </summary>
    [Fact]
    public async Task AHoleCutByExtrudingASketchCircleTakesABolt()
    {
        await using var s=new Scene();var (plate,body,wall,fingerprint)=await s.ExtrudedPlateAsync();
        var doc=s.Session.Snapshot;
        // The rims are fitted curves, not circles.
        Assert.False(s.Rim(doc.Bodies[body],4.5,10).Circle);
        var hole=await s.Kernel.ReadAssemblyHoleAsync(doc,plate,body,wall,fingerprint,new(34.5,20,8),s.Assets);
        Assert.Equal(wall,hole.WallFace);Assert.Equal(9,hole.DiameterMm,9);Assert.True(hole.Through);Assert.False(hole.Counterbored);
        Assert.True(Near(hole.Seat,new(30,20,10)),$"{hole.Seat}");Assert.True(Near(hole.Inward,new(0,0,-1)),$"{hole.Inward}");
        var bolt=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,hole:new(plate,body,wall,fingerprint,new(34.5,20,8)));
        await s.Session.ExecuteAsync(bolt);
        var placed=Assert.Single(s.Of(bolt.Definition!.Value)).WorldTransform;
        Assert.True(Near(placed.Translation,new(30,20,10)),$"The bolt stands at {placed.Translation}.");
        Assert.True(Near(placed.Rotation.Rotate(new(0,0,1)),new(0,0,1)));
        Assert.Equal(2,s.Session.Snapshot.AssemblyConstraints.Count);
        Assert.All(s.Session.Snapshot.AssemblyConstraints.Values,m=>Assert.Equal(AssemblyConstraintStatus.Satisfied,m.Evaluate(s.Session.Snapshot).Status));
        var datum=await s.Kernel.ResolveAssemblyDatumAsync(s.Session.Snapshot,plate,body,wall,fingerprint,s.Assets);
        Assert.Equal(AssemblyDatumGeometry.CylinderFace,datum.Geometry);Assert.Equal(4.5,datum.RadiusMm,9);

        // A counterbore ⌀16 mm 5 mm deep extruded down from above the top: the shaft's upper half seats the bolt on its floor.
        await s.Session.UndoAsync();
        var cut=await s.CutAsync(8,10,5);
        var (shaft,print)=s.SweptFace(cut,4.5);
        var counterbored=await s.Kernel.ReadAssemblyHoleAsync(s.Session.Snapshot,plate,cut.Id,shaft,print,new(34.5,20,4),s.Assets);
        Assert.True(counterbored.Counterbored);Assert.Equal(shaft,counterbored.WallFace);
        Assert.True(Near(counterbored.Seat,new(30,20,5)),$"{counterbored.Seat}");Assert.True(Near(counterbored.Inward,new(0,0,-1)));
    }

    /// <summary>
    /// 2026-12-09: the rim of a hole clicked in place of its wall: the bolt goes in from the end of that rim, wherever the click was. The
    /// rims of an extruded hole are fitted curves, those of a drilled one circles; the mouth of a counterbore and the edge of its floor
    /// round the shaft seat it on the floor, the bottom rim from below. An edge that is no rim of one hole is refused and changes nothing.
    /// </summary>
    [Fact]
    public async Task TheClickedRimOfAHoleDecidesTheEndTheBoltGoesInFrom()
    {
        await using var s=new Scene();var (plate,body,wall,fingerprint)=await s.ExtrudedPlateAsync();
        var cad=s.Session.Snapshot.Bodies[body];
        var (top,_)=s.Rim(cad,4.5,10);var (bottom,_)=s.Rim(cad,4.5,0);
        var fromTop=await s.Kernel.ReadAssemblyHoleAsync(s.Session.Snapshot,plate,body,top,fingerprint,new(25.5,20,0),s.Assets);
        Assert.Equal(wall,fromTop.WallFace);Assert.True(Near(fromTop.Seat,new(30,20,10)),$"{fromTop.Seat}");Assert.True(Near(fromTop.Inward,new(0,0,-1)));
        // The bottom rim, with a click given near the top: the rim decides.
        var command=new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,hole:new(plate,body,bottom,fingerprint,new(34.5,20,9)));
        await s.Session.ExecuteAsync(command);
        var placed=Assert.Single(s.Of(command.Definition!.Value)).WorldTransform;
        Assert.True(Near(placed.Translation,new(30,20,0)),$"The bolt stands at {placed.Translation}.");
        Assert.True(Near(placed.Rotation.Rotate(new(0,0,1)),new(0,0,-1)));
        Assert.Equal(2,s.Session.Snapshot.AssemblyConstraints.Count);
        Assert.All(s.Session.Snapshot.AssemblyConstraints.Values,m=>Assert.Equal(AssemblyConstraintStatus.Satisfied,m.Evaluate(s.Session.Snapshot).Status));
        // A straight edge of the plate is no rim.
        int straight;
        using(var shape=OcctGeometryBridge.ReadShape(cad.Geometry,s.Assets))using(var map=TopologySnapshot.Create(shape))
            straight=map.Topology.First(t=>
            {
                if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)return false;
                using var edge=map.CopySubshape(t.Selection);var box=edge.GetBoundingBox();
                return edge.GetEdgeCurveSnapshot().CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Line&&box.Maximum.X-box.Minimum.X>50;
            }).Selection.Index;
        var kept=s.Session.Snapshot;
        var refused=await Assert.ThrowsAnyAsync<Exception>(()=>s.Session.ExecuteAsync(new InsertStandardPartCommand(Bolt,RigidTransform3d.Identity,
            hole:new(plate,body,straight,fingerprint,new(30,0,10)))));
        Assert.Equal("Kernel.AssemblyHoleRimNotOfHole",Key(refused));Assert.Same(kept,s.Session.Snapshot);

        // A drilled hole counterbored ⌀16 mm 5 mm deep: its rims are circles.
        await using var d=new Scene();var (drilled,plain,_,_)=await d.PlateAsync();
        await d.Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(8,10,RigidTransform3d.Translate(30,20,5)),"Counterbore",d.PlatePart));
        var cutter=d.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Counterbore");
        await d.Session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[plain,cutter.Id]));
        var bored=d.Session.Snapshot.Bodies.Values.Single(b=>b.PartId==d.PlatePart);
        var (shaft,print)=d.RoundFace(bored,4.5);
        var (mouth,round)=d.Rim(bored,8,10);var (floor,_)=d.Rim(bored,4.5,5);var (end,_)=d.Rim(bored,4.5,0);
        Assert.True(round);
        foreach(int rim in new[]{mouth,floor})
        {
            var seat=await d.Kernel.ReadAssemblyHoleAsync(d.Session.Snapshot,drilled,bored.Id,rim,print,Vector3d.Zero,d.Assets);
            Assert.Equal(shaft,seat.WallFace);Assert.True(seat.Counterbored);Assert.True(Near(seat.Seat,new(30,20,5)),$"{seat.Seat}");
        }
        var below=await d.Kernel.ReadAssemblyHoleAsync(d.Session.Snapshot,drilled,bored.Id,end,print,new(30,20,10),d.Assets);
        Assert.False(below.Counterbored);Assert.True(Near(below.Seat,new(30,20,0)),$"{below.Seat}");Assert.True(Near(below.Inward,new(0,0,1)));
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
            Assert.True(document.IsModelPickPending);Assert.Equal(Strings.StandardPickHoleHint,document.ToolStatus);Assert.Equal(Strings.StandardPickHoleHint,document.ToolPrompt);
            // A fastener's pick takes the rims of holes as well as their walls (2026-12-09).
            Assert.True(document.ModelPickTakesEdges);
            document.ReceiveModelPick(new ModelPick(plate,body,wall,fingerprint,new(34.5,20,8),new(34.5,20,8)));
            Assert.False(document.ModelPickTakesEdges);
            await picking;Assert.Null(document.ToolPrompt);Assert.Equal(Strings.ToolStatusHint,document.ToolStatus);
            // A 9 mm hole is the normal ISO 273 clearance of M8 (2026-12-09): the status names it and the size stays M8.
            Assert.Equal(string.Format(Strings.StandardPickedHoleSize,9.0,"M8"),library.Status);Assert.Equal("M8",library.Size);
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

            // The hole's bottom rim clicked: the position is the hole's bottom end, whatever point of the rim was hit.
            var bottom=s.Rim(s.Session.Snapshot.Bodies[body],4.5,0).Index;
            picking=library.PickPositionCommand.ExecuteAsync(null);
            document.ReceiveModelPick(new ModelPick(plate,body,bottom,fingerprint,new(25.5,20,0),new(25.5,20,0),Cadoryx.Db.History.TopologyKind.Edge));
            await picking;
            Assert.Equal(string.Format(Strings.StandardPickedHoleSize,9.0,"M8"),library.Status);Assert.Equal("M8",library.Size);
            Assert.Equal((30.0,20.0,0.0),(library.PositionX,library.PositionY,library.PositionZ));
            await library.InsertCommand.ExecuteAsync(null);
            Assert.Equal(4,s.Session.Snapshot.AssemblyConstraints.Count);
            // A gear does not go in a hole: its pick takes faces only.
            library.Kind=StandardPartKind.SpurGear;
            picking=library.PickPositionCommand.ExecuteAsync(null);
            Assert.False(document.ModelPickTakesEdges);document.CancelModelPick();await picking;
            library.Kind=StandardPartKind.HexBolt;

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
