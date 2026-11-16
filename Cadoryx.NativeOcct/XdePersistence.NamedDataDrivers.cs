using OCCT;

namespace Cadoryx.NativeOcct;

internal static partial class XdePersistence
{
    private const int NamedDataMarker = 0x4F534E44;
    private const string XmlNamedDataMarker = "occtsharp_nameddata_v1";

    private static void BinaryNamedData(PersistenceCallbackState state)
    {
        if (state.IsRetrieval())
        {
            bool result = state.PasteRetrievalBase();
            if (result && state.BinaryLength() - state.BinaryPosition() >= 4)
            {
                int marker = 0;
                using var hex = new TCollection_AsciiString();
                result = state.GetInteger(ref marker) && marker == NamedDataMarker && state.GetAsciiString(hex);
                if (result)
                {
                    using var attribute = state.TargetAttribute();
                    using var data = Handle_TDataStd_NamedData.DownCast(attribute);
                    XdePersistencePayload.Require(!data.IsNull(), "Invalid NamedData retrieval target.");
                    XdePersistencePayload.RestoreNamedData(data, hex.ToCString());
                }
            }
            state.SetRetrievalResult(result);
            return;
        }
        using var source = state.SourceAttribute();
        using var named = Handle_TDataStd_NamedData.DownCast(source);
        XdePersistencePayload.Require(!named.IsNull(), "Invalid NamedData storage source.");
        if (!XdePersistencePayload.NamedDataNeedsExtension(named, false))
        {
            state.PasteStorageBase(source);
            return;
        }
        using var safe = XdePersistencePayload.StockNamedDataCopy(named, false);
        using var safeAttribute = safe.AsTDF_Attribute();
        state.PasteStorageBase(safeAttribute);
        state.PutInteger(NamedDataMarker);
        using var encoded = new TCollection_AsciiString(Convert.ToHexString(XdePersistencePayload.EncodeNamedData(named)));
        state.PutAsciiString(encoded);
    }

    private static void XmlNamedData(PersistenceCallbackState state)
    {
        using var element = state.XmlElement();
        if (state.IsRetrieval())
        {
            string hex = element.HasAttribute(XmlNamedDataMarker) ? element.AttributeText(XmlNamedDataMarker) : string.Empty;
            if (hex.Length == 0)
            {
                state.SetRetrievalResult(state.PasteRetrievalBase());
                return;
            }
            using var target = state.TargetAttribute();
            using var data = Handle_TDataStd_NamedData.DownCast(target);
            XdePersistencePayload.Require(!data.IsNull(), "Invalid NamedData retrieval target.");
            XdePersistencePayload.RestoreNamedData(data, hex);
            state.SetRetrievalResult(true);
            return;
        }
        using var source = state.SourceAttribute();
        using var named = Handle_TDataStd_NamedData.DownCast(source);
        XdePersistencePayload.Require(!named.IsNull(), "Invalid NamedData XML storage source.");
        if (!XdePersistencePayload.NamedDataNeedsExtension(named, true))
        {
            state.PasteStorageBase(source);
            return;
        }
        using var safe = XdePersistencePayload.StockNamedDataCopy(named, true);
        using var safeAttribute = safe.AsTDF_Attribute();
        state.PasteStorageBase(safeAttribute);
        element.SetAttributeText(XmlNamedDataMarker, Convert.ToHexString(XdePersistencePayload.EncodeNamedData(named)));
    }
}
