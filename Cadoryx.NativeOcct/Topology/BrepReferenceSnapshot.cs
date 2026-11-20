using System.Text;
using OCCT;
using static Cadoryx.NativeOcct.Topology.BrepGraphProtocol;

namespace Cadoryx.NativeOcct.Topology;

public readonly record struct BrepReferenceRow(int ReferenceIndex, int DeclaredSourceTopologyIndex,
    int DecodedTopologyIndex, TopAbs_ShapeEnum Kind, int Orientation);

/// <summary>Original capture provenance and membership in one newly decoded native graph.</summary>
public sealed class BrepReferenceReport
{
    internal BrepReferenceReport(Guid? sourceDomainId, bool captured, int sourceCount, int decodedCount,
        TopAbs_ShapeEnum rootKind, int rootOrientation, BrepReferenceRow[] rows)
    {
        SourceDomainId = sourceDomainId;
        NativeSourceCaptureProven = captured;
        DecodedDomainId = Guid.NewGuid();
        DeclaredSourceTopologyCount = sourceCount;
        DecodedTopologyCount = decodedCount;
        RootKind = rootKind;
        RootOrientation = rootOrientation;
        Rows = Array.AsReadOnly(rows);
    }

    public int SchemaVersion { get; } = 1;
    public Guid? SourceDomainId { get; }
    public Guid DecodedDomainId { get; }
    public int DeclaredSourceTopologyCount { get; }
    public int DecodedTopologyCount { get; }
    public TopAbs_ShapeEnum RootKind { get; }
    public int RootOrientation { get; }
    public IReadOnlyList<BrepReferenceRow> Rows { get; }
    public bool NativeSourceCaptureProven { get; }
    public bool NativeDecodedMembershipProven { get; } = true;
    public bool ProvesCompleteOccurrencePaths { get; }
    public bool ProvesComposedReferenceIdentity { get; }
}

/// <summary>Preserves the OCRREF25/schema1 bytes and queries every token in the same native ShapeSet.</summary>
public sealed class BrepReferenceSnapshot
{
    public const int MaximumBytes = BrepGraphProtocol.MaximumBytes;
    public const int MaximumReferences = MaximumRows;
    private readonly byte[] brep;
    private readonly byte[] table;
    private readonly Guid? sourceDomainId;
    private readonly bool nativeSourceCaptureProven;

    private BrepReferenceSnapshot(byte[] brep, byte[] table, Guid? sourceDomainId, bool captured, BrepReferenceReport report)
        => (this.brep, this.table, this.sourceDomainId, nativeSourceCaptureProven, Report) = (brep, table, sourceDomainId, captured, report);

    public BrepReferenceReport Report { get; }
    public byte[] CopyBrepBytes() => (byte[])brep.Clone();
    public byte[] CopyReferenceTable() => (byte[])table.Clone();

    public static BrepReferenceSnapshot Capture(TopoDS_Shape root) => Capture(root, [root]);

    public static BrepReferenceSnapshot Capture(TopoDS_Shape root, IEnumerable<TopoDS_Shape> references)
    {
        NativeTopology.RequireShape(root);
        ArgumentNullException.ThrowIfNull(references);
        var selected = new List<TopoDS_Shape>();
        foreach (var reference in references)
        {
            Require(selected.Count < MaximumReferences, "Too many serialized references.");
            NativeTopology.RequireShape(reference);
            selected.Add(reference);
        }
        using var source = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(root, source);
        Require(source.Extent() is >= 1 and <= MaximumTopology && NativeBrep.IsValid(root), "Source topology exceeds bound or is invalid.");
        using var encoder = new BRepTools_ShapeSet(true, false);
        encoder.SetFormatNb((int)TopTools_FormatVersion.TopTools_FormatVersion_CURRENT);
        encoder.Add(root);
        for (int index = 1; index <= source.Extent(); ++index)
        {
            using var member = source.FindKey(index);
            RegisterExistingLocation(encoder, member);
        }
        var rows = new (int Index, TopAbs_ShapeEnum Kind, int Orientation, string Token)[selected.Count];
        for (int index = 0; index < rows.Length; ++index)
        {
            var member = selected[index];
            int address = source.FindIndex(member) - 1;
            Require(address >= 0, "Selected source is outside the actual native root.");
            rows[index] = (address, member.ShapeType(), (int)member.Orientation(), encoder.Write(member));
        }
        string rootToken = encoder.Write(root);
        string graph = encoder.Write() + encoder.Write(root);
        byte[] brep = Encoding.UTF8.GetBytes(FileHeader + graph);
        Require(brep.Length <= MaximumBytes, "Actual serialized BRep exceeds byte limit.");
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, true))
        {
            writer.Write("OCRREF25"u8);
            writer.Write(1);
            writer.Write(source.Extent());
            writer.Write((int)root.ShapeType());
            writer.Write((int)root.Orientation());
            writer.Write(rows.Length);
            writer.Write(encoder.NbShapes());
            writer.Write(CountLine(graph, "Locations"));
            writer.Write(brep.Length);
            WriteToken(writer, rootToken);
            foreach (var row in rows)
            {
                writer.Write(row.Index);
                writer.Write((int)row.Kind);
                writer.Write(row.Orientation);
                WriteToken(writer, row.Token);
            }
        }
        byte[] table = FinishTable(buffer, brep);
        Guid sourceDomain = Guid.NewGuid();
        using var restored = Decode(brep, table, sourceDomain, true);
        return new(brep, table, sourceDomain, true, restored.Report);
    }

    public static BrepReferenceSnapshot Open(ReadOnlySpan<byte> brepBytes, ReadOnlySpan<byte> referenceTable)
    {
        CheckBytes(brepBytes, nameof(brepBytes));
        CheckBytes(referenceTable, nameof(referenceTable));
        byte[] brep = brepBytes.ToArray(), table = referenceTable.ToArray();
        using var restored = Decode(brep, table, null, false);
        return new(brep, table, null, false, restored.Report);
    }

    public BrepReferenceRestoreResult Restore() => Decode(brep, table, sourceDomainId, nativeSourceCaptureProven);

    public BrepReferenceRestoreResult RestoreFromProvenNativeSource()
    {
        if (!nativeSourceCaptureProven)
            throw new InvalidOperationException("Stored BRep/reference bytes cannot prove original native capture. Select in the decoded graph.");
        return Restore();
    }

    private static BrepReferenceRestoreResult Decode(byte[] brep, byte[] table, Guid? sourceDomainId, bool captured)
    {
        CheckEnvelope(brep, table, "OCRREF25"u8, 72);
        var reader = new TableReader(table.AsSpan(0, table.Length - 32));
        int version = reader.Integer(), sourceCount = reader.Integer(), rootKind = reader.Integer(), orientation = reader.Integer();
        int rowCount = reader.Integer(), shapes = reader.Integer(), locations = reader.Integer(), brepSize = reader.Integer();
        Require(version == 1 && sourceCount is >= 1 and <= MaximumTopology && rootKind <= 7 && orientation <= 3 &&
            rowCount <= MaximumReferences && shapes is >= 1 and <= MaximumTopology && locations <= MaximumTopology && brepSize == brep.Length,
            "Invalid serialized-reference versioned dimensions.");
        string rootToken = reader.Token();
        CheckToken(rootToken, shapes, locations);
        var declarations = new (int Source, int Kind, int Orientation, string Token)[rowCount];
        for (int index = 0; index < declarations.Length; ++index)
        {
            int source = reader.Integer(), kind = reader.Integer(), direction = reader.Integer();
            Require(source < sourceCount && kind <= 7 && direction <= 3, "Invalid declared source address, kind or orientation.");
            string token = reader.Token();
            CheckToken(token, shapes, locations);
            declarations[index] = (source, kind, direction, token);
        }
        Require(reader.AtEnd, "Trailing or incomplete reference table.");
        using var graph = DecodedBrepGraph.Open(brep, shapes, locations, rootKind, orientation, sourceCount);
        Require(NativeBrep.IsValid(graph.Root), "Invalid decoded reference root.");
        using var rootByToken = graph.ReadToken(rootToken);
        Require(rootByToken.IsEqual(graph.Root), "Stored root reference is not the actual decoded root.");
        TopoDS_Shape? root = null;
        var members = new List<TopoDS_Shape>();
        var rows = new BrepReferenceRow[rowCount];
        try
        {
            for (int index = 0; index < declarations.Length; ++index)
            {
                var declared = declarations[index];
                var member = graph.ReadToken(declared.Token);
                try
                {
                    int target = graph.Topology.FindIndex(member) - 1;
                    Require(!member.IsNull() && target >= 0 && (int)member.ShapeType() == declared.Kind && (int)member.Orientation() == declared.Orientation,
                        "Decoded native member is outside the root or has wrong kind/orientation.");
                    Require(graph.Decoder.Write(member) == declared.Token, "Stored native reference is not canonical in this decoded set.");
                    rows[index] = new(index, declared.Source, target, member.ShapeType(), declared.Orientation);
                    members.Add(member);
                }
                catch { member?.Dispose(); throw; }
            }
            root = new(graph.Root);
            var report = new BrepReferenceReport(sourceDomainId, captured, sourceCount, graph.Topology.Extent(),
                (TopAbs_ShapeEnum)rootKind, orientation, rows);
            return new(root, members.ToArray(), report);
        }
        catch
        {
            root?.Dispose();
            foreach (var member in members) member?.Dispose();
            throw;
        }
    }
}

/// <summary>Owns one restored graph. Each member shares its actual native identity with Root.</summary>
public sealed class BrepReferenceRestoreResult : IDisposable
{
    private readonly TopoDS_Shape[] members;

    internal BrepReferenceRestoreResult(TopoDS_Shape root, TopoDS_Shape[] members, BrepReferenceReport report)
    {
        Root = root;
        this.members = members;
        Members = Array.AsReadOnly(members);
        Report = report;
    }

    public TopoDS_Shape Root { get; }
    public IReadOnlyList<TopoDS_Shape> Members { get; }
    public BrepReferenceReport Report { get; }

    public void Dispose()
    {
        try { Root.Dispose(); }
        finally { foreach (var member in members) member?.Dispose(); }
    }
}
