using OCCT;

namespace Cadoryx.NativeOcct.Measurement;

public static class NativeAreaProperties
{
    public static ModelMassProperties InspectAreaProperties(this TopoDS_Shape shape, MeasurementUnits? units = null)
    {
        RequireArea(shape);
        if (ExactVolumeIntegrator.HasKnotBreaks(shape))
            return shape.InspectAdaptiveAreaProperties(1e-9, units).Properties;
        using var result = new GProp_GProps();
        BRepGProp.SurfaceProperties(shape, result);
        return NativePropertyData.Copy(result, MassPropertyKind.Area) with { Units = units ?? new() };
    }

    public static AdaptiveMassProperties InspectAdaptiveAreaProperties(this TopoDS_Shape shape,
        double relativeTolerance = 1e-9, MeasurementUnits? units = null)
    {
        if (!double.IsFinite(relativeTolerance) || relativeTolerance is < 1e-12 or > 1e-3)
            throw new ArgumentOutOfRangeException(nameof(relativeTolerance));
        RequireArea(shape);
        using var integrationShape = PartitionKnotSpans(shape);
        using var result = new GProp_GProps();
        double error = BRepGProp.SurfaceProperties(integrationShape, result, relativeTolerance);
        if (!double.IsFinite(error) || error < 0 || !double.IsFinite(result.Mass()))
            throw new InvalidOperationException("Adaptive inspection did not produce finite properties.");
        var properties = NativePropertyData.Copy(result, MassPropertyKind.Area) with { Units = units ?? new() };
        NativePropertyData.RequireFinite(properties);
        return new(properties, relativeTolerance, error);
    }

    private static void RequireArea(TopoDS_Shape shape)
    {
        NativeBrep.RequireExactFaces(shape);
        if (shape.ShapeType() is not (TopAbs_ShapeEnum.TopAbs_FACE or TopAbs_ShapeEnum.TopAbs_SHELL))
            throw new ArgumentException("Area inspection requires a face or shell.", nameof(shape));
    }

    private static TopoDS_Shape PartitionKnotSpans(TopoDS_Shape shape)
    {
        if (!ExactVolumeIntegrator.HasKnotBreaks(shape)) return new(shape);
        using var copy = new BRepBuilderAPI_Copy(shape, true, false);
        if (!copy.IsDone()) throw new InvalidOperationException("Inspection could not copy the exact shape.");
        using var copiedShape = copy.Shape();
        using var curve2d = ShapeUpgradeCallbacks.CreateCurve2d(ComputeCurve2dSpans);
        using var curve3d = ShapeUpgradeCallbacks.CreateCurve3d(ComputeCurve3dSpans);
        using var surface = ShapeUpgradeCallbacks.CreateSurface(ComputeSurfaceSpans);
        using var wire = Handle_ShapeUpgrade_WireDivide.Create();
        wire.SetSplitCurve2dTool(curve2d.Tool);
        wire.SetSplitCurve3dTool(curve3d.Tool);
        using var face = Handle_ShapeUpgrade_FaceDivide.Create();
        face.SetWireDivideTool(wire);
        face.SetSplitSurfaceTool(surface.Tool);
        using var divide = new ShapeUpgrade_ShapeDivide(copiedShape);
        divide.SetSplitFaceTool(face);
        // Invoke rethrows a managed callback failure even if OCCT converts its
        // native propagation into a FAIL status. Only then inspect the result.
        ScopedCallbackScope.Invoke(() => { divide.Perform(); }, curve2d, curve3d, surface);
        var result = divide.Result();
        try
        {
            if (divide.Status(ShapeExtend_Status.ShapeExtend_FAIL) || result.IsNull())
            {
                var flags = new List<string>();
                for (int status = (int)ShapeExtend_Status.ShapeExtend_FAIL1; status <= (int)ShapeExtend_Status.ShapeExtend_FAIL8; ++status)
                    if (divide.Status((ShapeExtend_Status)status))
                        flags.Add((status - (int)ShapeExtend_Status.ShapeExtend_FAIL1 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                string details = string.Join(" ", flags);
                if (!result.IsNull())
                    details += $"; remaining breaks={ExactVolumeIntegrator.HasKnotBreaks(result)}; valid={NativeBrep.IsValid(result)}";
                throw new InvalidOperationException("Inspection could not partition exact knot spans. Failure flags " + details);
            }
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    private static void ComputeCurve2dSpans(ShapeUpgrade_SplitCurve2dCallbackState state)
    {
        using var geometry = state.Curve();
        using var originalSplits = state.SplitValues();
        using var adaptor = Handle_Geom2dAdaptor_Curve.Create(geometry, originalSplits.Value(1), originalSplits.Value(originalSplits.Length()));
        using var values = new NCollection_Array1_double(1, adaptor.NbIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        adaptor.Intervals(values, GeomAbs_Shape.GeomAbs_CN);
        using var splits = SplitSequence(values);
        state.SetSplitValues(splits);
        using var merged = state.SplitValues();
        int count = merged.Length() - 1;
        state.SetNbCurves(count);
        state.SetStatusCode(ShapeExtend.EncodeStatus(count > 1 ? ShapeExtend_Status.ShapeExtend_DONE1 : ShapeExtend_Status.ShapeExtend_OK));
    }

    private static void ComputeCurve3dSpans(ShapeUpgrade_SplitCurve3dCallbackState state)
    {
        using var geometry = state.Curve();
        using var originalSplits = state.SplitValues();
        using var adaptor = Handle_GeomAdaptor_Curve.Create(geometry, originalSplits.Value(1), originalSplits.Value(originalSplits.Length()));
        using var values = new NCollection_Array1_double(1, adaptor.NbIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        adaptor.Intervals(values, GeomAbs_Shape.GeomAbs_CN);
        using var splits = SplitSequence(values);
        state.SetSplitValues(splits);
        using var merged = state.SplitValues();
        int count = merged.Length() - 1;
        state.SetNbCurves(count);
        state.SetStatusCode(ShapeExtend.EncodeStatus(count > 1 ? ShapeExtend_Status.ShapeExtend_DONE1 : ShapeExtend_Status.ShapeExtend_OK));
    }

    private static void ComputeSurfaceSpans(ShapeUpgrade_SplitSurfaceCallbackState state, bool segment)
    {
        using var geometry = state.Surface();
        using var originalU = state.USplitValues();
        using var originalV = state.VSplitValues();
        using var adaptor = Handle_GeomAdaptor_Surface.Create(geometry,
            originalU.Value(1), originalU.Value(originalU.Length()), originalV.Value(1), originalV.Value(originalV.Length()));
        using var u = new NCollection_Array1_double(1, adaptor.NbUIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        using var v = new NCollection_Array1_double(1, adaptor.NbVIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        adaptor.UIntervals(u, GeomAbs_Shape.GeomAbs_CN);
        adaptor.VIntervals(v, GeomAbs_Shape.GeomAbs_CN);
        using var uSplits = SplitSequence(u);
        using var vSplits = SplitSequence(v);
        state.SetUSplitValues(uSplits);
        state.SetVSplitValues(vSplits);
        using var mergedU = state.USplitValues();
        using var mergedV = state.VSplitValues();
        int rows = mergedU.Length() - 1, columns = mergedV.Length() - 1;
        state.SetNbResultingRow(rows);
        state.SetNbResultingCol(columns);
        state.SetStatusCode(ShapeExtend.EncodeStatus(rows > 1 || columns > 1 ? ShapeExtend_Status.ShapeExtend_DONE1 : ShapeExtend_Status.ShapeExtend_OK));
    }

    private static Handle_NCollection_HSequence_double SplitSequence(NCollection_Array1_double values)
    {
        var sequence = Handle_NCollection_HSequence_double.Create();
        try
        {
            for (int index = values.Lower(); index <= values.Upper(); ++index) sequence.Append(values.Value(index));
            return sequence;
        }
        catch { sequence?.Dispose(); throw; }
    }
}
