namespace Cadoryx.Db;

/// <summary>
/// A message for the user from a layer that has no texts of its own: the key of the text in Cadoryx.Lang and its arguments, with the
/// English text that goes to logs, files and the command line. An argument that is a message, or a list of messages, is translated as well.
/// </summary>
public sealed record CadMessage(string Key,string Text,params object[] Arguments)
{
    /// <summary>Where a refusal carries its message (in <see cref="Exception.Data"/>).</summary>
    public const string DataKey="Cad.Message";
    public override string ToString()=>Text;
    /// <summary>A refusal with this message: <see cref="Exception.Message"/> is the English text.</summary>
    public CadValidationException Failure(){var error=new CadValidationException(Text);error.Data[DataKey]=this;return error;}
    public static CadValidationException Failure(string key,string text,params object[] arguments)=>new CadMessage(key,text,arguments).Failure();
    /// <summary>Attaches this message to an exception of another type, which keeps its type (callers may catch it by type) and its English text.</summary>
    public TException On<TException>(TException error) where TException:Exception{error.Data[DataKey]=this;return error;}
}
