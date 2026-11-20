namespace Cadoryx.NativeOcct.Sketches;

public enum SketchDiagnosticCode
{
    Gap = 1,
    DuplicateCurve = 2,
    ZeroLength = 3,
    SelfIntersection = 4,
    OpenChain = 5,
    AmbiguousNesting = 6,
    OffsetCornerFailure = 7,
    OffsetRegularityFailure = 8
}
