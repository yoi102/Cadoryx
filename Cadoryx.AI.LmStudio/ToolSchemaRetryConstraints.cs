using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.Db;
using Cadoryx.AI.Contracts;

namespace Cadoryx.AI.LmStudio;

/// <summary>Present a rejected action's existing shape without repairing or executing its arguments.</summary>
internal static class ToolSchemaRetryConstraints
{
    public static JsonElement Create(AiToolDefinition definition, IReadOnlyList<AiChatMessage> messages)
    {
        var presented = ToolSchemaPresentation.Create(definition.Parameters);
        // Combinator unions have different required sets. Never infer a new
        // action contract from their flattened presentation.
        if (definition.Name != "cad_drawing" || definition.Parameters.ValueKind != JsonValueKind.Object ||
            new[] { "oneOf", "anyOf", "allOf", "$ref" }.Any(name => definition.Parameters.TryGetProperty(name, out _)))
            return presented;
        int start = messages.Count - 1;
        while (start >= 0 && messages[start].Role != AiChatRole.User) start--;
        if (start < 0) return presented;
        for (int index = messages.Count - 1; index > start; index--)
        {
            var message = messages[index];
            if (message.Role != AiChatRole.Tool || message.ToolCallId is not { } callId) continue;
            var calls = messages.Skip(start + 1).Take(index - start - 1)
                .Where(item => item.Role == AiChatRole.Assistant).SelectMany(item => item.ToolCalls ?? [])
                .Where(call => call.Id == callId).ToArray();
            if (!calls.Any(call => call.Name == definition.Name)) continue;
            if (calls.Length != 1) return presented;
            // Only the newest result of this tool in the current user turn can
            // constrain a retry. Success or another error clears older advice.
            try
            {
                using var result = JsonDocument.Parse(message.Content ?? "");
                using var arguments = JsonDocument.Parse(calls[0].ArgumentsJson);
                var narrowed=Narrow(presented, arguments.RootElement, result.RootElement);
                return ToolSchemaAuthorRetryConstraints.Create(narrowed,arguments.RootElement,result.RootElement,messages,start,index);
            }
            catch (JsonException) { return presented; }
        }
        return presented;
    }

    private static JsonElement Narrow(JsonElement schema, JsonElement arguments, JsonElement feedback)
    {
        if (!UniqueObject(arguments) || !UniqueObject(feedback) ||
            !feedback.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.False ||
            !String(feedback, "argumentValidation", out var marker) || marker != "rejected" ||
            !String(arguments, "action", out var action) || !String(feedback, "action", out var rejected) || action != rejected ||
            !UniqueObject(schema) || !schema.TryGetProperty("properties", out var properties) || !UniqueObject(properties) ||
            !properties.TryGetProperty("action", out var actionSchema) || !UniqueObject(actionSchema) ||
            !actionSchema.TryGetProperty("enum", out var actions) || actions.ValueKind != JsonValueKind.Array ||
            !actions.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.String && value.GetString() == action) ||
            !Names(feedback, "allowedArguments", out var allowed) || !Names(feedback, "requiredArguments", out var required) ||
            !allowed.Contains("action") || !required.Contains("action") || !required.IsSubsetOf(allowed) ||
            allowed.Any(name => !properties.TryGetProperty(name, out _)))
            return schema;
        if (schema.TryGetProperty("required", out _) &&
            (!Names(schema, "required", out var originalRequired) || !originalRequired.IsSubsetOf(required))) return schema;
        // Independently establish a structural rejection; arbitrary prose,
        // stale-state values and attached JSON cannot become repair commands.
        bool mismatch = feedback.TryGetProperty("missingOrInvalid", out _) && Names(feedback, "missingOrInvalid", out var missing) &&
            missing.Any(name => allowed.Contains(name) && !arguments.TryGetProperty(name, out _));
        mismatch |= feedback.TryGetProperty("unexpectedArguments", out _) && Names(feedback, "unexpectedArguments", out var unexpected) &&
            unexpected.Any(name => !allowed.Contains(name) && arguments.TryGetProperty(name, out _));
        if (!mismatch) return schema;
        var narrowed = JsonNode.Parse(schema.GetRawText())!.AsObject();
        var fields = narrowed["properties"]!.AsObject();
        foreach (var name in fields.Select(field => field.Key).Where(name => !allowed.Contains(name)).ToArray()) fields.Remove(name);
        fields["action"]!["enum"] = new JsonArray(JsonValue.Create(action));
        narrowed["required"] = new JsonArray(required.Order(StringComparer.Ordinal).Select(name => (JsonNode?)JsonValue.Create(name)).ToArray());
        return JsonSerializer.SerializeToElement(narrowed, LmStudioJson.Nodes.TypeInfo<JsonObject>());
    }

    private static bool UniqueObject(JsonElement value) => value.ValueKind == JsonValueKind.Object &&
        value.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() == value.GetRawPropertyCount();

    private static bool String(JsonElement value, string name, out string text)
    {
        text = "";
        if (!value.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String) return false;
        text = property.GetString()!;
        return text.Length is > 0 and <= 80;
    }

    private static bool Names(JsonElement value, string name, out HashSet<string> names)
    {
        names = new(StringComparer.Ordinal);
        if (!value.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.Array || property.GetArrayLength() > 64) return false;
        foreach (var item in property.EnumerateArray())
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 and <= 80 } text || !names.Add(text)) return false;
        return true;
    }

    private static int GetRawPropertyCount(this JsonElement value) => value.EnumerateObject().Count();
}
