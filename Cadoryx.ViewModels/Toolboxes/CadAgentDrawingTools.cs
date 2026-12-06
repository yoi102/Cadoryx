using System.Text.Json;
using Cadoryx.AI.Contracts;
using Cadoryx.CommandLine;
using Cadoryx.Editor;
using static Cadoryx.ViewModels.Toolboxes.CadAgentParameterTools;
using static Cadoryx.ViewModels.Toolboxes.CadAgentJsonShapes;

namespace Cadoryx.ViewModels.Toolboxes;

internal static class CadAgentDrawingTools
{
    private static readonly string[] ContractTypes = ["sheet","view","dimension","datum","control_frame","balloon","hole_table","field","note","template","parts_table","zones"];
    internal static readonly string Schema=JsonSerializer.Serialize(new DrawingToolSchema(type:"object",properties:new DrawingToolProperties(
        action:new ActionFieldSchema(type:"string",description:"Except contract (inspect_sources too): documentId/stateId required.",@enum:new[]{"contract","inspect","inspect_sources","create","edit","reselect","delete","set_parts_table","set_zones","refresh","save_template","apply_template","import_template","detach_coordinates"}),
        type:new TypeFieldSchema(type:"string",@enum:ContractTypes,description:"Required for inspect/create/edit/reselect/delete; contract kind."),
        documentId:new DescribedUuidSchema(type:"string",format:"uuid",description:"REQUIRED except contract: cad_status.documentId."),
        stateId:new DescribedUuidSchema(type:"string",format:"uuid",description:"REQUIRED except contract: cad_status.stateId."),
        sheetId:new FormatSchema(type:"string",format:"uuid"),id:new FormatSchema(type:"string",format:"uuid"),name:new DescribedTextSchema(type:"string",maxLength:64,description:"save_template only; else authorJson."),
        path:new DescribedTextSchema(type:"string",maxLength:8192,description:"Full occurrences.items[].path"),bodyId:new FormatSchema(type:"string",format:"uuid"),revision:new FormatSchema(type:"string",format:"uuid"),
        authorJson:new TextSchema(type:"string",minLength:2,maxLength:65536),offset:new RangeSchema(type:"integer",minimum:0,maximum:100000),limit:new RangeSchema(type:"integer",minimum:1,maximum:50)),
        required:new[]{"action"},additionalProperties:false),CadAgentJson.Plain);
    // Diagnostic only: never fill, remove or substitute caller fields or identities.
    private static string? ArgumentGuide(JsonElement args,string action)
    {
        var allowed=CadDrawingAuthoring.AllowedRequestFields(action,true);
        var seen=new HashSet<string>(StringComparer.Ordinal);var unexpected=new List<string>();
        foreach(var property in args.EnumerateObject())
            if(!allowed.Contains(property.Name,StringComparer.Ordinal)||!seen.Add(property.Name))
            {
                if(unexpected.Count<16)unexpected.Add(property.Name.Length<=80?property.Name:property.Name[..80]+"...");
            }
        var missing=action=="contract"?Array.Empty<string>():new[]{"documentId","stateId"}.Where(name=>
            !args.TryGetProperty(name,out var value)||value.ValueKind!=JsonValueKind.String||
            !Guid.TryParseExact(value.GetString(),"D",out var id)||id==Guid.Empty).ToArray();
        if(missing.Length==0&&unexpected.Count==0)return null;
        var result=new Dictionary<string,object>{["success"]=false,
            ["message"]="Invalid drawing arguments for action="+action+". "+
                (missing.Length==0?"":"Missing or invalid: "+string.Join(", ",missing)+". ")+
                (unexpected.Count==0?"":"Unknown or duplicate: "+string.Join(", ",unexpected)+". ")+
                "contract accepts only action/type; other actions require exact documentId/stateId from cad_status. inspect requires type, documentId and stateId together. Outer name is only save_template; create/edit names belong in authorJson.",
            ["argumentValidation"]="rejected",["action"]=action,
            ["requiredArguments"]=action=="contract"?new[]{"action","type"}:new[]{"action","documentId","stateId"},
            ["missingOrInvalid"]=missing,["unexpectedArguments"]=unexpected,["allowedArguments"]=allowed};
        if(missing.Length>0)
        {
            result["identitySource"]=new EmptyToolRequest(toolName:"cad_status",arguments:new EmptyObject());
            result["identityRole"]="Copy documentId/stateId from the active cad_status response, not an item, body, sheet or source selection. Read current state before explicitly submitting the drawing request again. No identities were supplied or filled in automatically.";
        }
        if(action=="contract")
        {
            // These are existing read-only request shapes, never a repaired or
            // executed caller request. An absent/ambiguous type remains a choice.
            var types=ContractTypes;
            if(!unexpected.Contains("type",StringComparer.Ordinal)&&args.TryGetProperty("type",out var value)&&
                value.ValueKind==JsonValueKind.String&&ContractTypes.Contains(value.GetString(),StringComparer.Ordinal))
                types=[value.GetString()!];
            result["validRequests"]=types.Select(type=>new ContractArguments(action:"contract",type:type)).ToArray();
            result["requestNote"]="Read-only examples. Choose the requested type; contract omits every document, state, owner and source identity. The rejected request was not executed.";
        }
        return JsonSerializer.Serialize(result,CadAgentJson.Plain);
    }
    internal static async Task<string> ExecuteAsync(AiToolCall call,CadDocumentViewModel? document,CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();if(call.ArgumentsJson.Length>131072)throw new ArgumentException("Drawing request exceeds its input budget.");
            using var parsed=JsonDocument.Parse(call.ArgumentsJson);var args=parsed.RootElement;
            var action=RequiredString(args,"action",32);
            if(ArgumentGuide(args,action) is {} guide)return guide;
            DocumentCommandExpectation? expected=action=="contract"?null:new(new(RequiredGuid(args,"documentId")),new(RequiredGuid(args,"stateId")));
            return await CadDrawingAuthoring.ApplyAsync(document,expected,args,true,token);
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException or IOException or UnauthorizedAccessException)
        {return JsonSerializer.Serialize(new MessageReply(success:false,message:e.Message),CadAgentJson.Plain);}
    }
    internal sealed record DrawingToolSchema(string type,DrawingToolProperties properties,string[] required,bool additionalProperties);
    internal sealed record DrawingToolProperties(ActionFieldSchema action,TypeFieldSchema type,DescribedUuidSchema documentId,DescribedUuidSchema stateId,FormatSchema sheetId,FormatSchema id,DescribedTextSchema name,DescribedTextSchema path,FormatSchema bodyId,FormatSchema revision,TextSchema authorJson,RangeSchema offset,RangeSchema limit);
    internal sealed record ActionFieldSchema(string type,string description,string[] @enum);
    internal sealed record TypeFieldSchema(string type,string[] @enum,string description);
    internal sealed record DescribedUuidSchema(string type,string format,string description);
    internal sealed record FormatSchema(string type,string format);
    internal sealed record DescribedTextSchema(string type,int maxLength,string description);
}

internal sealed partial class CadCommandContext
{
    public async Task<CadCommandResult> EditDrawingAsync(string requestJson,CancellationToken cancellationToken=default)
    {
        ValidateInvocation();using var parsed=JsonDocument.Parse(requestJson);
        var receipt=await CadDrawingAuthoring.ApplyAsync(document,expectation,parsed.RootElement,false,cancellationToken);
        using var result=JsonDocument.Parse(receipt);
        return new(result.RootElement.GetProperty("success").GetBoolean(),receipt);
    }
}
