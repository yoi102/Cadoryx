using OCCT;
using static Cadoryx.NativeOcct.NativeFeatureInputGraph;

namespace Cadoryx.NativeOcct;

internal static class NativeSketchDerivatives
{
    private readonly record struct Homogeneous(double X, double Y, double Weight);
    private readonly record struct Vector(double X, double Y)
    {
        public static Vector operator +(Vector first, Vector second) => new(first.X + second.X, first.Y + second.Y);
        public static Vector operator -(Vector first, Vector second) => new(first.X - second.X, first.Y - second.Y);
        public static Vector operator *(Vector value, double scale) => new(value.X * scale, value.Y * scale);
        public static Vector operator /(Vector value, double scale) => new(value.X / scale, value.Y / scale);
        internal double Dot(Vector other) => X * other.X + Y * other.Y;
    }

    internal static SketchVector2d Derivative(Handle_Geom2d_Curve curve, double parameter, int order)
    {
        Require(order is >= 1 and <= 3, "Exact sketch derivative order must be1..3.");
        var coefficients = Taylor(curve, parameter, order, 0);
        double factorial = 1;
        for (int index = 1; index <= order; ++index) factorial *= index;
        var result = coefficients[order] * factorial;
        Require(double.IsFinite(result.X) && double.IsFinite(result.Y), "Exact sketch derivative is not finite.");
        return new(result.X, result.Y);
    }

    private static Homogeneous Blend(Homogeneous first, Homogeneous second, double alpha,
        Homogeneous firstDerivative, Homogeneous secondDerivative, double slope)
        => new(first.X + alpha * (second.X - first.X) + slope * (secondDerivative.X - firstDerivative.X),
            first.Y + alpha * (second.Y - first.Y) + slope * (secondDerivative.Y - firstDerivative.Y),
            first.Weight + alpha * (second.Weight - first.Weight) + slope * (secondDerivative.Weight - firstDerivative.Weight));

    private static Vector[] Quotient(Homogeneous[] homogeneous)
    {
        Require(double.IsFinite(homogeneous[0].Weight) && homogeneous[0].Weight > 0, "Exact derivative has a singular rational denominator.");
        var result = new Vector[homogeneous.Length];
        for (int order = 0; order < result.Length; ++order)
        {
            var value = new Vector(homogeneous[order].X, homogeneous[order].Y);
            for (int index = 1; index <= order; ++index) value -= result[order - index] * homogeneous[index].Weight;
            result[order] = value / homogeneous[0].Weight;
        }
        return result;
    }

    private static Homogeneous[][] ControlSeries(int count, int order)
    {
        var values = new Homogeneous[count][];
        for (int index = 0; index < count; ++index) values[index] = new Homogeneous[order + 1];
        return values;
    }

    private static Vector[] BezierSeries(Handle_Geom2d_BezierCurve curve, double parameter, int order)
    {
        int degree = curve.Degree();
        var values = ControlSeries(degree + 1, order);
        for (int index = 0; index <= degree; ++index)
        {
            using var point = curve.Pole(index + 1);
            double weight = curve.Weight(index + 1);
            values[index][0] = new(point.X() * weight, point.Y() * weight, weight);
        }
        for (int level = 1; level <= degree; ++level)
            for (int control = 0; control <= degree - level; ++control)
                for (int derivative = order; derivative >= 0; --derivative)
                {
                    var first = values[control];
                    var second = values[control + 1];
                    first[derivative] = Blend(first[derivative], second[derivative], parameter,
                        derivative > 0 ? first[derivative - 1] : default,
                        derivative > 0 ? second[derivative - 1] : default, derivative > 0 ? 1 : 0);
                }
        return Quotient(values[0]);
    }

    private static Vector[] SplineSeries(Handle_Geom2d_BSplineCurve source, double parameter, int order)
    {
        using var geometry = source.IsPeriodic() ? source.Copy() : null;
        using var copied = geometry is null ? null : Handle_Geom2d_BSplineCurve.DownCast(geometry);
        var curve = copied ?? source;
        if (copied is not null)
        {
            double first = source.FirstParameter(), last = source.LastParameter(), period = source.Period();
            if (parameter < first || parameter > last) parameter = first + ((parameter - first) % period + period) % period;
            copied.Segment(first, last);
        }
        int degree = curve.Degree(), lastPole = curve.NbPoles() - 1;
        var knots = new List<double>();
        for (int index = 1; index <= curve.NbKnots(); ++index)
            for (int repeat = 0; repeat < curve.Multiplicity(index); ++repeat) knots.Add(curve.Knot(index));
        Require(knots.Count == lastPole + degree + 2, "Invalid exact derivative spline knot relationship.");
        int span = degree;
        while (span < lastPole && parameter >= knots[span + 1]) ++span;
        var values = ControlSeries(degree + 1, order);
        for (int control = 0; control <= degree; ++control)
        {
            int index = span - degree + control + 1;
            using var point = curve.Pole(index);
            double weight = curve.Weight(index);
            values[control][0] = new(point.X() * weight, point.Y() * weight, weight);
        }
        for (int level = 1; level <= degree; ++level)
        {
            for (int control = degree; control >= level; --control)
            {
                int index = span - degree + control;
                double denominator = knots[index + degree - level + 1] - knots[index];
                Require(denominator > 0, "Exact derivative selected a degenerate spline span.");
                double alpha = (parameter - knots[index]) / denominator, slope = 1 / denominator;
                var second = values[control];
                var first = values[control - 1];
                for (int derivative = order; derivative >= 0; --derivative)
                    second[derivative] = Blend(first[derivative], second[derivative], alpha,
                        derivative > 0 ? first[derivative - 1] : default,
                        derivative > 0 ? second[derivative - 1] : default, derivative > 0 ? slope : 0);
            }
        }
        return Quotient(values[^1]);
    }

    private static Vector[] Taylor(Handle_Geom2d_Curve curve, double parameter, int order, int depth)
    {
        Require(!curve.IsNull() && depth <= 64 && order <= 67, "Exact derivative tree exceeds its resource bound.");
        using var trimmed = Handle_Geom2d_TrimmedCurve.DownCast(curve);
        if (!trimmed.IsNull())
        {
            using var basis = trimmed.BasisCurve();
            return Taylor(basis, parameter, order, depth + 1);
        }
        using var offset = Handle_Geom2d_OffsetCurve.DownCast(curve);
        if (!offset.IsNull())
        {
            using var basis = offset.BasisCurve();
            return OffsetSeries(basis, offset.Offset(), parameter, order, depth);
        }
        using var spline = Handle_Geom2d_BSplineCurve.DownCast(curve);
        if (!spline.IsNull()) return SplineSeries(spline, parameter, order);
        using var bezier = Handle_Geom2d_BezierCurve.DownCast(curve);
        if (!bezier.IsNull()) return BezierSeries(bezier, parameter, order);
        var result = new Vector[order + 1];
        using var point = curve.Value(parameter);
        result[0] = new(point.X(), point.Y());
        double factorial = 1;
        for (int derivative = 1; derivative <= order; ++derivative)
        {
            factorial *= derivative;
            using var value = curve.DN(parameter, derivative);
            result[derivative] = new(value.X() / factorial, value.Y() / factorial);
        }
        return result;
    }

    private static Vector[] OffsetSeries(Handle_Geom2d_Curve curve, double offset, double parameter, int order, int depth)
    {
        var basis = Taylor(curve, parameter, order + 1, depth + 1);
        var velocity = new Vector[order + 1];
        var result = new Vector[order + 1];
        var squared = new double[order + 1];
        var speed = new double[order + 1];
        var inverse = new double[order + 1];
        for (int derivative = 0; derivative <= order; ++derivative) velocity[derivative] = basis[derivative + 1] * (derivative + 1);
        for (int derivative = 0; derivative <= order; ++derivative)
            for (int index = 0; index <= derivative; ++index) squared[derivative] += velocity[index].Dot(velocity[derivative - index]);
        speed[0] = Math.Sqrt(squared[0]);
        Require(double.IsFinite(speed[0]) && speed[0] > 0, "Exact offset derivative has a singular basis tangent.");
        inverse[0] = 1 / speed[0];
        for (int derivative = 1; derivative <= order; ++derivative)
        {
            double remainder = squared[derivative];
            for (int index = 1; index < derivative; ++index) remainder -= speed[index] * speed[derivative - index];
            speed[derivative] = remainder / (2 * speed[0]);
            for (int index = 1; index <= derivative; ++index) inverse[derivative] -= speed[index] * inverse[derivative - index] / speed[0];
        }
        for (int derivative = 0; derivative <= order; ++derivative)
        {
            var normal = new Vector();
            for (int index = 0; index <= derivative; ++index)
            {
                var value = velocity[index];
                normal += new Vector(value.Y, -value.X) * inverse[derivative - index];
            }
            result[derivative] = basis[derivative] + normal * offset;
        }
        return result;
    }
}
