using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OCCT;

namespace Cadoryx.NativeOcct.Topology;

internal static class BrepGraphProtocol
{
    internal const int MaximumBytes = 64 * 1024 * 1024;
    internal const int MaximumRows = 512;
    internal const int MaximumTopology = 1000000;
    internal const int MaximumToken = 64;
    internal const string FileHeader = "DBRep_DrawableShape\n";
    internal const string GraphHeader = "\nCASCADE Topology V3, (c) Open Cascade\n";

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new ArgumentException(message);
    }

    internal static void CheckBytes(ReadOnlySpan<byte> bytes, string name)
    {
        if (bytes.Length is < 1 or > MaximumBytes)
            throw new ArgumentOutOfRangeException(name, "Serialized bytes exceed the bounded contract.");
    }

    internal static byte[] Digest(ReadOnlySpan<byte> brep, ReadOnlySpan<byte> table)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(brep);
        hash.AppendData(table);
        return hash.GetHashAndReset();
    }

    internal static void CheckEnvelope(ReadOnlySpan<byte> brep, ReadOnlySpan<byte> table,
        ReadOnlySpan<byte> magic, int minimumTableBytes)
    {
        Require(brep.Length > FileHeader.Length + 1 && brep.Length <= MaximumBytes &&
            table.Length >= minimumTableBytes && table.Length <= MaximumBytes, "Serialized graph/table byte limit is invalid.");
        Require(brep.StartsWith("DBRep_DrawableShape\n"u8) && table.StartsWith(magic), "Unsupported BRep/table header.");
        Require(CryptographicOperations.FixedTimeEquals(Digest(brep, table[..^32]), table[^32..]),
            "BRep/table integrity mismatch.");
    }

    internal static int CountLine(string graph, string key)
    {
        string prefix = key + " ";
        int found = -1;
        ReadOnlySpan<char> remaining = graph;
        while (!remaining.IsEmpty)
        {
            int newline = remaining.IndexOf('\n');
            ReadOnlySpan<char> line = newline < 0 ? remaining : remaining[..newline];
            remaining = newline < 0 ? [] : remaining[(newline + 1)..];
            if (!line.StartsWith(prefix.AsSpan(), StringComparison.Ordinal)) continue;
            Require(found < 0, "Repeated native graph count header.");
            int offset = prefix.Length;
            long value = ReadTextInteger(line, ref offset);
            SkipWhitespace(line, ref offset);
            Require(offset == line.Length && value >= 0 && value <= MaximumTopology, "Native graph count exceeds its bound.");
            found = (int)value;
        }
        Require(found >= 0, "Native graph count header is absent.");
        return found;
    }

    internal static void CheckToken(string token, int shapes, int locations)
    {
        Require(token.Length >= 4 && "+-iIeE".Contains(token[0]), "Invalid native reference orientation token.");
        int offset = 1;
        long shape = ReadTextInteger(token, ref offset);
        long location = ReadTextInteger(token, ref offset);
        SkipWhitespace(token, ref offset);
        Require(offset == token.Length && shape >= 1 && shape <= shapes && location >= 0 && location <= locations,
            "Native reference token is outside its actual serialized set.");
    }

    private static long ReadTextInteger(ReadOnlySpan<char> text, ref int offset)
    {
        SkipWhitespace(text, ref offset);
        int first = offset;
        if (offset < text.Length && text[offset] is '+' or '-') ++offset;
        int digits = offset;
        while (offset < text.Length && text[offset] is >= '0' and <= '9') ++offset;
        bool parsed = long.TryParse(text[first..offset], NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out long value);
        Require(offset > digits && parsed, "Invalid native graph integer.");
        return value;
    }

    private static void SkipWhitespace(ReadOnlySpan<char> text, ref int offset)
    {
        while (offset < text.Length && text[offset] is ' ' or '\t' or '\n' or '\r' or '\f' or '\v') ++offset;
    }

    internal static void WriteToken(BinaryWriter writer, string token)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(token);
        Require(bytes.Length is > 0 and <= MaximumToken, "Native writer reference token exceeds the bound.");
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    internal static byte[] FinishTable(MemoryStream buffer, byte[] brep)
    {
        byte[] table = buffer.ToArray();
        byte[] digest = Digest(brep, table);
        buffer.Write(digest);
        Require(buffer.Length <= MaximumBytes, "Serialized table exceeds byte limit.");
        return buffer.ToArray();
    }

    internal static void RegisterExistingLocation(BRepTools_ShapeSet encoder, TopoDS_Shape member)
    {
        int count = encoder.NbShapes();
        // Native Add first registers S.Location(), then looks up its location-free
        // TShape. Every member is already in this set after Add(root). This retains
        // the original location-registration order without mutating a copied getter.
        int index = encoder.Add(member);
        Require(index > 0 && encoder.NbShapes() == count, "Source member changed the serialized TShape set.");
    }

    internal ref struct TableReader(ReadOnlySpan<byte> bytes)
    {
        private readonly ReadOnlySpan<byte> data = bytes;
        private int offset = 8;
        internal bool AtEnd => offset == data.Length;

        internal int Integer()
        {
            Require(data.Length - offset >= 4, "Truncated native reference table.");
            int value = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));
            offset += 4;
            Require(value >= 0, "Negative/overflow native reference table integer.");
            return value;
        }

        internal string Token()
        {
            int length = Integer();
            Require(length is > 0 and <= MaximumToken && length <= data.Length - offset, "Invalid native reference token length.");
            string token = Encoding.Latin1.GetString(data.Slice(offset, length));
            offset += length;
            return token;
        }
    }
}

/// <summary>One actual ShapeSet decoder shared by its root and every reference token.</summary>
internal sealed class DecodedBrepGraph : IDisposable
{
    internal BRepTools_ShapeSet Decoder { get; }
    internal TopoDS_Shape Root { get; }
    internal NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher Topology { get; }

    private DecodedBrepGraph(BRepTools_ShapeSet decoder, TopoDS_Shape root,
        NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher topology)
        => (Decoder, Root, Topology) = (decoder, root, topology);

    internal static DecodedBrepGraph Open(byte[] brep, int shapes, int locations, int rootKind, int orientation, int sourceCount)
    {
        ReadOnlySpan<byte> graphBytes = brep.AsSpan(BrepGraphProtocol.FileHeader.Length);
        string graph = Encoding.Latin1.GetString(graphBytes);
        BrepGraphProtocol.Require(graph.StartsWith(BrepGraphProtocol.GraphHeader, StringComparison.Ordinal) &&
            BrepGraphProtocol.CountLine(graph, "TShapes") == shapes && BrepGraphProtocol.CountLine(graph, "Locations") == locations,
            "Native graph format or set count mismatch.");
        foreach (string key in new[] { "Curve2ds", "Curves", "Surfaces" }) BrepGraphProtocol.CountLine(graph, key);
        var decoder = new BRepTools_ShapeSet(true, false);
        TopoDS_Shape? root = null;
        NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher? topology = null;
        try
        {
            using var stream = new NativeMemoryStream();
            stream.Reset(graphBytes.ToArray());
            decoder.Read(stream);
            BrepGraphProtocol.Require(decoder.NbShapes() == shapes, "Decoded native shape-set count mismatch.");
            root = new();
            decoder.Read(root, stream);
            RequireEnd(stream);
            BrepGraphProtocol.Require(!root.IsNull() && (int)root.ShapeType() == rootKind && (int)root.Orientation() == orientation,
                "Missing/invalid decoded root, kind or orientation.");
            topology = new();
            TopExp.MapShapes(root, topology);
            BrepGraphProtocol.Require(topology.Extent() == sourceCount, "Serialized graph topology coverage changed.");
            return new(decoder, root, topology);
        }
        catch
        {
            topology?.Dispose();
            root?.Dispose();
            decoder?.Dispose();
            throw;
        }
    }

    internal TopoDS_Shape ReadToken(string token)
    {
        using var stream = new NativeMemoryStream();
        stream.Reset(Encoding.Latin1.GetBytes(token));
        var member = new TopoDS_Shape();
        try { Decoder.Read(member, stream); return member; }
        catch { member?.Dispose(); throw; }
    }

    private static void RequireEnd(NativeMemoryStream stream)
    {
        if ((stream.StateBits() & 1) != 0) return;
        long position = stream.TellRead();
        long length = checked((long)stream.Length());
        BrepGraphProtocol.Require(position >= 0 && position <= length, "Failed native graph stream.");
        byte[] tail = stream.Read(length - position + 1);
        foreach (byte value in tail)
            BrepGraphProtocol.Require(value is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r' or (byte)'\f' or (byte)'\v',
                "Trailing native graph bytes.");
        BrepGraphProtocol.Require((stream.StateBits() & 1) != 0, "Native graph stream did not reach its end.");
    }

    public void Dispose()
    {
        try { Topology.Dispose(); }
        finally
        {
            try { Root.Dispose(); }
            finally { Decoder.Dispose(); }
        }
    }
}
