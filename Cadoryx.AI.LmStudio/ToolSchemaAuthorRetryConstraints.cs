using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.Db;
using Cadoryx.AI.Contracts;

namespace Cadoryx.AI.LmStudio;

/// <summary>Locate missing author fields using an actual paired contract; never manufacture author values.</summary>
internal static class ToolSchemaAuthorRetryConstraints
{
    internal static JsonElement Create(JsonElement schema,JsonElement arguments,JsonElement feedback,
        IReadOnlyList<AiChatMessage> messages,int userIndex,int resultIndex)
    {
        if(!Object(arguments)||!Object(feedback)||!Object(schema)||
            !feedback.TryGetProperty("success",out var success)||success.ValueKind!=JsonValueKind.False||
            !Text(feedback,"authorValidation",out var validation)||validation!="rejected"||
            !Text(feedback,"authorArgument",out var argument)||argument!="authorJson"||
            !Text(arguments,"action",out var action)||action is not ("create" or "edit" or "reselect")||
            !Text(feedback,"action",out var rejectedAction)||action!=rejectedAction||
            !Text(arguments,"type",out var type)||!Text(feedback,"type",out var rejectedType)||type!=rejectedType||
            !feedback.TryGetProperty("authorObjectPath",out var pointerValue)||pointerValue.ValueKind!=JsonValueKind.String||
            pointerValue.GetString() is not {Length:<=512} pointer||
            !Names(feedback,"missingAuthorFields",out var missing)||missing.Count==0||
            !arguments.TryGetProperty(argument,out var raw)||raw.ValueKind!=JsonValueKind.String||raw.GetString() is not {Length:>=2 and <=65536} author||
            !schema.TryGetProperty("properties",out var properties)||!Object(properties)||
            !properties.TryGetProperty("action",out var actionSchema)||!HasEnum(actionSchema,action)||!HasEnum(actionSchema,"contract")||
            !properties.TryGetProperty("type",out var typeSchema)||!HasEnum(typeSchema,type)||
            !properties.TryGetProperty(argument,out var authorSchema)||!Object(authorSchema)||
            !Text(authorSchema,"type",out var representation)||representation!="string")return schema;
        var contract=Contract(messages,userIndex,resultIndex,type);
        if(contract is not {} actualContract)return schema;
        try
        {
            using var parsed=JsonDocument.Parse(author);
            if(!actualContract.TryGetProperty("authorSchema",out var objectSchema)||
                !actualContract.TryGetProperty("$defs",out var definitions)||!Object(definitions)||
                !FindObject(parsed.RootElement,objectSchema,definitions,pointer,out var value,out var declared)||
                !Names(declared,"required",out var required)||!missing.IsSubsetOf(required)||
                !declared.TryGetProperty("properties",out var fields)||!Object(fields)||
                missing.Any(name=>value.TryGetProperty(name,out _)||!fields.TryGetProperty(name,out _)))return schema;

            var detail=string.Join("; ",missing.Order(StringComparer.Ordinal).Select(name=>
            {
                var field=fields.GetProperty(name);
                return Resolve(field,definitions,out field)&&Names(field,"enum",out var choices)
                    ?name+" (allowed: "+string.Join(", ",choices.Order(StringComparer.Ordinal))+")":name;
            }));
            var narrowed=JsonNode.Parse(schema.GetRawText())!.AsObject();var presented=narrowed["properties"]!.AsObject();
            // Both choices already exist. The type is the caller's explicit,
            // contract-verified choice, never one inferred from model geometry.
            presented["action"]!["enum"]=new JsonArray("contract",action);
            presented["type"]!["enum"]=new JsonArray(type);
            presented[argument]!["description"]="JSON STRING, not outer request fields. Its object at JSON Pointer '"+pointer+
                "' is missing required fields: "+detail+". Put these fields INSIDE authorJson. Read cad_drawing contract type="+type+
                " for the complete author schema, then explicitly resubmit. No author values or identities were repaired.";
            return JsonSerializer.SerializeToElement(narrowed, LmStudioJson.Nodes.TypeInfo<JsonObject>());
        }
        catch(JsonException){return schema;}
    }

    private static JsonElement? Contract(IReadOnlyList<AiChatMessage> messages,int userIndex,int resultIndex,string type)
    {
        for(int index=resultIndex-1;index>userIndex;index--)
        {
            var message=messages[index];if(message.Role!=AiChatRole.Tool||message.ToolCallId is not {} id)continue;
            var calls=messages.Skip(userIndex+1).Take(index-userIndex-1).Where(m=>m.Role==AiChatRole.Assistant)
                .SelectMany(m=>m.ToolCalls??[]).Where(c=>c.Id==id).ToArray();
            if(!calls.Any(c=>c.Name=="cad_drawing"))continue;
            if(calls.Length!=1)return null;
            try
            {
                using var args=JsonDocument.Parse(calls[0].ArgumentsJson);
                if(!Object(args.RootElement)||!Text(args.RootElement,"action",out var action)||action!="contract"||
                    !Text(args.RootElement,"type",out var requested)||requested!=type)continue;
                if(args.RootElement.EnumerateObject().Count()!=2)return null;
                using var result=JsonDocument.Parse(message.Content??"");var value=result.RootElement;
                if(!Object(value)||!value.TryGetProperty("success",out var success)||success.ValueKind!=JsonValueKind.True||
                    !Text(value,"type",out var returned)||returned!=type)return null;
                return value.Clone();
            }
            catch(JsonException){return null;}
        }
        return null;
    }

    private static bool FindObject(JsonElement value,JsonElement schema,JsonElement definitions,string pointer,
        out JsonElement found,out JsonElement declared)
    {
        found=default;declared=default;
        if(pointer.Length>0&&!pointer.StartsWith('/'))return false;
        var segments=pointer.Length==0?Array.Empty<string>():pointer[1..].Split('/');if(segments.Length>24)return false;
        foreach(var segment in segments)
        {
            if(!Resolve(schema,definitions,out schema))return false;
            if(value.ValueKind==JsonValueKind.Array)
            {
                if(!int.TryParse(segment,NumberStyles.None,CultureInfo.InvariantCulture,out int index)||
                    index.ToString(CultureInfo.InvariantCulture)!=segment||index<0||index>=value.GetArrayLength()||
                    !schema.TryGetProperty("items",out schema))return false;
                value=value[index];
            }
            else
            {
                // Authored CLR properties are identifiers. This also prevents
                // arbitrary pointer/prose from becoming a tool description.
                if(!Identifier(segment)||!Object(value)||!value.TryGetProperty(segment,out value)||
                    !schema.TryGetProperty("properties",out var fields)||!Object(fields)||
                    !fields.TryGetProperty(segment,out schema))return false;
            }
        }
        if(!Object(value)||!Resolve(schema,definitions,out schema)||!Object(schema))return false;
        found=value;declared=schema;return true;
    }
    private static bool Resolve(JsonElement schema,JsonElement definitions,out JsonElement resolved)
    {
        resolved=default;var seen=new HashSet<string>(StringComparer.Ordinal);
        while(Object(schema)&&schema.TryGetProperty("$ref",out var reference))
        {
            if(schema.EnumerateObject().Count()!=1||reference.ValueKind!=JsonValueKind.String||
                reference.GetString() is not {} name||!name.StartsWith("#/$defs/",StringComparison.Ordinal)||
                !Identifier(name[8..])||!seen.Add(name)||seen.Count>24||!definitions.TryGetProperty(name[8..],out schema))return false;
        }
        if(!Object(schema)||new[]{"oneOf","anyOf","allOf"}.Any(name=>schema.TryGetProperty(name,out _)))return false;
        resolved=schema;return true;
    }
    private static bool HasEnum(JsonElement value,string text)=>Object(value)&&value.TryGetProperty("enum",out var items)&&
        items.ValueKind==JsonValueKind.Array&&items.EnumerateArray().Any(item=>item.ValueKind==JsonValueKind.String&&item.GetString()==text);
    private static bool Object(JsonElement value)=>value.ValueKind==JsonValueKind.Object&&
        value.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()==value.EnumerateObject().Count();
    private static bool Identifier(string value)=>value.Length is >0 and <=80&&(char.IsAsciiLetter(value[0])||value[0]=='_')&&
        value.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');
    private static bool Text(JsonElement value,string name,out string text)
    {
        text="";if(!Object(value)||!value.TryGetProperty(name,out var item)||item.ValueKind!=JsonValueKind.String||
            item.GetString() is not {Length:>0 and <=80} found)return false;text=found;return true;
    }
    private static bool Names(JsonElement value,string name,out HashSet<string> names)
    {
        names=new(StringComparer.Ordinal);if(!Object(value)||!value.TryGetProperty(name,out var items)||items.ValueKind!=JsonValueKind.Array||items.GetArrayLength()>64)return false;
        foreach(var item in items.EnumerateArray())
            if(item.ValueKind!=JsonValueKind.String||item.GetString() is not {} text||!Identifier(text)||!names.Add(text))return false;
        return true;
    }
}
