using Cadoryx.Db;

namespace Cadoryx.Commands;

/// <summary>Pieces of "Commands." messages that are built from other refusals.</summary>
public static class CommandMessages
{
    /// <summary>What a caught refusal says, as an argument of another message: its own message when it carries one, or else its English text.</summary>
    public static object Reason(Exception error)=>error.Data[CadMessage.DataKey] as CadMessage??(object)error.Message;

    /// <summary>
    /// The messages one after another with <paramref name="separator"/> between them (a line break or a space), as one message: its
    /// English text is the texts joined that way, and each part is translated on its own.
    /// </summary>
    public static CadMessage Join(IEnumerable<CadMessage> messages,string separator)
    {
        CadMessage? joined=null;
        foreach(var message in messages)joined=joined is null?message:new CadMessage("Commands.JoinedParts",joined.Text+separator+message.Text,joined,message,separator);
        return joined??throw new ArgumentException("No messages to join.",nameof(messages));
    }
}
