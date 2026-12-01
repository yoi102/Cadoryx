using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

/// <summary>The text of a <see cref="CadMessage"/> in the language of the interface; a key without a text keeps the English one.</summary>
public static class CadMessageText
{
    public static string Of(CadMessage message)
    {
        if((Strings.ResourceManager.GetString(message.Key,Strings.Culture)??Cadoryx.Lang.Errors.ErrorTexts.Format(message.Key,Strings.Culture)) is not {} format)return message.Text;
        return string.Format(CultureInfo.CurrentCulture,format,message.Arguments.Select(Argument).ToArray());
    }
    /// <summary>The message a refusal carries, translated, or else its own text.</summary>
    public static string Of(Exception error)=>error.Data[CadMessage.DataKey] is CadMessage message?Of(message):error.Message;
    private static object? Argument(object? value)=>value switch
    {
        CadMessage message=>Of(message),
        IEnumerable<CadMessage> list=>string.Join(Strings.CadListSeparator,list.Select(Of)),
        // 3D sketch constraints are named as the weldment editor lists them, not by their English kinds (2026-12-01).
        Sketch3DConstraintKind kind=>WeldmentEditorViewModel.KindLabel(kind),
        Sketch3DConstraint constraint=>WeldmentEditorViewModel.Describe(constraint),
        IEnumerable<Sketch3DConstraint> constraints=>string.Join(Strings.Sketch3DConstraintSeparator,constraints.Select(WeldmentEditorViewModel.Describe)),
        _=>value
    };
}
