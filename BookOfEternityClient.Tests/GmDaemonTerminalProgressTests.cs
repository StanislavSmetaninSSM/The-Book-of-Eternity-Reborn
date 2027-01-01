using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmDaemonTerminalProgressTests
{
    [Theory]
    [InlineData(4097L)]
    [InlineData(1_073_741_825L)]
    public async Task ActualHelperTerminalProgressProjectsOnlyFreshLengthAndTimestamp(long length)
    {
        var root = Directory.CreateTempSubdirectory("boe-terminal-progress-");
        try
        {
            var files = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            const string path = "lore/progress.bin";
            var payload = files.ResolvePath(path);
            using (var stream = File.Create(payload)) stream.SetLength(length);
            var opaque = files.ResolvePath("game_state/control/pending_turn_snapshot/lore/progress.bin");
            Directory.CreateDirectory(Path.GetDirectoryName(opaque)!);
            using (var stream = File.Create(opaque)) stream.SetLength(length);
            var scratch = files.ResolvePath("output/partial.TMP");
            using (var stream = File.Create(scratch)) stream.SetLength(length);
            await File.WriteAllTextAsync(files.ResolvePath("output/narrative_response.json"), "{}");

            var before = GC.GetTotalAllocatedBytes(precise: true);
            var first = await RequestAsync(files, """{"action":"terminal-progress"}""", expectSuccess: true);
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            Assert.True(allocated < 16 * 1024 * 1024, $"Unexpected terminal progress allocations: {allocated}.");
            var rows = first.GetProperty("files").EnumerateArray().ToArray();
            Assert.Equal(new[] { "output/narrative_response.json", path },
                rows.Select(row => row.GetProperty("path").GetString()));
            Assert.All(rows, row => Assert.Equal(3, row.EnumerateObject().Count()));
            Assert.Equal(length, rows[1].GetProperty("length").GetInt64());
            var oldTime = File.GetLastWriteTimeUtc(payload);
            Assert.Equal(oldTime.Ticks, rows[1].GetProperty("lastWriteUtcTicks").GetInt64());
            if (length == 4097)
            {
                var scoped = await RequestAsync(files, JsonSerializer.Serialize(new
                {
                    action = "terminal-progress",
                    terminalWait = new { actionId = Guid.NewGuid().ToString("N"),
                        generation = first.GetProperty("generation").GetString() }
                }), expectSuccess: true);
                // The optional identity is refusal annotation, not authority or
                // a selector. Outside terminalProcessing it projects the very
                // same already-admitted fresh metadata as the fixed request.
                Assert.Equal(first.GetProperty("generation").GetString(), scoped.GetProperty("generation").GetString());
                Assert.Equal(first.GetProperty("files").GetRawText(), scoped.GetProperty("files").GetRawText());
            }

            // A same-length write-time change must be observed without rereading its content.
            File.SetLastWriteTimeUtc(payload, oldTime.AddMinutes(1));
            var timeOnly = await RequestAsync(files, """{"action":"terminal-progress"}""", expectSuccess: true);
            Assert.Equal(length, timeOnly.GetProperty("files")[1].GetProperty("length").GetInt64());
            Assert.Equal(File.GetLastWriteTimeUtc(payload).Ticks,
                timeOnly.GetProperty("files")[1].GetProperty("lastWriteUtcTicks").GetInt64());
            Assert.NotEqual(oldTime.Ticks, timeOnly.GetProperty("files")[1].GetProperty("lastWriteUtcTicks").GetInt64());

            using (var stream = File.OpenWrite(payload)) stream.SetLength(length + 1);
            var changed = await RequestAsync(files, """{"action":"terminal-progress"}""", expectSuccess: true);
            Assert.Equal(length + 1, changed.GetProperty("files")[1].GetProperty("length").GetInt64());
            Assert.Equal(first.GetProperty("generation").GetString(), changed.GetProperty("generation").GetString());
            if (length == 4097 && OperatingSystem.IsLinux())
            {
                const string marker = "game_state/control/validation_repair_request.json";
                const string repairProbe = """{"action":"repair-marker"}""";
                var absent = await RequestAsync(files, repairProbe, expectSuccess: true);
                Assert.Equal("Missing", absent.GetProperty("files")[0].GetProperty("kind").GetString());
                Assert.False(absent.TryGetProperty("deferred", out _));
                await File.WriteAllTextAsync(files.ResolvePath(marker), """{"fixture":true}""");
                var seen = await RequestAsync(files, repairProbe, expectSuccess: true);
                Assert.Equal(first.GetProperty("generation").GetString(), seen.GetProperty("generation").GetString());
                var row = Assert.Single(seen.GetProperty("files").EnumerateArray());
                Assert.Equal(marker, row.GetProperty("path").GetString());
                Assert.Equal("File", row.GetProperty("kind").GetString());
                Assert.Equal("""{"fixture":true}""", Encoding.UTF8.GetString(Convert.FromBase64String(row.GetProperty("bytes").GetString()!)));
            }

        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task FixedIdleObservationDefersExactStoppedMainOwnerSharingBeforeAnyData()
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-idle-load-guard-");
        try
        {
            var files = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            string generation;
            await using (var bootstrap = await files.AcquireCanonicalWriteLeaseAsync())
                generation = files.GetOrCreateSessionGeneration(bootstrap);
            var identity = new GmSessionRunIdentity(files.BasePath, Guid.NewGuid().ToString("N"),
                generation, 1, GmSessionRunBackend.LinuxSupervisor, Guid.NewGuid().ToString("N"), "fixture-boot");
            var stopped = new GmSessionRunRecord(1, identity, GmSessionRunDisposition.Stopped,
                new(identity, GmSessionRunStopKind.OwnedScopeEmpty, identity.BootId));
            var recordPath = Path.Combine(root.FullName, ".boe_runtime", "gm-runs", "main.json");
            Directory.CreateDirectory(Path.GetDirectoryName(recordPath)!);
            var record = GmSessionRunRecordCodec.Encode(stopped);
            File.WriteAllBytes(recordPath, record);
            using (var held = await GmMainOwnerGuard.AcquireAsync(files.BasePath, attempts: 1))
            {
                // Prove the actual ordinary file constructor refuses sharing.
                var guardPath = Path.Combine(root.FullName, ".boe_runtime", "locks", "gm-main-owner.lock");
                var busy = Assert.Throws<IOException>(() =>
                {
                    using var other = new FileStream(guardPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                });
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(busy));
                using var output = new MemoryStream();
                Assert.Equal(0, await GmMainParticipatingControl.RunIdleObservationAsync(files, output));
                output.Position = 0;
                using var message = JsonDocument.Parse(await new StreamReader(output).ReadLineAsync()
                    ?? throw new InvalidDataException("Idle deferral missing."));
                Assert.True(message.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("idle-deferred-before-admission", message.RootElement.GetProperty("state").GetString());
                Assert.Equal(2, message.RootElement.EnumerateObject().Count());
                Assert.Equal(record, File.ReadAllBytes(recordPath));
            }
            // Release of the local guard alone is not a Running replacement
            // receipt. The exact stopped A still admits no daemon observation.
            using var next = new MemoryStream();
            Assert.Equal(0, await GmMainParticipatingControl.RunIdleObservationAsync(files, next));
            next.Position = 0;
            using var fresh = JsonDocument.Parse(await new StreamReader(next).ReadLineAsync()
                ?? throw new InvalidDataException("Fresh idle deferral missing."));
            Assert.Equal("idle-deferred-before-admission", fresh.RootElement.GetProperty("state").GetString());
            Assert.Equal(2, fresh.RootElement.EnumerateObject().Count());
            Assert.Equal(record, File.ReadAllBytes(recordPath));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task FixedIdleObservationShowsBusyWithoutDataThenFreshPendingUnderSameGeneration()
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-fixed-idle-observation-");
        try
        {
            var files = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            string generation;
            await using (var bootstrap = await files.AcquireCanonicalWriteLeaseAsync())
                generation = files.GetOrCreateSessionGeneration(bootstrap);
            async Task<JsonElement> ObserveAsync()
            {
                using var output = new MemoryStream();
                Assert.Equal(0, await GmMainParticipatingControl.RunIdleObservationAsync(files, output));
                output.Position = 0;
                using var message = JsonDocument.Parse(await new StreamReader(output).ReadLineAsync() ??
                    throw new InvalidDataException("Fixed observation reply missing."));
                var result = message.RootElement.Clone();
                Assert.True(result.GetProperty("ok").GetBoolean());
                Assert.True(result.GetProperty("localScopeCompleted").GetBoolean());
                Assert.False(result.GetProperty("closeObserved").GetBoolean());
                return result;
            }

            var empty = (await ObserveAsync()).GetProperty("observation");
            Assert.Equal(generation, empty.GetProperty("generation").GetString());
            Assert.False(empty.GetProperty("hasPending").GetBoolean());
            Assert.False(empty.GetProperty("statusExists").GetBoolean());
            var session = Guid.NewGuid().ToString("D");
            var id = Guid.NewGuid().ToString("N");
            var request = files.ResolvePath("input/turn_request.json");
            var status = files.ResolvePath("game_state/control/gm_daemon_status.json");
            Directory.CreateDirectory(Path.GetDirectoryName(status)!);
            await File.WriteAllTextAsync(status, "{}");
            var json = JsonSerializer.Serialize(new { sessionId = session, requestId = id, turnNumber = 2 });
            await File.WriteAllTextAsync(request, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            using (var writer = new FileStream(Path.Combine(root.FullName, ".boe_runtime", "locks", "canonical-write.lock"),
                FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var deferred = await ObserveAsync();
                Assert.Equal("idle-deferred", deferred.GetProperty("state").GetString());
                Assert.Equal(JsonValueKind.Null, deferred.GetProperty("observation").ValueKind);
            }

            var seen = await ObserveAsync();
            Assert.Equal("idle-observed", seen.GetProperty("state").GetString());
            var data = seen.GetProperty("observation");
            Assert.Equal(generation, data.GetProperty("generation").GetString());
            Assert.True(data.GetProperty("hasPending").GetBoolean());
            Assert.True(data.GetProperty("statusExists").GetBoolean());
            Assert.Equal($"{session}|{id}|2", data.GetProperty("turnKey").GetString());

            var replacement = Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(request, json.Replace(id, replacement, StringComparison.Ordinal));
            Assert.Equal($"{session}|{replacement}|2",
                (await ObserveAsync()).GetProperty("observation").GetProperty("turnKey").GetString());
            await File.WriteAllTextAsync(request, json.Replace("requestId", "RequestId", StringComparison.Ordinal));
            var nonCanonical = (await ObserveAsync()).GetProperty("observation");
            Assert.True(nonCanonical.GetProperty("hasPending").GetBoolean());
            Assert.Equal(JsonValueKind.Null, nonCanonical.GetProperty("turnKey").ValueKind);

            // GameLoop can retain a legitimate non-GUID session identifier
            // (including a loaded game). The observed key must remain exact
            // across this real fixed observer, not fall into the unkeyed route.
            foreach (var restoredSession in new[] { "seeded_live_mortal_99c1d267814e4e22bbaf9a3b9a439268", "История_Олдервуда" })
            {
                await File.WriteAllTextAsync(request, JsonSerializer.Serialize(new
                    { sessionId = restoredSession, requestId = id, turnNumber = 43 }));
                var restored = (await ObserveAsync()).GetProperty("observation");
                Assert.True(restored.GetProperty("hasPending").GetBoolean());
                Assert.Equal($"{restoredSession}|{id}|43", restored.GetProperty("turnKey").GetString());
            }
            foreach (var ambiguousSession in new[] { "", " leading", "trailing ", "bad|id", "bad\nkey", "bad\u0000key" })
            {
                await File.WriteAllTextAsync(request, JsonSerializer.Serialize(new
                    { sessionId = ambiguousSession, requestId = id, turnNumber = 43 }));
                var ambiguous = (await ObserveAsync()).GetProperty("observation");
                Assert.True(ambiguous.GetProperty("hasPending").GetBoolean());
                Assert.Equal(JsonValueKind.Null, ambiguous.GetProperty("turnKey").ValueKind);
            }
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("""{"action":"terminal-progress","paths":["output/a"]}""")]
    [InlineData("""{"action":"terminal-progress","trees":["lore"]}""")]
    [InlineData("""{"action":"terminal-progress","bytes":"AA=="}""")]
    [InlineData("""{"action":"terminal-progress","generation":"deadbeef"}""")]
    [InlineData("""{"action":"terminal-progress","action":"terminal-progress"}""")]
    [InlineData("""{"action":"terminal-progress","terminalWait":null}""")]
    [InlineData("""{"action":"terminal-progress","terminalWait":null,"terminalWait":null}""")]
    [InlineData("""{"action":"terminal-progress","TerminalWait":{"actionId":"1bc935c29a674170a17ac395ebe74a2a","generation":"51991a122662438794e0ece790a3faba"}}""")]
    [InlineData("""{"action":"terminal-progress","terminalWait":{"actionId":"1bc935c29a674170a17ac395ebe74a2a","generation":"51991a122662438794e0ece790a3faba","paths":["lore"]}}""")]
    [InlineData("""{"action":"terminal-progress","terminalWait":{"actionId":"1bc935c29a674170a17ac395ebe74a2a","actionId":"1bc935c29a674170a17ac395ebe74a2a","generation":"51991a122662438794e0ece790a3faba"}}""")]
    [InlineData("""{"action":"terminal-progress","terminalWait":{"actionId":"invalid","generation":"51991a122662438794e0ece790a3faba"}}""")]
    [InlineData("""{"action":"repair-marker","paths":["lore/wrong.json"]}""")]
    [InlineData("""{"action":"repair-marker","generation":"foreign"}""")]
    [InlineData("""{"action":"repair-marker","action":"repair-marker"}""")]
    public async Task ActualHelperTerminalProgressRefusesMixedSelectors(string request)
    {
        var root = Directory.CreateTempSubdirectory("boe-terminal-progress-refusal-");
        try
        {
            var files = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            var response = await RequestAsync(files, request, expectSuccess: false);
            Assert.False(response.GetProperty("ok").GetBoolean());
            Assert.True(response.GetProperty("daemonReadRefused").GetBoolean());
            Assert.False(response.TryGetProperty("length", out _));
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("scoped")]
    [InlineData("control")]
    [InlineData("length")]
    [InlineData("temp")]
    [InlineData("escape")]
    [InlineData("duplicate")]
    [InlineData("lost")]
    public async Task ScriptWatcherKeepsProgressAndRejectsMalformedOrLostMetadata(string scenario)
    {
        var repo=TestRepoPaths.RepoRoot;
        var start=new ProcessStartInfo("pwsh")
        {
            UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(var arg in new[]{"-NoProfile","-File",
            Path.Combine(repo,"tests/fixtures/ProductionMain/daemon-terminal-progress.ps1"),
            "-RepoRoot",repo,"-Scenario",scenario})start.ArgumentList.Add(arg);
        using var process=Process.Start(start)!;
        var stdout=process.StandardOutput.ReadToEndAsync();
        var stderr=process.StandardError.ReadToEndAsync();
        // The valid fixture exercises the complete 25-case source cohort before
        // checking the watch projection; an exact standalone run took 15.6s even
        // after immutable AST reuse. This is a test process guard, not a GM timeout.
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(scenario == "valid" ? 45 : 12));
        Assert.True(process.ExitCode==0,(await stdout)+(await stderr));
    }

    private static async Task<JsonElement> RequestAsync(FileSystemManager files, string request, bool expectSuccess)
    {
        var bytes = Encoding.UTF8.GetBytes(request);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var transfer = Guid.NewGuid().ToString("N");
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        await MainOperationReader.WriteAsync(input, new { sequence=1,action="daemon-request-begin",transfer,length=bytes.Length,hash }, default);
        await MainOperationReader.WriteAsync(input, new { sequence=2,action="daemon-request-chunk",transfer,offset=0,bytes=Convert.ToBase64String(bytes) }, default);
        await MainOperationReader.WriteAsync(input, new { sequence=3,action="daemon-request-end",transfer }, default);
        if (expectSuccess)
            await MainOperationReader.WriteAsync(input, new { sequence=4,action="daemon-response-chunk",transfer,offset=0 }, default);
        await MainOperationReader.WriteAsync(input, new { sequence=expectSuccess ? 5 : 4,action="close",outcome=0 }, default);
        input.Position=0;
        Assert.Equal(0, await GmMainParticipatingControl.RunAsync(files,input,output));
        output.Position=0;
        var reader = new MainOperationReader(output);
        for (var i=0;i<3;i++)
            Assert.True((await reader.ReadAsync<JsonElement>(default)).GetProperty("ok").GetBoolean());
        var header=await reader.ReadAsync<JsonElement>(default);
        JsonElement response=header;
        if (expectSuccess)
        {
            Assert.True(header.GetProperty("ok").GetBoolean());
            var length=header.GetProperty("length").GetInt64();
            Assert.InRange(length,1,4096);
            var chunk=await reader.ReadAsync<JsonElement>(default);
            Assert.True(chunk.GetProperty("complete").GetBoolean());
            var body=Convert.FromBase64String(chunk.GetProperty("bytes").GetString()!);
            Assert.Equal(length,body.LongLength);
            Assert.Equal(header.GetProperty("hash").GetString(),Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant());
            using var json=JsonDocument.Parse(body);
            response=json.RootElement.Clone();
            Assert.True(response.GetProperty("matches").GetBoolean());
        }
        var close=await reader.ReadAsync<JsonElement>(default);
        Assert.True(close.GetProperty("ok").GetBoolean());
        Assert.True(close.GetProperty("localScopeCompleted").GetBoolean());
        Assert.Equal(output.Length, output.Position);
        return response;
    }
}
