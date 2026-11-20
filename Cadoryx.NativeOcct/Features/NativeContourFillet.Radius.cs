using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using static Cadoryx.NativeOcct.Features.NativeContourDiscovery;
using Cadoryx.NativeOcct.Surfaces;

namespace Cadoryx.NativeOcct.Features;

internal static partial class NativeContourFillet
{
    private readonly record struct RadiusEvidence(double Error, int Samples);

    private static RadiusEvidence ApplyLaw(BRepFilletAPI_MakeFillet algorithm, int contour, NativeScalarLaw law, double tolerance)
    {
        double maximumError = 0;
        int totalSamples = 0;
        if (algorithm.Closed(contour))
        {
            var first = law.Sample(0);
            var last = law.Sample(1);
            Require(Matches(first.Value, last.Value) && Matches(first.FirstDerivative ?? 0, last.FirstDerivative ?? 0),
                "A closed contour radius law must match value and first derivative at its seam.");
        }
        double length = algorithm.Length(contour);
        Positive(length, nameof(contour));
        double distance = 0;
        for (int edgeIndex = 1; edgeIndex <= algorithm.NbEdges(contour); ++edgeIndex)
        {
            using var edge = algorithm.Edge(contour, edgeIndex);
            using var properties = new GProp_GProps();
            BRepGProp.LinearProperties(edge, properties);
            double edgeLength = properties.Mass();
            Positive(edgeLength, nameof(contour));
            double first = distance / length;
            double last = edgeIndex == algorithm.NbEdges(contour) ? 1 : (distance + edgeLength) / length;
            Require(last > first && last <= 1 + 1e-8, "Invalid contour arc-length domain.");
            bool accepted = false;
            for (int count = 17; count <= 4097; count = (count - 1) * 2 + 1)
            {
                using var profile = new NCollection_Array1_gp_Pnt2d(1, count);
                var parameters = new double[count];
                for (int index = 0; index < count; ++index)
                {
                    double u = index == 0 ? 0 : index == count - 1 ? 1 : (1 - Math.Cos(Math.PI * index / (count - 1))) / 2;
                    parameters[index] = u;
                    double parameter = Math.Clamp(first + (last - first) * u, 0, 1);
                    using var point = new gp_Pnt2d(u, law.Sample(parameter).Value);
                    profile.SetValue(index + 1, point);
                }
                using var interpolation = Handle_Law_Interpol.Create();
                interpolation.Set(profile, 0, 0, false);
                using var curve = interpolation.Curve();
                bool positive = true;
                for (int pole = 1; pole <= curve.NbPoles(); ++pole) positive &= curve.Pole(pole) > 0;
                double error = 0;
                for (int index = 0; index < 4 * (count - 1); ++index)
                {
                    int segment = index / 4;
                    double u = parameters[segment] + (parameters[segment + 1] - parameters[segment]) * ((index % 4 + .5) / 4);
                    double parameter = Math.Clamp(first + (last - first) * u, 0, 1);
                    error = Math.Max(error, Math.Abs(interpolation.Value(u) - law.Sample(parameter).Value));
                }
                if (!(positive && error <= tolerance)) continue;
                Require(totalSamples <= 65536 - count, "Contour radius samples exceed the bounded limit.");
                algorithm.SetRadius(profile, contour, edgeIndex);
                totalSamples += count;
                maximumError = Math.Max(maximumError, error);
                accepted = true;
                break;
            }
            Require(accepted, "The scalar law cannot meet the sampled radius approximation policy within 4097 samples per edge.");
            distance += edgeLength;
        }
        return new(maximumError, totalSamples);
    }

    private static bool Matches(double first, double last)
        => Math.Abs(first - last) <= 1e-10 * Math.Max(1, Math.Max(Math.Abs(first), Math.Abs(last)));
}
