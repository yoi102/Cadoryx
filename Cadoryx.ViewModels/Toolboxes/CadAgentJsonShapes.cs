namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>Shapes of the JSON the agent tools write from more than one class (named records instead of anonymous types, so that source-generated JSON can write them).</summary>
internal static class CadAgentJsonShapes
{
    internal sealed record MessageReply(bool success,string message);
    internal sealed record TextSchema(string type,int minLength,int maxLength);
    internal sealed record ObjectSchema(string type,Dictionary<string, object> properties,string[] required,bool additionalProperties);
    internal sealed record PatternSchema(string type,string pattern);
    internal sealed record RangeSchema(string type,int minimum,int maximum);
    internal sealed record ConstSchema(string @const);
    internal sealed record EnumValuesSchema(string[] @enum);
    internal sealed record TypeOnlySchema(string type);
    internal sealed record EmptyObject();
    internal sealed record EnumSchema(string type,string[] @enum);
    internal sealed record AnyOfSchema(object[] anyOf);
    internal sealed record UuidSchema(string type,string format,int minLength,int maxLength);
    internal sealed record ArraySchema(string type,object items,int minItems,int maxItems);
    internal sealed record InspectArguments(string area,int offset,int limit);
    internal sealed record DrawingSourceItem(string path,string bodyId,string? featureId,string revision,string asset);
    internal sealed record ToolRequest(string toolName,InspectArguments arguments);
    internal sealed record ContractArguments(string action,string type);
    internal sealed record EmptyToolRequest(string toolName,EmptyObject arguments);
    internal sealed record DiagnosticItem(string code,string message,bool IsError);
    internal sealed record OneOfSchema(object[] oneOf);
    internal sealed record ObjectListSchema(string type,Dictionary<string, object> properties,List<string> required,bool additionalProperties);
    internal sealed record DocumentStateProperties(object documentId,object stateId);
    internal sealed record ActionArguments(string action);
    internal sealed record CursorJson(string stateId,string partId,int Position);
    internal sealed record LengthAngleUnits(string length,string angle);
    internal sealed record SketchConstraintReply(bool success,string action,bool changed,string id,string constraintId,Guid revision,string documentId,string stateId);
}
