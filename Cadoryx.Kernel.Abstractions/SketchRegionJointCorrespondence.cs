using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Kernel.Abstractions;

public static class SketchRegionJointCorrespondence
{
    public static ImmutableArray<SketchRegionJointAuthor> Copy(ImmutableArray<ExactExpressionRegionJoint> joints)
    {
        if(joints.IsDefault)throw CadMessage.Failure("Kernel.RegionConnectionTableMissing","Missing complete creating-operation region connection witness table.");
        return joints.Select(j=>j is null?throw CadMessage.Failure("Kernel.RegionConnectionWitnessMissing","Missing owned region connection witness."):
            new SketchRegionJointAuthor(j.PreviousSourceSlot,j.NextSourceSlot,j.PreviousSource,j.NextSource,j.Kind switch
            {
                ExactExpressionRegionJointKind.SourceEndpoints=>SketchRegionJointKind.SourceEndpoints,
                ExactExpressionRegionJointKind.NativeIntersection=>SketchRegionJointKind.NativeIntersection,
                ExactExpressionRegionJointKind.RoundBridge=>SketchRegionJointKind.RoundBridge,
                ExactExpressionRegionJointKind.BevelBridge=>SketchRegionJointKind.BevelBridge,
                _=>throw CadMessage.Failure("Kernel.RegionConnectionBranchUnknown","Unknown creating-operation region connection branch.")
            },j.PreviousParameter,j.NextParameter,j.PreviousTraversalReversed,j.NextTraversalReversed)).ToImmutableArray();
    }
}
