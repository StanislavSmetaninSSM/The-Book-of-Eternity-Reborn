using System.IO.Pipes;
using System.Text.Json;

namespace BookOfEternityClient.Services.GmRuntime;

/// <summary>Transport coordinates, never application admission or process authority.</summary>
public sealed record BridgeTransportEndpoint(int Version, string Kind, string Address, string? TransportRun);

public static class BridgeTransportConnector
{
    private static readonly JsonSerializerOptions EndpointJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // Only immutable transport coordinates are decoded here. They cannot grant an
    // application pin, adopt a process, or replace the original operation handshake.
    public static BridgeTransportEndpoint DecodeEndpoint(string json)
    {
        try { using var doc = JsonDocument.Parse(json); return DecodeEndpoint(doc.RootElement); }
        catch (JsonException ex) { throw new InvalidDataException("Malformed bridge endpoint JSON.", ex); }
    }

    private static BridgeTransportEndpoint DecodeEndpoint(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Bridge endpoint must be an object.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
            if (!names.Add(property.Name) || property.Name is not ("version" or "kind" or "address" or "transportRun"))
                throw new InvalidDataException("Ambiguous or unknown bridge endpoint field.");
        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) ||
            !root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("address", out var address) || address.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Incomplete bridge endpoint.");
        string? run = null;
        if (root.TryGetProperty("transportRun", out var runValue))
        {
            if (runValue.ValueKind is not (JsonValueKind.Null or JsonValueKind.String))
                throw new InvalidDataException("Invalid bridge transport run.");
            if (runValue.ValueKind == JsonValueKind.String) run = runValue.GetString();
        }
        var endpoint = new BridgeTransportEndpoint(number, kind.GetString()!, address.GetString()!, run);
        Validate(endpoint);
        return endpoint;
    }

    public static BridgeTransportEndpoint DecodeStatus(string json)
    {
        try { using var doc = JsonDocument.Parse(json); return DecodeStatus(doc.RootElement); }
        catch (JsonException ex) { throw new InvalidDataException("Malformed bridge status JSON.", ex); }
    }

    public static BridgeTransportEndpoint DecodeStatus(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Bridge status must be an object.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in root.EnumerateObject())
            if (!names.Add(property.Name) ||
                (string.Equals(property.Name, "transportEndpoint", StringComparison.OrdinalIgnoreCase) && property.Name != "transportEndpoint"))
                throw new InvalidDataException("Ambiguous bridge status fields.");
        if (!root.TryGetProperty("transportEndpoint", out var endpoint))
            throw new InvalidDataException("Versioned bridge transport endpoint is absent; no legacy fallback.");
        return DecodeEndpoint(endpoint);
    }

    public static string EncodeEndpoint(BridgeTransportEndpoint endpoint)
    {
        Validate(endpoint);
        return JsonSerializer.Serialize(endpoint, EndpointJson);
    }

    // The shipped PowerShell launcher calls this one asynchronous operation. It
    // owns and joins every I/O, instead of abandoning timed-out Wait tasks.
    public static async Task<string> RequestAsync(string statusJson, string requestJson, int timeoutMilliseconds, CancellationToken token = default)
    {
        if (timeoutMilliseconds <= 0) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
        var endpoint = DecodeStatus(statusJson);
        using var request = JsonDocument.Parse(requestJson);
        if (request.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Bridge request must be an object.");
#if DEBUG
        // Explicit process-local qualification only. The fixture owns stderr
        // and sets a fresh correlation ID; no payload or endpoint is recorded.
        var traceId = request.RootElement.TryGetProperty("command", out var traceCommand) &&
            traceCommand.ValueKind == JsonValueKind.String &&
            traceCommand.GetString() is "status" or "diagnostics"
            ? Environment.GetEnvironmentVariable("BOE_TEST_SHIPPED_RPC_PHASE_ID") : null;
        if (!Guid.TryParseExact(traceId, "N", out _)) traceId = null;
        TraceRequestPhase(traceId, "connect-begun");
#endif
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeoutMilliseconds);
        await using var stream = await ConnectAsync(endpoint, deadline.Token).ConfigureAwait(false);
#if DEBUG
        TraceRequestPhase(traceId, "connect-finished");
#endif
        await MainOperationReader.WriteAsync(stream, request.RootElement, deadline.Token, int.MaxValue).ConfigureAwait(false);
#if DEBUG
        TraceRequestPhase(traceId, "request-written");
#endif
        var reader=new MainOperationReader(stream);
        var body=request.RootElement;
        var scopedWait=body.TryGetProperty("command",out var command) && command.ValueKind==JsonValueKind.String &&
            command.GetString()?.Trim().ToLowerInvariant() is ("shutdown" or "restartshell" or "restartcli") &&
            body.TryGetProperty("expectedMainIdentity",out var identity) && identity.ValueKind==JsonValueKind.Object &&
            body.TryGetProperty("waitForContention",out var enabled) && enabled.ValueKind==JsonValueKind.True &&
            body.TryGetProperty("operationId",out var id) && id.ValueKind==JsonValueKind.String && Guid.TryParseExact(id.GetString(),"N",out _)
            ? id.GetString():null;
        var response=scopedWait==null
            ? await reader.ReadAsync<JsonElement?>(deadline.Token,int.MaxValue).ConfigureAwait(false)
            : await reader.ReadOriginalWithWaitAsync(scopedWait,TimeSpan.FromMilliseconds(timeoutMilliseconds),token,int.MaxValue).ConfigureAwait(false);
#if DEBUG
        TraceRequestPhase(traceId, "response-read");
#endif
        return response?.GetRawText() ?? throw new IOException("Bridge returned an empty response.");
    }

#if DEBUG
    private static void TraceRequestPhase(string? id, string phase)
    {
        if (id is null) return;
        try
        {
            Console.Error.WriteLine($"BOE_RPC_PHASE {id} {phase} {System.Diagnostics.Stopwatch.GetTimestamp()}");
        }
        catch (Exception) { /* An optional observer cannot alter original transport settlement. */ }
    }
#endif

    public static async Task<Stream> ConnectAsync(BridgeTransportEndpoint endpoint, CancellationToken token = default)
    {
        Validate(endpoint);
        token.ThrowIfCancellationRequested();
        if (endpoint.Kind == "linux-fifo-v1")
            return await LinuxBridgeFifoClient.ConnectAsync(new(endpoint.Address, endpoint.TransportRun!), token).ConfigureAwait(false);
        var pipe = new NamedPipeClientStream(".", endpoint.Address, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            return pipe;
        }
        catch { pipe.Dispose(); throw; }
    }

    // Pure name grammar, independent of the executing OS; no connection or authority.
    internal static bool IsSimpleNamedPipeName(string name)
    {
        if (name.Length is 0 or > 128) return false;
        var segmentHasCharacter = false;
        foreach (var character in name)
        {
            if (character == '.')
            {
                if (!segmentHasCharacter) return false;
                segmentHasCharacter = false;
            }
            else
            {
                if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')) return false;
                segmentHasCharacter = true;
            }
        }
        return segmentHasCharacter;
    }

    internal static void Validate(BridgeTransportEndpoint endpoint)
    {
        if (endpoint == null || endpoint.Version != 1 || string.IsNullOrWhiteSpace(endpoint.Address) ||
            endpoint.Address.Length > 4096 || endpoint.Address.Contains('\0'))
            throw new InvalidDataException("Invalid bridge transport endpoint.");
        if (endpoint.Kind == "linux-fifo-v1")
        {
            if (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(endpoint.Address) ||
                endpoint.Address != Path.GetFullPath(endpoint.Address) || endpoint.TransportRun == null ||
                !LinuxBridgeFifoProtocol.Nonce(endpoint.TransportRun) ||
                Path.GetFileName(endpoint.Address) != "boe-bridge-" + endpoint.TransportRun)
                throw new InvalidDataException("Invalid Linux FIFO endpoint.");
        }
        else if (endpoint.Kind == "named-pipe-v1")
        {
            // Linux absolute socket paths preserve endpoint identity across TMPDIR changes.
            var absoluteLinux = OperatingSystem.IsLinux() && Path.IsPathFullyQualified(endpoint.Address) &&
                endpoint.Address == Path.GetFullPath(endpoint.Address);
            var simpleName = IsSimpleNamedPipeName(endpoint.Address);
            if (endpoint.TransportRun != null || (OperatingSystem.IsLinux() ? !absoluteLinux : !simpleName))
                throw new InvalidDataException("Invalid named-pipe endpoint.");
        }
        else throw new InvalidDataException("Unsupported bridge transport endpoint.");
    }
}
