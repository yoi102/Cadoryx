using OCCT;

namespace Cadoryx.NativeOcct;

public static partial class NativeShapeExchange
{
    /// <summary>Reads one STEP shape with the original relationship normalization and exact offset-distance scope.</summary>
    public static TopoDS_Shape ReadStep(string filePath)
    {
        string path = InputPath(filePath);
        OcctRuntime.Initialize();
        using var reader = new STEPControl_Reader();
        if (StepReadCompatibility.ReadFile(reader, path) != IFSelect_ReturnStatus.IFSelect_RetDone)
            throw new IOException("OCCT could not read the STEP file.");
        TopoDS_Shape shape;
        using (new ExactStepOffsetReadScope(reader))
        {
            if (reader.TransferRoots() <= 0)
                throw new InvalidOperationException("The STEP file produced no transferable roots.");
            shape = reader.OneShape();
        }
        try
        {
            ExactStepOffsets.CompleteImportedPlanarOffsetPcurves(shape);
            return RequireResult(shape, "STEP transfer");
        }
        catch { shape?.Dispose(); throw; }
    }

    /// <summary>True when some edge of <paramref name="shape"/> carries a native offset curve that STEP writes exactly.</summary>
    public static bool HasExactOffsetCurves(TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        return XdeTreeCopy.GeometryHasOffsets(shape);
    }

    /// <summary>Writes one shape to STEP AP214/AP242 defaults, preserving exact offset curves.</summary>
    public static string WriteStep(TopoDS_Shape shape, string filePath)
    {
        NativeTopology.RequireShape(shape);
        string path = OutputPath(filePath);
        OcctRuntime.Initialize();
        using var writer = new STEPControl_Writer();
        lock (ExactStepOffsets.TransferGate)
        {
            if (!ExactStepOffsets.TryTransferExact(writer, shape))
            {
                if (writer.Transfer(shape, STEPControl_StepModelType.STEPControl_AsIs) != IFSelect_ReturnStatus.IFSelect_RetDone)
                    throw new InvalidOperationException("OCCT could not transfer the shape to STEP.");
                ExactStepOffsets.Complete(writer, shape);
            }
        }
        if (writer.Write(path) != IFSelect_ReturnStatus.IFSelect_RetDone)
            throw new IOException("OCCT could not write the STEP file.");
        return path;
    }
}

internal static partial class ExactStepOffsets
{
    /// <summary>
    /// STEPControl_Writer::SetShapeProcessFlags stores the flags on the controller's shared ActorWrite,
    /// i.e. process-wide. Every STEP transfer of this assembly holds this gate, and an exact transfer
    /// restores the stock defaults (InitializeMissingParameters: SplitCommonVertex + DirectFaces)
    /// afterwards, so no other export ever runs with shape processing disabled.
    /// </summary>
    internal static readonly object TransferGate = new();

    internal readonly struct ShapeProcessDisabled : IDisposable
    {
        private readonly Action<SWIGTYPE_p_std__bitsetT_ShapeProcess__Operation__Last_1_t> set;
        public ShapeProcessDisabled(Action<SWIGTYPE_p_std__bitsetT_ShapeProcess__Operation__Last_1_t> set)
        {
            if (!Monitor.IsEntered(TransferGate)) throw new InvalidOperationException("Exact STEP transfer requires the shared transfer gate.");
            this.set = set;
            set(ShapeProcess_OperationsFlagsFactory.None());
        }
        public void Dispose()
        {
            var none = ShapeProcess_OperationsFlagsFactory.None();
            var split = ShapeProcess_OperationsFlagsFactory.With(none, ShapeProcess.Operation.SplitCommonVertex, true);
            set(ShapeProcess_OperationsFlagsFactory.With(split, ShapeProcess.Operation.DirectFaces, true));
        }
    }

    /// <summary>
    /// Admits only a shape with actual exact-offset geometry: transfers a deep private geometry copy
    /// without the lossy shape-process pass, then completes the STEP graph from the copy mapping.
    /// </summary>
    internal static bool TryTransferExact(STEPControl_Writer writer, TopoDS_Shape original)
    {
        using var edges = new TopTools_IndexedMapOfShape();
        TopExp.MapShapes(original, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
        if (edges.Extent() > 100000) throw new GeometryInspectionException("Exact STEP private transfer edge budget exceeded.");
        bool hasOffset = false;
        for (int i = 1; i <= edges.Extent() && !hasOffset; i++)
        {
            using var shape = edges.FindKey(i);
            using var edge = TKBRep.TopoDS_Edge(shape);
            double first = 0, last = 0;
            using var curve = BRep_Tool.Curve(edge, ref first, ref last);
            hasOffset = !curve.IsNull() && HasOffset(curve);
        }
        if (!hasOffset) return false;
        using var privateCopy = new BRepBuilderAPI_Copy(original, true, false);
        using var copied = privateCopy.Shape();
        if (!privateCopy.IsDone() || copied.IsNull()) throw new GeometryInspectionException("Exact STEP private geometry copy failed.");
        PrepareTransferSkeleton(copied);
        // Original: writer.SetShapeProcessFlags(ShapeProcess::OperationsFlags{}) disables every
        // shape-process operation for this transfer. The std::bitset flag type has no SWIG
        // contract yet (docs/SWIG_MIGRATION.md, wrapper gap list); never transfer with the lossy pass.
        using (new ShapeProcessDisabled(writer.SetShapeProcessFlags))
            if (writer.Transfer(copied, STEPControl_StepModelType.STEPControl_AsIs) != IFSelect_ReturnStatus.IFSelect_RetDone)
                throw new GeometryInspectionException("Exact STEP private transfer failed.");
        Complete(writer, original, privateCopy);
        return true;
    }
}
