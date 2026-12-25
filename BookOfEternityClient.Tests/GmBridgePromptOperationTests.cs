using BookOfEternityClient.Services.GmRuntime;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

/// <summary>Real bridge assembly and pipe accept loop, controlled input/view only; no native startup.</summary>
public sealed class GmBridgePromptOperationTests
{
    [Fact]
    public async Task AutomaticDispatch_DoesNotEraseManualDraft()
    {
        await using var host = new PromptHostFixture();
        host.Screen = "CONTROLLED CLI\n› ручной черновик";
        var oldClear = host.Method("ClearPendingInputBeforePromptDispatchAsync");
        if (oldClear != null)
        {
            // Causal baseline: invoke the actual unconditional clear used before old dispatch readiness.
            await (Task)oldClear.Invoke(host.Host, [host.Binding, CancellationToken.None])!;
        }
        else
        {
            var response = await host.Rpc(host.Request("draft"));
            Assert.Equal("not-written", response.GetProperty("promptDelivery").GetProperty("disposition").GetString());
        }
        Assert.Empty(host.Input.Bytes);
    }

    [Fact]
    public async Task ActualPipe_SlowPeerDoesNotBlockStatus()
    {
        await using var host = new PromptHostFixture();
        using var slow = await host.Connect();
        await slow.WriteAsync(Encoding.UTF8.GetBytes("{\"command\":\"dispatchPrompt\""));
        await slow.FlushAsync();
        var response = host.Rpc(new { command = "status" });
        var error = await Record.ExceptionAsync(async () => await response.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Null(error);
        Assert.Empty(host.Input.Bytes);
    }

    private static string? Disposition(JsonElement response) => response.GetProperty("promptDelivery").GetProperty("disposition").GetString();
    private static object Control(PromptHostFixture host, string command, string id) => new
    { command, operationId = id, operationKind = "turn", operationRevision = "revision-1", inputBindingId = host.BindingId, text = "автоматический запрос", appendEnter = true };

    [Fact]
    public async Task TwoPromptsOneBinding_CustomSequences_OneSubmitEach()
    {
        await using var host = new PromptHostFixture();
        var text = "one\ntwo";
        host.Input.Written = bytes => host.Observe(bytes == "<submit>" ? "WORKING" : "CONTROLLED CLI\n› " + text);
        Assert.Equal("submission-observed", Disposition(await host.Rpc(host.Request("first", text))));
        host.Observe("CONTROLLED CLI\n› ");
        Assert.Equal("submission-observed", Disposition(await host.Rpc(host.Request("second", text))));
        Assert.Equal("<paste>one\ntwo</paste><submit><paste>one\ntwo</paste><submit>", Encoding.UTF8.GetString(host.Input.Bytes));
        Assert.Equal(host.BindingId, (await host.Rpc(new { command = "status" })).GetProperty("status").GetProperty("inputBindingId").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("CONTROLLED CLI\nAUTH\n› ")]
    [InlineData("CONTROLLED CLI\nTRUST\n› ")]
    [InlineData("CONTROLLED CLI\nUPDATE\n› ")]
    public async Task UnsupportedOrBlockedView_WritesNothing(string screen)
    {
        await using var host = new PromptHostFixture();
        host.Screen = screen;
        Assert.Equal("not-written", Disposition(await host.Rpc(host.Request("blocked"))));
        Assert.Empty(host.Input.Bytes);
    }

    [Fact]
    public async Task PasteNeedsFreshObservation_TimeoutRetainsDraftAndPause()
    {
        await using var host = new PromptHostFixture();
        // Matching text without a newer renderer observation is not proof of this paste.
        host.Input.Written = _ => host.Screen = "CONTROLLED CLI\n› text";
        Assert.Equal("draft-uncertain", Disposition(await host.Rpc(host.Request("first", "text"))));
        host.Observe("CONTROLLED CLI\n› ");
        Assert.False((await host.Rpc(new { command = "setReady", ready = true })).GetProperty("ok").GetBoolean());
        Assert.Equal("not-written", Disposition(await host.Rpc(host.Request("other"))));
        Assert.Equal("<paste>text</paste>", Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Fact]
    public async Task DuplicateAndChangedBody_RetainOriginalWithoutRepaste()
    {
        await using var host = new PromptHostFixture();
        host.Input.Written = bytes => host.Observe(bytes == "<submit>" ? "WORKING" : "CONTROLLED CLI\n› text");
        Assert.Equal("submission-observed", Disposition(await host.Rpc(host.Request("same", "text"))));
        Assert.Equal("submission-observed", Disposition(await host.Rpc(host.Request("same", "text"))));
        var conflict = await host.Rpc(host.Request("same", "changed"));
        Assert.Equal("identity-conflict", conflict.GetProperty("promptDelivery").GetProperty("reason").GetString());
        Assert.Equal("<paste>text</paste><submit>", Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Theory]
    [InlineData(false, "draft-uncertain")]
    [InlineData(true, "unknown-outcome")]
    public async Task PartialWrite_RecordsPhaseAndNeverReplays(bool submit, string expected)
    {
        await using var host = new PromptHostFixture();
        host.Input.Fail = !submit;
        host.Input.Written = bytes => { host.Observe("CONTROLLED CLI\n› text"); if (submit) host.Input.Fail = true; };
        Assert.Equal(expected, Disposition(await host.Rpc(host.Request("partial", "text"))));
        var count = host.Input.Bytes.Length;
        Assert.Equal(expected, Disposition(await host.Rpc(host.Request("partial", "text"))));
        Assert.Equal(count, host.Input.Bytes.Length);
    }

    [Fact]
    public async Task ActualPipe_HeldPasteStatusQueueCancelOverflowAndRevoke()
    {
        await using var host = new PromptHostFixture();
        host.Input.Hold = true;
        var active = host.Rpc(host.Request("active", "text"));
        await host.Input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var queued = host.Rpc(host.Request("queued"));
        for (var i = 0; i < 100 && (int)host.Get("_admittedPrompts")! < 2; i++) await Task.Delay(10);
        Assert.Equal(2, (int)host.Get("_admittedPrompts")!);
        Assert.Equal("busy", (await host.Rpc(host.Request("overflow"))).GetProperty("promptDelivery").GetProperty("reason").GetString());
        Assert.True((await host.Rpc(new { command = "status" }).WaitAsync(TimeSpan.FromSeconds(2))).GetProperty("ok").GetBoolean());
        await host.Rpc(Control(host, "cancelPrompt", "queued")).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("queued-cancelled", Disposition(await queued.WaitAsync(TimeSpan.FromSeconds(2))));
        host.Invoke("RevokeInputLifetime", host.Binding);
        Assert.True((await host.Rpc(new { command = "status" }).WaitAsync(TimeSpan.FromSeconds(2))).GetProperty("ok").GetBoolean());
        Assert.False(active.IsCompleted); // Revocation must retain the ignored-cancellation write.
        host.Input.Release.TrySetResult(true);
        Assert.Equal("draft-uncertain", Disposition(await active));
        Assert.Equal("<paste>text</paste>", Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Theory]
    [InlineData(false, "draft-uncertain")]
    [InlineData(true, "unknown-outcome")]
    public async Task ActualPipe_ManualTakeoverBeforeOrAfterSubmit(bool afterSubmit, string expected)
    {
        await using var host = new PromptHostFixture();
        host.Input.Written = bytes => { if (afterSubmit && bytes.StartsWith("<paste>")) host.Observe("CONTROLLED CLI\n› text"); };
        var active = host.Rpc(host.Request("takeover", "text"));
        for (var i = 0; i < 150 && !(afterSubmit ? Encoding.UTF8.GetString(host.Input.Bytes).Contains("<submit>") : host.Input.Entered.Task.IsCompleted); i++) await Task.Delay(5);
        Assert.Contains(afterSubmit ? "<submit>" : "<paste>", Encoding.UTF8.GetString(host.Input.Bytes));
        var manual = host.Rpc(new { command = "addText", text = "manual" });
        Assert.Equal(expected, Disposition(await active));
        await manual;
        Assert.Equal("<paste>text</paste>" + (afterSubmit ? "<submit>" : "") + "manual", Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Fact]
    public async Task StaleBinding_IsZeroWriteAndCannotQueryAnotherBinding()
    {
        await using var host = new PromptHostFixture();
        var stale = new { command = "dispatchPrompt", text = "text", operationId = "stale", operationKind = "turn",
            operationRevision = "revision-1", inputBindingId = "other-binding" };
        Assert.Equal("stale-binding", (await host.Rpc(stale)).GetProperty("promptDelivery").GetProperty("reason").GetString());
        Assert.Empty(host.Input.Bytes);
    }

    [Fact]
    public async Task ChangedBodyQuery_CannotBorrowOriginalSuccess()
    {
        await using var host = new PromptHostFixture();
        host.Input.Written = bytes => host.Observe(bytes == "<submit>" ? "WORKING" : "CONTROLLED CLI\n› original");
        Assert.Equal("submission-observed", Disposition(await host.Rpc(host.Request("content", "original"))));
        var changed = new { command = "promptStatus", operationId = "content", operationKind = "turn", operationRevision = "revision-1",
            inputBindingId = host.BindingId, text = "changed", appendEnter = true };
        Assert.NotEqual("submission-observed", Disposition(await host.Rpc(changed)));
        Assert.Equal("<paste>original</paste><submit>", Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Fact]
    public async Task DuplicateFlood_HeldInputCannotOccupyControlService()
    {
        await using var host = new PromptHostFixture();
        host.Input.Hold = true;
        var active = host.Rpc(host.Request("flood", "text"));
        await host.Input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var duplicates = Enumerable.Range(0, 15).Select(_ => host.Rpc(host.Request("flood", "text"))).ToArray();
        await Task.Delay(200);
        var error = await Record.ExceptionAsync(async () => await host.Rpc(new { command = "status" }).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Null(error);
        await host.Rpc(new { command = "cancelPrompt", operationId="flood", operationKind="turn", operationRevision="revision-1",
            inputBindingId=host.BindingId, text="text", appendEnter=true }).WaitAsync(TimeSpan.FromSeconds(2));
        host.Input.Release.TrySetResult(true);
        await active;
        await Task.WhenAll(duplicates);
        Assert.Equal("<paste>text</paste>", Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Fact]
    public async Task ManualTakeover_BlocksAutomaticShellBootstrap()
    {
        await using var host = new PromptHostFixture();
        host.Invoke("TakeManualInput", host.Binding);
        var method = host.Method("WriteShellBootstrapAsync");
        var write = method != null ? (Task)method.Invoke(host.Host, [host.Binding, "shell-command", CancellationToken.None])! :
            (Task)host.Invoke("WriteExclusiveInputAsync", host.Binding, "shell-command", true, CancellationToken.None)!;
        await write;
        Assert.Empty(host.Input.Bytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualPipe_NonReadingPeersCannotRetainUnboundedErrorWrites(bool handlerThrows)
    {
        await using var host = new PromptHostFixture();
        var status = host.Get("_status")!;
        status.GetType().GetProperty("CliLaunchCommand")!.SetValue(status, new string('x', 1024 * 1024));
        if (handlerThrows) host.Invoke("RevokeInputLifetime", host.Binding);
        for (var i = 0; i < 16; i++)
        {
            var peer = await host.Connect();
            await peer.WriteAsync(Encoding.UTF8.GetBytes(handlerThrows ? "{\"command\":\"addText\",\"text\":\"manual\"}\n" : "{\"command\":\"status\"}\n"));
            await peer.FlushAsync();
        }
        // Every first response has its own three-second deadline. A second unbounded
        // error response must not keep all slots held after those deadlines expire.
        var error = await Record.ExceptionAsync(async () => await host.Rpc(new { command = "status" }).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(error);
        Assert.Empty(host.Input.Bytes);
    }

    [Fact]
    public async Task ProvenZeroWrite_ReadmittingRequestAwaitsItsOwnTransaction()
    {
        await using var host = new PromptHostFixture();
        host.Screen = "CONTROLLED CLI\n› manual draft";
        Assert.Equal("not-written", Disposition(await host.Rpc(host.Request("retry", "text"))));
        Assert.Empty(host.Input.Bytes);
        host.Observe("CONTROLLED CLI\n› ");
        host.Input.Hold = true;
        host.Input.Written = bytes => host.Observe(bytes == "<submit>" ? "WORKING" : "CONTROLLED CLI\n› text");
        var retry = host.Rpc(host.Request("retry", "text"));
        await host.Input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(50);
        Assert.False(retry.IsCompleted, "The request admitting a proven-zero-write retry must await its transaction.");
        host.Input.Release.TrySetResult(true);
        Assert.Equal("submission-observed", Disposition(await retry));
        Assert.Equal("<paste>text</paste><submit>", Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Fact]
    public async Task RealKeyboard_TakesOverQueuedOperationBeforeAnyPaste()
    {
        await using var host = new PromptHostFixture();
        var gate = (SemaphoreSlim)host.Get("_promptGate")!;
        await gate.WaitAsync();
        var keys = System.Threading.Channels.Channel.CreateUnbounded<ConsoleKeyInfo?>();
        var keyboard = (Task)host.Invoke("PumpKeyboardAsync", host.Binding,
            (Func<CancellationToken, ValueTask<ConsoleKeyInfo?>>)(token => keys.Reader.ReadAsync(token)), host.Shell.Token)!;
        try
        {
            var operation = host.Rpc(host.Request("queued-key"));
            for (var i=0; i<100 && (int)host.Get("_admittedPrompts")! == 0; i++) await Task.Delay(5);
            await keys.Writer.WriteAsync(new ConsoleKeyInfo('m', ConsoleKey.M, false, false, false));
            Assert.Equal("queued-cancelled", Disposition(await operation.WaitAsync(TimeSpan.FromSeconds(2))));
        }
        finally { gate.Release(); }
        await host.Input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await host.Shell.CancelAsync();
        await keyboard.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("m", Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Fact]
    public async Task ActualStop_JoinsWholeOperationBeforeReplacement()
    {
        await using var host = new PromptHostFixture();
        host.Input.Hold=true;
        var operation = host.Rpc(host.Request("retiring", "text"));
        await host.Input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var stop = (Task)host.Invoke("StopShellAsync")!;
        await Task.Delay(50);
        Assert.False(stop.IsCompleted);
        Assert.Same(host.Binding, host.Get("_inputLifetime"));
        host.Input.Release.TrySetResult(true);
        Assert.Equal("draft-uncertain", Disposition(await operation));
        await stop.WaitAsync(TimeSpan.FromSeconds(2));
        var replacementInput = new RecordingInput();
        var replacementShell = new CancellationTokenSource();
        host.Owned.Add(replacementInput); host.Owned.Add(replacementShell);
        host.Invoke("BeginInputLifetime", replacementInput, replacementShell);
        Assert.NotSame(host.Binding, host.Get("_inputLifetime"));
        Assert.Equal("draft-uncertain", Disposition(await host.Rpc(host.Request("retiring", "text"))));
        Assert.Empty(replacementInput.Bytes);
    }

    [Fact]
    public async Task ProfileMutation_DoesNotChangeFrozenSubmitSequence()
    {
        await using var host = new PromptHostFixture();
        host.Input.Written = bytes =>
        {
            if (bytes.StartsWith("<paste>"))
            {
                var path=Path.Combine(host.Root,"config.json");
                File.WriteAllText(path,File.ReadAllText(path).Replace("<submit>","CHANGED"));
                host.Observe("CONTROLLED CLI\n› text");
            }
            else host.Observe("WORKING");
        };
        Assert.Equal("submission-observed",Disposition(await host.Rpc(host.Request("frozen", "text"))));
        Assert.Equal("<paste>text</paste><submit>",Encoding.UTF8.GetString(host.Input.Bytes));
    }

    internal sealed class PromptHostFixture : IAsyncDisposable
    {
        internal static readonly string Repo = FindRepo();
        private static readonly string BridgePath = Path.Combine(Repo, "BookOfEternityGMBridge/bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net8.0/BookOfEternityGMBridge.dll");
        internal readonly Type HostType = Assembly.LoadFrom(BridgePath).GetType("BookOfEternityGMBridge.BridgeHost", true)!;
        internal readonly object Host;
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "boe-prompt-" + Guid.NewGuid().ToString("N"));
        internal readonly string Pipe = "boe-prompt-" + Guid.NewGuid().ToString("N");
        internal readonly RecordingInput Input = new();
        internal readonly CancellationTokenSource Shell = new();
        internal readonly object Binding;
        internal readonly List<IDisposable> Owned = [];
        private readonly List<Task> _clients = [];
        private readonly List<Stream> _pipes = [];
        private readonly Task _server;
        internal string Screen = "CONTROLLED CLI\n› ";
        internal string BindingId => (string?)Binding.GetType().GetProperty("Id")?.GetValue(Binding) ?? "baseline-binding";
        internal CancellationTokenSource HostCancellation => (CancellationTokenSource)Get("_cts")!;
        internal PromptHostFixture()
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root, "config.json"), JsonSerializer.Serialize(new
            {
                GmCliLaunchCommand = "controlled-cli", GmBridgePromptVisibilityTimeoutSeconds = 1,
                GmCliInputProfile = new
                {
                    IdleMarker = "CONTROLLED CLI", PromptPrefix = "› ", WorkingMarker = "WORKING",
                    PasteStart = "<paste>", PasteEnd = "</paste>", NewlineSequence = "\n", SubmitSequence = "<submit>",
                    ObservationTimeoutMilliseconds = 1000, BlockedMarkers = new[] { "AUTH", "TRUST", "UPDATE" }
                }
            }));
            Host = Activator.CreateInstance(HostType, [Root, Pipe])!;
            Binding = Invoke("BeginInputLifetime", Input, Shell)!;
            HostType.GetField("_promptScreenReader", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(Host, (Func<string>)(() => Screen));
            var status = Get("_status")!;
            status.GetType().GetProperty("Ready")!.SetValue(status, true);
            _server = (Task)Invoke("RunServerLoopAsync", HostCancellation.Token)!;
        }
        internal object Request(string id, string text = "автоматический запрос") => new
        {
            command = "dispatchPrompt", text, appendEnter = true, operationId = id,
            operationKind = "turn", operationRevision = "revision-1", inputBindingId = BindingId
        };
        internal MethodInfo? Method(string name) => HostType.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
        internal object? Get(string name) => HostType.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Host);
        internal object? Invoke(string name, params object?[] arguments)
        {
            try { return Method(name)!.Invoke(Host, arguments); }
            catch (TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
        }
        internal async Task<Stream> Connect()
        {
            // The listener, not the fixture, selects the supported transport.
            // Keep the same actual request/response and cleanup assertions on it.
            var status = Invoke("SnapshotStatus")!;
            var endpoint = status.GetType().GetProperty("TransportEndpoint")!.GetValue(status)
                as BridgeTransportEndpoint ?? throw new IOException("Actual fixture listener endpoint absent.");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var stream = await BridgeTransportConnector.ConnectAsync(endpoint, deadline.Token);
            lock (_pipes) _pipes.Add(stream);
            return stream;
        }
        internal Task<JsonElement> Rpc(object request)
        {
            var task = RpcCore(request);
            lock (_clients) _clients.Add(task);
            return task;
        }
        private async Task<JsonElement> RpcCore(object request)
        {
            using var pipe = await Connect();
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(JsonSerializer.Serialize(request));
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            var response = await reader.ReadLineAsync();
            using var json = JsonDocument.Parse(response ?? throw new IOException("Missing bridge response."));
            return json.RootElement.Clone();
        }
        internal void Observe(string screen)
        {
            Screen = screen;
            var sync = Get("_sync")!;
            lock (sync)
            {
                var field = HostType.GetField("_outputVersion", BindingFlags.Instance | BindingFlags.NonPublic)!;
                field.SetValue(Host, (long)field.GetValue(Host)! + 1);
                ((TaskCompletionSource<bool>)Get("_outputChanged")!).TrySetResult(true);
            }
        }
        public async ValueTask DisposeAsync()
        {
            Input.Release.TrySetResult(true);
            try { await Shell.CancelAsync(); } catch (ObjectDisposedException) { }
            await HostCancellation.CancelAsync();
            lock (_pipes) foreach (var pipe in _pipes) pipe.Dispose();
            Task[] tasks;
            lock (_clients) tasks = _clients.Append(_server).ToArray();
            foreach (var task in tasks)
            {
                try { await task.WaitAsync(TimeSpan.FromSeconds(6)); } catch { }
                Assert.True(task.IsCompleted, "Every owned RPC and accept task must settle.");
            }
            ((IDisposable)Host).Dispose();
            Shell.Dispose(); Input.Dispose();
            foreach (var item in Owned) item.Dispose();
            Directory.Delete(Root, true);
            Assert.False(Directory.Exists(Root));
        }
        internal static string FindRepo()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "BookOfEternityGMBridge/Program.cs"))) return d.FullName;
            throw new DirectoryNotFoundException();
        }
    }

    internal sealed class RecordingInput : Stream
    {
        private readonly MemoryStream _bytes = new();
        internal Action<string>? Written;
        internal bool Hold;
        internal bool Fail;
        internal readonly TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<bool> Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal byte[] Bytes { get { lock (_bytes) return _bytes.ToArray(); } }
        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
        {
            var failThisWrite = Fail;
            lock (_bytes) _bytes.Write(buffer, offset, failThisWrite ? Math.Min(1, count) : count);
            Written?.Invoke(Encoding.UTF8.GetString(buffer, offset, count));
            Entered.TrySetResult(true);
            if (Hold) await Release.Task; // Deliberately retains actual in-flight I/O despite cancellation.
            if (failThisWrite) throw new IOException("Controlled partial input failure.");
        }
        public override Task FlushAsync(CancellationToken token) => Task.CompletedTask;
        public override void Flush() { }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _bytes.Length;
        public override long Position { get => _bytes.Position; set => throw new NotSupportedException(); }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _bytes.Dispose(); base.Dispose(disposing); }
    }
}
