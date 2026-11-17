using OCCT;

namespace Cadoryx.NativeOcct;

internal readonly record struct ExactStepOffsetReport(int RepairedEdges, int RepairedExtrusions);

internal static partial class ExactStepOffsets
{
    internal static bool HasOffset(Geom_Curve curve, int depth = 0)
    {
        if (curve.IsNull() || depth > 32)
            throw new GeometryInspectionException("Invalid or over-depth exact STEP curve.");
        using var transient = curve.Share();
        var offset = OcctHandles.DownCast<Geom_OffsetCurve>(transient);
        if (!offset.IsNull()) return true;
        var trimmed = OcctHandles.DownCast<Geom_TrimmedCurve>(transient);
        if (trimmed.IsNull()) return false;
        using var basis = trimmed.BasisCurve();
        return HasOffset(basis, depth + 1);
    }

    internal static StepGeom_Curve ExactCurve(Geom_Curve curve, StepData_Factors factors, int depth = 0)
    {
        if (curve.IsNull() || depth > 32)
            throw new GeometryInspectionException("Invalid or over-depth exact STEP basis.");
        var transient = curve;
        var offset = OcctHandles.DownCast<Geom_OffsetCurve>(transient);
        if (!offset.IsNull())
        {
            double distance = offset.Offset();
            if (!double.IsFinite(distance)) throw new GeometryInspectionException("Non-finite exact STEP offset.");
            using var basisCurve = offset.BasisCurve();
            using var basis = ExactCurve(basisCurve, factors, depth + 1);
            using var direction = offset.Direction();
            using var directionMaker = new GeomToStep_MakeDirection(direction);
            using var stepDirection = directionMaker.Value();
            using var result = new StepGeom_OffsetCurve3d();
            using var name = new TCollection_HAsciiString(string.Empty);
            double writtenDistance = -distance / factors.LengthFactor();
            if (!double.IsFinite(writtenDistance) || distance != 0 && writtenDistance == 0)
                throw new GeometryInspectionException("Exact STEP units overflowed or underflowed a written offset distance.");
            result.Init(name, basis, writtenDistance, StepData_Logical.StepData_LUnknown, stepDirection);
            return result.Share();
        }
        var trimmed = OcctHandles.DownCast<Geom_TrimmedCurve>(transient);
        if (!trimmed.IsNull())
        {
            using var basis = trimmed.BasisCurve();
            if (HasOffset(basis)) return ExactCurve(basis, factors, depth + 1);
        }
        using var maker = new GeomToStep_MakeCurve(curve, factors);
        var converted = maker.Value();
        if (!converted.IsNull()) return converted;
        converted?.Dispose();
        throw new GeometryInspectionException("Exact STEP basis conversion produced no curve.");
    }

    private static Standard_Transient Bound(Transfer_FinderProcess process, TopoDS_Shape source)
    {
        using var mapper = TransferBRep.ShapeMapper(process, source);
        using var finder = mapper.Share();
        using var binder = process.Find(finder);
        var simple = OcctHandles.DownCast<Transfer_SimpleBinderOfTransient>(binder);
        if (simple.IsNull() || binder.IsMultiple())
            throw new GeometryInspectionException("Missing or ambiguous exact source-to-STEP transfer binding.");
        using var next = binder.NextResult();
        if (!next.IsNull()) throw new GeometryInspectionException("Missing or ambiguous exact source-to-STEP transfer binding.");
        return simple.Result();
    }

    internal static ExactStepOffsetReport Complete(STEPControl_Writer writer, TopoDS_Shape original,
        BRepBuilderAPI_Copy? transferCopy = null, bool reverseCopy = false)
    {
        if (reverseCopy && transferCopy is null) throw new ArgumentException("Reverse mapping requires the actual transfer copy.");
        using var model = writer.Model();
        using var session = writer.WS();
        using var transfer = session.TransferWriter();
        using var process = transfer.FinderProcess();
        if (original.IsNull() || model.IsNull() || process.IsNull())
            throw new GeometryInspectionException("Exact STEP completion requires an original shape and a live transfer.");
        using var interfaceModel = model.Share();
        using var graph = new Interface_Graph(interfaceModel);
        int repairedEdges = CompleteEdges(original, transferCopy, reverseCopy, model, process, graph);
        int repairedExtrusions = CompleteExtrusions(original, transferCopy, reverseCopy, model, process, graph);
        ValidateReferences(model);
        return new(repairedEdges, repairedExtrusions);
    }

    internal static ExactStepOffsetReport CompleteTransferred(STEPControl_Writer writer,
        BRepBuilderAPI_Copy? exactGeometry = null)
    {
        using var session = writer.WS();
        using var transfer = session.TransferWriter();
        using var process = transfer.FinderProcess();
        if (process.IsNull()) throw new GeometryInspectionException("Exact STEP completion requires actual transferred shape mappers.");
        using var sources = new TopoDS_Compound();
        using var builder = new BRep_Builder();
        builder.MakeCompound(sources);
        using var mapped = new TopTools_IndexedMapOfShape();
        for (int index = 1; index <= process.NbMapped(); index++)
        {
            using var finder = process.Mapped(index);
            var mapper = OcctHandles.DownCast<TransferBRep_ShapeMapper>(finder);
            if (mapper.IsNull()) continue;
            using var shape = mapper.Value();
            if (shape.IsNull() || shape.ShapeType() is not (TopAbs_ShapeEnum.TopAbs_EDGE or TopAbs_ShapeEnum.TopAbs_FACE) || mapped.Contains(shape))
                continue;
            mapped.Add(shape);
            builder.Add(sources, shape);
        }
        return Complete(writer, sources, exactGeometry, exactGeometry is not null);
    }

    private static int CompleteEdges(TopoDS_Shape original, BRepBuilderAPI_Copy? transferCopy, bool reverseCopy,
        StepData_StepModel model, Transfer_FinderProcess process, Interface_Graph graph)
    {
        using var edges = new TopTools_IndexedMapOfShape();
        TopExp.MapShapes(original, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
        if (edges.Extent() > 100000) throw new GeometryInspectionException("Exact STEP edge budget exceeded.");
        int repaired = 0;
        for (int index = 1; index <= edges.Extent(); index++)
        {
            using var member = edges.FindKey(index);
            using var exactSource = reverseCopy ? transferCopy!.ModifiedShape(member) : new TopoDS_Shape(member);
            if (exactSource.IsNull() || exactSource.ShapeType() != TopAbs_ShapeEnum.TopAbs_EDGE)
                throw new GeometryInspectionException("XDE transfer edge is outside the actual exact copy mapping.");
            using var sourceEdge = TKBRep.TopoDS_Edge(exactSource);
            double first = 0, last = 0;
            using var curve = BRep_Tool.Curve(sourceEdge, ref first, ref last);
            if (curve.IsNull() || !HasOffset(curve)) continue;
            using var transferSource = transferCopy is null || reverseCopy
                ? new TopoDS_Shape(member) : transferCopy.ModifiedShape(member);
            using var binding = Bound(process, transferSource);
            var edge = OcctHandles.DownCast<StepShape_EdgeCurve>(binding);
            if (edge.IsNull()) throw new GeometryInspectionException("Exact source-to-STEP binding has the wrong result type.");
            using var factors = ExactStepUnits.WriterFactors(graph, binding, model);
            using var converted = ExactCurve(curve, factors);
            using var geometry = edge.EdgeGeometry();
            var surfaceCurve = OcctHandles.DownCast<StepGeom_SurfaceCurve>(geometry);
            if (surfaceCurve.IsNull()) edge.SetEdgeGeometry(converted);
            else surfaceCurve.SetCurve3d(converted);
            using var transient = converted.Share();
            model.AddWithRefs(transient);
            repaired++;
        }
        return repaired;
    }

    private static int CompleteExtrusions(TopoDS_Shape original, BRepBuilderAPI_Copy? transferCopy, bool reverseCopy,
        StepData_StepModel model, Transfer_FinderProcess process, Interface_Graph graph)
    {
        using var faces = new TopTools_IndexedMapOfShape();
        TopExp.MapShapes(original, TopAbs_ShapeEnum.TopAbs_FACE, faces);
        if (faces.Extent() > 100000) throw new GeometryInspectionException("Exact STEP face budget exceeded.");
        int repaired = 0;
        for (int index = 1; index <= faces.Extent(); index++)
        {
            using var member = faces.FindKey(index);
            using var exactSource = reverseCopy ? transferCopy!.ModifiedShape(member) : new TopoDS_Shape(member);
            if (exactSource.IsNull() || exactSource.ShapeType() != TopAbs_ShapeEnum.TopAbs_FACE)
                throw new GeometryInspectionException("XDE transfer face is outside the actual exact copy mapping.");
            using var faceShape = TKBRep.TopoDS_Face(exactSource);
            using var surface = BRep_Tool.Surface(faceShape);
            var trimmed = OcctHandles.DownCast<Geom_RectangularTrimmedSurface>(surface);
            using var support = trimmed.IsNull() ? surface.Share() : trimmed.BasisSurface();
            var extrusion = OcctHandles.DownCast<Geom_SurfaceOfLinearExtrusion>(support);
            if (extrusion.IsNull()) continue;
            using var curve = extrusion.BasisCurve();
            if (!HasOffset(curve)) continue;
            using var transferSource = transferCopy is null || reverseCopy
                ? new TopoDS_Shape(member) : transferCopy.ModifiedShape(member);
            using var binding = Bound(process, transferSource);
            var face = OcctHandles.DownCast<StepShape_AdvancedFace>(binding);
            if (face.IsNull()) throw new GeometryInspectionException("Exact source-to-STEP binding has the wrong result type.");
            using var factors = ExactStepUnits.WriterFactors(graph, binding, model);
            using var geometry = face.FaceGeometry();
            var converted = OcctHandles.DownCast<StepGeom_SurfaceOfLinearExtrusion>(geometry);
            if (converted.IsNull()) throw new GeometryInspectionException("Exact offset extrusion transfer changed its surface kind.");
            using var basis = ExactCurve(curve, factors);
            converted.SetSweptCurve(basis);
            using var transient = basis.Share();
            model.AddWithRefs(transient);
            repaired++;
        }
        return repaired;
    }

    private static void ValidateReferences(StepData_StepModel model)
    {
        for (int index = 1; index <= model.NbEntities(); index++)
        {
            using var entity = model.Value(index);
            var swept = OcctHandles.DownCast<StepGeom_SweptSurface>(entity);
            if (!swept.IsNull())
            {
                using var basis = swept.SweptCurve();
                if (basis.IsNull()) throw new GeometryInspectionException("STEP graph contains an unresolved swept basis.");
            }
            var offset = OcctHandles.DownCast<StepGeom_OffsetCurve3d>(entity);
            if (offset.IsNull()) continue;
            using var curve = offset.BasisCurve();
            using var direction = offset.RefDirection();
            if (curve.IsNull() || direction.IsNull())
                throw new GeometryInspectionException("STEP graph contains an unresolved exact offset reference.");
            using var curveEntity = curve.Share();
            using var directionEntity = direction.Share();
            if (model.Number(curveEntity) == 0 || model.Number(directionEntity) == 0)
                throw new GeometryInspectionException("STEP graph contains an unresolved exact offset reference.");
        }
    }
}
