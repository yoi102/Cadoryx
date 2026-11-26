using Cadoryx.Db;

namespace Cadoryx.IO;

/// <summary>
/// Refusals of files and exchange with their message: the exception keeps its type (callers catch damaged files as
/// <see cref="InvalidDataException"/> and unknown formats as <see cref="NotSupportedException"/>) and its English text, and carries the
/// "IO." message the window shows in its own language.
/// </summary>
internal static class FileRefusals
{
    /// <summary>The file is damaged or not what it declares.</summary>
    public static InvalidDataException Corrupt(this CadMessage message,Exception? inner=null)=>message.On(new InvalidDataException(message.Text,inner));
    /// <summary>The file, a part of it or the operation needs something this version or this setup does not have.</summary>
    public static NotSupportedException Unsupported(this CadMessage message,Exception? inner=null)=>message.On(new NotSupportedException(message.Text,inner));
    /// <summary>An exception of another type made from the English text.</summary>
    public static TException As<TException>(this CadMessage message,Func<string,TException> create) where TException:Exception=>message.On(create(message.Text));
    /// <summary>A refusal that passes on the text of <paramref name="inner"/> also passes on its message.</summary>
    public static TException Keeping<TException>(this TException error,Exception inner) where TException:Exception
    {
        if(inner.Data[CadMessage.DataKey] is CadMessage message)error.Data[CadMessage.DataKey]=message;
        return error;
    }
    /// <summary>The reason of <paramref name="error"/> as an argument: its message when it has one (translated with the rest), else its text.</summary>
    public static object Reason(Exception error)=>error.Data[CadMessage.DataKey] as CadMessage??(object)error.Message;
}
