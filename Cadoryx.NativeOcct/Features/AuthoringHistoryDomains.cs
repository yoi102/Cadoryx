using Shape = OCCT.TopoDS_Shape;
using ShapeKind = OCCT.TopAbs_ShapeEnum;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

[Flags]
public enum AuthoringHistorySourceIssue
{
    None = 0, NoSourceIdentity = 1, InvalidArgument = 2, OutsideCopiedArgument = 4,
    KindMismatch = 8, MultipleArguments = 16, LegacyIndexDiffers = 32
}
[Flags]
public enum AuthoringHistoryTargetIssue
{ None = 0, NoShape = 1, NoFinalResult = 2, OutsideFinalResult = 4 }
public readonly record struct AuthoringHistoryDomainRow(int HistoryIndex, int SourceArgumentIndex,
    int LegacySourceTopologyIndex, ShapeKind? SourceKind, int CopiedSourceTopologyIndex,
    int SourceArgumentMemberships, AuthoringHistorySourceIssue SourceIssues,
    ShapeKind? TargetKind, int FinalTargetTopologyIndex, AuthoringHistoryTargetIssue TargetIssues,
    AuthoringHistoryKind Kind)
{
    /// <summary>Single argument membership proved by native identity; not complete occurrence paths.</summary>
    public bool HasUniqueNativeCopySourceMembership => CopiedSourceTopologyIndex >= 0 &&
        SourceArgumentMemberships == 1 && (SourceIssues & ~AuthoringHistorySourceIssue.LegacyIndexDiffers) == AuthoringHistorySourceIssue.None;
    public bool IsNativeMemberOfFinalResult => FinalTargetTopologyIndex >= 0 && TargetIssues == AuthoringHistoryTargetIssue.None;
}

/// <summary>Owned values describing the actual History source identity in the captured copied
/// input domains and the target's native membership in the actual final result. Source and final
/// addresses belong to separate domains. This does not prove occurrence paths, serialization,
/// material composition or cross-author reference continuation.</summary>
public sealed class AuthoringHistoryDomainReport
{
    internal AuthoringHistoryDomainReport(Guid inputDomainId, int finalTopologyCount, AuthoringHistoryDomainRow[] rows)
    {
        InputDomainId = inputDomainId; FinalDomainId = Guid.NewGuid(); FinalTopologyCount = finalTopologyCount;
        Rows = Array.AsReadOnly(rows);
    }
    public int SchemaVersion { get; } = 1;
    public Guid InputDomainId { get; }
    public Guid FinalDomainId { get; }
    public int FinalTopologyCount { get; }
    public IReadOnlyList<AuthoringHistoryDomainRow> Rows { get; }
    public bool ProvesCompleteOccurrencePaths { get; }
    public bool ProvesComposedReferenceIdentity { get; }
}

