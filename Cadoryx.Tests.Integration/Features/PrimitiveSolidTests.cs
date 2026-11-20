using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;

namespace Cadoryx.Tests.Features;

public sealed class PrimitiveSolidTests
{
    public static TheoryData<string> Kinds => new() { "sphere", "cone", "frustum", "torus", "wedge", "ridge" };

    private static (GeometryRecipe Recipe, double Volume, Bounds3d Bounds) Case(string kind)
    {
        var at = RigidTransform3d.Translate(5, -3, 2);
        return kind switch
        {
            "sphere" => (new SphereRecipe(4, at), 4.0 / 3 * Math.PI * 64, new(new(1, -7, -2), new(9, 1, 6))),
            "cone" => (new ConeRecipe(3, 0, 9, at), Math.PI * 9 * 9 / 3, new(new(2, -6, 2), new(8, 0, 11))),
            "frustum" => (new ConeRecipe(4, 2, 6, at), Math.PI * 6 / 3 * (16 + 8 + 4), new(new(1, -7, 2), new(9, 1, 8))),
            "torus" => (new TorusRecipe(10, 2, at), 2 * Math.PI * Math.PI * 10 * 4, new(new(-7, -15, 0), new(17, 9, 4))),
            "wedge" => (new WedgeRecipe(10, 4, 6, 2, at), (10 + 2) / 2.0 * 6 * 4, new(new(5, -3, 2), new(15, 1, 8))),
            _ => (new WedgeRecipe(10, 4, 6, 0, at), 10 / 2.0 * 6 * 4, new(new(5, -3, 2), new(15, 1, 8)))
        };
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task PrimitiveBuildsExactVolumeBoundsAndSurvivesStorage(string kind)
    {
        var (recipe, volume, bounds) = Case(kind);
        var assets = new MemoryAssetStore(); var storage = new CadDocumentStorage(); using var files = new TestFiles();
        await using var session = new CadDocumentSession(DocumentSnapshot.Create("Primitive " + kind), assets,
            new OcctGeometryKernel(), new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(recipe, kind));
        var feature = session.Snapshot.Features.Values.Single();
        Assert.Equal(volume, feature.Result.VolumeMm3, 3);
        Assert.Equal(BodyKind.Solid, feature.Result.Kind);
        var actual = feature.Result.Bounds;
        foreach (var (e, a) in new[] { (bounds.Min, actual.Min), (bounds.Max, actual.Max) })
        {
            Assert.Equal(e.X, a.X, 3); Assert.Equal(e.Y, a.Y, 3); Assert.Equal(e.Z, a.Z, 3);
        }
        string path = files.PathFor(kind + ".cadoryx"); await session.SaveAsync(storage, path);
        using var loaded = await storage.LoadAsync(path, assets);
        Assert.Equal(recipe, loaded.Snapshot.Features.Values.Single().Recipe);
    }

    [Fact]
    public async Task PrimitiveParametersDriveRecomputeAndRejectInvalidShapes()
    {
        var assets = new MemoryAssetStore();
        await using var session = new CadDocumentSession(DocumentSnapshot.Create("Primitive parameters"), assets,
            new OcctGeometryKernel(), new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new ConeRecipe(4, 0, 6, RigidTransform3d.Identity), "Cone"));
        var cone = session.Snapshot.Features.Values.Single();
        var targets = ParameterTargets.All(session.Snapshot).Where(t => t.Owner == cone.Id.Value).Select(t => t.Property).ToArray();
        Assert.Equal(["BottomRadius", "TopRadius", "Height"], targets.Where(t => t is "BottomRadius" or "TopRadius" or "Height").ToArray());
        var top = new CadParameter(Guid.NewGuid(), "top", ParameterDimension.Length, "2 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([top],
            [new ParameterBinding(Guid.NewGuid(), top.Id, ParameterTarget.Feature(cone.Id, "TopRadius"))])));
        var driven = session.Snapshot.Features[cone.Id];
        Assert.Equal(new ConeRecipe(4, 2, 6, RigidTransform3d.Identity), driven.Recipe);
        Assert.Equal(Math.PI * 6 / 3 * (16 + 8 + 4), driven.Result.VolumeMm3, 3);
        var before = session.Snapshot;
        await Assert.ThrowsAnyAsync<Exception>(() => session.ExecuteAsync(new SetParametersCommand(
            session.Snapshot.Parameters with { Parameters = [top with { Expression = "4 mm" }] })));
        Assert.Same(before, session.Snapshot);
    }

    [Fact]
    public void PrimitiveRecipesValidateMoveAndScale()
    {
        Assert.Throws<CadValidationException>(() => new SphereRecipe(0, RigidTransform3d.Identity).Validate());
        Assert.Throws<CadValidationException>(() => new ConeRecipe(0, 0, 5, RigidTransform3d.Identity).Validate());
        Assert.Throws<CadValidationException>(() => new TorusRecipe(2, 2, RigidTransform3d.Identity).Validate());
        Assert.Throws<CadValidationException>(() => new WedgeRecipe(1, 1, 1, -1, RigidTransform3d.Identity).Validate());
        var wedge = new WedgeRecipe(10, 4, 6, 2, RigidTransform3d.Identity);
        Assert.True(PrimitiveRecipes.IsPrimitive(wedge));
        var moved = PrimitiveRecipes.WithPlacement(wedge, RigidTransform3d.Translate(1, 2, 3));
        Assert.Equal(new Vector3d(1, 2, 3), PrimitiveRecipes.Placement(moved).Translation);
        var scaled = Assert.IsType<WedgeRecipe>(OccurrenceGizmoMath.ScalePrimitive(wedge, 2));
        Assert.Equal((20, 8, 12, 4), (scaled.X, scaled.Y, scaled.Z, scaled.TopX));
        Assert.Equal(new Vector3d(-5, -2, -3), scaled.Placement.Translation);
        var torus = Assert.IsType<TorusRecipe>(OccurrenceGizmoMath.ScalePrimitive(new TorusRecipe(10, 2, RigidTransform3d.Translate(1, 1, 1)), 0.5));
        Assert.Equal((5, 1), (torus.MajorRadius, torus.MinorRadius));
        Assert.Equal(new Vector3d(1, 1, 1), torus.Placement.Translation);
        var handles = SolidDimensionHandles.Describe(new ConeRecipe(4, 0, 6, RigidTransform3d.Identity), RigidTransform3d.Identity);
        Assert.Equal([SolidDimension.ConeHeight, SolidDimension.ConeBottomRadius], handles.Select(h => h.Dimension).ToArray());
        Assert.Equal(4, SolidDimensionHandles.Describe(wedge, RigidTransform3d.Identity).Count);
    }

    [Theory]
    [InlineData("Sphere")][InlineData("Cone")][InlineData("Torus")][InlineData("Wedge")]
    public async Task ViewportConstructionCommitsEachPrimitive(string kind)
    {
        var kernel = new OcctGeometryKernel();
        await using var session = new CadDocumentSession(DocumentSnapshot.Create(kind), new MemoryAssetStore(),
            kernel, new InlineSessionDispatcher());
        var vm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            vm.StartTool(kind);
            Assert.True(vm.IsViewportConstructing);
            Assert.True(vm.HasSizeX);
            Assert.Equal(kind == "Wedge", vm.HasSizeW);
            Assert.False(vm.ConstructionPointer(new(0, 0, 0), 100, 100, 2, true).PreviewNow);
            var drag = vm.ConstructionPointer(new(8, 6, 0), 116, 112, 2, true);
            bool done = drag.PreviewNow;
            if (!done)
            {
                Assert.NotNull(drag.Ghost);
                done = vm.ConstructionPointer(new(8, 6, 0), 116, 92, 2, true).PreviewNow;
            }
            Assert.True(done);
            Assert.False(vm.IsViewportConstructing);
            await vm.PreviewCommand.ExecuteAsync(null);
            Assert.True(vm.HasPreview);
            await vm.ConfirmCommand.ExecuteAsync(null);
            var feature = session.Snapshot.Features.Values.Single();
            switch (feature.Recipe)
            {
                case SphereRecipe s: Assert.Equal(10, s.Radius, 6); break;
                case ConeRecipe c: Assert.Equal((10, 0), (c.BottomRadius, c.TopRadius)); Assert.Equal(10, c.Height, 6); break;
                case TorusRecipe t: Assert.Equal(10, t.MajorRadius, 6); Assert.Equal(2.5, t.MinorRadius, 6); break;
                case WedgeRecipe w: Assert.Equal((8, 6), (w.X, w.Y)); Assert.Equal(10, w.Z, 6); Assert.InRange(w.TopX, 0, 8); break;
                default: Assert.Fail("Unexpected recipe " + feature.Recipe.GetType().Name); break;
            }
            vm.EditFeature(feature.Id);
            Assert.Equal(kind, vm.ToolKind);
            Assert.NotNull(vm.SolidHandleRecipe());
        }
        finally { await vm.StopToolsAsync(); vm.Detach(); }
    }
}
