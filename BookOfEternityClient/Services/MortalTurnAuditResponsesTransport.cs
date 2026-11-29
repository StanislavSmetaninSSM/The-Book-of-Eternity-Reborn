using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace BookOfEternityClient.Services;

internal enum MortalAuditTransportStatus { Received, Unavailable, TimedOut, Cancelled, InputTooLarge }

/// <summary>Review DATA and an optional opaque diagnostic identifier, never settlement authority.</summary>
internal sealed record MortalAuditTransportAttempt(
    MortalAuditTransportStatus Status, string? ClientRequestId, MortalTurnAuditResult? Verdict);

/// <summary>
/// Explicit, standalone Responses transport. It reads no credentials itself and owns no
/// game files. There is no activation, retry policy, redirect or default wiring to a turn.
/// </summary>
internal sealed class MortalTurnAuditResponsesTransport : IDisposable
{
    private static readonly Uri Endpoint = new("https://api.openai.com/v1/responses");
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly HttpClient _http;
    private readonly AuthenticationHeaderValue _authorization;
    private readonly string _model;
    private readonly int _maxOutputTokens;
    private readonly TimeSpan _deadline;
    private readonly int _maxRequestBytes;
    private readonly int _maxResponseBytes;

    internal MortalTurnAuditResponsesTransport(string model, string apiKey, int maxOutputTokens,
        TimeSpan deadline, int maxRequestBytes, int maxResponseBytes, HttpMessageHandler? testHandler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputTokens);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRequestBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResponseBytes);
        if (deadline <= TimeSpan.Zero || deadline.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(deadline));

        _authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        _model = model;
        _maxOutputTokens = maxOutputTokens;
        _deadline = deadline;
        _maxRequestBytes = maxRequestBytes;
        _maxResponseBytes = maxResponseBytes;
        _http = new HttpClient(testHandler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    internal async Task<MortalAuditTransportAttempt> ReviewAsync(
        MortalTurnAuditPacket packet, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return new(MortalAuditTransportStatus.Cancelled, null, null);
        using var deadline = new CancellationTokenSource(_deadline);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        var token = attempt.Token;
        string? clientRequestId = null;
        try
        {
            var json = MortalTurnAuditResponsesProtocol.CreateRequest(packet, _model, _maxOutputTokens);
            if (StrictUtf8.GetByteCount(json) > _maxRequestBytes)
                return new(MortalAuditTransportStatus.InputTooLarge, null, null);
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = _authorization;
            token.ThrowIfCancellationRequested();
            clientRequestId = Guid.NewGuid().ToString("N");
            request.Headers.Add("X-Client-Request-Id", clientRequestId);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!response.IsSuccessStatusCode)
                return new(MortalAuditTransportStatus.Unavailable, clientRequestId, null);
            var body = await ReadResponseAsync(response.Content, token).ConfigureAwait(false);
            var verdict = MortalTurnAuditResponsesProtocol.ReadResponse(packet, body);
            token.ThrowIfCancellationRequested();
            return new(MortalAuditTransportStatus.Received, clientRequestId, verdict);
        }
        catch (OperationCanceledException)
        {
            var status = cancellationToken.IsCancellationRequested ? MortalAuditTransportStatus.Cancelled :
                deadline.IsCancellationRequested ? MortalAuditTransportStatus.TimedOut : MortalAuditTransportStatus.Unavailable;
            return new(status, clientRequestId, null);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or DecoderFallbackException)
        {
            // Provider bytes, exception strings and credentials are not diagnostics.
            return new(MortalAuditTransportStatus.Unavailable, clientRequestId, null);
        }
    }

    private async Task<string> ReadResponseAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength > _maxResponseBytes)
            throw new InvalidDataException("Independent review response exceeded its byte limit.");
        using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[Math.Min(_maxResponseBytes, 8192)];
        int n;
        while ((n = await stream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            if (n > _maxResponseBytes - output.Length)
                throw new InvalidDataException("Independent review response exceeded its byte limit.");
            output.Write(buffer, 0, n);
        }
        return StrictUtf8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }

    public void Dispose() => _http.Dispose();
}
