using OCCT;

namespace Cadoryx.NativeOcct.Exchange;

internal readonly record struct ExactStepOffsetReport(int RepairedEdges, int RepairedExtrusions);

internal static partial class ExactStepOffsets
{
    internal static bool HasOffset(Handle_Geom_Curve curve, int depth = 0)
    {
        if (curve.IsNull() || depth > 32)
            throw new GeometryInspectionException("Invalid or over-depth exact STEP curve.");
        using var transient = curve.Share();
        var offset = Handle_Geom_OffsetCurve.DownCast(transient);
        if (!offset.IsNull()) return true;
        var trimmed = Handle_Geom_TrimmedCurve.DownCast(transient);
        if (trimmed.IsNull()) return false;
        using var basis = trimmed.BasisCurve();
        return HasOffset(basis, depth + 1);
    }

    internal static Handle_StepGeom_Curve ExactCurve(Handle_Geom_Curve curve, StepData_Factors factors, int depth = 0)
    {
        if (curve.IsNull() || depth > 32)
            throw new GeometryInspectionException("Invalid or over-depth exact STEP basis.");
        var transient = curve;
        var offset = Handle_Geom_OffsetCurve.DownCast(transient);
        if (!offset.IsNull())
        {
            double distance = offset.Offset();
            if (!double.IsFinite(distance)) throw new GeometryInspectionException("Non-finite exact STEP offset.");
            using var basisCurve = offset.BasisCurve();
            using var basis = ExactCurve(basisCurve, factors, depth + 1);
            using var direction = offset.Direction();
            using var directionMaker = new GeomToStep_MakeDirection(direction);
            using var stepDirection = directionMaker.Value();
            using var result = Handle_StepGeom_OffsetCurve3d.Create();
            using var name = Handle_TCollection_HAsciiString.Create(string.Empty);
            double writtenDistance = -distance / factors.LengthFactor();
            if (!double.IsFinite(writtenDistance) || distance != 0 && writtenDistance == 0)
                throw new GeometryInspectionException("Exact STEP units overflowed or underflowed a written offset distance.");
            result.Init(name, basis, writtenDistance, StepData_Logical.StepData_LUnknown, stepDirection);
            return result.Share().AsStepGeom_Curve();
        }
        var trimmed = Handle_Geom_TrimmedCurve.DownCast(transient);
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

    private static Handle_Standard_Transient Bound(Handle_Transfer_FinderProcess process, TopoDS_Shape source)
    {
        using var mapper = TransferBRep.ShapeMapper(process, source);
        using var finder = mapper.Share();
        using var binder = process.Find(finder.AsTransfer_Finder());
        var simple = Handle_Transfer_SimpleBinderOfTransient.DownCast(binder);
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
        using var graph = new Interface_Graph(interfaceModel.AsInterface_InterfaceModel());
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
        using var mapped = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        for (int index = 1; index <= process.NbMapped(); index++)
        {
            using var finder = process.Mapped(index);
            var mapper = Handle_TransferBRep_ShapeMapper.DownCast(finder);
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
        Handle_StepData_StepModel model, Handle_Transfer_FinderProcess process, Interface_Graph graph)
    {
        using var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(original, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
        if (edges.Extent() > 100000) throw new GeometryInspectionException("Exact STEP edge budget exceeded.");
        int repaired = 0;
        for (int index = 1; index <= edges.Extent(); index++)
        {
            using var member = edges.FindKey(index);
            using var exactSource = reverseCopy ? transferCopy!.ModifiedShape(member) : new TopoDS_Shape(member);
            if (exactSource.IsNull() || exactSource.ShapeType() != TopAbs_ShapeEnum.TopAbs_EDGE)
                throw new GeometryInspectionException("XDE transfer edge is outside the actual exact copy mapping.");
            using var sourceEdge = TopoDSFunctions.Edge(exactSource);
            double first = 0, last = 0;
            using var curve = BRep_Tool.Curve(sourceEdge, ref first, ref last);
            if (curve.IsNull() || !HasOffset(curve)) continue;
            using var transferSource = transferCopy is null || reverseCopy
                ? new TopoDS_Shape(member) : transferCopy.ModifiedShape(member);
            using var binding = Bound(process, transferSource);
            var edge = Handle_StepShape_EdgeCurve.DownCast(binding);
            if (edge.IsNull()) throw new GeometryInspectionException("Exact source-to-STEP binding has the wrong result type.");
            using var factors = ExactStepUnits.WriterFactors(graph, binding, model);
            using var converted = ExactCurve(curve, factors);
            using var geometry = edge.EdgeGeometry();
            var surfaceCurve = Handle_StepGeom_SurfaceCurve.DownCast(geometry);
            if (surfaceCurve.IsNull()) edge.SetEdgeGeometry(converted);
            else surfaceCurve.SetCurve3d(converted);
            using var transient = converted.Share();
            model.AddWithRefs(transient.AsStandard_Transient());
            repaired++;
        }
        return repaired;
    }

    private static int CompleteExtrusions(TopoDS_Shape original, BRepBuilderAPI_Copy? transferCopy, bool reverseCopy,
        Handle_StepData_StepModel model, Handle_Transfer_FinderProcess process, Interface_Graph graph)
    {
        using var faces = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(original, TopAbs_ShapeEnum.TopAbs_FACE, faces);
        if (faces.Extent() > 100000) throw new GeometryInspectionException("Exact STEP face budget exceeded.");
        int repaired = 0;
        for (int index = 1; index <= faces.Extent(); index++)
        {
            using var member = faces.FindKey(index);
            using var exactSource = reverseCopy ? transferCopy!.ModifiedShape(member) : new TopoDS_Shape(member);
            if (exactSource.IsNull() || exactSource.ShapeType() != TopAbs_ShapeEnum.TopAbs_FACE)
                throw new GeometryInspectionException("XDE transfer face is outside the actual exact copy mapping.");
            using var faceShape = TopoDSFunctions.Face(exactSource);
            using var surface = BRep_Tool.Surface(faceShape);
            var trimmed = Handle_Geom_RectangularTrimmedSurface.DownCast(surface);
            using var support = trimmed.IsNull() ? surface.Share() : trimmed.BasisSurface();
            var extrusion = Handle_Geom_SurfaceOfLinearExtrusion.DownCast(support);
            if (extrusion.IsNull()) continue;
            using var curve = extrusion.BasisCurve();
            if (!HasOffset(curve)) continue;
            using var transferSource = transferCopy is null || reverseCopy
                ? new TopoDS_Shape(member) : transferCopy.ModifiedShape(member);
            using var binding = Bound(process, transferSource);
            var face = Handle_StepShape_AdvancedFace.DownCast(binding);
            if (face.IsNull()) throw new GeometryInspectionException("Exact source-to-STEP binding has the wrong result type.");
            using var factors = ExactStepUnits.WriterFactors(graph, binding, model);
            using var geometry = face.FaceGeometry();
            var converted = Handle_StepGeom_SurfaceOfLinearExtrusion.DownCast(geometry);
            if (converted.IsNull()) throw new GeometryInspectionException("Exact offset extrusion transfer changed its surface kind.");
            using var basis = ExactCurve(curve, factors);
            converted.SetSweptCurve(basis);
            using var transient = basis.Share();
            model.AddWithRefs(transient.AsStandard_Transient());
            repaired++;
        }
        return repaired;
    }

    private static void ValidateReferences(Handle_StepData_StepModel model)
    {
        for (int index = 1; index <= model.NbEntities(); index++)
        {
            using var entity = model.Value(index);
            var swept = Handle_StepGeom_SweptSurface.DownCast(entity);
            if (!swept.IsNull())
            {
                using var basis = swept.SweptCurve();
                if (basis.IsNull()) throw new GeometryInspectionException("STEP graph contains an unresolved swept basis.");
            }
            var offset = Handle_StepGeom_OffsetCurve3d.DownCast(entity);
            if (offset.IsNull()) continue;
            using var curve = offset.BasisCurve();
            using var direction = offset.RefDirection();
            if (curve.IsNull() || direction.IsNull())
                throw new GeometryInspectionException("STEP graph contains an unresolved exact offset reference.");
            using var curveEntity = curve.Share();
            using var directionEntity = direction.Share();
            if (model.Number(curveEntity.AsStandard_Transient()) == 0 || model.Number(directionEntity.AsStandard_Transient()) == 0)
                throw new GeometryInspectionException("STEP graph contains an unresolved exact offset reference.");
        }
    }
}
