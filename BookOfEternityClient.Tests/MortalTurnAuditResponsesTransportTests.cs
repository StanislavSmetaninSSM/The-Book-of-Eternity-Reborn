using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class MortalTurnAuditResponsesTransportTests
{
    private static MortalTurnAuditPacket Packet() => new("session", "generation", "request", 42, 1,
        [new("before", "original", "world/map", "{}"), new("after", "candidate", "world/map", "{}"),
         new("story", "narrative", "output/story", "Someone dreams of a new crossing.")]);

    private static MortalTurnAuditResponsesTransport Transport(CountingHandler handler, TimeSpan? timeout = null,
        int maxRequestBytes = 16_384, int maxResponseBytes = 16_384) =>
        new("offline-model", "fake-local-test-key", 200, timeout ?? TimeSpan.FromSeconds(5),
            maxRequestBytes, maxResponseBytes, handler);

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    public async Task HttpFailureNeverResends(HttpStatusCode status)
    {
        var handler = new CountingHandler((_, _) =>
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent("private response must not be emitted")
            };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
            response.Headers.Location = new Uri("https://elsewhere.invalid/");
            return Task.FromResult(response);
        });
        using var transport = Transport(handler);
        var result = await transport.ReviewAsync(Packet(), CancellationToken.None);
        Assert.Equal(1, handler.Sends);
        Assert.Equal(MortalAuditTransportStatus.Unavailable, result.Status);
        Assert.Null(result.Verdict);
        Assert.Equal(Assert.Single(handler.RequestIds), result.ClientRequestId);
    }

    [Fact]
    public async Task TimeoutCancelsExactlyOnePhysicalSend()
    {
        var handler = new CountingHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("Expected cancellation.");
        });
        using var transport = Transport(handler, TimeSpan.FromMilliseconds(500));
        var result = await transport.ReviewAsync(Packet(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, handler.Sends);
        Assert.Equal(MortalAuditTransportStatus.TimedOut, result.Status);
        Assert.Null(result.Verdict);
        Assert.Equal(Assert.Single(handler.RequestIds), result.ClientRequestId);
    }

    [Fact]
    public async Task CallerCancellationNeverSendsAnAlreadyCancelledRequest()
    {
        var handler = new CountingHandler((_, _) => throw new InvalidOperationException("Unexpected send."));
        using var transport = Transport(handler);
        var result = await transport.ReviewAsync(Packet(), new CancellationToken(canceled: true));
        Assert.Equal(0, handler.Sends);
        Assert.Equal(MortalAuditTransportStatus.Cancelled, result.Status);
        Assert.Null(result.ClientRequestId);
        Assert.Null(result.Verdict);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CapsDoNotTruncateOrResend(bool lengthKnown)
    {
        var handler = new CountingHandler((_, _) =>
        {
            var bytes = Encoding.UTF8.GetBytes(new string('x', 4_500));
            HttpContent content = lengthKnown ? new ByteArrayContent(bytes) :
                new StreamContent(new NonSeekableBody(bytes));
            Assert.Equal(lengthKnown, content.Headers.ContentLength.HasValue);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using (var requestCapped = Transport(handler, maxRequestBytes: 32))
        {
            var result = await requestCapped.ReviewAsync(Packet(), CancellationToken.None);
            Assert.Equal(MortalAuditTransportStatus.InputTooLarge, result.Status);
            Assert.Null(result.ClientRequestId);
            Assert.Equal(0, handler.Sends);
        }
        using (var responseCapped = Transport(handler, maxResponseBytes: 1_000))
        {
            var result = await responseCapped.ReviewAsync(Packet(), CancellationToken.None);
            Assert.Equal(MortalAuditTransportStatus.Unavailable, result.Status);
            Assert.Null(result.Verdict);
            Assert.Equal(1, handler.Sends);
        }
    }

    [Fact]
    public async Task TimeoutAfterHeadersStillCancelsBodyWithoutResending()
    {
        var body = new NonSeekableBody([], stall: true);
        var handler = new CountingHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }));
        using var transport = Transport(handler, TimeSpan.FromMilliseconds(500));
        var result = await transport.ReviewAsync(Packet(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, body.ReadCalls);
        Assert.Equal(1, handler.Sends);
        Assert.Equal(MortalAuditTransportStatus.TimedOut, result.Status);
        Assert.Null(result.Verdict);
        Assert.Equal(Assert.Single(handler.RequestIds), result.ClientRequestId);
    }

    [Fact]
    public async Task ValidatedVerdictBindsPacketAndOpaqueSendIdentifierIsNotReused()
    {
        var packet = Packet();
        var handler = new CountingHandler(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(new Uri("https://api.openai.com/v1/responses"), request.RequestUri);
            Assert.Equal(new AuthenticationHeaderValue("Bearer", "fake-local-test-key"), request.Headers.Authorization);
            var body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain("fake-local-test-key", body);
            Assert.Equal(MortalTurnAuditResponsesProtocol.CreateRequest(packet, "offline-model", 200), body);
            var verdict = JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = "pass",
                reviewedDocuments = new[] { "before", "after", "story" }, findings = Array.Empty<object>()
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    @object = "response", status = "completed",
                    output = new[] { new
                    {
                        type = "message", status = "completed", role = "assistant",
                        content = new[] { new { type = "output_text", text = verdict } }
                    } }
                }), Encoding.UTF8, "application/json")
            };
        });
        using var transport = Transport(handler);
        var first = await transport.ReviewAsync(packet, CancellationToken.None);
        var next = await transport.ReviewAsync(packet, CancellationToken.None);
        Assert.Equal(2, handler.Sends);
        Assert.Equal(MortalAuditTransportStatus.Received, first.Status);
        Assert.Equal(MortalAuditTransportStatus.Received, next.Status);
        Assert.True(first.Verdict!.IsConsistent);
        Assert.Equal(packet.Digest, next.Verdict!.PacketDigest);
        Assert.Equal(handler.RequestIds, new[] { first.ClientRequestId, next.ClientRequestId });
        Assert.NotEqual(first.ClientRequestId, next.ClientRequestId);
        Assert.All(handler.RequestIds, id => Assert.True(Guid.TryParseExact(id, "N", out _)));
    }

    private sealed class NonSeekableBody(byte[] bytes, bool stall = false) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        internal int ReadCalls { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadCalls++;
            if (stall) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class CountingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        internal int Sends { get; private set; }
        internal List<string> RequestIds { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sends++;
            RequestIds.Add(Assert.Single(request.Headers.GetValues("X-Client-Request-Id")));
            return send(request, cancellationToken);
        }

        // The cap case shares send counts across two clients without a socket.
        protected override void Dispose(bool disposing) { }
    }
}
