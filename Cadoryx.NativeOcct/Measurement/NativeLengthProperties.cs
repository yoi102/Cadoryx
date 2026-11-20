using Cadoryx.NativeOcct;
using OCCT;

namespace Cadoryx.NativeOcct.Measurement;

public static class NativeLengthProperties
{
    public static ModelMassProperties InspectLengthProperties(this TopoDS_Shape shape, MeasurementUnits? units = null)
    {
        NativeBrep.RequireExactFaces(shape);
        if (shape.ShapeType() is not (TopAbs_ShapeEnum.TopAbs_EDGE or TopAbs_ShapeEnum.TopAbs_WIRE))
            throw new ArgumentException("Length inspection requires an edge or wire.", nameof(shape));
        using var result = new GProp_GProps();
        BRepGProp.LinearProperties(shape, result);
        return NativePropertyData.Copy(result, MassPropertyKind.Length) with { Units = units ?? new() };
    }
}
