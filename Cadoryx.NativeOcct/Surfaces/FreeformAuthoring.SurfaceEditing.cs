using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    public static TopoDS_Shape ElevateSurfaceDegree(TopoDS_Shape face, int uDegree, int vDegree,
        double tolerance = 1e-7)
        => EditSurface(face, 1, uDegree, vDegree, null, tolerance);

    public static TopoDS_Shape ReverseSurfaceU(TopoDS_Shape face, double tolerance = 1e-7)
        => EditSurface(face, 2, 0, 0, null, tolerance);

    public static TopoDS_Shape ReverseSurfaceV(TopoDS_Shape face, double tolerance = 1e-7)
        => EditSurface(face, 3, 0, 0, null, tolerance);

    public static TopoDS_Shape TrimSurface(TopoDS_Shape face, SurfaceParameterBounds bounds,
        double tolerance = 1e-7)
        => EditSurface(face, 4, 0, 0, bounds, tolerance);

    private static TopoDS_Shape EditSurface(TopoDS_Shape face, int operation,
        int uDegree, int vDegree, SurfaceParameterBounds? bounds, double tolerance)
    {
        NativeTopology.RequireShape(face);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        bounds?.Validate(nameof(bounds));
        using var source = GetFaceSurface(face);
        var trimmed = Handle_Geom_RectangularTrimmedSurface.DownCast(source);
        using var basis = trimmed.IsNull() ? source.Share() : trimmed.BasisSurface();
        var sourceBezier = Handle_Geom_BezierSurface.DownCast(basis);
        var sourceSpline = Handle_Geom_BSplineSurface.DownCast(basis);
        if (!sourceBezier.IsNull())
        {
            // D155 owns a new object created by the original native copy constructor.
            using var bezier = Handle_Geom_BezierSurface.Create(sourceBezier);
            switch (operation)
            {
                case 1: bezier.Increase(uDegree, vDegree); break;
                case 2: bezier.UReverse(); break;
                case 3: bezier.VReverse(); break;
                case 4:
                    var range = bounds ?? throw new ArgumentException("Surface segmentation requires four bounds.", nameof(bounds));
                    bezier.Segment(range.FirstU, range.LastU, range.FirstV, range.LastV);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(operation));
            }
            using var surface = bezier.Share();
            return BuildEditedFace(surface.AsGeom_Surface(), bounds, tolerance);
        }
        if (sourceSpline.IsNull())
            throw new ArgumentException("Surface editing requires a Bezier or B-spline face.", nameof(face));
        // D155 owns a new object created by the original native copy constructor.
        using var spline = Handle_Geom_BSplineSurface.Create(sourceSpline);
        switch (operation)
        {
            case 1: spline.IncreaseDegree(uDegree, vDegree); break;
            case 2: spline.UReverse(); break;
            case 3: spline.VReverse(); break;
            case 4:
                var range = bounds ?? throw new ArgumentException("Surface segmentation requires four bounds.", nameof(bounds));
                spline.Segment(range.FirstU, range.LastU, range.FirstV, range.LastV);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
        using var result = spline.Share();
        return BuildEditedFace(result.AsGeom_Surface(), bounds, tolerance);
    }

    private static TopoDS_Shape BuildEditedFace(Handle_Geom_Surface surface,
        SurfaceParameterBounds? bounds, double tolerance)
    {
        using var builder = new BRepBuilderAPI_MakeFace();
        if (bounds is { } range)
            builder.Init(surface, range.FirstU, range.LastU, range.FirstV, range.LastV, tolerance);
        else
            builder.Init(surface, true, tolerance);
        if (!builder.IsDone())
            throw new InvalidOperationException("OCCT could not build the edited freeform face.");
        return builder.Face();
    }
}
