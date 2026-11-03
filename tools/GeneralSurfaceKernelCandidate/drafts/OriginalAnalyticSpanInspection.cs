using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
// Qualified-owner overlay source only. Excluded from the current local91
// production build; this implements the early original-member inspection seam,
// not the native limit-domain/material proof seam.
using Cadoryx.Db;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    static partial void TryConfirmOriginalAnalyticSpanLimit(Shape originalGraph, Shape exactMember,
        CancellationToken token, ref bool handled)
    {
        token.ThrowIfCancellationRequested();
        // The adapted family observation selects a guard only. Capture must
        // still admit the exact original concrete type and retained closure.
        var kind = exactMember.GetFaceSurfaceSnapshot().SurfaceType;
        if (kind is not (SurfaceGeometryType.Plane or SurfaceGeometryType.Cylinder or SurfaceGeometryType.Sphere)) return;
        var before = BrepReferenceSnapshot.Capture(originalGraph).CopyBrepBytes();
        using var owner = OriginalAnalyticBoundaryContexts.Capture(originalGraph, exactMember);
        var source = OriginalAnalyticContextProofReader.Read(owner);
        var expected = kind switch
        {
            SurfaceGeometryType.Plane => AnalyticProofSurfaceKind.Plane,
            SurfaceGeometryType.Cylinder => AnalyticProofSurfaceKind.Cylinder,
            SurfaceGeometryType.Sphere => AnalyticProofSurfaceKind.Sphere,
            _ => throw new InvalidDataException("Original analytic family has no inspection dispatcher.")
        };
        if (source.Equation.Kind != expected || !before.SequenceEqual(BrepReferenceSnapshot.Capture(originalGraph).CopyBrepBytes()))
            throw new InvalidDataException("Original analytic inspection changed the retained graph or its selected support.");
        token.ThrowIfCancellationRequested();
        // This does not accept an extrusion. The independent native limit
        // provider must still prove ordering, all boundaries, cap branches,
        // complete material and unchanged inputs before an edit can commit.
        handled = true;
    }
}
