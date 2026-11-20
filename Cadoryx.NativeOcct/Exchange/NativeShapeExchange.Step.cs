using OCCT;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Xde;

namespace Cadoryx.NativeOcct.Exchange;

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

    /// <summary>
    /// Disables every shape-process operation for one exact transfer and restores the writer defaults
    /// (SplitCommonVertex, DirectFaces) afterwards. OCCT.Wrapper p63 exposes the <c>std::bitset&lt;18&gt;</c> flags as
    /// <c>ulong</c>: bit i is <c>ShapeProcess_Operation</c> value i.
    /// </summary>
    internal readonly struct ShapeProcessDisabled : IDisposable
    {
        private static readonly ulong Defaults =
            (1UL << (int)ShapeProcess_Operation.SplitCommonVertex) | (1UL << (int)ShapeProcess_Operation.DirectFaces);
        private readonly Action<ulong> set;
        public ShapeProcessDisabled(Action<ulong> set)
        {
            if (!Monitor.IsEntered(TransferGate)) throw new InvalidOperationException("Exact STEP transfer requires the shared transfer gate.");
            this.set = set;
            set(0);
        }
        public void Dispose() => set(Defaults);
    }

    /// <summary>
    /// Admits only a shape with actual exact-offset geometry: transfers a deep private geometry copy
    /// without the lossy shape-process pass, then completes the STEP graph from the copy mapping.
    /// </summary>
    internal static bool TryTransferExact(STEPControl_Writer writer, TopoDS_Shape original)
    {
        using var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(original, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
        if (edges.Extent() > 100000) throw new GeometryInspectionException("Exact STEP private transfer edge budget exceeded.");
        bool hasOffset = false;
        for (int i = 1; i <= edges.Extent() && !hasOffset; i++)
        {
            using var shape = edges.FindKey(i);
            using var edge = TopoDSFunctions.Edge(shape);
            double first = 0, last = 0;
            using var curve = BRep_Tool.Curve(edge, ref first, ref last);
            hasOffset = !curve.IsNull() && HasOffset(curve);
        }
        if (!hasOffset) return false;
        using var privateCopy = new BRepBuilderAPI_Copy(original, true, false);
        using var copied = privateCopy.Shape();
        if (!privateCopy.IsDone() || copied.IsNull()) throw new GeometryInspectionException("Exact STEP private geometry copy failed.");
        PrepareTransferSkeleton(copied);
        // writer.SetShapeProcessFlags(ShapeProcess::OperationsFlags{}) disables every
        // shape-process operation for this transfer; never transfer with the lossy pass.
        using (new ShapeProcessDisabled(writer.SetShapeProcessFlags))
            if (writer.Transfer(copied, STEPControl_StepModelType.STEPControl_AsIs) != IFSelect_ReturnStatus.IFSelect_RetDone)
                throw new GeometryInspectionException("Exact STEP private transfer failed.");
        Complete(writer, original, privateCopy);
        return true;
    }
}
