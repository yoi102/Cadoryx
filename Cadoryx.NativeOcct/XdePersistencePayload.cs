using System.Globalization;
using System.Text;

namespace Cadoryx.NativeOcct;

/// <summary>Existing application-local OCAF extension envelopes.</summary>
internal static partial class XdePersistencePayload
{
    internal const int ByteLimit = 16777216;
    internal const int EntryLimit = 4096;
    internal const int ValueLimit = 1048576;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal sealed class PayloadWriter : IDisposable
    {
        private readonly MemoryStream stream = new();
        private readonly BinaryWriter writer;

        internal PayloadWriter(int kind)
        {
            writer = new(stream, Utf8, true);
            Int32(1);
            Int32(kind);
        }

        private void Reserve(int bytes)
        {
            Require(bytes >= 0 && stream.Length + bytes <= ByteLimit, "Persistence envelope exceeds byte limit.");
        }

        internal void Int32(int value) { Reserve(4); writer.Write(value); }
        internal void Real(double value) { Reserve(8); writer.Write(value); }
        internal void Byte(byte value) { Reserve(1); writer.Write(value); }
        internal void Text(string value)
        {
            byte[] bytes = Utf8.GetBytes(value);
            Reserve(checked(4 + bytes.Length));
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
        internal byte[] Bytes() { writer.Flush(); return stream.ToArray(); }
        public void Dispose() { try { writer.Dispose(); } finally { stream.Dispose(); } }
    }

    internal sealed class PayloadReader : IDisposable
    {
        private readonly MemoryStream stream;
        private readonly BinaryReader reader;

        internal PayloadReader(byte[] bytes, int kind)
        {
            Require(bytes.Length is >= 8 and <= ByteLimit, "Invalid persistence envelope size.");
            stream = new(bytes, false);
            reader = new(stream, Utf8, true);
            try { Require(Int32() == 1 && Int32() == kind, "Invalid persistence envelope version/type."); }
            catch { Dispose(); throw; }
        }

        private void Available(int bytes)
        {
            Require(bytes >= 0 && bytes <= stream.Length - stream.Position, "Truncated persistence envelope.");
        }
        internal int Int32() { Available(4); return reader.ReadInt32(); }
        internal double Real() { Available(8); return reader.ReadDouble(); }
        internal byte Byte() { Available(1); return reader.ReadByte(); }
        internal string Text()
        {
            int length = Int32();
            Available(length);
            string value = Utf8.GetString(reader.ReadBytes(length));
            Require(!value.Contains('\0'), "Embedded NUL in persistence text.");
            return value;
        }
        internal int Count(int maximum = EntryLimit)
        {
            int count = Int32();
            Require(count >= 0 && count <= maximum, "Invalid persistence count.");
            return count;
        }
        internal void End() => Require(stream.Position == stream.Length, "Trailing persistence data.");
        public void Dispose() { try { reader.Dispose(); } finally { stream.Dispose(); } }
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    internal static void Finite(double value) => Require(double.IsFinite(value), "Nonfinite persisted real.");

    internal static void RequireTextSize(string value) =>
        Require(Utf8.GetByteCount(value) <= ByteLimit, "Persistence text exceeds byte limit.");

    internal static byte[] Unhex(string text, int maximumBytes = ByteLimit)
    {
        Require(text.Length % 2 == 0 && text.Length <= (long)maximumBytes * 2, "Invalid persistence hex length.");
        foreach (char value in text)
            Require(value is >= '0' and <= '9' or >= 'A' and <= 'F', "Invalid persistence hex digit.");
        return Convert.FromHexString(text);
    }

    internal static string EncodeNoteComment(string user, string time, string comment)
    {
        using var writer = new PayloadWriter(2);
        writer.Text(user);
        writer.Text(time);
        writer.Text(comment);
        return Convert.ToHexString(writer.Bytes());
    }

    internal static (string User, string Time, string Comment) DecodeNoteComment(string text)
    {
        using var reader = new PayloadReader(Unhex(text), 2);
        var result = (reader.Text(), reader.Text(), reader.Text());
        reader.End();
        return result;
    }

    internal readonly record struct BinaryNote(string User, string Time, string Title, string MimeType, byte[] Data);

    internal static string EncodeBinaryNote(BinaryNote note)
    {
        Require(note.Data.Length <= 4 * 1024 * 1024, "Binary note exceeds byte limit.");
        using var writer = new PayloadWriter(2);
        writer.Int32(33);
        writer.Text(note.User);
        writer.Text(note.Time);
        writer.Text(note.Title);
        writer.Text(note.MimeType);
        writer.Int32(note.Data.Length);
        foreach (byte value in note.Data) writer.Byte(value);
        return Convert.ToHexString(writer.Bytes());
    }

    internal static BinaryNote DecodeBinaryNote(string text)
    {
        using var reader = new PayloadReader(Unhex(text), 2);
        Require(reader.Int32() == 33, "Invalid binary note persistence type.");
        string user = reader.Text(), time = reader.Text(), title = reader.Text(), mime = reader.Text();
        Require(mime.Length is > 0 and <= 256, "Invalid binary note MIME type.");
        foreach (char value in mime) Require(value is >= (char)32 and < (char)127, "Non-ASCII binary note MIME type.");
        var data = new byte[reader.Count(4 * 1024 * 1024)];
        for (int index = 0; index < data.Length; index++) data[index] = reader.Byte();
        reader.End();
        return new(user, time, title, mime, data);
    }

    internal static string EncodeEmptyCollection(int kind, int lowerBound, string guid)
    {
        using var writer = new PayloadWriter(1);
        writer.Int32(62);
        writer.Int32(kind);
        writer.Int32(lowerBound);
        writer.Text(guid);
        return Convert.ToHexString(writer.Bytes());
    }

    internal static (int LowerBound, string Guid) DecodeEmptyCollection(string text, int expectedKind)
    {
        using var reader = new PayloadReader(Unhex(text, 128), 1);
        Require(reader.Int32() == 62 && reader.Int32() == expectedKind, "Invalid empty collection persistence type.");
        int lower = reader.Int32();
        Require(lower > int.MinValue, "Invalid empty collection lower bound.");
        string guid = reader.Text();
        reader.End();
        return (lower, guid);
    }

    internal static string EncodeRgba(XdeColor color)
    {
        color.Validate();
        return "RGBA1:" + Bits(color.Red) + Bits(color.Green) + Bits(color.Blue) + Bits(color.Alpha);
    }

    private static string Bits(double value) => BitConverter.DoubleToUInt64Bits(value).ToString("X16", CultureInfo.InvariantCulture);

    internal static XdeColor DecodeRgba(string text)
    {
        Require(text.Length == 70 && text.StartsWith("RGBA1:", StringComparison.Ordinal), "Invalid exact XML RGBA payload.");
        for (int index = 6; index < text.Length; index++)
            Require(text[index] is >= '0' and <= '9' or >= 'A' and <= 'F', "Invalid exact XML color digit.");
        Span<double> values = stackalloc double[4];
        for (int index = 0; index < values.Length; index++)
        {
            ulong bits = ulong.Parse(text.AsSpan(6 + index * 16, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            values[index] = BitConverter.UInt64BitsToDouble(bits);
            Require(double.IsFinite(values[index]) && values[index] is >= 0 and <= 1, "Invalid exact XML color value.");
        }
        return new(values[0], values[1], values[2], values[3]);
    }
}
