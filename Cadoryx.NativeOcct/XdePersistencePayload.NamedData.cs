using OCCT;

namespace Cadoryx.NativeOcct;

internal static partial class XdePersistencePayload
{
    internal static byte[] EncodeNamedData(Handle_TDataStd_NamedData data)
    {
        using var writer = new PayloadWriter(1);
        writer.Int32(data.IsNull() ? 0 : 1);
        if (data.IsNull()) return writer.Bytes();
        using (var integers = data.GetIntegersContainer())
        using (var keys = integers.KeysSnapshot())
            WriteMap(writer, keys, key => writer.Int32(integers.Find(key)));
        using (var reals = data.GetRealsContainer())
        using (var keys = reals.KeysSnapshot())
            WriteMap(writer, keys, key => { double value = reals.Find(key); Finite(value); writer.Real(value); });
        using (var strings = data.GetStringsContainer())
        using (var keys = strings.KeysSnapshot())
            WriteMap(writer, keys, key => { using var value = strings.Find(key); writer.Text(value.ToUtf8()); });
        using (var bytes = data.GetBytesContainer())
        using (var keys = bytes.KeysSnapshot())
            WriteMap(writer, keys, key => writer.Int32(bytes.Find(key)));
        using (var arrays = data.GetArraysOfIntegersContainer())
        using (var keys = arrays.KeysSnapshot())
            WriteMap(writer, keys, key => { using var value = arrays.Find(key); WriteArray(writer, value); });
        using (var arrays = data.GetArraysOfRealsContainer())
        using (var keys = arrays.KeysSnapshot())
            WriteMap(writer, keys, key => { using var value = arrays.Find(key); WriteArray(writer, value); });
        return writer.Bytes();
    }

    private static void WriteMap(PayloadWriter writer, NCollection_Sequence_TCollection_ExtendedString keys,
        Action<TCollection_ExtendedString> value)
    {
        Require(keys.Length() <= EntryLimit, "NamedData map exceeds entry limit.");
        var sorted = new List<(string Text, byte[] Bytes)>(keys.Length());
        for (int index = 1; index <= keys.Length(); index++)
        {
            using var key = keys.Value(index);
            string text = key.ToUtf8();
            byte[] encoded = Utf8.GetBytes(text);
            Require(encoded.Length <= EntryLimit, "NamedData key exceeds limit.");
            sorted.Add((text, encoded));
        }
        sorted.Sort((first, second) => first.Bytes.AsSpan().SequenceCompareTo(second.Bytes));
        writer.Int32(sorted.Count);
        foreach (var key in sorted)
        {
            writer.Text(key.Text);
            using var nativeKey = TCollection_ExtendedString.FromUtf8(key.Text);
            value(nativeKey);
        }
    }

    private static void WriteArray(PayloadWriter writer, Handle_NCollection_HArray1_int array)
    {
        if (array.IsNull()) { writer.Int32(1); writer.Int32(-1); return; }
        int lower = array.Lower(), count = array.Length();
        RequireArrayBounds(lower, count);
        writer.Int32(lower);
        writer.Int32(count);
        for (int index = 0; index < count; index++) writer.Int32(array.Value(lower + index));
    }

    private static void WriteArray(PayloadWriter writer, Handle_NCollection_HArray1_double array)
    {
        if (array.IsNull()) { writer.Int32(1); writer.Int32(-1); return; }
        int lower = array.Lower(), count = array.Length();
        RequireArrayBounds(lower, count);
        writer.Int32(lower);
        writer.Int32(count);
        for (int index = 0; index < count; index++)
        {
            double value = array.Value(lower + index);
            Finite(value);
            writer.Real(value);
        }
    }

    private static void RequireArrayBounds(int lower, int count) => Require(count is >= 0 and <= ValueLimit &&
        lower > int.MinValue && (long)lower + count <= int.MaxValue, "Unsafe stored NamedData array bounds.");

    internal static Handle_TDataStd_NamedData DecodeNamedData(byte[] bytes)
    {
        using var reader = new PayloadReader(bytes, 1);
        Require(reader.Int32() == 1, "Persisted NamedData cannot be absent.");
        using var integers = new NCollection_DataMap_TCollection_ExtendedString_int();
        ReadMap(reader, key => integers.Bind(key, reader.Int32()));
        using var reals = new NCollection_DataMap_TCollection_ExtendedString_double();
        ReadMap(reader, key => { double value = reader.Real(); Finite(value); reals.Bind(key, value); });
        using var strings = new NCollection_DataMap_TCollection_ExtendedString_TCollection_ExtendedString();
        ReadMap(reader, key => { using var value = TCollection_ExtendedString.FromUtf8(reader.Text()); strings.Bind(key, value); });
        using var nativeBytes = new NCollection_DataMap_TCollection_ExtendedString_unsigned_char();
        ReadMap(reader, key =>
        {
            int value = reader.Int32();
            Require(value is >= 0 and <= 255, "Invalid NamedData byte.");
            nativeBytes.Bind(key, (byte)value);
        });
        long valueCount = 0;
        using var arrays = new NCollection_DataMap_TCollection_ExtendedString_opencascade__handle_NCollection_HArray1_int();
        ReadMap(reader, key => { using var array = ReadIntegerArray(reader, ref valueCount); arrays.Bind(key, array); });
        using var realArrays = new NCollection_DataMap_TCollection_ExtendedString_opencascade__handle_NCollection_HArray1_double();
        ReadMap(reader, key => { using var array = ReadRealArray(reader, ref valueCount); realArrays.Bind(key, array); });
        reader.End();
        var data = Handle_TDataStd_NamedData.Create();
        try
        {
            data.ChangeIntegers(integers);
            data.ChangeReals(reals);
            data.ChangeStrings(strings);
            data.ChangeBytes(nativeBytes);
            data.ChangeArraysOfIntegers(arrays);
            data.ChangeArraysOfReals(realArrays);
            return data;
        }
        catch { data.Dispose(); throw; }
    }

    private static void ReadMap(PayloadReader reader, Action<TCollection_ExtendedString> value)
    {
        int count = reader.Count();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < count; index++)
        {
            string key = reader.Text();
            Require(Utf8.GetByteCount(key) <= EntryLimit && keys.Add(key), "Invalid or duplicate NamedData key.");
            using var nativeKey = TCollection_ExtendedString.FromUtf8(key);
            value(nativeKey);
        }
    }

    private static (int Lower, int Count) ReadArrayBounds(PayloadReader reader, ref long values)
    {
        int lower = reader.Int32(), count = reader.Int32();
        Require(count is >= -1 and <= ValueLimit, "Invalid NamedData array size.");
        if (count == -1)
        {
            Require(lower == 1, "Null array has no custom native bounds.");
            return (lower, count);
        }
        RequireArrayBounds(lower, count);
        values += count;
        Require(values <= ValueLimit, "NamedData array value count exceeds limit.");
        return (lower, count);
    }

    private static Handle_NCollection_HArray1_int ReadIntegerArray(PayloadReader reader, ref long values)
    {
        var bounds = ReadArrayBounds(reader, ref values);
        if (bounds.Count == -1) return new();
        var array = Handle_NCollection_HArray1_int.Create(bounds.Lower, (int)((long)bounds.Lower + bounds.Count - 1));
        try
        {
            for (int index = 0; index < bounds.Count; index++) array.SetValue(bounds.Lower + index, reader.Int32());
            return array;
        }
        catch { array.Dispose(); throw; }
    }

    private static Handle_NCollection_HArray1_double ReadRealArray(PayloadReader reader, ref long values)
    {
        var bounds = ReadArrayBounds(reader, ref values);
        if (bounds.Count == -1) return new();
        var array = Handle_NCollection_HArray1_double.Create(bounds.Lower, (int)((long)bounds.Lower + bounds.Count - 1));
        try
        {
            for (int index = 0; index < bounds.Count; index++)
            {
                double value = reader.Real();
                Finite(value);
                array.SetValue(bounds.Lower + index, value);
            }
            return array;
        }
        catch { array.Dispose(); throw; }
    }
}
