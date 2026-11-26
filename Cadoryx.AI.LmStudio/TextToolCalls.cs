using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.AI.Contracts;

namespace Cadoryx.AI.LmStudio;

/// <summary>
/// Recovers tool calls that a local model wrote as text in its answer instead of LM Studio's
/// structured <c>tool_calls</c>, as Qwen-family models sometimes do:
/// <c>&lt;tool_call&gt;&lt;function=name&gt;&lt;parameter=p&gt;value&lt;/parameter&gt;&lt;/function&gt;&lt;/tool_call&gt;</c>
/// or <c>&lt;tool_call&gt;{"name":...,"arguments":{...}}&lt;/tool_call&gt;</c>.
/// All or nothing: the answer must consist only of complete blocks naming offered tools,
/// otherwise nothing is recovered and the text stays an ordinary answer.
/// </summary>
internal static class TextToolCalls
{
    private const string Open = "<tool_call>";
    private const string Close = "</tool_call>";

    public static bool TryParse(
        string? content,
        IReadOnlyList<AiToolDefinition> tools,
        out IReadOnlyList<AiToolCall> calls)
    {
        calls = [];
        if (string.IsNullOrWhiteSpace(content) || tools.Count == 0)
            return false;

        var text = content.AsSpan().Trim();
        while (text.StartsWith("<think>", StringComparison.Ordinal))
        {
            var end = text.IndexOf("</think>", StringComparison.Ordinal);
            if (end < 0)
                return false;
            text = text[(end + "</think>".Length)..].Trim();
        }

        if (!text.StartsWith(Open, StringComparison.Ordinal))
            return false;

        var result = new List<AiToolCall>();
        while (!text.IsEmpty)
        {
            if (!text.StartsWith(Open, StringComparison.Ordinal))
                return false;
            var end = text.IndexOf(Close, StringComparison.Ordinal);
            if (end < 0)
                return false;
            var inner = text[Open.Length..end].Trim().ToString();
            text = text[(end + Close.Length)..].TrimStart();

            if (!TryParseBlock(inner, tools, out var name, out var arguments))
                return false;
            result.Add(new AiToolCall("text-call-" + (result.Count + 1), name, arguments));
        }

        calls = result;
        return result.Count > 0;
    }

    private static bool TryParseBlock(
        string inner,
        IReadOnlyList<AiToolDefinition> tools,
        out string name,
        out string arguments)
    {
        name = "";
        arguments = "";
        AiToolDefinition? tool;
        if (inner.StartsWith('{'))
        {
            try
            {
                using var document = JsonDocument.Parse(inner);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    root.EnumerateObject().Any(property => property.Name is not ("name" or "arguments")) ||
                    !root.TryGetProperty("name", out var nameElement) ||
                    nameElement.ValueKind != JsonValueKind.String)
                    return false;
                name = nameElement.GetString()!;
                tool = Find(tools, name);
                if (tool is null)
                    return false;
                if (!root.TryGetProperty("arguments", out var argumentsElement) ||
                    argumentsElement.ValueKind == JsonValueKind.Null)
                {
                    arguments = "{}";
                    return true;
                }
                if (argumentsElement.ValueKind == JsonValueKind.String)
                {
                    using var nested = JsonDocument.Parse(argumentsElement.GetString()!);
                    if (nested.RootElement.ValueKind != JsonValueKind.Object)
                        return false;
                    arguments = nested.RootElement.GetRawText();
                    return true;
                }
                if (argumentsElement.ValueKind != JsonValueKind.Object)
                    return false;
                arguments = argumentsElement.GetRawText();
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        const string functionOpen = "<function=";
        const string functionClose = "</function>";
        if (!inner.StartsWith(functionOpen, StringComparison.Ordinal) ||
            !inner.EndsWith(functionClose, StringComparison.Ordinal))
            return false;
        var nameEnd = inner.IndexOf('>', functionOpen.Length);
        if (nameEnd < 0)
            return false;
        name = inner[functionOpen.Length..nameEnd].Trim();
        tool = Find(tools, name);
        if (tool is null)
            return false;

        var body = inner[(nameEnd + 1)..^functionClose.Length].AsSpan().Trim();
        var values = new JsonObject();
        const string parameterOpen = "<parameter=";
        const string parameterClose = "</parameter>";
        while (!body.IsEmpty)
        {
            if (!body.StartsWith(parameterOpen, StringComparison.Ordinal))
                return false;
            var keyEnd = body.IndexOf('>');
            if (keyEnd < 0)
                return false;
            var key = body[parameterOpen.Length..keyEnd].Trim().ToString();
            var rest = body[(keyEnd + 1)..];
            var valueEnd = rest.IndexOf(parameterClose, StringComparison.Ordinal);
            if (key.Length == 0 || valueEnd < 0 || values.ContainsKey(key))
                return false;
            var raw = rest[..valueEnd].Trim("\r\n").ToString();
            if (!TryConvert(tool, key, raw, out var value))
                return false;
            values[key] = value;
            body = rest[(valueEnd + parameterClose.Length)..].Trim();
        }

        arguments = values.ToJsonString();
        return true;
    }

    private static AiToolDefinition? Find(IReadOnlyList<AiToolDefinition> tools, string name) =>
        tools.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.Ordinal));

    // Qwen writes every value as bare text; the tool's own schema says whether it is a string.
    private static bool TryConvert(AiToolDefinition tool, string key, string raw, out JsonNode? value)
    {
        value = null;
        var declared = DeclaredTypes(tool.Parameters, key);
        if (declared.Count == 1 && declared.Contains("string"))
        {
            value = JsonValue.Create(raw);
            return true;
        }

        try
        {
            value = JsonNode.Parse(raw);
            if (declared.Count == 0 || declared.Contains(KindName(value)))
                return true;
        }
        catch (JsonException)
        {
        }

        if (declared.Count == 0 || declared.Contains("string"))
        {
            value = JsonValue.Create(raw);
            return true;
        }
        return false;
    }

    private static HashSet<string> DeclaredTypes(JsonElement schema, string key)
    {
        var types = new HashSet<string>(StringComparer.Ordinal);
        if (schema.ValueKind != JsonValueKind.Object ||
            !schema.TryGetProperty("properties", out var properties) ||
            properties.ValueKind != JsonValueKind.Object ||
            !properties.TryGetProperty(key, out var property) ||
            property.ValueKind != JsonValueKind.Object ||
            !property.TryGetProperty("type", out var type))
            return types;
        if (type.ValueKind == JsonValueKind.String)
            types.Add(type.GetString()!);
        else if (type.ValueKind == JsonValueKind.Array)
            foreach (var item in type.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String)
                    types.Add(item.GetString()!);
        if (types.Contains("number"))
            types.Add("integer");
        return types;
    }

    private static string KindName(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject => "object",
        JsonArray => "array",
        JsonValue scalar when scalar.GetValueKind() == JsonValueKind.String => "string",
        JsonValue scalar when scalar.GetValueKind() is JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValue scalar when scalar.GetValueKind() == JsonValueKind.Number =>
            scalar.ToJsonString().Contains('.') || scalar.ToJsonString().Contains('e') || scalar.ToJsonString().Contains('E')
                ? "number"
                : "integer",
        _ => "unknown"
    };
}
