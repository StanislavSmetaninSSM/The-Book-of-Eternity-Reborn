using BookOfEternityClient.Services.GmRuntime;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GmBridgeFifoTransportTests
{
    [Theory]
    [InlineData("boe", true)]
    [InlineData("boe-production_1", true)]
    [InlineData("boe.production", true)]
    [InlineData("boe.production-1_2", true)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("a..b", false)]
    [InlineData(".a", false)]
    [InlineData("a.", false)]
    [InlineData("../boe", false)]
    [InlineData("a/b", false)]
    [InlineData(@"a\b", false)]
    [InlineData(@"\\server\pipe", false)]
    [InlineData(@"C:\pipe", false)]
    [InlineData("a b", false)]
    [InlineData("a\0b", false)]
    public void SimpleNamedPipeName_PreservesDottedOverridesWithoutPaths(string name, bool accepted)
        => Assert.Equal(accepted, BridgeTransportConnector.IsSimpleNamedPipeName(name));

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void SimpleNamedPipeName_PreservesExistingLengthBound(int length, bool accepted)
        => Assert.Equal(accepted, BridgeTransportConnector.IsSimpleNamedPipeName(new string('a', length)));

    [Fact]
    public async Task PublicConnector_UsesOriginalFifoStreamAndEof()
    {
        var root = Path.Combine(TestDiagnosticPaths.Root, "bridge-connector", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await using var listener = LinuxBridgeFifoListener.Create(root);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var accepting = listener.AcceptAsync(timeout.Token);
            await using var client = await BridgeTransportConnector.ConnectAsync(
                new(1, "linux-fifo-v1", listener.Endpoint.DirectoryPath, listener.Endpoint.RunId), timeout.Token);
            await using var server = await accepting;
            await client.WriteAsync("original"u8.ToArray(), timeout.Token);
            var bytes = new byte[8];
            await server.ReadExactlyAsync(bytes, timeout.Token);
            Assert.Equal("original"u8.ToArray(), bytes);
            await server.DisposeAsync();
            Assert.Equal(0, await client.ReadAsync(new byte[1], timeout.Token));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task PublicConnector_ActualTicketWithoutPeerSettlesOriginalHandshakeDeadline()
    {
        var root = Path.Combine(TestDiagnosticPaths.Root, "bridge-connector", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var parent = LinuxBridgeFifoNative.OpenDirectory(root);
            var runId = Guid.NewGuid().ToString("N");
            var runName = "boe-bridge-" + runId;
            using var run = LinuxBridgeFifoNative.CreateDirectory(parent, runName);
            var runIdentity = LinuxBridgeFifoNative.Stat(run);
            var ticketIdentity = LinuxBridgeFifoNative.CreateFifo(run, "tickets");
            try
            {
                // Deliberately stalled original handshake: real ticket endpoint
                // exists, no peer is admitted. No app request or effect exists.
                using var anchor = LinuxBridgeFifoNative.OpenFifo(run, "tickets", LinuxBridgeFifoNative.ReadWrite);
                var status = System.Text.Json.JsonSerializer.Serialize(new
                {
                    transportEndpoint = new { version = 1, kind = "linux-fifo-v1", address = Path.Combine(root, runName), transportRun = runId }
                });
                var watch = System.Diagnostics.Stopwatch.StartNew();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BridgeTransportConnector.RequestAsync(
                    status, "{\"command\":\"status\"}", 60000));
                Assert.InRange(watch.Elapsed.TotalSeconds, 4, 12);
                var bytes = new byte[256];
                var count = LinuxBridgeFifoNative.Read(anchor, bytes, bytes.Length, out var error);
                Assert.True(count > 0, $"Original ticket missing: errno={error}");
                var ticket = System.Text.Encoding.ASCII.GetString(bytes, 0, count);
                var parts = ticket.TrimEnd('\n').Split(' ');
                Assert.Equal(4, parts.Length);
                Assert.Equal(new[] { "TICKET", "1", runId }, parts.Take(3));
                Assert.True(Guid.TryParseExact(parts[3], "N", out _));
                Assert.Equal(ticket.TrimEnd('\n') + "\n", ticket);
                Assert.Equal(-1, LinuxBridgeFifoNative.Read(anchor, bytes, bytes.Length, out var secondError));
                Assert.Equal(11, secondError); // exact single ticket, no retry or application message
                Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, runName)));
            }
            finally
            {
                LinuxBridgeFifoNative.RemoveFifo(run, "tickets", ticketIdentity);
                run.Dispose();
                LinuxBridgeFifoNative.RemoveDirectory(parent, runName, runIdentity);
            }
            Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(2, "linux-fifo-v1", "/tmp/boe-bridge-00000000000000000000000000000000", "00000000000000000000000000000000")]
    [InlineData(1, "unknown", "pipe", null)]
    [InlineData(1, "named-pipe-v1", "../pipe", null)]
    [InlineData(1, "named-pipe-v1", "pipe", "unexpected-run")]
    [InlineData(1, "linux-fifo-v1", "relative", "00000000000000000000000000000000")]
    [InlineData(1, "linux-fifo-v1", "/tmp/boe-bridge-00000000000000000000000000000000", "11111111111111111111111111111111")]
    public async Task PublicConnector_InvalidEndpointRefusesBeforeConnect(int version, string kind, string address, string? run)
        => await Assert.ThrowsAsync<InvalidDataException>(() => BridgeTransportConnector.ConnectAsync(new(version, kind, address, run)));

    [Fact]
    public async Task PublicConnector_CancelledTokenNeverCreatesPeer()
    {
        var root = Path.Combine(TestDiagnosticPaths.Root, "bridge-connector", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await using var listener = LinuxBridgeFifoListener.Create(root);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BridgeTransportConnector.ConnectAsync(
                new(1, "linux-fifo-v1", listener.Endpoint.DirectoryPath, listener.Endpoint.RunId), new CancellationToken(true)));
            Assert.Empty(Directory.GetDirectories(listener.Endpoint.DirectoryPath));
        }
        finally { Directory.Delete(root, true); }
    }
    [Fact]
    public async Task PublicConnector_LinuxRelativeNamedEndpointCannotDependOnTmpdir()
    {
        Assert.True(OperatingSystem.IsLinux());
        await Assert.ThrowsAsync<InvalidDataException>(() => BridgeTransportConnector.ConnectAsync(
            new(1, "named-pipe-v1", "ambiguous-relative-name", null), new CancellationToken(true)));
    }

    [Fact]
    public async Task PublicConnector_StaleRunDoesNotAdmitToFreshListener()
    {
        var root = Path.Combine(TestDiagnosticPaths.Root, "bridge-connector", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            BridgeTransportEndpoint stale;
            await using (var old = LinuxBridgeFifoListener.Create(root))
                stale = new(1, "linux-fifo-v1", old.Endpoint.DirectoryPath, old.Endpoint.RunId);
            await using var fresh = LinuxBridgeFifoListener.Create(root);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await Assert.ThrowsAnyAsync<IOException>(() => BridgeTransportConnector.ConnectAsync(stale, timeout.Token));
            Assert.Empty(Directory.GetDirectories(fresh.Endpoint.DirectoryPath));
            var accepting = fresh.AcceptAsync(timeout.Token);
            await using var client = await BridgeTransportConnector.ConnectAsync(
                new(1, "linux-fifo-v1", fresh.Endpoint.DirectoryPath, fresh.Endpoint.RunId), timeout.Token);
            await using var server = await accepting;
            await client.WriteAsync(new byte[] { 73 }, timeout.Token);
            var actual = new byte[1];
            await server.ReadExactlyAsync(actual, timeout.Token);
            Assert.Equal(73, actual[0]);
        }
        finally { Directory.Delete(root, true); }
    }

}
