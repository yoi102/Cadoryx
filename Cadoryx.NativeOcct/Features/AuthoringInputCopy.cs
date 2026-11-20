using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

[Flags]
public enum AuthoringInputCopyIssue
{
    None = 0, MissingTarget = 1, TargetOutsideArgument = 2, KindMismatch = 4,
    OriginalIdentityReused = 8, MultipleSourceArguments = 16, MultipleTargetArguments = 32
}

public readonly record struct AuthoringInputCopyArgument(int ArgumentIndex, int SourceTopologyCount,
    int TargetTopologyCount, TopAbs_ShapeEnum SourceRootKind, TopAbs_ShapeEnum TargetRootKind);
public readonly record struct AuthoringInputCopyRow(int ArgumentIndex, int SourceTopologyIndex,
    TopAbs_ShapeEnum SourceKind, int TargetTopologyIndex, TopAbs_ShapeEnum? TargetKind,
    int SourceArgumentMemberships, int TargetArgumentMemberships, AuthoringInputCopyIssue Issues)
{
    public bool HasUniqueArgumentMapping => Issues == AuthoringInputCopyIssue.None;
}

/// <summary>Actual copier correspondence between the original and copied argument maps.</summary>
public sealed class AuthoringInputCopyReport
{
    internal AuthoringInputCopyReport(Guid sourceDomainId, AuthoringInputCopyArgument[] arguments,
        AuthoringInputCopyRow[] rows)
    {
        SourceDomainId = sourceDomainId;
        TargetDomainId = Guid.NewGuid();
        Arguments = Array.AsReadOnly(arguments);
        Rows = Array.AsReadOnly(rows);
    }

    public int SchemaVersion { get; } = 1;
    public Guid SourceDomainId { get; }
    public Guid TargetDomainId { get; }
    public IReadOnlyList<AuthoringInputCopyArgument> Arguments { get; }
    public IReadOnlyList<AuthoringInputCopyRow> Rows { get; }
    public bool ProvesCompleteOccurrencePaths { get; }
    public bool ProvesHistorySourceAddresses { get; }
    public bool ProvesFinalResultIdentity { get; }
}

/// <summary>Owns one geometry copy of the entire input graph and its distinct-domain correspondence report.</summary>
public sealed class AuthoringInputCopy : IDisposable
{
    private readonly TopoDS_Shape[] inputs;
    private bool disposed;

    private AuthoringInputCopy(TopoDS_Shape[] inputs, AuthoringInputCopyReport report)
    {
        this.inputs = inputs;
        Inputs = Array.AsReadOnly(inputs);
        Report = report;
    }

    public IReadOnlyList<TopoDS_Shape> Inputs { get; }
    public AuthoringInputCopyReport Report { get; }

    public static AuthoringInputCopy Create(IEnumerable<TopoDS_Shape> inputs) => Create(inputs, null);

    internal static AuthoringInputCopy Create(IEnumerable<TopoDS_Shape> inputs, Guid? sourceDomainId)
    {
        var source = ScalarLawDefinition.Copy(inputs, 512);
        Require(source.Length > 0, "Authoring requires one to 512 input shapes.");
        var copied = new TopoDS_Shape[source.Length];
        try
        {
            using var compound = new TopoDS_Compound();
            using var builder = new BRep_Builder();
            builder.MakeCompound(compound);
            foreach (var shape in source)
            {
                NativeTopology.RequireShape(shape);
                bool wasFree = shape.Free();
                try { builder.Add(compound, shape); }
                finally { shape.Free(wasFree); }
            }
            using var copier = new BRepBuilderAPI_Copy(compound, true, false);
            Require(copier.IsDone(), "The authoring input graph could not be copied.");
            for (int index = 0; index < source.Length; ++index)
            {
                copied[index] = copier.ModifiedShape(source[index]);
                Require(!copied[index].IsNull(), "An input has no exact copy correspondence.");
                copied[index].Orientation(source[index].Orientation());
            }
            var report = Capture(copier, source, copied, sourceDomainId);
            return new(copied, report);
        }
        catch
        {
            foreach (var shape in copied) shape?.Dispose();
            throw;
        }
    }

    private static AuthoringInputCopyReport Capture(BRepBuilderAPI_Copy copier,
        IReadOnlyList<TopoDS_Shape> original, IReadOnlyList<TopoDS_Shape> copied, Guid? sourceDomainId)
    {
        var sources = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher[original.Count];
        var targets = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher[original.Count];
        using var sourceUnion = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using var targetUnion = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        var sourceMemberships = new List<int>();
        var targetMemberships = new List<int>();
        var arguments = new AuthoringInputCopyArgument[original.Count];
        try
        {
            int rowCount = 0;
            for (int argument = 0; argument < original.Count; ++argument)
            {
                var source = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                sources[argument] = source;
                TopExp.MapShapes(original[argument], source);
                var target = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                targets[argument] = target;
                TopExp.MapShapes(copied[argument], target);
                Require(source.Extent() >= 1 && source.Extent() <= 1000000 - rowCount &&
                    target.Extent() is >= 1 and <= 1000000, "Authoring copy domains exceed their bounded limit.");
                rowCount += source.Extent();
                CountMemberships(source, sourceUnion, sourceMemberships);
                CountMemberships(target, targetUnion, targetMemberships);
                arguments[argument] = new(argument, source.Extent(), target.Extent(),
                    original[argument].ShapeType(), copied[argument].ShapeType());
            }
            var rows = new List<AuthoringInputCopyRow>(rowCount);
            for (int argument = 0; argument < original.Count; ++argument)
            {
                for (int index = 1; index <= sources[argument].Extent(); ++index)
                {
                    using var source = sources[argument].FindKey(index);
                    using var target = CopyCorrespondence(copier, source);
                    int sourceCount = sourceMemberships[sourceUnion.FindIndex(source) - 1];
                    int targetIndex = -1, targetCount = 0;
                    TopAbs_ShapeEnum? targetKind = null;
                    var issues = AuthoringInputCopyIssue.None;
                    if (sourceCount > 1) issues |= AuthoringInputCopyIssue.MultipleSourceArguments;
                    if (target.IsNull()) issues |= AuthoringInputCopyIssue.MissingTarget;
                    else
                    {
                        targetKind = target.ShapeType();
                        targetIndex = targets[argument].FindIndex(target) - 1;
                        int unionIndex = targetUnion.FindIndex(target);
                        targetCount = unionIndex > 0 ? targetMemberships[unionIndex - 1] : 0;
                        if (targetIndex < 0) issues |= AuthoringInputCopyIssue.TargetOutsideArgument;
                        if (targetKind != source.ShapeType()) issues |= AuthoringInputCopyIssue.KindMismatch;
                        if (sourceUnion.Contains(target)) issues |= AuthoringInputCopyIssue.OriginalIdentityReused;
                        if (targetCount > 1) issues |= AuthoringInputCopyIssue.MultipleTargetArguments;
                    }
                    rows.Add(new(argument, index - 1, source.ShapeType(), targetIndex, targetKind,
                        sourceCount, targetCount, issues));
                }
            }
            return new(sourceDomainId ?? Guid.NewGuid(), arguments, rows.ToArray());
        }
        finally
        {
            foreach (var source in sources) source?.Dispose();
            foreach (var target in targets) target?.Dispose();
        }
    }

    private static void CountMemberships(NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher domain,
        NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher union, List<int> memberships)
    {
        for (int index = 1; index <= domain.Extent(); ++index)
        {
            using var member = domain.FindKey(index);
            int unionIndex = union.Add(member);
            if (unionIndex > memberships.Count) memberships.Add(0);
            ++memberships[unionIndex - 1];
        }
    }

    private static TopoDS_Shape CopyCorrespondence(BRepBuilderAPI_Copy copier, TopoDS_Shape source)
    {
        try { return copier.ModifiedShape(source); }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true &&
            error.Data["OCCT.Native.Type"] is "Standard_NoSuchObject")
        {
            return new TopoDS_Shape();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var input in inputs) input?.Dispose();
    }
}
