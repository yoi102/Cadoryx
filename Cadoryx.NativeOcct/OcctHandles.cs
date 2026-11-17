using System.Text;
using OCCT.Runtime;

namespace OCCT;

/// <summary>
/// Handle helpers for OCCT.CSharp.Wrapper. Handles are plain proxy classes there and an empty handle is
/// <c>null</c>. Every proxy owns one native reference, so <see cref="DownCast{T}"/> and
/// <see cref="Share{T}"/> return an independent proxy (its own reference, like a C++ handle copy) that
/// may be disposed separately from its source.
/// </summary>
public static class OcctHandles
{
    /// <summary>occ::down_cast; null for a null source or a failed cast, otherwise an independent proxy.</summary>
    public static T? DownCast<T>(Standard_Transient? source) where T : class
    {
        if (source is null) return null;
        T? cast = TransientFactory.DownCast<T>(source);
        if (cast is null || !ReferenceEquals(cast, source)) return cast;
        return NewReference<T>(source);
    }

    /// <summary>
    /// Handle copy (old <c>Handle_X(h)</c>/<c>AsBase()</c>): a new proxy holding its own reference to the same
    /// native object, so it can be returned or disposed independently of <paramref name="source"/>.
    /// </summary>
    public static T? Share<T>(this T? source) where T : Standard_Transient
        => source is null ? null : NewReference<T>(source);

    private static T NewReference<T>(Standard_Transient source) where T : class
    {
        var pointer = (IntPtr)unchecked((long)source.NativeAddress());
        TransientFactory.AddRef(pointer);
        return TransientFactory.Wrap<T>(pointer);
    }

    /// <summary>Null-handle test that also works on a null proxy.</summary>
    public static bool IsNull<T>(this T? handle) where T : class => handle is null;

    /// <summary>True when the dynamic C++ type is exactly <typeparamref name="T"/> (not a subclass).</summary>
    public static bool IsExactType<T>(Standard_Transient? handle) where T : class
        => handle is not null && string.Equals(handle.DynamicTypeName(), typeof(T).Name, StringComparison.Ordinal);

    /// <summary>Native identity of two handles (null equals null).</summary>
    public static bool IsSameHandle(this Standard_Transient? handle, Standard_Transient? other)
        => handle is null ? other is null : other is not null && handle.IsSameObject(other);
}

/// <summary>Collection, stream and dump helpers over the SWIG NCollection proxies.</summary>
public static class OcctCollections
{
    /// <summary>1-based list element (linear scan, as NCollection_List has no indexed access).</summary>
    public static TopoDS_Shape Value(this TopTools_ListOfShape list, int index)
    {
        ArgumentNullException.ThrowIfNull(list);
        using var iterator = new TopTools_ListOfShape.Iterator();
        iterator.Init(list);
        return Nth(index, iterator.More, iterator.Next, iterator.Value);
    }

    public static BRepCheck_Status Value(this BRepCheck_ListOfStatus list, int index)
    {
        ArgumentNullException.ThrowIfNull(list);
        using var iterator = new BRepCheck_ListOfStatus.Iterator();
        iterator.Init(list);
        return Nth(index, iterator.More, iterator.Next, iterator.Value);
    }

    public static BRep_CurveRepresentation Value(this BRep_ListOfCurveRepresentation list, int index)
    {
        ArgumentNullException.ThrowIfNull(list);
        using var iterator = new BRep_ListOfCurveRepresentation.Iterator();
        iterator.Init(list);
        return Nth(index, iterator.More, iterator.Next, iterator.Value);
    }

    public static BOPAlgo_CheckResult Value(this BOPAlgo_ListOfCheckResult list, int index)
    {
        ArgumentNullException.ThrowIfNull(list);
        using var iterator = new BOPAlgo_ListOfCheckResult.Iterator();
        iterator.Init(list);
        return Nth(index, iterator.More, iterator.Next, iterator.Value);
    }

    public static Graphic3d_CLight Value(this V3d_ListOfLight list, int index)
    {
        ArgumentNullException.ThrowIfNull(list);
        using var iterator = new V3d_ListOfLight.Iterator();
        iterator.Init(list);
        return Nth(index, iterator.More, iterator.Next, iterator.Value);
    }

    private static T Nth<T>(int index, Func<bool> more, Action next, Func<T> value)
    {
        if (index < 1) throw new ArgumentOutOfRangeException(nameof(index));
        for (int position = 1; more(); ++position, next())
            if (position == index) return value();
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    // NCollection_HSequence derives from Standard_Transient first in C#; reach the sequence through Sequence().
    public static int Length(this TColStd_HSequenceOfReal sequence) => sequence.Sequence().Length();
    public static double Value(this TColStd_HSequenceOfReal sequence, int index) => sequence.Sequence().Value(index);
    public static int Length(this TColStd_HSequenceOfTransient sequence) => sequence.Sequence().Length();
    public static Standard_Transient Value(this TColStd_HSequenceOfTransient sequence, int index) => sequence.Sequence().Value(index);
    public static int Length(this TColStd_HSequenceOfExtendedString sequence) => sequence.Sequence().Length();
    public static TCollection_ExtendedString Value(this TColStd_HSequenceOfExtendedString sequence, int index) => sequence.Sequence().Value(index);

    /// <summary>Standard_GUID::ShallowDump as text.</summary>
    public static string ShallowDump(this Standard_GUID id)
    {
        ArgumentNullException.ThrowIfNull(id);
        using var stream = new OCCT_MemoryStream();
        id.ShallowDump(stream.OStream());
        return stream.Text();
    }

    /// <summary>Snapshot of the map keys in iteration order (1-based access).</summary>
    public static OcctKeys<TDF_Attribute> KeysSnapshot(this NCollection_Map_Handle_TDF_Attribute_NCollection_DefaultHasher_Handle_TDF_Attribute map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var keys = new List<TDF_Attribute>();
        using var iterator = new NCollection_Map_Handle_TDF_Attribute_NCollection_DefaultHasher_Handle_TDF_Attribute.Iterator();
        iterator.Initialize(map);
        for (; iterator.More(); iterator.Next()) keys.Add(iterator.Key());
        return new(keys);
    }

    public static OcctKeys<TDF_Label> KeysSnapshot(this NCollection_Map_TDF_Label_NCollection_DefaultHasher_TDF_Label map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var keys = new List<TDF_Label>();
        using var iterator = new NCollection_Map_TDF_Label_NCollection_DefaultHasher_TDF_Label.Iterator();
        iterator.Initialize(map);
        for (; iterator.More(); iterator.Next()) keys.Add(iterator.Key());
        return new(keys);
    }

    public static OcctKeys<TopoDS_Shape> KeysSnapshot(this AIS_DataMapOfShapeDrawer map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var keys = new List<TopoDS_Shape>();
        using var iterator = new AIS_DataMapOfShapeDrawer.Iterator();
        iterator.Initialize(map);
        for (; iterator.More(); iterator.Next()) keys.Add(iterator.Key());
        return new(keys);
    }

    /// <summary>OCCT text dump of a shape set (BRepTools_ShapeSet::Write) as Latin-1 text.</summary>
    public static string Write(this BRepTools_ShapeSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        using var stream = new OCCT_MemoryStream();
        set.Write(stream.OStream());
        return Encoding.Latin1.GetString(stream.ToArray());
    }

    /// <summary>Shape token of a shape set (BRepTools_ShapeSet::Write(shape, stream)).</summary>
    public static string Write(this BRepTools_ShapeSet set, TopoDS_Shape shape)
    {
        ArgumentNullException.ThrowIfNull(set);
        using var stream = new OCCT_MemoryStream();
        set.Write(shape, stream.OStream());
        return Encoding.Latin1.GetString(stream.ToArray());
    }

    /// <summary>Boolean errors report, truncated to <paramref name="maxBytes"/>.</summary>
    public static string DumpErrorsBounded(this BRepAlgoAPI_Algo algorithm, ulong maxBytes)
    {
        ArgumentNullException.ThrowIfNull(algorithm);
        using var stream = new OCCT_MemoryStream();
        algorithm.DumpErrors(stream.OStream());
        return Bounded(stream, maxBytes);
    }

    public static string DumpWarningsBounded(this BRepAlgoAPI_Algo algorithm, ulong maxBytes)
    {
        ArgumentNullException.ThrowIfNull(algorithm);
        using var stream = new OCCT_MemoryStream();
        algorithm.DumpWarnings(stream.OStream());
        return Bounded(stream, maxBytes);
    }

    private static string Bounded(OCCT_MemoryStream stream, ulong maxBytes)
    {
        byte[] bytes = stream.ToArray();
        int length = (int)Math.Min((ulong)bytes.Length, maxBytes);
        return Encoding.UTF8.GetString(bytes, 0, length);
    }
}

/// <summary>Owned snapshot of map keys with the 1-based Length/Value shape of an NCollection sequence.</summary>
public sealed class OcctKeys<T> : IDisposable where T : class
{
    private readonly List<T> keys;
    internal OcctKeys(List<T> keys) => this.keys = keys;
    public int Length() => keys.Count;
    public T Value(int index) => keys[index - 1];
    public void Dispose() { }
}
