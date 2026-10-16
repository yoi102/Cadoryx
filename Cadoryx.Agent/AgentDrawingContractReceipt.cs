using System.Text.Json;
using Cadoryx.AI.Contracts;

namespace Cadoryx.Agent;

internal static class AgentDrawingContractReceipt
{
    // The author schema and its separate submission envelope form one read-only
    // receipt. A character prefix can cut a $ref or drop the submit action. Keep
    // the exact receipt; the normal history budget may omit the whole exchange
    // with its existing warning when it cannot fit. The context budget is unchanged.
    internal static bool IsCompleteAuthorContract(string content, AiToolCall? call)
    {
        if (call?.Name != "cad_drawing" || content.Length > 1048576) return false;
        try
        {
            using var arguments = JsonDocument.Parse(call.ArgumentsJson);
            var input = arguments.RootElement;
            if (!UniqueObject(input) || input.GetRawPropertyCount() != 2 ||
                !input.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String || action.GetString() != "contract" ||
                !input.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) return false;
            using var receipt = JsonDocument.Parse(content);
            var result = receipt.RootElement;
            return UniqueObject(result) && result.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True &&
                result.TryGetProperty("type", out var actualType) && actualType.ValueKind == JsonValueKind.String && actualType.GetString() == type.GetString() &&
                result.TryGetProperty("authorSchema", out var schema) && schema.ValueKind == JsonValueKind.Object &&
                result.TryGetProperty("$defs", out var definitions) && definitions.ValueKind == JsonValueKind.Object &&
                result.TryGetProperty("submission", out var submission) && submission.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) { return false; }
    }

    private static bool UniqueObject(JsonElement value) => value.ValueKind == JsonValueKind.Object &&
        value.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() == value.GetRawPropertyCount();

    private static int GetRawPropertyCount(this JsonElement value) => value.EnumerateObject().Count();
}
