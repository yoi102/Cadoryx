using Cadoryx.NativeOcct.Measurement;

namespace Cadoryx.NativeOcct.Surfaces;

internal sealed partial class PeriodicDistanceQuery
{
    private const double MinimumNormal = 2.22507385850720138309e-308;
    private sealed class InteriorSystem(SupportJet first, SupportJet second)
    {
        internal readonly SupportJet First = first, Second = second;
        internal readonly double[] Gradient = new double[4];
        internal readonly double[,] Hessian = new double[4, 4];
        internal double Residual, Roundoff;
    }

    private static InteriorSystem Stationarity(InteriorSupport first, InteriorSupport second,
        DistanceParameters p, DistanceParameters q)
    {
        var result = new InteriorSystem(first.Evaluate(p), second.Evaluate(q));
        var a = result.First.Point; var b = result.Second.Point;
        JetVector delta = new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        int count = first.Dimensions + second.Dimensions;
        JetVector Derivative(int index) => index < first.Dimensions ? result.First.Derivative(index) : result.Second.Derivative(index - first.Dimensions);
        double Sign(int index) => index < first.Dimensions ? 1 : -1;
        for (int i = 0; i < count; ++i)
        {
            var derivative = Derivative(i);
            double magnitude = derivative.Magnitude;
            // C++ numeric_limits<double>::min is the smallest NORMAL value.
            if (!double.IsFinite(magnitude) || magnitude <= MinimumNormal)
                throw new DistanceDomainException("Periodic interior derivative is degenerate.");
            result.Gradient[i] = Sign(i) * delta.Dot(derivative);
            result.Residual = Math.Max(result.Residual, Math.Abs(result.Gradient[i]) / magnitude);
            for (int j = 0; j < count; ++j)
            {
                result.Hessian[i, j] = Sign(i) * Sign(j) * derivative.Dot(Derivative(j));
                if (i < first.Dimensions && j < first.Dimensions) result.Hessian[i, j] += delta.Dot(result.First.Second(i, j));
                else if (i >= first.Dimensions && j >= first.Dimensions)
                    result.Hessian[i, j] -= delta.Dot(result.Second.Second(i - first.Dimensions, j - first.Dimensions));
            }
        }
        double coordinateScale = Math.Max(Math.Abs(a.X), Math.Max(Math.Abs(a.Y), Math.Max(Math.Abs(a.Z),
            Math.Max(Math.Abs(b.X), Math.Max(Math.Abs(b.Y), Math.Abs(b.Z))))));
        result.Roundoff = 128 * MachineEpsilon * (1 + delta.Magnitude + coordinateScale);
        if (!double.IsFinite(result.Residual) || !double.IsFinite(result.Roundoff))
            throw new DistanceDomainException("Periodic interior stationarity is nonfinite.");
        return result;
    }

    private static bool MinimumStep(InteriorSystem system, int count, double[] step)
    {
        // Cholesky proves a nonsingular local-minimum Hessian. Indefinite,
        // parallel and degenerate candidates keep their native result.
        double[,] lower = new double[4, 4]; double[] intermediate = new double[4];
        double scale = 0;
        for (int i = 0; i < count; ++i) scale = Math.Max(scale, Math.Abs(system.Hessian[i, i]));
        if (!double.IsFinite(scale) || scale <= 0) return false;
        for (int i = 0; i < count; ++i)
        for (int j = 0; j <= i; ++j)
        {
            double value = system.Hessian[i, j];
            for (int k = 0; k < j; ++k) value -= lower[i, k] * lower[j, k];
            if (!double.IsFinite(value)) return false;
            if (i == j)
            {
                if (value <= 64 * MachineEpsilon * scale) return false;
                lower[i, j] = Math.Sqrt(value);
            }
            else lower[i, j] = value / lower[j, j];
        }
        for (int i = 0; i < count; ++i)
        {
            double value = -system.Gradient[i];
            for (int j = 0; j < i; ++j) value -= lower[i, j] * intermediate[j];
            intermediate[i] = value / lower[i, i];
        }
        for (int i = count - 1; i >= 0; --i)
        {
            double value = intermediate[i];
            for (int j = i + 1; j < count; ++j) value -= lower[j, i] * step[j];
            step[i] = value / lower[i, i];
            if (!double.IsFinite(step[i])) return false;
        }
        return true;
    }

    private static bool RefineInterior(InteriorSupport first, InteriorSupport second,
        ref DistanceParameters p, ref DistanceParameters q, out ModelPoint firstPoint, out ModelPoint secondPoint)
    {
        firstPoint = default; secondPoint = default;
        if (first.Dimensions == 0 || second.Dimensions == 0 || (!first.Periodic && !second.Periodic)
            || !first.Contains(p) || !second.Contains(q)) return false;
        bool changed = false; int count = first.Dimensions + second.Dimensions;
        var initial = Stationarity(first, second, p, q);
        double initialDistance = DistanceBetween(initial.First.Point, initial.Second.Point);
        for (int iteration = 0; iteration < 16; ++iteration)
        {
            var system = Stationarity(first, second, p, q);
            if (system.Residual <= system.Roundoff)
            {
                if (!changed) return false;
                firstPoint = system.First.Point; secondPoint = system.Second.Point; return true;
            }
            double[] step = new double[4];
            if (!MinimumStep(system, count, step)) return false;
            bool accepted = false;
            for (int backtrack = 0; backtrack < 16; ++backtrack)
            {
                double factor = Math.ScaleB(1, -backtrack);
                var nextP = p; var nextQ = q;
                for (int i = 0; i < first.Dimensions; ++i) nextP[i] += factor * step[i];
                for (int i = 0; i < second.Dimensions; ++i) nextQ[i] += factor * step[first.Dimensions + i];
                if (!first.Contains(nextP) || !second.Contains(nextQ)) continue;
                var next = Stationarity(first, second, nextP, nextQ);
                if (DistanceBetween(next.First.Point, next.Second.Point) > initialDistance + next.Roundoff) continue;
                if (next.Residual >= system.Residual && next.Residual > next.Roundoff) continue;
                p = nextP; q = nextQ; changed = true; accepted = true; break;
            }
            if (!accepted) return false;
        }
        return false;
    }
}
