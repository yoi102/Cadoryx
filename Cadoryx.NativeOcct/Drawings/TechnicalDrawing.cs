using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Drawings;

public static class TechnicalDrawing
{
    public static DrawingView CreateView(TopoDS_Shape shape, DrawingProjection projection, DrawingOptions? options = null)
        => CreateView([shape], projection, options);

    public static DrawingView CreateView(IReadOnlyList<TopoDS_Shape> shapes,
        DrawingProjection projection, DrawingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (shapes.Count == 0) throw new ArgumentException("A drawing view requires at least one shape.", nameof(shapes));
        options ??= new();
        if (!Enum.IsDefined(options.Algorithm) || options.IsoparameterCount is < 0 or > 100 ||
            options.SamplesPerCurve is < 2 or > 4096 || !double.IsFinite(options.Deflection) || options.Deflection <= 0)
            throw new ArgumentOutOfRangeException(nameof(options));
        var inputs = shapes.ToArray();
        foreach (var shape in inputs) NativeTopology.RequireShape(shape);
        using var projector = CreateProjector(projection);
        var layers = new List<DrawingLayer>(10);
        void Add(TopoDS_Shape value)
        {
            var shape = NonNullLayer(value);
            try { layers.Add(new((DrawingEdgeCategory)(layers.Count / 2), (DrawingVisibility)(layers.Count % 2), shape)); }
            catch { shape?.Dispose(); throw; }
        }
        try
        {
            if (options.Algorithm == DrawingAlgorithm.Exact)
            {
                using var algorithm = Handle_HLRBRep_Algo.Create();
                foreach (var shape in inputs) algorithm.Add(shape, options.IsoparameterCount);
                algorithm.Projector(projector);
                algorithm.Update();
                algorithm.Hide();
                using var extraction = new HLRBRep_HLRToShape(algorithm);
                Add(extraction.VCompound());
                Add(extraction.HCompound());
                Add(extraction.Rg1LineVCompound());
                Add(extraction.Rg1LineHCompound());
                Add(extraction.RgNLineVCompound());
                Add(extraction.RgNLineHCompound());
                Add(extraction.OutLineVCompound());
                Add(extraction.OutLineHCompound());
                Add(extraction.IsoLineVCompound());
                Add(extraction.IsoLineHCompound());
            }
            else
            {
                using var algorithm = Handle_HLRBRep_PolyAlgo.Create();
                foreach (var shape in inputs)
                {
                    using var mesh = Handle_BRepMesh_IncrementalMesh.Create(shape, options.Deflection, false, 0.5, true);
                    algorithm.Load(shape);
                }
                algorithm.Projector(projector);
                algorithm.Update();
                using var extraction = new HLRBRep_PolyHLRToShape();
                extraction.Update(algorithm);
                Add(extraction.VCompound());
                Add(extraction.HCompound());
                Add(extraction.Rg1LineVCompound());
                Add(extraction.Rg1LineHCompound());
                Add(extraction.RgNLineVCompound());
                Add(extraction.RgNLineHCompound());
                Add(extraction.OutLineVCompound());
                Add(extraction.OutLineHCompound());
                Add(new TopoDS_Shape());
                Add(new TopoDS_Shape());
            }
            return new(projection, options, layers.ToArray());
        }
        catch
        {
            foreach (var layer in layers) layer?.Dispose();
            throw;
        }
    }

    public static TopoDS_Shape CreateSection(TopoDS_Shape shape, gp_Pln plane, bool approximate = true)
    {
        NativeTopology.RequireShape(shape);
        ArgumentNullException.ThrowIfNull(plane);
        using var section = new BRepAlgoAPI_Section(shape, plane, false);
        section.Approximation(approximate);
        section.Build();
        if (!section.IsDone()) throw new InvalidOperationException("OCCT section computation did not complete.");
        return NonNullLayer(section.Shape());
    }

    public static IReadOnlyList<DrawingPolyline> CopyPolylines(TopoDS_Shape shape, int samplesPerCurve = 24)
    {
        NativeTopology.RequireShape(shape);
        if (samplesPerCurve is < 2 or > 4096) throw new ArgumentOutOfRangeException(nameof(samplesPerCurve));
        var polylines = new List<DrawingPolyline>();
        int pointCount = 0;
        using var explorer = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_EDGE);
        for (; explorer.More(); explorer.Next())
        {
            using var current = explorer.Current();
            using var edge = TopoDSFunctions.Edge(current);
            using var curve = Handle_BRepAdaptor_Curve.Create(edge);
            double first = curve.FirstParameter(), last = curve.LastParameter();
            if (!double.IsFinite(first) || !double.IsFinite(last) || last < first) continue;
            int count = curve.GetType() == GeomAbs_CurveType.GeomAbs_Line ? 2 : samplesPerCurve;
            if (pointCount > int.MaxValue - count)
                throw new ArgumentException("Drawing polyline point count exceeds the 32-bit limit.", nameof(shape));
            pointCount += count;
            var points = new ModelPoint[count];
            for (int index = 0; index < count; ++index)
            {
                double parameter = first + (last - first) * index / (count - 1);
                using var point = curve.Value(parameter);
                points[index] = new(point.X(), point.Y(), point.Z());
            }
            bool closed = false;
            if (count > 2)
            {
                using var start = curve.Value(first);
                using var end = curve.Value(last);
                closed = start.SquareDistance(end) <= Precision.SquareConfusion();
            }
            polylines.Add(new(Array.AsReadOnly(points), closed));
        }
        return polylines.AsReadOnly();
    }

    private static HLRAlgo_Projector CreateProjector(DrawingProjection projection)
    {
        ValidateVector(projection.Origin, true);
        ValidateVector(projection.ViewDirection, false);
        ValidateVector(projection.UpDirection, false);
        if (!double.IsFinite(projection.Focus) || projection.Focus <= 0)
            throw new ArgumentOutOfRangeException(nameof(projection));
        using var point = new gp_Pnt(projection.Origin.X, projection.Origin.Y, projection.Origin.Z);
        using var view = new gp_Vec(projection.ViewDirection.X, projection.ViewDirection.Y, projection.ViewDirection.Z);
        using var up = new gp_Vec(projection.UpDirection.X, projection.UpDirection.Y, projection.UpDirection.Z);
        using var right = up.Crossed(view);
        if (right.SquareMagnitude() <= 1e-24 || right.SquareMagnitude() <= gp.Resolution())
            throw new ArgumentException("Drawing up and view directions must not be parallel.", nameof(projection));
        using var direction = new gp_Dir(view);
        using var xDirection = new gp_Dir(right);
        using var frame = new gp_Ax2(point, direction, xDirection);
        return projection.Perspective ? new HLRAlgo_Projector(frame, projection.Focus) : new HLRAlgo_Projector(frame);
    }

    private static void ValidateVector(ModelPoint value, bool allowZero)
    {
        if (!double.IsFinite(value.X) || !double.IsFinite(value.Y) || !double.IsFinite(value.Z) ||
            (!allowZero && value.X * value.X + value.Y * value.Y + value.Z * value.Z <= 1e-24))
            throw new ArgumentOutOfRangeException(nameof(value));
    }

    private static TopoDS_Shape NonNullLayer(TopoDS_Shape shape)
    {
        bool empty;
        try { empty = shape.IsNull(); }
        catch { shape?.Dispose(); throw; }
        if (!empty) return shape;
        using (shape)
        using (var compound = new TopoDS_Compound())
        using (var builder = new BRep_Builder())
        {
            builder.MakeCompound(compound);
            return new TopoDS_Shape(compound);
        }
    }
}
