using OCCT;

namespace Cadoryx.NativeOcct;

internal static partial class XdePersistence
{
    private const int EmptyCollectionMarker = 0x4F434431;
    private const string XmlEmptyCollectionMarker = "occtsharp_direct_empty_v1";
    private enum CollectionKind { IntegerArray = 0, RealArray = 1, StringArray = 2, ByteArray = 3, ReferenceList = 9 }

    private static void BinaryEmptyCollection(PersistenceCallbackState state, CollectionKind kind)
    {
        if (state.IsRetrieval())
        {
            bool result = state.PasteRetrievalBase();
            if (result && state.BinaryLength() - state.BinaryPosition() >= 4)
            {
                int marker = 0;
                using var text = new TCollection_AsciiString();
                result = state.GetInteger(ref marker) && marker == EmptyCollectionMarker && state.GetAsciiString(text);
                if (result)
                {
                    using var target = state.TargetAttribute();
                    RestoreEmptyCollection(target, kind, text.ToCString());
                }
            }
            state.SetRetrievalResult(result);
            return;
        }
        using var source = state.SourceAttribute();
        int? lower = EmptyCollectionLower(source, kind);
        if (!lower.HasValue) { state.PasteStorageBase(source); return; }
        using var id = source.ID();
        using var label = source.Label();
        using var safe = MakeEmptyCollection(kind, lower.Value, id, true, label);
        state.PasteStorageBase(safe);
        using var defaultId = DefaultCollectionId(kind);
        if (id.IsSame(defaultId)) state.PutGuid(id);
        state.PutInteger(EmptyCollectionMarker);
        string envelope = XdePersistencePayload.EncodeEmptyCollection((int)kind, lower.Value, id.ShallowDump());
        using var encoded = new TCollection_AsciiString(envelope);
        state.PutAsciiString(encoded);
    }

    private static void XmlEmptyCollection(PersistenceCallbackState state, CollectionKind kind)
    {
        using var element = state.XmlElement();
        if (state.IsRetrieval())
        {
            if (!element.HasAttribute(XmlEmptyCollectionMarker))
            {
                state.SetRetrievalResult(state.PasteRetrievalBase());
                return;
            }
            using var target = state.TargetAttribute();
            RestoreEmptyCollection(target, kind, element.AttributeText(XmlEmptyCollectionMarker));
            state.SetRetrievalResult(true);
            return;
        }
        using var source = state.SourceAttribute();
        int? lower = EmptyCollectionLower(source, kind);
        if (!lower.HasValue) { state.PasteStorageBase(source); return; }
        using var id = source.ID();
        using var label = source.Label();
        using var safe = MakeEmptyCollection(kind, lower.Value, id, true, label);
        state.PasteStorageBase(safe);
        element.SetAttributeText(XmlEmptyCollectionMarker,
            XdePersistencePayload.EncodeEmptyCollection((int)kind, lower.Value, id.ShallowDump()));
    }

    private static Standard_GUID DefaultCollectionId(CollectionKind kind) => kind switch
    {
        CollectionKind.IntegerArray => Handle_TDataStd_IntegerArray.GetID(),
        CollectionKind.RealArray => Handle_TDataStd_RealArray.GetID(),
        CollectionKind.StringArray => Handle_TDataStd_ExtStringArray.GetID(),
        CollectionKind.ByteArray => Handle_TDataStd_ByteArray.GetID(),
        CollectionKind.ReferenceList => Handle_TDataStd_ReferenceList.GetID(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static int? EmptyCollectionLower(Handle_TDF_Attribute source, CollectionKind kind)
    {
        switch (kind)
        {
            case CollectionKind.IntegerArray:
                using (var value = Handle_TDataStd_IntegerArray.DownCast(source))
                {
                    XdePersistencePayload.Require(!value.IsNull(), "Invalid integer-array persistence source.");
                    if (value.Length() != 0) return null;
                    using var array = value.Array();
                    return array.IsNull() ? 0 : array.Lower();
                }
            case CollectionKind.RealArray:
                using (var value = Handle_TDataStd_RealArray.DownCast(source))
                {
                    XdePersistencePayload.Require(!value.IsNull(), "Invalid real-array persistence source.");
                    if (value.Length() != 0) return null;
                    using var array = value.Array();
                    return array.IsNull() ? 0 : array.Lower();
                }
            case CollectionKind.StringArray:
                using (var value = Handle_TDataStd_ExtStringArray.DownCast(source))
                {
                    XdePersistencePayload.Require(!value.IsNull(), "Invalid string-array persistence source.");
                    if (value.Length() != 0) return null;
                    using var array = value.Array();
                    return array.IsNull() ? 0 : array.Lower();
                }
            case CollectionKind.ByteArray:
                using (var value = Handle_TDataStd_ByteArray.DownCast(source))
                {
                    XdePersistencePayload.Require(!value.IsNull(), "Invalid byte-array persistence source.");
                    if (value.Length() != 0) return null;
                    using var array = value.InternalArray();
                    return array.IsNull() ? 0 : array.Lower();
                }
            case CollectionKind.ReferenceList:
                using (var value = Handle_TDataStd_ReferenceList.DownCast(source))
                {
                    XdePersistencePayload.Require(!value.IsNull(), "Invalid reference-list persistence source.");
                    return value.IsEmpty() ? 0 : null;
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static void RestoreEmptyCollection(Handle_TDF_Attribute target, CollectionKind kind, string envelope)
    {
        var value = XdePersistencePayload.DecodeEmptyCollection(envelope, (int)kind);
        using var id = new Standard_GUID(value.Guid);
        using var restored = MakeEmptyCollection(kind, value.LowerBound, id, false, null);
        target.Restore(restored);
        target.SetID(id);
    }

    private static Handle_TDF_Attribute MakeEmptyCollection(CollectionKind kind, int lower, Standard_GUID id,
        bool stockPayload, TDF_Label? sourceLabel)
    {
        switch (kind)
        {
            case CollectionKind.IntegerArray:
                using (var value = Handle_TDataStd_IntegerArray.Create())
                {
                    value.SetID(id);
                    if (stockPayload) value.Init(0, 0);
                    else
                    {
                        using var empty = Handle_NCollection_HArray1_int.Create(lower, lower - 1);
                        value.ChangeArray(empty, false);
                    }
                    return value.AsTDF_Attribute();
                }
            case CollectionKind.RealArray:
                using (var value = Handle_TDataStd_RealArray.Create())
                {
                    value.SetID(id);
                    if (stockPayload) value.Init(0, 0);
                    else
                    {
                        using var empty = Handle_NCollection_HArray1_double.Create(lower, lower - 1);
                        value.ChangeArray(empty, false);
                    }
                    return value.AsTDF_Attribute();
                }
            case CollectionKind.StringArray:
                using (var value = Handle_TDataStd_ExtStringArray.Create())
                {
                    value.SetID(id);
                    if (stockPayload) value.Init(0, 0);
                    else
                    {
                        using var empty = Handle_NCollection_HArray1_TCollection_ExtendedString.Create(lower, lower - 1);
                        value.ChangeArray(empty, false);
                    }
                    return value.AsTDF_Attribute();
                }
            case CollectionKind.ByteArray:
                using (var value = Handle_TDataStd_ByteArray.Create())
                {
                    value.SetID(id);
                    if (stockPayload) value.Init(0, 0);
                    else
                    {
                        using var empty = Handle_NCollection_HArray1_unsigned_char.Create(lower, lower - 1);
                        value.ChangeArray(empty, false);
                    }
                    return value.AsTDF_Attribute();
                }
            case CollectionKind.ReferenceList:
                XdePersistencePayload.Require(stockPayload || lower == 0, "Invalid reference-list lower bound.");
                using (var value = Handle_TDataStd_ReferenceList.Create())
                {
                    value.SetID(id);
                    if (stockPayload)
                    {
                        XdePersistencePayload.Require(sourceLabel is not null && !sourceLabel.IsNull(), "Missing reference-list owner.");
                        value.Append(sourceLabel!);
                    }
                    return value.AsTDF_Attribute();
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }
}
