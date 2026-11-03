using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using OcctSharp;
using OcctSharp.OwnedValues;
using Xunit;

namespace Cadoryx.Tests;

public sealed class NativeTopologyMigrationSemanticsTests
{
    [Fact]
    public void FaceFixturePreservesLegacyFalsePlaneFlagForCylindricalBoundary()
    {
        using var cylinder = new global::OCCT.BRepPrimAPI_MakeCylinder(2, 4);
        using var solid = cylinder.Shape();
        var wires = solid.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE);
        bool witnessedNonPlanarBoundary = false;
        try
        {
            foreach (var wire in wires)
            {
                using var native = new global::OCCT.BRepBuilderAPI_MakeFace(wire, false);
                using var planeOnly = new global::OCCT.BRepBuilderAPI_MakeFace(wire, true);
                if (!native.IsDone() || planeOnly.IsDone()) continue;

                witnessedNonPlanarBoundary = true;
                using var expected = native.Face();
                using var actual = NativeTopologyFixtures.CreatePlanarFace(wire);
                Assert.True(expected.IsValid);
                Assert.True(actual.IsValid);
                Assert.Equal(expected.FaceCount, actual.FaceCount);
                Assert.Equal(expected.InspectProperties(InspectionPropertyKind.Area).Mass,
                    actual.InspectProperties(InspectionPropertyKind.Area).Mass, 8);
            }
            Assert.True(witnessedNonPlanarBoundary);
        }
        finally
        {
            foreach (var wire in wires) wire.Dispose();
        }
    }
}
