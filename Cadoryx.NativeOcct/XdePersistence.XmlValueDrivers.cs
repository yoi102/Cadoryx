using System.Globalization;
using OCCT;

namespace Cadoryx.NativeOcct;

internal static partial class XdePersistence
{
    private const string XmlCommentMarker = "occtsharp_note_v1";
    private const string XmlBinaryNoteMarker = "occtsharp_binary_note_v1";
    private const string XmlColorMarker = "occtsharp_rgba_v1";

    private static void XmlNoteComment(PersistenceCallbackState state)
    {
        using var element = state.XmlElement();
        if (state.IsRetrieval())
        {
            var value = element.HasAttribute(XmlCommentMarker)
                ? XdePersistencePayload.DecodeNoteComment(element.AttributeText(XmlCommentMarker))
                : (ReadLegacyCommentField(element, "user_name"), ReadLegacyCommentField(element, "time_stamp"),
                    ReadLegacyCommentField(element, "comment"));
            using var target = state.TargetAttribute();
            using var note = Handle_XCAFDoc_NoteComment.DownCast(target);
            XdePersistencePayload.Require(!note.IsNull(), "Invalid comment retrieval target.");
            using var user = TCollection_ExtendedString.FromUtf8(value.Item1);
            using var time = TCollection_ExtendedString.FromUtf8(value.Item2);
            using var comment = TCollection_ExtendedString.FromUtf8(value.Item3);
            using var noteBase = note.AsXCAFDoc_Note();
            noteBase.Set(user, time);
            note.Set(comment);
            state.SetRetrievalResult(true);
            return;
        }
        using var source = state.SourceAttribute();
        using var valueNote = Handle_XCAFDoc_NoteComment.DownCast(source);
        XdePersistencePayload.Require(!valueNote.IsNull(), "Invalid comment storage source.");
        using var nativeUser = valueNote.UserName();
        using var nativeTime = valueNote.TimeStamp();
        using var nativeComment = valueNote.Comment();
        string userText = nativeUser.ToUtf8(), timeText = nativeTime.ToUtf8(), commentText = nativeComment.ToUtf8();
        element.SetAttributeText("user_name", userText);
        element.SetAttributeText("time_stamp", timeText);
        element.SetAttributeText("comment", commentText);
        element.SetAttributeText(XmlCommentMarker, XdePersistencePayload.EncodeNoteComment(userText, timeText, commentText));
    }

    private static string ReadLegacyCommentField(PersistenceXmlNode element, string name)
    {
        XdePersistencePayload.Require(element.HasAttribute(name), "Missing XML note field.");
        int number = 0;
        string value = element.AttributeInteger(name, ref number)
            ? number.ToString(CultureInfo.InvariantCulture) : element.AttributeText(name);
        XdePersistencePayload.RequireTextSize(value);
        return value;
    }

    private static void XmlBinaryNote(PersistenceCallbackState state)
    {
        using var element = state.XmlElement();
        if (state.IsRetrieval())
        {
            if (!element.HasAttribute(XmlBinaryNoteMarker))
            {
                state.SetRetrievalResult(state.PasteRetrievalBase());
                return;
            }
            var value = XdePersistencePayload.DecodeBinaryNote(element.AttributeText(XmlBinaryNoteMarker));
            using var target = state.TargetAttribute();
            using var note = Handle_XCAFDoc_NoteBinData.DownCast(target);
            XdePersistencePayload.Require(!note.IsNull(), "Invalid binary note XML target.");
            using var user = TCollection_ExtendedString.FromUtf8(value.User);
            using var time = TCollection_ExtendedString.FromUtf8(value.Time);
            using var title = TCollection_ExtendedString.FromUtf8(value.Title);
            using var mime = new TCollection_AsciiString(value.MimeType);
            using var bytes = value.Data.Length == 0 ? new Handle_NCollection_HArray1_unsigned_char()
                : Handle_NCollection_HArray1_unsigned_char.Create(1, value.Data.Length);
            for (int index = 0; index < value.Data.Length; index++) bytes.SetValue(index + 1, value.Data[index]);
            using var noteBase = note.AsXCAFDoc_Note();
            noteBase.Set(user, time);
            note.Set(title, mime, bytes);
            state.SetRetrievalResult(true);
            return;
        }
        using var source = state.SourceAttribute();
        using var binaryNote = Handle_XCAFDoc_NoteBinData.DownCast(source);
        XdePersistencePayload.Require(!binaryNote.IsNull(), "Invalid binary note XML source.");
        int count = binaryNote.Size();
        using var data = binaryNote.Data();
        XdePersistencePayload.Require(count is >= 0 and <= 4 * 1024 * 1024 &&
            (data.IsNull() ? count == 0 : data.Length() == count), "Invalid binary note XML source size.");
        var copied = new byte[count];
        if (!data.IsNull())
            for (int index = 0; index < copied.Length; index++) copied[index] = data.Value(data.Lower() + index);
        using var nativeUser = binaryNote.UserName();
        using var nativeTime = binaryNote.TimeStamp();
        using var nativeTitle = binaryNote.Title();
        using var nativeMime = binaryNote.MIMEtype();
        var envelope = new XdePersistencePayload.BinaryNote(nativeUser.ToUtf8(), nativeTime.ToUtf8(),
            nativeTitle.ToUtf8(), nativeMime.ToCString(), copied);
        using var legacyUser = new TCollection_AsciiString(nativeUser);
        using var legacyTime = new TCollection_AsciiString(nativeTime);
        using var legacyTitle = new TCollection_AsciiString(nativeTitle);
        element.SetAttributeText("user_name", legacyUser.ToCString());
        element.SetAttributeText("time_stamp", legacyTime.ToCString());
        element.SetAttributeText("title", legacyTitle.ToCString());
        element.SetAttributeText("mime_type", nativeMime.ToCString());
        element.SetAttributeInteger("size", count);
        element.SetAttributeText(XmlBinaryNoteMarker, XdePersistencePayload.EncodeBinaryNote(envelope));
        element.SetStringValue(Convert.ToHexString(copied));
    }

    private static void XmlColor(PersistenceCallbackState state)
    {
        using var element = state.XmlElement();
        if (state.IsRetrieval())
        {
            if (!element.HasAttribute(XmlColorMarker))
            {
                state.SetRetrievalResult(state.PasteRetrievalBase());
                return;
            }
            XdeColor value = XdePersistencePayload.DecodeRgba(element.AttributeText(XmlColorMarker));
            using var target = state.TargetAttribute();
            using var color = Handle_XCAFDoc_Color.DownCast(target);
            XdePersistencePayload.Require(!color.IsNull(), "Invalid exact XML color target.");
            using var rgba = new Quantity_ColorRGBA((float)value.Red, (float)value.Green, (float)value.Blue, (float)value.Alpha);
            color.Set(rgba);
            state.SetRetrievalResult(true);
            return;
        }
        using var source = state.SourceAttribute();
        state.PasteStorageBase(source);
        using var attribute = Handle_XCAFDoc_Color.DownCast(source);
        XdePersistencePayload.Require(!attribute.IsNull(), "Invalid exact XML color source.");
        using var native = attribute.GetColorRGBA();
        using var rgb = native.GetRGB();
        var valueColor = new XdeColor(rgb.Red(), rgb.Green(), rgb.Blue(), native.Alpha());
        element.SetAttributeText(XmlColorMarker, XdePersistencePayload.EncodeRgba(valueColor));
    }
}
