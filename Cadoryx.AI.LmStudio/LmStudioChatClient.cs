using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Cadoryx.AI.Contracts;
using Cadoryx.Db;

namespace Cadoryx.AI.LmStudio;

public sealed class LmStudioChatClient(HttpClient httpClient) : IAiChatClient
{
    private const int MaxCompletionResponseBytes = 16 * 1024 * 1024;
    private const int MaxMetadataResponseBytes = 2 * 1024 * 1024;
    private const int MaxErrorResponseBytes = 256 * 1024;
    private static readonly TimeSpan DiscoveryTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Creates an <see cref="HttpClient"/> that blocks redirects and re-validates resolved IP addresses at TCP connect time
    /// so a local-network hostname cannot be DNS-rebound to a public IP between URL validation and socket connection.
    /// </summary>
    public static HttpClient CreateHttpClient(Func<string, CancellationToken, Task<IPAddress[]>>? resolveHostAsync = null)
    {
        var resolver = resolveHostAsync ?? Dns.GetHostAddressesAsync;
        return new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectCallback = async (context, cancellationToken) =>
            {
                var scheme = context.InitialRequestMessage.RequestUri?.Scheme;
                var isPlainHttp = string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase);
                var host = context.DnsEndPoint.Host;
                IPAddress[] addresses = IPAddress.TryParse(host, out var literal)
                    ? [literal]
                    : await resolver(host, cancellationToken).ConfigureAwait(false);
                if (isPlainHttp && (addresses.Length == 0 || !addresses.All(IsLocalNetworkAddress)))
                {
                    var text = $"Plain HTTP is only allowed for LM Studio on this computer or the local network; {host} is not a local network address. Use HTTPS for other servers.";
                    throw new CadMessage("Ui.LmStudioCleartextPublic", text, host).On(new HttpRequestException(text));
                }
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
    }
    internal static JsonSerializerOptions SerializerOptions { get; } = CadJsonMetadata.UseReflection
        ? CadJsonMetadata.Reflection(new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        })
        : LmStudioChatJsonContext.Default.Options;

    public async Task<IReadOnlyList<string>> GetModelsAsync(
        string endpoint,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DiscoveryTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, await BuildEndpointAsync(endpoint, "models", timeout.Token).ConfigureAwait(false));
        using var response = await SendGuardedAsync(request, timeout.Token).ConfigureAwait(false);
        await EnsureSuccessAsync(response, timeout.Token).ConfigureAwait(false);

        using var document = await ReadBoundedJsonAsync(response, MaxMetadataResponseBytes, timeout.Token).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return [];

        return data.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<AiChatCompletion> CompleteAsync(
        AiChatRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Model))
            throw new CadMessage("Ui.SelectLmStudioModel","Select an LM Studio model before sending a message.").On(new InvalidOperationException("Select an LM Studio model before sending a message."));

        var directRecovery = request.PreferDirectResponseForRecovery && request.Tools.Count > 0 &&
            await SupportsDisabledReasoningAsync(request.Endpoint, request.Model, cancellationToken).ConfigureAwait(false);
        var payload = new ChatCompletionRequestPayload(
            request.Model,
            LeadingSystemMessage(request.Messages).Select(CreateMessagePayload).ToArray(),
            request.Tools.Count == 0
                ? null
                : request.Tools.Select(tool => CreateToolPayload(tool, request.Messages)).ToArray(),
            request.Tools.Count == 0 ? null : request.FinalResponseOnly ? "none" : "auto",
            Math.Clamp(request.Temperature, 0, 2),
            Math.Clamp(request.MaxOutputTokens, 1, 32768),
            Stream: false,
            ReasoningEffort: directRecovery ? "none" : null);

        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, await BuildEndpointAsync(request.Endpoint, "chat/completions", cancellationToken).ConfigureAwait(false))
        {
            // The body's metadata from these options (the generated contract where only generated metadata may be used), the same that
            // PostAsJsonAsync with the options would resolve, so no reflection-based default options are involved.
            Content = JsonContent.Create(payload, SerializerOptions.TypeInfo<ChatCompletionRequestPayload>())
        };
        using var response = await SendGuardedAsync(requestMessage, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        using var document = await ReadBoundedJsonAsync(response, MaxCompletionResponseBytes, cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (!root.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0 ||
            choices[0].ValueKind != JsonValueKind.Object ||
            !choices[0].TryGetProperty("message", out var message) ||
            message.ValueKind != JsonValueKind.Object)
        {
            throw new CadMessage("Ui.LmStudioNoAssistantMessage","LM Studio returned a response without an assistant message.").On(new InvalidOperationException("LM Studio returned a response without an assistant message."));
        }

        // A token-limited response can contain an apparently complete first call
        // followed by a truncated second call. Never dispatch a partial batch.
        if (choices[0].TryGetProperty("finish_reason", out var finish) &&
            finish.ValueKind == JsonValueKind.String && finish.GetString() == "length")
        {
            const string truncated = "LM Studio reached a token limit before completing the response. " +
                "No tool calls from this incomplete response were accepted.";
            throw new CadMessage("Ui.LmStudioTokenLimit", truncated).On(new AiResponseTruncatedException(
                truncated,
                ReasoningDominatedBudget(root, request.MaxOutputTokens)));
        }

        var content = message.TryGetProperty("content", out var contentElement) &&
                      contentElement.ValueKind == JsonValueKind.String
            ? contentElement.GetString()
            : null;
        var toolCalls = ParseToolCalls(message);
        if (toolCalls.Count == 0 && TextToolCalls.TryParse(content, request.Tools, out var writtenCalls))
        {
            toolCalls = writtenCalls;
            content = null;
        }
        if (request.FinalResponseOnly && toolCalls.Count > 0)
            throw new CadMessage("Ui.LmStudioToolsInFinalRound","LM Studio requested tools in a final response-only round. No tool calls were accepted.").On(new InvalidOperationException("LM Studio requested tools in a final response-only round. No tool calls were accepted."));
        if (finish.ValueKind == JsonValueKind.String && finish.GetString() == "tool_calls" && toolCalls.Count == 0)
            throw InvalidToolCalls();
        var model = root.TryGetProperty("model", out var modelElement) && modelElement.ValueKind == JsonValueKind.String
            ? modelElement.GetString()
            : null;
        return new AiChatCompletion(content, toolCalls, model);
    }

    /// <summary>
    /// Many local chat templates (Qwen among them) reject a system message anywhere but first:
    /// "System message must be at the beginning." Later system notes, such as the context-compaction
    /// marker, are appended to the leading system message instead; their text is unchanged.
    /// </summary>
    internal static IReadOnlyList<AiChatMessage> LeadingSystemMessage(IReadOnlyList<AiChatMessage> messages)
    {
        var later = messages.Skip(1).Where(message => message.Role == AiChatRole.System).ToList();
        if (later.Count == 0)
            return messages;
        var notes = later.Select(message => message.Content).Where(content => !string.IsNullOrWhiteSpace(content));
        var result = new List<AiChatMessage>(messages.Count);
        if (messages[0].Role == AiChatRole.System)
            result.Add(AiChatMessage.System(string.Join("\n\n", new[] { messages[0].Content }.Concat(notes))));
        else
        {
            result.Add(AiChatMessage.System(string.Join("\n\n", notes)));
            result.Add(messages[0]);
        }
        result.AddRange(messages.Skip(1).Where(message => message.Role != AiChatRole.System));
        return result;
    }

    private static ChatMessagePayload CreateMessagePayload(AiChatMessage message)
    {
        return new ChatMessagePayload(
            Role: message.Role switch
            {
                AiChatRole.System => "system",
                AiChatRole.User => "user",
                AiChatRole.Assistant => "assistant",
                AiChatRole.Tool => "tool",
                _ => throw new ArgumentOutOfRangeException(nameof(message))
            },
            Content: message.ContentParts is { Count: > 0 } contentParts
                ? contentParts.Select(CreateContentPartPayload).ToArray()
                : message.Content,
            ToolCalls: message.ToolCalls?.Select(call => new ToolCallPayload(
                call.Id,
                "function",
                new ToolCallFunctionPayload(call.Name, call.ArgumentsJson))).ToArray(),
            ToolCallId: message.ToolCallId);
    }

    private static MessageContentPartPayload CreateContentPartPayload(AiChatContentPart part) =>
        part.Type switch
        {
            AiChatContentPartType.Text => new MessageContentPartPayload(
                "text",
                part.Text,
                null),
            AiChatContentPartType.Image => new MessageContentPartPayload(
                "image_url",
                null,
                new ImageUrlPayload(part.DataUrl ?? throw new ArgumentException("Image content requires a data URL."))),
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        };

    private static ToolDefinitionPayload CreateToolPayload(AiToolDefinition definition, IReadOnlyList<AiChatMessage> messages) =>
        new("function", new ToolFunctionPayload(
            definition.Name,
            definition.Description,
            ToolSchemaRetryConstraints.Create(definition, messages)));

    private static IReadOnlyList<AiToolCall> ParseToolCalls(JsonElement message)
    {
        if (!message.TryGetProperty("tool_calls", out var calls) || calls.ValueKind == JsonValueKind.Null)
            return [];
        if (calls.ValueKind != JsonValueKind.Array)
            throw InvalidToolCalls();

        var result = new List<AiToolCall>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var call in calls.EnumerateArray())
        {
            if (call.ValueKind != JsonValueKind.Object ||
                !call.TryGetProperty("function", out var function) || function.ValueKind != JsonValueKind.Object ||
                HasDuplicateProperties(call) || HasDuplicateProperties(function) ||
                (call.TryGetProperty("type", out var type) && (type.ValueKind != JsonValueKind.String || type.GetString() != "function")))
                throw InvalidToolCalls();

            var id = call.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.String
                ? idElement.GetString()
                : null;
            var name = function.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
                ? nameElement.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || !ids.Add(id))
                throw InvalidToolCalls();
            string arguments = "{}";
            if (function.TryGetProperty("arguments", out var argumentsElement) && argumentsElement.ValueKind != JsonValueKind.Null)
            {
                if (argumentsElement.ValueKind != JsonValueKind.String) throw InvalidToolCalls();
                arguments = argumentsElement.GetString()!;
            }
            try
            {
                using var parsedArguments = JsonDocument.Parse(arguments);
                if (parsedArguments.RootElement.ValueKind != JsonValueKind.Object) throw InvalidToolCalls();
            }
            catch (JsonException) { throw InvalidToolCalls(); }
            result.Add(new AiToolCall(id, name, arguments));
        }

        return result;
    }

    private static InvalidOperationException InvalidToolCalls() => new(
        "LM Studio returned an incomplete or invalid tool-call batch. No calls from this response were accepted.");

    private static bool HasDuplicateProperties(JsonElement value)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().Any(property => !names.Add(property.Name));
    }

    private static bool ReasoningDominatedBudget(JsonElement root, int maximumOutputTokens) =>
        root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
        usage.TryGetProperty("completion_tokens", out var completed) && completed.ValueKind == JsonValueKind.Number && completed.TryGetInt32(out var count) &&
        count >= Math.Clamp(maximumOutputTokens, 1, 32768) &&
        usage.TryGetProperty("completion_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object &&
        details.TryGetProperty("reasoning_tokens", out var reasoning) && reasoning.ValueKind == JsonValueKind.Number && reasoning.TryGetInt32(out var tokens) &&
        tokens > 0 && tokens <= count && tokens >= count / 2d;

    private async Task<bool> SupportsDisabledReasoningAsync(string endpoint, string model, CancellationToken cancellationToken)
    {
        var normalized = endpoint.Trim().TrimEnd('/');
        // Native metadata shares the configured endpoint prefix; do not guess
        // another server or issue a completion with an unsupported setting.
        if (!normalized.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DiscoveryTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, await BuildEndpointAsync(normalized[..^3], "api/v1/models", timeout.Token).ConfigureAwait(false));
            using var response = await SendGuardedAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            using var document = await ReadBoundedJsonAsync(response, MaxMetadataResponseBytes, timeout.Token).ConfigureAwait(false);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return false;
            var matches = models.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("loaded_instances", out var instances) && instances.ValueKind == JsonValueKind.Array &&
                instances.EnumerateArray().Any(instance => instance.ValueKind == JsonValueKind.Object &&
                    instance.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() == model)).ToArray();
            return matches.Length == 1 && matches[0].TryGetProperty("capabilities", out var capabilities) && capabilities.ValueKind == JsonValueKind.Object &&
                capabilities.TryGetProperty("reasoning", out var reasoning) && reasoning.ValueKind == JsonValueKind.Object &&
                reasoning.TryGetProperty("allowed_options", out var options) && options.ValueKind == JsonValueKind.Array &&
                options.EnumerateArray().Any(option => option.ValueKind == JsonValueKind.String && option.GetString() == "off");
        }
        catch (HttpRequestException) { return false; }
        catch (InvalidDataException) { return false; }
        catch (JsonException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }

    private async Task<HttpResponseMessage> SendGuardedAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.Data[CadMessage.DataKey] is null && ex.InnerException is HttpRequestException inner && inner.Data[CadMessage.DataKey] is CadMessage)
        {
            throw inner;
        }
    }

    /// <summary>Resolves a host name for the plain-HTTP check (replaced in tests so no real lookup is made).</summary>
    internal Func<string, CancellationToken, Task<IPAddress[]>> ResolveHostAsync { get; init; } = Dns.GetHostAddressesAsync;

    /// <summary>
    /// The URL of <paramref name="relativePath"/> under the endpoint. Prompts, attachments and replies must not cross the internet in clear
    /// text (12-11), so plain HTTP is allowed only to this computer and the local network (2026-12-14: LM Studio often runs on another
    /// machine of the same LAN, e.g. http://192.168.1.20:1234/v1): loopback, the private IPv4 ranges 10/8, 172.16/12 and 192.168/16,
    /// link-local 169.254/16, IPv6 unique-local fc00::/7 and link-local fe80::/10, and ".local" or single-label names that resolve only to
    /// such addresses. Any other host needs HTTPS; a public name is refused without being looked up.
    /// </summary>
    private async Task<Uri> BuildEndpointAsync(string endpoint, string relativePath, CancellationToken cancellationToken)
    {
        var normalized = string.IsNullOrWhiteSpace(endpoint)
            ? AiAssistantSettings.DefaultEndpoint
            : endpoint.Trim().TrimEnd('/');
        if (!Uri.TryCreate($"{normalized}/{relativePath}", UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            throw new CadMessage("Ui.LmStudioEndpointInvalid","LM Studio endpoint must be an absolute HTTP or HTTPS URL.").On(new ArgumentException("LM Studio endpoint must be an absolute HTTP or HTTPS URL.", nameof(endpoint)));
        }
        if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) && !await IsLocalNetworkHostAsync(uri, cancellationToken).ConfigureAwait(false))
        {
            var text = $"Plain HTTP is only allowed for LM Studio on this computer or the local network; {uri.Host} is not a local network address. Use HTTPS for other servers.";
            throw new CadMessage("Ui.LmStudioCleartextPublic", text, uri.Host).On(new ArgumentException(text, nameof(endpoint)));
        }

        return uri;
    }

    private async Task<bool> IsLocalNetworkHostAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.IsLoopback) return true;
        var host = uri.DnsSafeHost.TrimEnd('.');
        if (IPAddress.TryParse(host, out var literal)) return IsLocalNetworkAddress(literal);
        if (uri.HostNameType != UriHostNameType.Dns) return false;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return true;
        // Only names that cannot be public are looked up: an mDNS name (lmstudio.local) or a bare machine name (lmstudio-pc).
        if (!host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && host.Contains('.', StringComparison.Ordinal)) return false;
        IPAddress[] addresses;
        try { addresses = await ResolveHostAsync(host, cancellationToken).ConfigureAwait(false); }
        catch (SocketException) { return false; }
        catch (ArgumentException) { return false; }
        // Every address must be local: the connection may use any of them.
        return addresses.Length > 0 && addresses.All(IsLocalNetworkAddress);
    }

    /// <summary>Whether plain HTTP to this address stays on this computer or the local network.</summary>
    internal static bool IsLocalNetworkAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> b = stackalloc byte[4];
            if (!address.TryWriteBytes(b, out _)) return false;
            return b[0] == 10 || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            Span<byte> b = stackalloc byte[16];
            if (!address.TryWriteBytes(b, out _)) return false;
            return (b[0] & 0xFE) == 0xFC || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80);
        }
        return false;
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        var declared = response.Content.Headers.ContentLength;
        if (declared is { } length && length > maxBytes)
            throw new InvalidDataException($"LM Studio response exceeds the maximum allowed size of {maxBytes} bytes.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream(declared is > 0 and <= 65536 ? (int)declared.Value : 4096);
        var buffer = new byte[16384];
        int total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"LM Studio response exceeds the maximum allowed size of {maxBytes} bytes.");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    private static async Task<JsonDocument> ReadBoundedJsonAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        var bytes = await ReadBoundedBytesAsync(response, maxBytes, cancellationToken).ConfigureAwait(false);
        return JsonDocument.Parse(bytes);
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        string detail;
        try
        {
            var bytes = await ReadBoundedBytesAsync(response, MaxErrorResponseBytes, cancellationToken).ConfigureAwait(false);
            detail = Encoding.UTF8.GetString(bytes);
        }
        catch (InvalidDataException)
        {
            detail = "(error response exceeded size limit)";
        }
        if (IsContextWindowExceeded(detail))
        {
            var small = $"LM Studio context window is too small. {detail}".Trim();
            throw new CadMessage("Ui.LmStudioContextTooSmall", small, detail).On(new AiContextWindowExceededException(
                small,
                response.StatusCode,
                ReadTokenCount(detail, "n_prompt_tokens"),
                ReadTokenCount(detail, "n_ctx")));
        }
        if (detail.Length > 800)
            detail = detail[..800];
        var failed = $"LM Studio returned {(int)response.StatusCode} ({response.ReasonPhrase}). {detail}".Trim();
        throw new CadMessage("Ui.LmStudioHttpError", failed, (int)response.StatusCode, response.ReasonPhrase ?? "", detail).On(new HttpRequestException(
            failed,
            null,
            response.StatusCode));
    }

    private static bool IsContextWindowExceeded(string detail) =>
        detail.Contains("exceed_context_size_error", StringComparison.OrdinalIgnoreCase) ||
        detail.Contains("exceeds the available context size", StringComparison.OrdinalIgnoreCase);

    private static int? ReadTokenCount(string detail, string propertyName)
    {
        var match = Regex.Match(
            detail,
            $"{Regex.Escape(propertyName)}[^0-9]{{0,16}}(?<value>\\d+)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        return match.Success && int.TryParse(match.Groups["value"].Value, out var value)
            ? value
            : null;
    }

    internal sealed record ChatCompletionRequestPayload(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessagePayload> Messages,
        [property: JsonPropertyName("tools")] IReadOnlyList<ToolDefinitionPayload>? Tools,
        [property: JsonPropertyName("tool_choice")] string? ToolChoice,
        [property: JsonPropertyName("temperature")] double Temperature,
        [property: JsonPropertyName("max_tokens")] int MaxTokens,
        [property: JsonPropertyName("stream")] bool Stream,
        [property: JsonPropertyName("reasoning_effort")] string? ReasoningEffort);

    internal sealed record ChatMessagePayload(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] object? Content,
        [property: JsonPropertyName("tool_calls")] IReadOnlyList<ToolCallPayload>? ToolCalls,
        [property: JsonPropertyName("tool_call_id")] string? ToolCallId);

    internal sealed record MessageContentPartPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("image_url")] ImageUrlPayload? ImageUrl);

    internal sealed record ImageUrlPayload(
        [property: JsonPropertyName("url")] string Url);

    internal sealed record ToolDefinitionPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("function")] ToolFunctionPayload Function);

    internal sealed record ToolFunctionPayload(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("parameters")] JsonElement Parameters);

    internal sealed record ToolCallPayload(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("function")] ToolCallFunctionPayload Function);

    internal sealed record ToolCallFunctionPayload(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("arguments")] string Arguments);
}
