using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.IO.Exchange;
using Cadoryx.Kernel.Abstractions.Assets;
using Xunit;

namespace Cadoryx.Tests;

public sealed class AuditCoreSafetyRegressionTests
{
    [Fact]
    public void DxfHugeArcAndEllipseAnglesDoNotHang()
    {
        double span = SketchDxfImport.PositiveAngleSpan(1e20, 0);
        Assert.True(double.IsFinite(span) && span > 0 && span <= Math.Tau);

        string dxf = string.Join("\r\n",
        [
            "0","SECTION","2","ENTITIES",
            "0","ARC","10","0","20","0","40","10","50","1e20","51","0",
            "0","ELLIPSE","10","0","20","0","11","10","21","0","40","0.5","41","1e20","42","0",
            "0","ENDSEC","0","EOF"
        ]);
        var content = SketchDxfImport.Read(dxf);
        Assert.Equal(2, content.Entities.Length);
    }

    [Fact]
    public void DxfHugePolylineStopsAtMaximumEntities()
    {
        var lines = new List<string> { "0", "SECTION", "2", "ENTITIES", "0", "LWPOLYLINE", "70", "0" };
        for (int i = 0; i <= SketchDxfImport.MaximumEntities + 5; i++)
        {
            lines.Add("10"); lines.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            lines.Add("20"); lines.Add((i % 2).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        lines.AddRange(["0", "ENDSEC", "0", "EOF"]);
        Assert.Throws<CadValidationException>(() => SketchDxfImport.Read(string.Join("\r\n", lines)));
    }

    [Fact]
    public void MigrationStepLimitHasHeadroomAboveLegacyChain()
    {
        Assert.True(CadSectionMigrationRegistry.MaximumMigrationSteps >= 512);
    }

    [Fact]
    public void PartIdentityCloneRemapsNewerFaceAndSheetMetalRecipes()
    {
        var doc = DocumentSnapshot.Create("Clone");
        var sourcePart = DefinitionId.New();
        var targetPart = DefinitionId.New();
        var oldFeature = FeatureId.New();
        var newFeature = FeatureId.New();
        var oldSketch = SketchId.New();
        var newSketch = SketchId.New();
        var asset = new GeometryAssetRef(new AssetId(new string('a', 64)), GeometryRevisionId.New(), BodyKind.Solid,
            new Bounds3d(Vector3d.Zero, new(10, 10, 10)), 1000);
        var selection = new ExactTopologySelection(doc.Id, oldFeature, asset.Revision, asset.AssetId, "fp", 0, HistoryShapeKind.Face, "1");
        var edgeSelection = new ExactTopologySelection(doc.Id, oldFeature, asset.Revision, asset.AssetId, "fp", 1, HistoryShapeKind.Edge, "1");

        var clone = new PartIdentityClone(doc, sourcePart, targetPart,
            new Dictionary<FeatureId, FeatureId> { [oldFeature] = newFeature },
            new Dictionary<BodyId, BodyId>(),
            new Dictionary<SketchId, SketchId> { [oldSketch] = newSketch });

        var push = (PlanarPushPullRecipe)clone.Recipe(new PlanarPushPullRecipe(asset, selection, 5, Vector3d.UnitZ));
        Assert.Equal(newFeature, push.Face.FeatureId);

        var defeature = (DefeatureRecipe)clone.Recipe(new DefeatureRecipe(asset, [selection]));
        Assert.Equal(newFeature, defeature.Faces[0].FeatureId);

        var faceOffset = (FaceOffsetRecipe)clone.Recipe(new FaceOffsetRecipe(asset, [selection], 2));
        Assert.Equal(newFeature, faceOffset.Faces[0].FeatureId);

        var faceFillet = (FaceFilletRecipe)clone.Recipe(new FaceFilletRecipe(asset, [selection], [selection], 1));
        Assert.Equal(newFeature, faceFillet.FirstFaces[0].FeatureId);
        Assert.Equal(newFeature, faceFillet.SecondFaces[0].FeatureId);

        var fullRound = (FullRoundFilletRecipe)clone.Recipe(new FullRoundFilletRecipe(asset, [selection], [selection], [selection]));
        Assert.Equal(newFeature, fullRound.Centre[0].FeatureId);

        var conversion = (SheetMetalConversionRecipe)clone.Recipe(new SheetMetalConversionRecipe(
            asset,
            new SheetMetalConversionFace(selection, Vector3d.Zero, Vector3d.UnitZ),
            [new SheetMetalConversionBend(edgeSelection, Vector3d.Zero, new(1, 0, 0), Vector3d.UnitZ, new(0, 1, 0))],
            2, 1, 0.5));
        Assert.Equal(newFeature, conversion.FixedFace.Face.FeatureId);
        Assert.Equal(newFeature, conversion.Bends[0].Edge.FeatureId);

        var edgeFlange = (SheetMetalEdgeFlangeRecipe)clone.Recipe(new SheetMetalEdgeFlangeRecipe(
            asset,
            [new SheetMetalFlangeEdge(edgeSelection, Vector3d.Zero, new(1, 0, 0), Vector3d.UnitZ)],
            10, 90, 1, 0.5));
        Assert.Equal(newFeature, edgeFlange.Edges[0].Edge.FeatureId);

        var sketchedBend = (SheetMetalSketchedBendRecipe)clone.Recipe(new SheetMetalSketchedBendRecipe(
            asset, oldSketch, RigidTransform3d.Identity,
            [new SheetMetalBendLine(SketchEntityId.New(), new(0, 0), new(10, 0))],
            new(0, 5), 90, SheetMetalBendDirection.Up, SheetMetalBendPosition.BendCenterline, 1, 0.5));
        Assert.Equal(newSketch, sketchedBend.Sketch);

        var path = new SweepPath([new SketchBoundaryCurve(new(0, 0), new(10, 0))], RigidTransform3d.Identity)
        {
            Source = new SketchPathReference(oldSketch, Guid.NewGuid(), [new SketchPathEdge(SketchEntityId.New(), false)])
        };
        var curvePattern = (CurvePatternRecipe)clone.Recipe(new CurvePatternRecipe(asset, path, 3, false));
        Assert.Equal(newSketch, curvePattern.Path.Source!.Sketch);

        var rib = (RibRecipe)clone.Recipe(new RibRecipe(asset, path, 2, false));
        Assert.Equal(newSketch, rib.Path.Source!.Sketch);
    }

    [Fact]
    public void DiskAssetStoreRestagesWhenOldBinFileIsStillLocked()
    {
        string root = Path.Combine(Path.GetTempPath(), "cadoryx-disk-restage-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var store = new DiskAssetStore(root);
            byte[] data = Encoding.UTF8.GetBytes("immutable-brep-payload-for-restage-test");
            using var first = (IAssetFileLease)store.Stage(data);
            using var heldOpen = first.OpenRead();
            first.Dispose();
            // Even while heldOpen keeps the prior .bin file open/unreclaimed, re-staging the same payload succeeds.
            using var second = store.Stage(data);
            Assert.Equal(data, second.Content.ToArray());
        }
        finally
        {
            if (Directory.Exists(root)) try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task ExchangeMeasurementVerifyRejectsOversizedReportEntry()
    {
        string path = Path.Combine(Path.GetTempPath(), "cadoryx-zip-bomb-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var s = zip.CreateEntry("report.json").Open())
                    await s.WriteAsync(new byte[5 * 1024 * 1024]);
                using (var s = zip.CreateEntry("export.stl").Open())
                    await s.WriteAsync(new byte[] { 1, 2, 3 });
            }
            await Assert.ThrowsAsync<InvalidDataException>(() => ExchangeMeasurementService.VerifyAsync(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
