namespace Cadoryx.NativeOcct.Features;

public enum AuthoringContinuity { C0, C1, C2 }
public enum LoftParameterization { ChordLength, Centripetal, Uniform }
public sealed record GuidedLoftOptions
{
    public bool Solid { get; init; }
    public bool Ruled { get; init; }
    public bool CorrectCompatibility { get; init; } = true;
    public bool Smoothing { get; init; }
    public int MaximumDegree { get; init; } = 8;
    public AuthoringContinuity Continuity { get; init; } = AuthoringContinuity.C2;
    public LoftParameterization Parameterization { get; init; }
    public double Tolerance { get; init; } = 1e-6;
    public double LengthWeight { get; init; } = 1;
    public double CurvatureWeight { get; init; } = 1;
    public double TorsionWeight { get; init; } = 1;
}
