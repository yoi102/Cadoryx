using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.BoundaryProjection;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal static partial class FiniteFromUntilNativeCandidate91
{
    // One native material construction/verification path serves every admitted
    // family. A limit proof owns its contexts and must keep them alive until
    // all source, result-cap, material and immutability checks have completed.
    private abstract class LimitDomainProof : IDisposable
    {
        public abstract Interval UntilHeights { get; }
        public abstract void ConfirmOrderedDomain(CancellationToken token);
        public abstract Shape ProjectLimit(bool fromRole, CancellationToken token);
        public abstract Shape ProjectCap(Shape material, Shape face, bool fromRole, CancellationToken token);
        public abstract void ConfirmCapBranch(Shape face, bool fromRole, CancellationToken token);
        public abstract void ConfirmInputState(CancellationToken token);
        public abstract void Dispose();
    }

    private static LimitDomainProof CreateLimitDomainProof(Shape profile, Shape from, Shape until,
        Axis3 plane, Direction3d direction, CancellationToken token, Shape? fromGraph, Shape? untilGraph)
    {
        LimitDomainProof? analytic = null;
        try
        {
            TryCreateAnalyticLimitDomainProof(profile, from, until, plane, direction, token, fromGraph, untilGraph, ref analytic);
            return analytic ?? new CoefficientLimitDomainProof(from, until, plane, direction, token, fromGraph, untilGraph);
        }
        catch
        {
            analytic?.Dispose();
            throw;
        }
    }

    // No implementation is compiled with qualified91. The compiler removes
    // this private optional hook; default dispatch still runs every original
    // coefficient guard. A later qualified overlay must supply a complete
    // owning proof, never a caller-provided 'exact' flag or a Boolean fallback.
    static partial void TryCreateAnalyticLimitDomainProof(Shape profile, Shape from, Shape until,
        Axis3 plane, Direction3d direction, CancellationToken token, Shape? fromGraph, Shape? untilGraph,
        ref LimitDomainProof? result);

    private sealed class CoefficientLimitDomainProof : LimitDomainProof
    {
        private readonly Shape from, until;
        private readonly Shape? fromGraph, untilGraph;
        private readonly Axis3 plane;
        private readonly Direction3d direction;
        private readonly Interval firstHeights;
        public override Interval UntilHeights { get; }

        public CoefficientLimitDomainProof(Shape from, Shape until, Axis3 plane, Direction3d direction,
            CancellationToken token, Shape? fromGraph, Shape? untilGraph)
        {
            this.from = from; this.until = until; this.plane = plane; this.direction = direction;
            this.fromGraph = fromGraph; this.untilGraph = untilGraph;
            // Preserve the original qualified91 acquisition/check sequence.
            var fromData = SurfaceDataReader.ReadNative(from, new(direction.X, direction.Y, direction.Z));
            var untilData = SurfaceDataReader.ReadNative(until, new(direction.X, direction.Y, direction.Z));
            RequireInjective(from, direction, token); RequireInjective(until, direction, token);
            var first = Heights(fromData, plane, direction); var last = Heights(untilData, plane, direction);
            firstHeights = first;
            UntilHeights = last;
        }

        public override void ConfirmOrderedDomain(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var first = firstHeights; var last = UntilHeights;
            if (first.Low <= 1e-6 || last.Low <= first.High + 1e-6 || last.High > 1_000_000)
                throw new InvalidDataException("Whole original surface coefficients do not certify positive ordered From/Until separation.");
        }

        public override Shape ProjectLimit(bool fromRole, CancellationToken token) =>
            CertifiedProjectedFace91.Create(fromRole ? from : until, plane, direction, token,
                originalGraph: fromRole ? fromGraph : untilGraph);

        public override Shape ProjectCap(Shape material, Shape face, bool fromRole, CancellationToken token) =>
            CertifiedProjectedFace91.Create(face, plane, direction, token, originalGraph: material);

        // General supports already have a complete injectivity certificate;
        // the shared material path checks original finite cap coverage. There
        // is no second analytic root to select in this coefficient strategy.
        public override void ConfirmCapBranch(Shape face, bool fromRole, CancellationToken token) => token.ThrowIfCancellationRequested();
        public override void ConfirmInputState(CancellationToken token) => token.ThrowIfCancellationRequested();
        public override void Dispose() { } // Borrowed input Shapes; no retained native owner in this strategy.
    }
}
