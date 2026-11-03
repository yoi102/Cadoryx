using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using OcctSharp; // Stable mass-property integration remains a separate source migration group.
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
                using var typedWire = global::OCCT.TopoDSFunctions.Wire(wire);
                using var native = new global::OCCT.BRepBuilderAPI_MakeFace(typedWire, false);
                using var planeOnly = new global::OCCT.BRepBuilderAPI_MakeFace(typedWire, true);
                if (!native.IsDone() || planeOnly.IsDone()) continue;

                witnessedNonPlanarBoundary = true;
                using var expected = native.Face();
                using var actual = NativeTopologyFixtures.CreatePlanarFace(wire);
                Assert.True(NativeBrep.IsValid(expected));
                Assert.True(NativeBrep.IsValid(actual));
                Assert.Equal(expected.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE),
                    actual.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE));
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
