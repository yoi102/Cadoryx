using Shape = OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.Sketches;

namespace Cadoryx.NativeOcct.Features;

public enum GuidedSweepFrame { CorrectedFrenet, Frenet, FixedFrame, FixedBinormal, Discrete, SupportSurface, AuxiliarySpine }
public enum GuidedSweepContact { None, KeepContact, ContactOnBorder }
public enum GuidedSweepTransition { Transformed, RightCorner, RoundCorner }
public enum SweepSolidPolicy { Shell, RequireSolid, AllowValidShellIfSolidificationFails }
public sealed record GuidedSweepSection(Shape Profile, Shape? SpineVertex = null, bool WithContact = false, bool WithCorrection = false);
public sealed record GuidedSectionDefinition(int ProfileInputIndex, int? SpineVertexInputIndex, bool WithContact, bool WithCorrection);
public sealed record GuidedSweepOptions
{
    public GuidedSweepFrame Frame { get; init; }
    public ModelPoint FrameOrigin { get; init; } = new(0, 0, 0);
    public ModelPoint FrameDirection { get; init; } = new(0, 0, 1);
    public ModelPoint FrameXDirection { get; init; } = new(1, 0, 0);
    public GuidedSweepContact Contact { get; init; }
    public bool CurvilinearEquivalence { get; init; } = true;
    public GuidedSweepTransition Transition { get; init; }
    public SweepSolidPolicy SolidPolicy { get; init; }
    public bool ForceApproximationC1 { get; init; }
    public int MaximumDegree { get; init; } = 11;
    public int MaximumSegments { get; init; } = 64;
    public double Tolerance3d { get; init; } = 1e-4;
    public double ToleranceBoundary { get; init; } = 1e-4;
    public double ToleranceAngular { get; init; } = 1e-2;
    internal void Validate()
    {
        if (!Enum.IsDefined(Frame) || !Enum.IsDefined(Contact) || !Enum.IsDefined(Transition) || !Enum.IsDefined(SolidPolicy))
            throw new ArgumentOutOfRangeException(nameof(Frame));
        if (MaximumDegree is < 2 or > 25 || MaximumSegments is < 1 or > 512) throw new ArgumentOutOfRangeException(nameof(MaximumDegree));
        SketchModeling.ValidateTolerance(Tolerance3d, nameof(Tolerance3d)); SketchModeling.ValidateTolerance(ToleranceBoundary, nameof(ToleranceBoundary));
        SketchModeling.ValidateTolerance(ToleranceAngular, nameof(ToleranceAngular));
        foreach (double value in new[] { FrameOrigin.X, FrameOrigin.Y, FrameOrigin.Z, FrameDirection.X, FrameDirection.Y, FrameDirection.Z,
            FrameXDirection.X, FrameXDirection.Y, FrameXDirection.Z })
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(FrameOrigin));
    }
}

