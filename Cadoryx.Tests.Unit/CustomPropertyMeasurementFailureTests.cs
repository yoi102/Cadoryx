using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Audit of 2026-12-14: after every command the surface area a linked custom property needs is measured. A measurement the kernel could
/// not make failed the command when its exception was not one of four types, and since the body then stayed unmeasured every later
/// command failed the same way. An OCCT failure keeps its mapped .NET type (an ArgumentException, a NullReferenceException, a
/// DivideByZeroException ...), so those got through. Now the area stays unknown (shown empty) and the command goes on.
/// </summary>
public sealed class CustomPropertyMeasurementFailureTests
{
    [Theory]
    [InlineData("argument")]
    [InlineData("null")]
    [InlineData("arithmetic")]
    [InlineData("validation")]
    public async Task AFailedAreaMeasurementLeavesTheAreaUnknownAndTheCommandsWorking(string failure)
    {
        var assets = new MemoryAssetStore();
        var kernel = new FailingInspector(failure);
        var part = DefinitionId.New(); var bodyId = BodyId.New(); var featureId = FeatureId.New(); var slot = ComponentSlotId.New();
        var snapshot = DocumentSnapshot.Create("Areas");
        CadDocumentSession session;
        using (var bytes = assets.Stage("Managed geometry stand-in; never native BRep"u8))
        {
            var geometry = new GeometryAssetRef(bytes.Id, GeometryRevisionId.New(), BodyKind.Solid, new(Vector3d.Zero, new(2, 3, 4)), 24);
            var layer = snapshot.Layers.Keys.Single();
            snapshot = snapshot with
            {
                Bodies = snapshot.Bodies.Add(bodyId, new CadBody(bodyId, part, "Imported", geometry, featureId, layer, new())),
                Features = snapshot.Features.Add(featureId, new FeatureDefinition(featureId, part, "Imported", new ImportedRecipe(geometry), [], bodyId, geometry)),
                Definitions = snapshot.Definitions.Add(part, new PartDefinition(part, "Part", [bodyId], [featureId])).SetItem(snapshot.RootAssemblyId,
                    new AssemblyDefinition(snapshot.RootAssemblyId, "Root", [new(slot, part, "Seed", RigidTransform3d.Identity)])),
                CustomProperties = CustomPropertyBook.Empty.With(part, [CustomProperty.Linked("Area", CustomPropertyLink.SurfaceArea)]),
            };
            snapshot.Validate();
            session = new CadDocumentSession(snapshot, assets, kernel, new InlineSessionDispatcher());
        }
        await using (session)
        {
            Assert.Single(CustomPropertyValues.UnmeasuredAreas(session.Snapshot));
            // Before: the inspector's exception failed the rename, and every command after it.
            await session.ExecuteAsync(new EditDocumentCommand("Rename", d => d with { Name = "Renamed" }));
            await session.ExecuteAsync(new EditDocumentCommand("Rename again", d => d with { Name = "Renamed again" }));
            Assert.Equal("Renamed again", session.Snapshot.Name);
            Assert.Equal(2, session.UndoNames.Count);
            Assert.Equal(2, kernel.Calls);
            Assert.Empty(session.Snapshot.CustomProperties.SurfaceAreas);
            Assert.Equal("", CustomPropertyValues.Evaluate(session.Snapshot, part, CustomProperty.Linked("Area", CustomPropertyLink.SurfaceArea)));
        }
    }

    [Fact]
    public async Task CancellingTheCommandStillCancelsIt()
    {
        var assets = new MemoryAssetStore();
        using var cancellation = new CancellationTokenSource();
        var kernel = new FailingInspector("cancel") { Cancellation = cancellation };
        var part = DefinitionId.New(); var bodyId = BodyId.New(); var featureId = FeatureId.New(); var slot = ComponentSlotId.New();
        var snapshot = DocumentSnapshot.Create("Areas");
        CadDocumentSession session;
        using (var bytes = assets.Stage("Managed geometry stand-in; never native BRep"u8))
        {
            var geometry = new GeometryAssetRef(bytes.Id, GeometryRevisionId.New(), BodyKind.Solid, new(Vector3d.Zero, new(2, 3, 4)), 24);
            var layer = snapshot.Layers.Keys.Single();
            snapshot = snapshot with
            {
                Bodies = snapshot.Bodies.Add(bodyId, new CadBody(bodyId, part, "Imported", geometry, featureId, layer, new())),
                Features = snapshot.Features.Add(featureId, new FeatureDefinition(featureId, part, "Imported", new ImportedRecipe(geometry), [], bodyId, geometry)),
                Definitions = snapshot.Definitions.Add(part, new PartDefinition(part, "Part", [bodyId], [featureId])).SetItem(snapshot.RootAssemblyId,
                    new AssemblyDefinition(snapshot.RootAssemblyId, "Root", [new(slot, part, "Seed", RigidTransform3d.Identity)])),
                CustomProperties = CustomPropertyBook.Empty.With(part, [CustomProperty.Linked("Area", CustomPropertyLink.SurfaceArea)]),
            };
            session = new CadDocumentSession(snapshot, assets, kernel, new InlineSessionDispatcher());
        }
        await using (session)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                session.ExecuteAsync(new EditDocumentCommand("Rename", d => d with { Name = "Renamed" }), cancellation.Token));
            Assert.Equal("Areas", session.Snapshot.Name);
            Assert.Empty(session.UndoNames);
        }
    }

    private sealed class FailingInspector(string failure) : IGeometryKernel, IGeometryInspector
    {
        internal int Calls { get; private set; }
        internal CancellationTokenSource? Cancellation { get; init; }
        public string Version => "Inspector that fails";
        public bool Supports(GeometryRecipe recipe) => false;
        public Task<GeometryInspection> InspectAsync(IReadOnlyList<GeometryInstance> instances, IAssetStore assets, CancellationToken token = default)
        {
            Calls++;
            Exception error = failure switch
            {
                "argument" => new ArgumentException("Standard_DomainError"),
                "null" => new NullReferenceException("Standard_NullObject"),
                "arithmetic" => new DivideByZeroException("Standard_DivideByZero"),
                "validation" => new CadValidationException("Not measurable"),
                _ => new OperationCanceledException(token),
            };
            if (failure == "cancel") { Cancellation!.Cancel(); token.ThrowIfCancellationRequested(); }
            // As OCCT.Wrapper marks a native failure.
            error.Data["OCCT.Native.StandardFailure"] = true;
            throw error;
        }
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe, IAssetStore assets, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected geometry evaluation");
        public Task<LoadedDocument> ImportAsync(string path, IAssetStore assets, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CadExportOptions options, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
