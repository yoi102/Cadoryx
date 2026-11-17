using OCCT;

namespace Cadoryx.NativeOcct;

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
        using var curve2d = new SpanSplitCurve2d();
        using var curve3d = new SpanSplitCurve3d();
        using var surface = new SpanSplitSurface();
        using var wire = new ShapeUpgrade_WireDivide();
        wire.SetSplitCurve2dTool(curve2d);
        wire.SetSplitCurve3dTool(curve3d);
        using var face = new ShapeUpgrade_FaceDivide();
        face.SetWireDivideTool(wire);
        face.SetSplitSurfaceTool(surface);
        using var divide = new ShapeUpgrade_ShapeDivide(copiedShape);
        divide.SetSplitFaceTool(face);
        // The C# overrides run as SWIG directors inside Perform. They never let an exception
        // escape into OCCT; a recorded managed failure is rethrown here before the result is used.
        divide.Perform();
        GC.KeepAlive(curve2d); GC.KeepAlive(curve3d); GC.KeepAlive(surface);
        SpanSplitFailure.ThrowFirst(curve2d.Failure, curve3d.Failure, surface.Failure);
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

    private static void ComputeCurve2dSpans(ShapeUpgrade_SplitCurve2d state)
    {
        using var geometry = state.Curve();
        using var originalSplits = state.SplitValues();
        using var adaptor = new Geom2dAdaptor_Curve(geometry, originalSplits.Value(1), originalSplits.Value(originalSplits.Length()));
        using var values = new TColStd_Array1OfReal(1, adaptor.NbIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        adaptor.Intervals(values, GeomAbs_Shape.GeomAbs_CN);
        using var splits = SplitSequence(values);
        state.SetSplitValues(splits);
        using var merged = state.SplitValues();
        int count = merged.Length() - 1;
        state.SetNbCurves(count);
        state.SetStatusCode(ShapeExtend.EncodeStatus(count > 1 ? ShapeExtend_Status.ShapeExtend_DONE1 : ShapeExtend_Status.ShapeExtend_OK));
    }

    private static void ComputeCurve3dSpans(ShapeUpgrade_SplitCurve3d state)
    {
        using var geometry = state.Curve();
        using var originalSplits = state.SplitValues();
        using var adaptor = new GeomAdaptor_Curve(geometry, originalSplits.Value(1), originalSplits.Value(originalSplits.Length()));
        using var values = new TColStd_Array1OfReal(1, adaptor.NbIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        adaptor.Intervals(values, GeomAbs_Shape.GeomAbs_CN);
        using var splits = SplitSequence(values);
        state.SetSplitValues(splits);
        using var merged = state.SplitValues();
        int count = merged.Length() - 1;
        state.SetNbCurves(count);
        state.SetStatusCode(ShapeExtend.EncodeStatus(count > 1 ? ShapeExtend_Status.ShapeExtend_DONE1 : ShapeExtend_Status.ShapeExtend_OK));
    }

    private static void ComputeSurfaceSpans(ShapeUpgrade_SplitSurface state, bool segment)
    {
        using var geometry = state.Surface();
        using var originalU = state.USplitValues();
        using var originalV = state.VSplitValues();
        using var adaptor = new GeomAdaptor_Surface(geometry,
            originalU.Value(1), originalU.Value(originalU.Length()), originalV.Value(1), originalV.Value(originalV.Length()));
        using var u = new TColStd_Array1OfReal(1, adaptor.NbUIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        using var v = new TColStd_Array1OfReal(1, adaptor.NbVIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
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

    private static TColStd_HSequenceOfReal SplitSequence(TColStd_Array1OfReal values)
    {
        var sequence = new TColStd_HSequenceOfReal();
        try
        {
            for (int index = values.Lower(); index <= values.Upper(); ++index) sequence.Append(values.Value(index));
            return sequence;
        }
        catch { sequence?.Dispose(); throw; }
    }

    /// <summary>Knot-span split of a pcurve (SWIG director override of ShapeUpgrade_SplitCurve2d::Compute).</summary>
    private sealed class SpanSplitCurve2d : ShapeUpgrade_SplitCurve2d
    {
        internal Exception? Failure;
        public override void Compute()
        {
            try { ComputeCurve2dSpans(this); }
            catch (Exception exception) { Failure ??= exception; SetStatusCode(ShapeExtend.EncodeStatus(ShapeExtend_Status.ShapeExtend_FAIL1)); }
        }
    }

    /// <summary>Knot-span split of an edge curve (director override of ShapeUpgrade_SplitCurve3d::Compute).</summary>
    private sealed class SpanSplitCurve3d : ShapeUpgrade_SplitCurve3d
    {
        internal Exception? Failure;
        public override void Compute()
        {
            try { ComputeCurve3dSpans(this); }
            catch (Exception exception) { Failure ??= exception; SetStatusCode(ShapeExtend.EncodeStatus(ShapeExtend_Status.ShapeExtend_FAIL1)); }
        }
    }

    /// <summary>Knot-span split of a face support (director override of ShapeUpgrade_SplitSurface::Compute).</summary>
    private sealed class SpanSplitSurface : ShapeUpgrade_SplitSurface
    {
        internal Exception? Failure;
        public override void Compute(bool segment)
        {
            try { ComputeSurfaceSpans(this, segment); }
            catch (Exception exception) { Failure ??= exception; SetStatusCode(ShapeExtend.EncodeStatus(ShapeExtend_Status.ShapeExtend_FAIL1)); }
        }
    }

    private static class SpanSplitFailure
    {
        internal static void ThrowFirst(params Exception?[] failures)
        {
            foreach (var failure in failures)
                if (failure is not null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
