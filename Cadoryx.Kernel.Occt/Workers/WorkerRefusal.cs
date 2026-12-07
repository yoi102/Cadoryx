using System.Text.Json;
using Cadoryx.Db;

namespace Cadoryx.Kernel.Occt.Workers;

/// <summary>
/// The message of a refusal raised inside a native worker, carried back in its response so that the host can show it in the language of the
/// interface. Arguments travel as JSON values: numbers come back as <see cref="double"/>, enumerations as their names, nested messages as messages,
/// and any other value (a list of constraints, a vector) as its English text, which is what it would have read as anyway.
/// </summary>
internal sealed record WorkerRefusal(string Key,string Text,JsonElement[] Arguments)
{
    /// <summary>The default options, or the generated ones that know every type an argument can be carried as.</summary>
    private static JsonSerializerOptions Json=>KernelOcctJson.Default;
    internal static WorkerRefusal? Of(Exception error)=>error.Data[CadMessage.DataKey] is CadMessage message?Carry(message):null;
    private static WorkerRefusal Carry(CadMessage message)=>new(message.Key,message.Text,[..message.Arguments.Select(argument=>JsonSerializer.SerializeToElement<object?>(argument switch
    {
        CadMessage nested=>Carry(nested),
        IEnumerable<CadMessage> list=>list.Select(Carry).ToArray(),
        Enum value=>value.ToString(),
        null or string or bool or sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal=>argument,
        System.Collections.IEnumerable items=>string.Join("; ",items.Cast<object?>()),
        _=>argument.ToString()
    },Json.TypeInfo<object?>()))]);
    /// <summary>The refusal the host raises for a worker's validation error: with its message when the worker carried one for that very text.</summary>
    internal static CadValidationException Failure(WorkerRefusal? carried,string text)=>
        carried is not null&&carried.Text==text&&carried.Message() is {} message?message.Failure():new CadValidationException(text);
    private CadMessage? Message()
    {
        try{return new(Key,Text,[..Arguments.Select(Value)]);}
        catch(Exception error) when(error is JsonException or InvalidOperationException or FormatException){return null;}
    }
    private static object Value(JsonElement value)=>value.ValueKind switch
    {
        JsonValueKind.Number=>value.GetDouble(),
        JsonValueKind.String=>value.GetString()!,
        JsonValueKind.True=>true,
        JsonValueKind.False=>false,
        JsonValueKind.Object=>value.Deserialize(Json.TypeInfo<WorkerRefusal>())!.Message()??throw new FormatException(),
        JsonValueKind.Array=>value.EnumerateArray().Select(item=>item.Deserialize(Json.TypeInfo<WorkerRefusal>())!.Message()??throw new FormatException()).ToArray(),
        _=>value.ToString()
    };
}
