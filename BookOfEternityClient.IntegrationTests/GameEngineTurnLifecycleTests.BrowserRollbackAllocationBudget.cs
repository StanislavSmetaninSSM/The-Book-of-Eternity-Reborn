using System.Reflection;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    // Causal allocation contract on the existing complete physical proof, not
    // a new reader seam or an elapsed-time acceptance claim.
    [Fact]
    public async Task BrowserOriginalAdmission_RollbackPayloadGrowthDoesNotAllocateWholeContent()
    {
        const string logical = "game_state/core/rollback_allocation_probe.json";
        const int smallBytes = 22, largeBytes = 693766, proofsPerSample = 4, samples = 3;
        const long allowedAllocationGrowth = 128 * 1024;

        async Task<(FileSystemManager Files, PendingPlayerActionService.Staged Staged, GameEngine.PendingTurnSnapshotManifest Manifest)> Prepare(string label, int length)
        {
            var own = Path.Combine(_rootPath, "rollback-allocation-" + label);
            Directory.CreateDirectory(own);
            var files = new FileSystemManager(own, NullLogger<FileSystemManager>.Instance);
            // Counter scope must exclude optional observer/fixture-hook work.
            var collector = typeof(FileSystemManager).GetField("_browserAdmissionDiagnostic", BindingFlags.Instance | BindingFlags.NonPublic)!;
            collector.SetValue(files, null); Assert.Null(collector.GetValue(files));
            Assert.Null(typeof(FileSystemManager).GetField("_hooks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(files));
            files.EnsureDirectoryStructure();
            const string prefix = "{\"probe\":true}";
            var content = Encoding.UTF8.GetBytes(prefix + new string(' ', length - prefix.Length));
            Assert.Equal(length, content.Length);
            await files.WriteFileAtomicBytesAsync(logical, content);
            var (_, staged) = await PrepareBrowserInputStagingAsync(withRollback: true, files: files);
            var manifest = GameEngine.ValidateDetachedBrowserBinding(staged);
            Assert.True(manifest.Files.ContainsKey(logical)); Assert.True(manifest.RollbackBackups.ContainsKey(logical));
            Assert.Equal(content, File.ReadAllBytes(files.ResolvePath(manifest.Files[logical])));
            Assert.Equal(content, File.ReadAllBytes(files.ResolvePath(manifest.RollbackBackups[logical])));
            return (files, staged, manifest);
        }

        var small = await Prepare("small", smallBytes);
        var large = await Prepare("large", largeBytes);
        Assert.Equal(small.Manifest.Files.Keys.Order(), large.Manifest.Files.Keys.Order());
        Assert.Equal(small.Manifest.RollbackBackups.Keys.Order(), large.Manifest.RollbackBackups.Keys.Order());
        Assert.Equal(small.Manifest.RollbackBaselineFiles.Order(), large.Manifest.RollbackBaselineFiles.Order());
        // The only canonical content difference permitted here is probe padding.
        foreach (var key in small.Manifest.Files.Keys.Where(key => key != logical))
            Assert.Equal(File.ReadAllBytes(small.Files.ResolvePath(small.Manifest.Files[key])),
                File.ReadAllBytes(large.Files.ResolvePath(large.Manifest.Files[key])));
        foreach (var key in small.Manifest.RollbackBackups.Keys.Where(key => key != logical))
            Assert.Equal(File.ReadAllBytes(small.Files.ResolvePath(small.Manifest.RollbackBackups[key])),
                File.ReadAllBytes(large.Files.ResolvePath(large.Manifest.RollbackBackups[key])));

        async Task<long[]> Measure(FileSystemManager files, PendingPlayerActionService.Staged staged)
        {
            return await SessionOperationContext.RunParticipatingExpectedSessionAsync(files, staged.Binding.Generation, async () =>
            {
                await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
                Assert.True(lease.IsActive); Assert.Same(files, lease.Owner);
                var before = Directory.EnumerateFiles(files.GameSessionPath, "*", SearchOption.AllDirectories)
                    .ToDictionary(path => Path.GetRelativePath(files.GameSessionPath, path), File.ReadAllBytes, StringComparer.Ordinal);
                for (var warm = 0; warm < 8; warm++) InvokeHeldOriginalFullProof(files, staged, lease);
                var allocated = new long[samples];
                // No await, manual GC, output or assertions inside counter intervals.
                for (var sample = 0; sample < samples; sample++)
                {
                    var starting = GC.GetAllocatedBytesForCurrentThread();
                    for (var proof = 0; proof < proofsPerSample; proof++) InvokeHeldOriginalFullProof(files, staged, lease);
                    allocated[sample] = (GC.GetAllocatedBytesForCurrentThread() - starting) / proofsPerSample;
                }
                Assert.True(lease.IsActive);
                var after = Directory.EnumerateFiles(files.GameSessionPath, "*", SearchOption.AllDirectories)
                    .ToDictionary(path => Path.GetRelativePath(files.GameSessionPath, path), File.ReadAllBytes, StringComparer.Ordinal);
                Assert.Equal(before.Keys.Order(), after.Keys.Order());
                foreach (var key in before.Keys) Assert.Equal(before[key], after[key]);
                return allocated;
            });
        }

        var smallAllocations = await Measure(small.Files, small.Staged);
        var largeAllocations = await Measure(large.Files, large.Staged);
        var smallMedian = smallAllocations.Order().ElementAt(1);
        var largeMedian = largeAllocations.Order().ElementAt(1);
        var growth = largeMedian - smallMedian;
        _directGachaOutput?.WriteLine(JsonSerializer.Serialize(new
        {
            Qualification = "Warmed same-thread managed allocation slope on the actual complete held physical proof. Two independently owned genuine signed fixtures. Same logical inventory; only probe padding grows. No native/CPU/elapsed-time claim; no manual GC or observers.",
            SmallPayloadBytes = smallBytes, LargePayloadBytes = largeBytes, PayloadGrowthBytes = largeBytes - smallBytes,
            SnapshotCount = small.Manifest.Files.Count, RollbackCount = small.Manifest.RollbackBackups.Count,
            ProofsPerSample = proofsPerSample, Samples = samples,
            SmallAllocationsPerProof = smallAllocations, LargeAllocationsPerProof = largeAllocations,
            MedianAllocationGrowth = growth, AllowedAllocationGrowth = allowedAllocationGrowth
        }));
        Assert.True(growth <= allowedAllocationGrowth,
            $"Whole-content rollback allocation remains: payload grows {largeBytes - smallBytes}B, median full-proof managed allocation grows {growth}B (budget {allowedAllocationGrowth}B).");
    }

    [Fact]
    public async Task BrowserOriginalPendingContext_RollbackGrowthKeepsBoundedAllocationAndFreshAuthority()
    {
        const string logical="game_state/core/rollback_context_allocation_probe.json";
        const int smallBytes=64,largeBytes=8*1024*1024;
        const long allowedGrowth=1024*1024;
        async Task<(FileSystemManager Files,GameEngine Engine,PendingPlayerActionService.Staged Staged)> Prepare(string label,int length)
        {
            var root=Path.Combine(_rootPath,"browser-context-allocation-"+label);
            Directory.CreateDirectory(root);
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            var diagnostic=typeof(FileSystemManager).GetField("_browserAdmissionDiagnostic",BindingFlags.Instance|BindingFlags.NonPublic)!;
            diagnostic.SetValue(files,null);
            files.EnsureDirectoryStructure();
            const string prefix="{\"probe\":true}";
            var content=Encoding.UTF8.GetBytes(prefix+new string(' ',length-prefix.Length));
            await files.WriteFileAtomicBytesAsync(logical,content);
            var (engine,staged)=await PrepareBrowserInputStagingAsync(withRollback:true,files:files);
            return (files,engine,staged);
        }
        var small=await Prepare("small",smallBytes);
        var large=await Prepare("large",largeBytes);
        var first=GameEngine.ValidateDetachedBrowserBinding(small.Staged);
        var second=GameEngine.ValidateDetachedBrowserBinding(large.Staged);
        Assert.Equal(first.Files.Keys.Order(),second.Files.Keys.Order());
        Assert.Equal(first.RollbackBackups.Keys.Order(),second.RollbackBackups.Keys.Order());
        Assert.True(second.RollbackBackups.ContainsKey(logical));
        async Task<long> Measure((FileSystemManager Files,GameEngine Engine,PendingPlayerActionService.Staged Staged) fixture,bool drift)
        {
            var (files,engine,staged)=fixture;
            var manifest=GameEngine.ValidateDetachedBrowserBinding(staged);
            var backup=files.ResolvePath(manifest.RollbackBackups[logical]);
            string HashBackup(){using var stream=File.OpenRead(backup);return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));}
            var originalHash=HashBackup();
            return await SessionOperationContext.RunParticipatingExpectedSessionAsync(files,staged.Binding.Generation,async()=>
            {
                using var original=files.BeginBrowserOriginalOperation(staged.Binding,staged);
                var warm=await InvokePrivateTaskResultAsync(engine,"LoadValidatedPendingTurnSnapshotContextAsync",manifest,false);
                Assert.NotNull(warm);
                // Async path: the process-wide counter contains all actual
                // allocated bytes in this exclusive test, including continuation threads.
                var start=GC.GetTotalAllocatedBytes(precise:true);
                var candidate=await InvokePrivateTaskResultAsync(engine,"LoadValidatedPendingTurnSnapshotContextAsync",manifest,false);
                var allocated=GC.GetTotalAllocatedBytes(precise:true)-start;
                Assert.NotNull(candidate);Assert.Equal(originalHash,HashBackup());
                if(drift)
                {
                    // Replacing one byte preserves size but changes exact hash;
                    // the whole current context must not reuse old authority.
                    byte originalByte;
                    using(var writer=new FileStream(backup,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                    {writer.Position=writer.Length-1;originalByte=(byte)writer.ReadByte();writer.Position=writer.Length-1;writer.WriteByte(9);}
                    try
                    {
                        Assert.NotEqual(originalHash,HashBackup());
                        object? invalid=null;
                        var refusal=await Record.ExceptionAsync(async()=>
                            invalid=await InvokePrivateTaskNullableResultAsync(engine,"LoadValidatedPendingTurnSnapshotContextAsync",manifest,false));
                        Assert.True(invalid==null && (refusal==null||refusal is InvalidDataException),$"Invalid context or refusal: {refusal}");
                    }
                    finally
                    {
                        using var writer=new FileStream(backup,FileMode.Open,FileAccess.Write,FileShare.None);
                        writer.Position=writer.Length-1;writer.WriteByte(originalByte);
                    }
                    Assert.Equal(originalHash,HashBackup());
                    Assert.NotNull(await InvokePrivateTaskResultAsync(engine,"LoadValidatedPendingTurnSnapshotContextAsync",manifest,false));
                }
                return allocated;
            });
        }
        var smallAllocation=await Measure(small,false);
        var largeAllocation=await Measure(large,true);
        var growth=largeAllocation-smallAllocation;
        _directGachaOutput?.WriteLine(JsonSerializer.Serialize(new {SmallBytes=smallBytes,LargeBytes=largeBytes,
            SmallAllocatedBytes=smallAllocation,LargeAllocatedBytes=largeAllocation,Growth=growth,AllowedGrowth=allowedGrowth}));
        Assert.True(growth<=allowedGrowth,$"Browser original pending context allocates whole rollback content: small {smallAllocation}B, large {largeAllocation}B, growth {growth}B");
    }


    [Fact]
    public async Task BrowserOriginalPendingContext_ExistingPhysicalLeaseDoesNotReacquire()
    {
        var attempts=0;var armed=false;
        var root=Path.Combine(_rootPath,"existing-pending-context-lease");
        Directory.CreateDirectory(root);
        var files=new FileSystemManager(root,
            NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,
            new FileSystemManagerHooks {
                BeforeCanonicalWriteLockOpenAsync=()=>
                {
                    if(armed)Interlocked.Increment(ref attempts);
                    return Task.CompletedTask;
                }
            });
        files.EnsureDirectoryStructure();
        var (engine,staged)=await PrepareBrowserInputStagingAsync(withRollback:true,files:files);
        var manifest=GameEngine.ValidateDetachedBrowserBinding(staged);
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(files,staged.Binding.Generation,async()=>
        {
            using var original=files.BeginBrowserOriginalOperation(staged.Binding,staged);
            await using var lease=await files.AcquireCanonicalWriteLeaseAsync();
            object? context=null;Exception? refusal=null;
            armed=true;
            try { context=await InvokePrivateTaskNullableResultAsync(engine,"LoadValidatedPendingTurnSnapshotContextAsync",manifest,false); }
            catch(Exception failure){refusal=failure;}
            finally{armed=false;}
            Assert.True(lease.IsActive);
            Assert.True(context!=null && refusal==null && attempts==0,
                $"Already-held original context made {attempts} physical constructor attempts: {refusal}");
            return true;
        });
    }

}
