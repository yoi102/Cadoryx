using System.Text;
using OCCT;
using static Cadoryx.NativeOcct.Topology.BrepGraphProtocol;

namespace Cadoryx.NativeOcct.Topology;

public sealed class BrepOccurrenceRow
{
    internal BrepOccurrenceRow(int referenceIndex, int declaredIndex, int decodedIndex, TopAbs_ShapeEnum kind,
        int orientation, int[] path, int same, int exact)
    {
        ReferenceIndex = referenceIndex;
        DeclaredSourceTopologyIndex = declaredIndex;
        DecodedTopologyIndex = decodedIndex;
        Kind = kind;
        Orientation = orientation;
        Path = Array.AsReadOnly(path);
        SameIdentityPathCount = same;
        ExactIdentityPathCount = exact;
    }

    public int ReferenceIndex { get; }
    public int DeclaredSourceTopologyIndex { get; }
    public int DecodedTopologyIndex { get; }
    public TopAbs_ShapeEnum Kind { get; }
    public int Orientation { get; }
    public IReadOnlyList<int> Path { get; }
    public int SameIdentityPathCount { get; }
    public int ExactIdentityPathCount { get; }
    public bool IsShapeIdentityAmbiguous => SameIdentityPathCount > 1;
}

public sealed class BrepOccurrenceReport
{
    internal BrepOccurrenceReport(Guid? sourceDomainId, bool captured, int sourceCount, int decodedCount,
        TopAbs_ShapeEnum rootKind, int orientation, BrepOccurrenceRow[] rows)
    {
        SourceDomainId = sourceDomainId;
        NativeSourceCaptureProven = captured;
        DecodedDomainId = Guid.NewGuid();
        DeclaredSourceTopologyCount = sourceCount;
        DecodedTopologyCount = decodedCount;
        RootKind = rootKind;
        RootOrientation = orientation;
        Rows = Array.AsReadOnly(rows);
    }

    public int SchemaVersion { get; } = 1;
    public Guid? SourceDomainId { get; }
    public Guid DecodedDomainId { get; }
    public int DeclaredSourceTopologyCount { get; }
    public int DecodedTopologyCount { get; }
    public TopAbs_ShapeEnum RootKind { get; }
    public int RootOrientation { get; }
    public IReadOnlyList<BrepOccurrenceRow> Rows { get; }
    public bool NativeSourceCaptureProven { get; }
    public bool ProvesCompleteDecodedOccurrencePaths { get; } = true;
    public bool ProvesComposedReferenceIdentity { get; }
    public bool HasAmbiguousShapeIdentities => Rows.Any(row => row.IsShapeIdentityAmbiguous);
}

/// <summary>Retains OCROCC26/schema1 with complete bounded containment and actual path/token identity checks.</summary>
public sealed class BrepOccurrenceSnapshot
{
    public const int MaximumBytes = BrepGraphProtocol.MaximumBytes;
    public const int MaximumOccurrences = MaximumRows;
    public const int MaximumDepth = 64;
    private readonly byte[] brep;
    private readonly byte[] table;
    private readonly Guid? sourceDomainId;
    private readonly bool nativeSourceCaptureProven;

    private BrepOccurrenceSnapshot(byte[] brep, byte[] table, Guid? sourceDomainId, bool captured, BrepOccurrenceReport report)
        => (this.brep, this.table, this.sourceDomainId, nativeSourceCaptureProven, Report) = (brep, table, sourceDomainId, captured, report);

    public BrepOccurrenceReport Report { get; }
    public byte[] CopyBrepBytes() => (byte[])brep.Clone();
    public byte[] CopyOccurrenceTable() => (byte[])table.Clone();

    public static BrepOccurrenceSnapshot Capture(TopoDS_Shape root, CancellationToken cancellationToken = default)
    {
        NativeTopology.RequireShape(root);
        cancellationToken.ThrowIfCancellationRequested();
        var entries = BrepOccurrenceGraph.Walk(root, cancellationToken);
        try
        {
            Require(NativeBrep.IsValid(root), "Invalid native occurrence source root.");
            using var source = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            TopExp.MapShapes(root, source);
            using var encoder = new BRepTools_ShapeSet(true, false);
            encoder.SetFormatNb((int)TopTools_FormatVersion.TopTools_FormatVersion_CURRENT);
            encoder.Add(root);
            int pathCount = 0;
            foreach (var entry in entries)
            {
                RegisterExistingLocation(encoder, entry.Member);
                pathCount += entry.Path.Length;
            }
            string rootToken = encoder.Write(root);
            string graph = encoder.Write() + encoder.Write(root);
            byte[] brep = Encoding.UTF8.GetBytes(FileHeader + graph);
            Require(brep.Length <= MaximumBytes, "Occurrence BRep exceeds byte limit.");
            using var buffer = new MemoryStream();
            using (var writer = new BinaryWriter(buffer, Encoding.UTF8, true))
            {
                writer.Write("OCROCC26"u8);
                writer.Write(1);
                writer.Write(source.Extent());
                writer.Write(entries.Count);
                writer.Write(pathCount);
                writer.Write((int)root.ShapeType());
                writer.Write((int)root.Orientation());
                writer.Write(encoder.NbShapes());
                writer.Write(CountLine(graph, "Locations"));
                writer.Write(brep.Length);
                WriteToken(writer, rootToken);
                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var actual = BrepOccurrenceGraph.Resolve(root, entry.Path);
                    Require(actual.IsEqual(entry.Member), "Actual source occurrence path/member differ.");
                    int address = source.FindIndex(entry.Member) - 1;
                    Require(address >= 0, "Actual source occurrence is outside the root.");
                    var (same, exact) = BrepOccurrenceGraph.Multiplicity(entries, entry.Member);
                    writer.Write(address);
                    writer.Write((int)entry.Member.ShapeType());
                    writer.Write((int)entry.Member.Orientation());
                    writer.Write(entry.Path.Length);
                    writer.Write(same);
                    writer.Write(exact);
                    foreach (int child in entry.Path) writer.Write(child);
                    WriteToken(writer, encoder.Write(entry.Member));
                }
            }
            byte[] table = FinishTable(buffer, brep);
            cancellationToken.ThrowIfCancellationRequested();
            Guid sourceDomain = Guid.NewGuid();
            using var decoded = Decode(brep, table, sourceDomain, true, cancellationToken);
            return new(brep, table, sourceDomain, true, decoded.Report);
        }
        finally { foreach (var entry in entries) entry.Member.Dispose(); }
    }

    public static BrepOccurrenceSnapshot Open(ReadOnlySpan<byte> brepBytes, ReadOnlySpan<byte> occurrenceTable,
        CancellationToken cancellationToken = default)
    {
        CheckBytes(brepBytes, nameof(brepBytes));
        CheckBytes(occurrenceTable, nameof(occurrenceTable));
        cancellationToken.ThrowIfCancellationRequested();
        byte[] brep = brepBytes.ToArray(), table = occurrenceTable.ToArray();
        using var decoded = Decode(brep, table, null, false, cancellationToken);
        return new(brep, table, null, false, decoded.Report);
    }

    public BrepOccurrenceRestoreResult Restore(CancellationToken cancellationToken = default)
        => Decode(brep, table, sourceDomainId, nativeSourceCaptureProven, cancellationToken);

    public BrepOccurrenceRestoreResult RestoreFromProvenNativeSource(CancellationToken cancellationToken = default)
    {
        if (!nativeSourceCaptureProven)
            throw new InvalidOperationException("Stored occurrence bytes cannot prove original native capture. Select in the decoded graph.");
        return Restore(cancellationToken);
    }

    private static BrepOccurrenceRestoreResult Decode(byte[] brep, byte[] table, Guid? sourceDomainId,
        bool captured, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckEnvelope(brep, table, "OCROCC26"u8, 80);
        var reader = new TableReader(table.AsSpan(0, table.Length - 32));
        int version = reader.Integer(), sourceCount = reader.Integer(), rowCount = reader.Integer(), pathCount = reader.Integer();
        int rootKind = reader.Integer(), orientation = reader.Integer(), shapes = reader.Integer(), locations = reader.Integer(), bytes = reader.Integer();
        Require(version == 1 && sourceCount is >= 1 and <= MaximumTopology && rowCount is >= 1 and <= MaximumOccurrences &&
            pathCount <= MaximumOccurrences * MaximumDepth && rootKind <= 7 && orientation <= 3 && shapes is >= 1 and <= MaximumTopology &&
            locations <= MaximumTopology && bytes == brep.Length, "Invalid occurrence reference dimensions.");
        string rootToken = reader.Token();
        CheckToken(rootToken, shapes, locations);
        var declarations = new OccurrenceDeclaration[rowCount];
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        int actualPathCount = 0;
        for (int index = 0; index < declarations.Length; ++index)
        {
            int source = reader.Integer(), kind = reader.Integer(), direction = reader.Integer(), depth = reader.Integer();
            int same = reader.Integer(), exact = reader.Integer();
            Require(source < sourceCount && kind <= 7 && direction <= 3 && depth <= MaximumDepth && same >= 1 && same <= rowCount &&
                exact >= 1 && exact <= same, "Invalid occurrence row address, type, direction, path or multiplicity.");
            int[] path = new int[depth];
            for (int child = 0; child < path.Length; ++child) path[child] = reader.Integer();
            actualPathCount += depth;
            Require(seenPaths.Add(string.Join('/', path)), "Repeated occurrence path cannot prove complete containment.");
            string reference = reader.Token();
            CheckToken(reference, shapes, locations);
            declarations[index] = new(source, kind, direction, same, exact, path, reference);
        }
        Require(reader.AtEnd && actualPathCount == pathCount, "Trailing/incomplete occurrence table or path coverage count.");
        using var graph = DecodedBrepGraph.Open(brep, shapes, locations, rootKind, orientation, sourceCount);
        var occurrences = BrepOccurrenceGraph.Walk(graph.Root, token);
        TopoDS_Shape? root = null;
        var members = new List<TopoDS_Shape>();
        try
        {
            Require(occurrences.Count == rowCount && NativeBrep.IsValid(graph.Root), "Incomplete/invalid decoded occurrence graph.");
            using var rootByToken = graph.ReadToken(rootToken);
            Require(rootByToken.IsEqual(graph.Root) && graph.Decoder.Write(rootByToken) == rootToken,
                "Occurrence root token is not the actual canonical decoded root.");
            var rows = new BrepOccurrenceRow[rowCount];
            for (int index = 0; index < declarations.Length; ++index)
            {
                token.ThrowIfCancellationRequested();
                var declared = declarations[index];
                var member = graph.ReadToken(declared.Token);
                try
                {
                    using var actual = BrepOccurrenceGraph.Resolve(graph.Root, declared.Path);
                    Require(!member.IsNull() && actual.IsEqual(member) && (int)member.ShapeType() == declared.Kind &&
                        (int)member.Orientation() == declared.Orientation, "Decoded path and native reference differ in identity, kind, direction or location.");
                    int address = graph.Topology.FindIndex(member) - 1;
                    Require(address >= 0, "Native occurrence member is outside the actual root.");
                    Require(graph.Decoder.Write(member) == declared.Token, "Non-canonical occurrence token.");
                    var (same, exact) = BrepOccurrenceGraph.Multiplicity(occurrences, member);
                    Require(same == declared.Same && exact == declared.Exact, "Occurrence shared identity multiplicity changed.");
                    rows[index] = new(index, declared.Source, address, member.ShapeType(), declared.Orientation, declared.Path, same, exact);
                    members.Add(member);
                }
                catch { member?.Dispose(); throw; }
            }
            foreach (var occurrence in occurrences)
                Require(seenPaths.Contains(string.Join('/', occurrence.Path)), "Missing actual occurrence path.");
            root = new(graph.Root);
            var report = new BrepOccurrenceReport(sourceDomainId, captured, sourceCount, graph.Topology.Extent(),
                (TopAbs_ShapeEnum)rootKind, orientation, rows);
            token.ThrowIfCancellationRequested();
            return new(root, members.ToArray(), report);
        }
        catch
        {
            root?.Dispose();
            foreach (var member in members) member?.Dispose();
            throw;
        }
        finally { foreach (var occurrence in occurrences) occurrence.Member.Dispose(); }
    }

    private sealed record OccurrenceDeclaration(int Source, int Kind, int Orientation, int Same, int Exact, int[] Path, string Token);
}

/// <summary>Owns decoded shape values and independent native query values for path and identity resolution.</summary>
public sealed class BrepOccurrenceRestoreResult : IDisposable
{
    private readonly TopoDS_Shape[] members;
    private readonly TopoDS_Shape[] queryMembers;
    private bool disposed;

    internal BrepOccurrenceRestoreResult(TopoDS_Shape root, TopoDS_Shape[] members, BrepOccurrenceReport report)
    {
        Root = root;
        this.members = members;
        Report = report;
        Members = Array.AsReadOnly(members);
        queryMembers = new TopoDS_Shape[members.Length];
        try
        {
            for (int index = 0; index < members.Length; ++index) queryMembers[index] = new(members[index]);
        }
        catch { foreach (var member in queryMembers) member?.Dispose(); throw; }
    }

    public TopoDS_Shape Root { get; }
    public IReadOnlyList<TopoDS_Shape> Members { get; }
    public BrepOccurrenceReport Report { get; }

    public TopoDS_Shape Resolve(IReadOnlyList<int> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        CheckAlive();
        if (path.Count > BrepOccurrenceSnapshot.MaximumDepth || path.Any(index => index < 0))
            throw new ArgumentOutOfRangeException(nameof(path));
        var row = Report.Rows.FirstOrDefault(row => row.Path.SequenceEqual(path));
        if (row is null) throw new ArgumentException("Path is outside this actual decoded occurrence graph.", nameof(path));
        return new(queryMembers[row.ReferenceIndex]);
    }

    public IReadOnlyList<int> FindSameIdentityOccurrences(TopoDS_Shape member) => FindOccurrences(member, false);
    public IReadOnlyList<int> FindExactIdentityOccurrences(TopoDS_Shape member) => FindOccurrences(member, true);

    private IReadOnlyList<int> FindOccurrences(TopoDS_Shape member, bool exact)
    {
        CheckAlive();
        NativeTopology.RequireShape(member);
        var indices = new List<int>();
        for (int index = 0; index < queryMembers.Length; ++index)
            if (exact ? queryMembers[index].IsEqual(member) : queryMembers[index].IsSame(member)) indices.Add(index);
        return indices.AsReadOnly();
    }

    public TopoDS_Shape ResolveUnique(TopoDS_Shape member)
    {
        var same = FindSameIdentityOccurrences(member);
        if (same.Count != 1) throw new InvalidOperationException("Native shape identity is absent or occurs at multiple paths. Choose an explicit current path.");
        if (FindExactIdentityOccurrences(member).Count != 1)
            throw new InvalidOperationException("Candidate orientation differs from the actual occurrence. Choose an explicit current path.");
        return new(queryMembers[same[0]]);
    }

    private void CheckAlive()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Root.IsNull();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Root.Dispose(); }
        finally
        {
            try { foreach (var member in members) member?.Dispose(); }
            finally { foreach (var member in queryMembers) member?.Dispose(); }
        }
    }
}
