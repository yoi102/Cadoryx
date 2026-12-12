using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Regression tests for viewport primitive construction performance, state resets,
/// degenerate pointer safety, and reliable commit completion (2026-12-13).
/// </summary>
public sealed class PrimitiveConstructionTests
{
    [Fact]
    public async Task ViewportConstructionSuppressesSpuriousPreviewChangedEvents()
    {
        var kernel = new OcctGeometryKernel();
        await using var session = new CadDocumentSession(DocumentSnapshot.Create("CylinderPerf"),
            new MemoryAssetStore(), kernel, new InlineSessionDispatcher());
        var vm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            int previewChanged = 0;
            vm.PreviewChanged += (_, _) => previewChanged++;

            vm.StartTool("Cylinder");
            Assert.Equal(0, previewChanged);
            vm.ConstructionPointer(new(0, 0, 0), 100, 100, 2, true);
            for (int i = 1; i <= 30; i++)
                Assert.NotNull(vm.ConstructionPointer(new(i, i * 0.5, 0), 100 + i * 2, 100 + i, 2, false).Ghost);
            vm.ConstructionPointer(new(30, 15, 0), 160, 130, 2, true);
            Assert.True(vm.IsConstructionHeightStage);
            for (int i = 1; i <= 30; i++)
                Assert.NotNull(vm.ConstructionPointer(new(30, 15, 0), 160, 130 - i * 2, 2, false).Ghost);
            var finish = vm.ConstructionPointer(new(30, 15, 0), 160, 70, 2, true);
            Assert.True(finish.PreviewNow);
            Assert.Equal(0, previewChanged);

            await vm.CompleteViewportConstructionAsync(commitImmediately: true);
            Assert.Single(session.Snapshot.Bodies);
            Assert.Equal(0, previewChanged);

            // Real typed-value previews still raise PreviewChanged when shown and when invalidated.
            vm.StartTool("Box");
            vm.UseTypedValues();
            await vm.PreviewCommand.ExecuteAsync(null);
            Assert.True(vm.HasPreview);
            Assert.Equal(1, previewChanged);
            vm.SizeX = 75;
            Assert.False(vm.HasPreview);
            Assert.Equal(2, previewChanged);
        }
        finally
        {
            await vm.StopToolsAsync();
            vm.Detach();
        }
    }

    [Fact]
    public async Task StartToolSameKindResetsDefaultSizes()
    {
        var kernel = new OcctGeometryKernel();
        await using var session = new CadDocumentSession(DocumentSnapshot.Create("ResetDefaults"),
            new MemoryAssetStore(), kernel, new InlineSessionDispatcher());
        var vm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            vm.StartTool("Cylinder");
            Assert.Equal((15d, 40d), (vm.SizeX, vm.SizeZ));
            vm.SizeX = 123;
            vm.SizeZ = 0.001;
            vm.StartTool("Cylinder");
            Assert.Equal((15d, 40d), (vm.SizeX, vm.SizeZ));
            Assert.True(vm.IsViewportConstructing);
        }
        finally
        {
            await vm.StopToolsAsync();
            vm.Detach();
        }
    }

    [Theory]
    [InlineData("Box")]
    [InlineData("Cylinder")]
    [InlineData("Sphere")]
    [InlineData("Cone")]
    [InlineData("Torus")]
    [InlineData("Wedge")]
    public async Task DegenerateAndExtremePointerSamplesDoNotThrowOrAbortConstruction(string kind)
    {
        var kernel = new OcctGeometryKernel();
        await using var session = new CadDocumentSession(DocumentSnapshot.Create("Edges-" + kind),
            new MemoryAssetStore(), kernel, new InlineSessionDispatcher());
        var vm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            vm.StartTool(kind);
            // Non-finite anchor is ignored.
            Assert.Equal((null, false), vm.ConstructionPointer(new(double.NaN, 0, 0), 100, 100, 2, true));
            // Click 1.
            Assert.Equal((null, false), vm.ConstructionPointer(new(0, 0, 0), 100, 100, 2, true));
            // 0px move returns null ghost without throwing (including Torus and Cone).
            var zero = vm.ConstructionPointer(new(0, 0, 0), 100, 100, 2, false);
            Assert.Null(zero.Ghost);
            Assert.False(zero.PreviewNow);
            Assert.True(vm.IsViewportConstructing);
            // Extreme near-horizon point (> 1_000_000 mm) returns null ghost without throwing.
            var huge = vm.ConstructionPointer(new(5_000_000, 0, 0), 100, 1, 2, false);
            Assert.Null(huge.Ghost);
            Assert.True(vm.IsViewportConstructing);
            // Non-finite pointer sample is safely ignored.
            var nan = vm.ConstructionPointer(new(double.PositiveInfinity, 0, 0), 100, 1, 2, false);
            Assert.Null(nan.Ghost);
            Assert.True(vm.IsViewportConstructing);
            // Normal move still produces a valid ghost afterwards.
            var valid = vm.ConstructionPointer(new(12, 8, 0), 124, 116, 2, false);
            Assert.NotNull(valid.Ghost);
            valid.Ghost!.Validate();
        }
        finally
        {
            await vm.StopToolsAsync();
            vm.Detach();
        }
    }
}
