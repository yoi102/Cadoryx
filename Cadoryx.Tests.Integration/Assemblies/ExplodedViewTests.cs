using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Assemblies;

public sealed class ExplodedViewTests
{
    [Fact]
    public async Task ExplodingMovesComponentsApartOnScreenOnly()
    {
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Explode"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,2,2,RigidTransform3d.Identity),"Block"));
        var part=session.Snapshot.Bodies.Values.Single().PartId;
        await session.ExecuteAsync(new EditDocumentCommand("Second instance",s=>
        {
            var root=(AssemblyDefinition)s.Definitions[s.RootAssemblyId];
            return s with{Definitions=s.Definitions.SetItem(root.Id,root with{Children=root.Children.Add(new(ComponentSlotId.New(),part,"Block 2",RigidTransform3d.Translate(10,0,0)))})};
        }));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var assembled=vm.Scene;var placed=session.Snapshot;
            int changes=0;vm.SceneChanged+=(_,_)=>changes++;
            vm.ExplodeFactor=1;
            Assert.Equal(1,changes);
            var exploded=vm.Scene;
            double Gap(CadScene scene)=>Math.Abs(scene.Items[1].WorldTransform.Translation.X-scene.Items[0].WorldTransform.Translation.X);
            // Each centre moves its own distance from the middle again: the 10 mm spacing doubles.
            Assert.Equal(10,Gap(assembled),9);Assert.Equal(20,Gap(exploded),9);
            Assert.Same(placed,session.Snapshot);
            vm.ExplodeFactor=0;
            Assert.Equal(10,Gap(vm.Scene),9);
            Assert.Throws<ArgumentOutOfRangeException>(()=>vm.ExplodeFactor=2);
            // A single component has nothing to explode from.
            var empty=CadScene.FromDocument(DocumentSnapshot.Create("Empty"));
            Assert.Same(empty,CadDocumentViewModel.Explode(empty,1));
            // A component without finite bounds stays put and does not turn the others' offsets into NaN.
            var odd=assembled.Items[0] with{Path=new OccurrencePath(session.Snapshot.Id,[ComponentSlotId.New()]),
                Geometry=assembled.Items[0].Geometry with{Bounds=new(new(double.NaN,0,0),Vector3d.Zero)}};
            var mixed=CadDocumentViewModel.Explode(assembled with{Items=assembled.Items.Add(odd)},1);
            Assert.All(mixed.Items,i=>Assert.True(double.IsFinite(i.WorldTransform.Translation.X)));
            Assert.Equal(20,Gap(mixed),9);Assert.Equal(odd.WorldTransform,mixed.Items[2].WorldTransform);
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task ExplodeTrailsMatchDisplacedComponentsAndHideDuringPreview()
    {
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("ExplodeTrails"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,2,2,RigidTransform3d.Identity),"Block"));
        var part=session.Snapshot.Bodies.Values.Single().PartId;
        await session.ExecuteAsync(new EditDocumentCommand("Second instance",s=>
        {
            var root=(AssemblyDefinition)s.Definitions[s.RootAssemblyId];
            return s with{Definitions=s.Definitions.SetItem(root.Id,root with{Children=root.Children.Add(new(ComponentSlotId.New(),part,"Block 2",RigidTransform3d.Translate(10,0,0)))})};
        }));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            Assert.Empty(vm.CurrentExplodeTrails());
            vm.ExplodeFactor=1;
            var trails=vm.CurrentExplodeTrails();
            Assert.Equal(2,trails.Length);
            Assert.All(trails,t=>Assert.Equal(5,Math.Abs(t.To.X-t.From.X),6));
            // Previewing an edit hides explode trails until preview ends.
            vm.SetSketchPreview(session.Snapshot);
            Assert.Empty(vm.CurrentExplodeTrails());
            vm.SetSketchPreview(null);
            Assert.Equal(2,vm.CurrentExplodeTrails().Length);
            vm.ExplodeFactor=0;
            Assert.Empty(vm.CurrentExplodeTrails());
        }
        finally{vm.Detach();}
    }
}
