using OCCT;
using Cadoryx.NativeOcct.Measurement;

namespace Cadoryx.NativeOcct.Surfaces;

internal sealed partial class PeriodicDistanceQuery
{
    private readonly record struct JetVector(double X, double Y, double Z)
    {
        internal double Dot(JetVector other) => X * other.X + Y * other.Y + Z * other.Z;
        internal double Magnitude => Math.Sqrt(X * X + Y * Y + Z * Z);
        internal static JetVector Copy(gp_Vec value) => new(value.X(), value.Y(), value.Z());
    }
    private readonly record struct SupportJet(ModelPoint Point, JetVector D0, JetVector D1,
        JetVector DD00, JetVector DD01, JetVector DD10, JetVector DD11)
    {
        internal JetVector Derivative(int index) => index == 0 ? D0 : D1;
        internal JetVector Second(int i, int j) => i == 0 ? j == 0 ? DD00 : DD01 : j == 0 ? DD10 : DD11;
    }

    /// <summary>Original support identity, geometry and finite domain. No rebuilt topology.</summary>
    private sealed class InteriorSupport : IDisposable
    {
        private readonly TopoDS_Shape _shape;
        private Handle_Geom_Curve? _curve;
        private Handle_Geom_Surface? _surface;
        internal int Dimensions { get; }
        internal bool Periodic { get; }
        private DistanceParameters _lower, _upper;

        internal InteriorSupport(TopoDS_Shape original)
        {
            _shape = new(original);
            try
            {
                if (_shape.ShapeType() == TopAbs_ShapeEnum.TopAbs_EDGE)
                {
                    using var edge = TopoDSFunctions.Edge(_shape);
                    _curve = BRep_Tool.Curve(edge, ref _lower.U, ref _upper.U);
                    if (_curve.IsNull()) return;
                    using var basis = UnwrapCurve(_curve, "Periodic interior curve trim depth exceeded.");
                    Periodic = basis.IsPeriodic(); Dimensions = 1;
                }
                else if (_shape.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE)
                {
                    using var face = TopoDSFunctions.Face(_shape);
                    _surface = BRep_Tool.Surface(face);
                    if (_surface.IsNull()) return;
                    BRepTools.UVBounds(face, ref _lower.U, ref _upper.U, ref _lower.V, ref _upper.V);
                    using var basis = UnwrapSurface(_surface);
                    Periodic = basis.IsUPeriodic() || basis.IsVPeriodic(); Dimensions = 2;
                }
            }
            catch { Dispose(); throw; }
        }

        internal bool Contains(DistanceParameters parameters)
        {
            if (Dimensions == 0) return false;
            for (int i = 0; i < Dimensions; ++i)
                if (!double.IsFinite(parameters[i]) || !double.IsFinite(_lower[i]) || !double.IsFinite(_upper[i])
                    || parameters[i] <= _lower[i] || parameters[i] >= _upper[i]) return false;
            if (Dimensions == 2)
            {
                using var face = TopoDSFunctions.Face(_shape);
                using var uv = new gp_Pnt2d(parameters.U, parameters.V);
                using var classifier = new BRepClass_FaceClassifier(face, uv, Precision.PConfusion());
                if (classifier.State() != TopAbs_State.TopAbs_IN) return false;
            }
            return true;
        }

        internal SupportJet Evaluate(DistanceParameters parameters)
        {
            using var point = new gp_Pnt();
            using var d0 = new gp_Vec();
            using var dd00 = new gp_Vec();
            if (Dimensions == 1)
            {
                _curve!.D2(parameters.U, point, d0, dd00);
                return new(Point(point), JetVector.Copy(d0), default, JetVector.Copy(dd00), default, default, default);
            }
            using var d1 = new gp_Vec();
            using var dd11 = new gp_Vec();
            using var dd01 = new gp_Vec();
            _surface!.D2(parameters.U, parameters.V, point, d0, d1, dd00, dd11, dd01);
            var mixed = JetVector.Copy(dd01);
            return new(Point(point), JetVector.Copy(d0), JetVector.Copy(d1), JetVector.Copy(dd00), mixed, mixed, JetVector.Copy(dd11));
        }

        private static Handle_Geom_Surface UnwrapSurface(Handle_Geom_Surface source)
        {
            var basis = source.Share();
            try
            {
                for (int depth = 0; ; ++depth)
                {
                    var trim = Handle_Geom_RectangularTrimmedSurface.DownCast(basis);
                    if (trim.IsNull()) break;
                    if (depth >= 64) throw new DistanceDomainException("Periodic interior surface trim depth exceeded.");
                    var next = trim.BasisSurface(); basis?.Dispose(); basis = next;
                }
                return basis;
            }
            catch { basis?.Dispose(); throw; }
        }
        public void Dispose() { _curve?.Dispose(); _surface?.Dispose(); _shape?.Dispose(); }
    }
}
