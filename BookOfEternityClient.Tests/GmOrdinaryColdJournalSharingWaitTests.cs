using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryColdJournalSharingWaitTests
{
    [Theory]
    [InlineData("v1","journal",false)]
    [InlineData("v1","target",false)]
    [InlineData("v3","journal",false)]
    [InlineData("v3","target",false)]
    [InlineData("v1","journal",true)]
    [InlineData("v3","target",true)]
    public async Task ColdOrdinaryAcquisitionWaitsOnOriginalJournalBeforeRecoveryEffects(string version,string held,bool cancel)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-cold-journal-held-"+Guid.NewGuid().ToString("N"));
        try
        {
            PortableLoadFixtureState? expected=null;
            FileSystemManager seed;
            string generationId;
            string target;
            byte[] oldGeneration;
            if(version=="v1")
            {
                seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
                seed.EnsureDirectoryStructure();
                await using(var initial=await seed.AcquireCanonicalWriteLeaseAsync())
                    generationId=seed.GetOrCreateSessionGeneration(initial);
                File.WriteAllBytes(Path.Combine(root,"replace"),[0xEF,0xBB,0xBF,0xFF]);
                File.WriteAllBytes(Path.Combine(root,"delete"),[]);
                target=Path.Combine(root,"replace");
            }
            else
            {
                expected=await PortableLoadFixture.CreateAsync(root);
                seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
                generationId="0123456789abcdef0123456789abcdef";
                target=seed.ResolvePath("lore/cold-first.bin");
            }
            oldGeneration=File.ReadAllBytes(seed.SessionGenerationPath);
            await InterruptOriginalPublisher(root,version,generationId);
            var active=Path.Combine(seed.RuntimeRootPath,"trusted-local-publication-v1/active.json");
            var originalJournal=File.ReadAllBytes(active);
            var selected=held=="journal"?active:target;
            var heldBytes=File.ReadAllBytes(selected);
            var reached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int recoveryEffects=0;
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,
                new FileSystemManagerHooks{
                    AfterCanonicalWriteLockOpenedAsync=()=>{reached.TrySetResult();return Task.CompletedTask;},
                    LocalPublicationRecoveryObserver=(_,__)=>Interlocked.Increment(ref recoveryEffects)
                });
            using var holder=new FileStream(selected,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            var conflict=Assert.ThrowsAny<IOException>(()=>
            {using var independent=new FileStream(selected,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
            Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
            using var token=new CancellationTokenSource();
            Task pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(async()=>{
                await using var acquired=await files.AcquireCanonicalWriteLeaseAsync(cancellationToken:token.Token);
            });
            try
            {
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await Task.Delay(TimeSpan.FromSeconds(3));
                Assert.False(pending.IsCompleted);Assert.Equal(0,recoveryEffects);
                holder.Position=0;var observed=new byte[heldBytes.Length];holder.ReadExactly(observed);Assert.Equal(heldBytes,observed);
                if(held!="journal")Assert.Equal(originalJournal,File.ReadAllBytes(active));
                if(cancel)
                {
                    token.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
                    Assert.Equal(0,recoveryEffects);
                }
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(25)));
            }
            if(cancel)
            {
                Assert.Equal(originalJournal,File.ReadAllBytes(active));
                // A distinct explicitly requested cold acquisition settles the
                // still-original durable intent after the held name releases.
                await using var later=await seed.AcquireCanonicalWriteLeaseAsync();
            }
            else
            {
                await pending.WaitAsync(TimeSpan.FromSeconds(25));
                Assert.True(recoveryEffects>0);
            }
            Assert.False(File.Exists(active));
            Assert.Equal(oldGeneration,File.ReadAllBytes(seed.SessionGenerationPath));
            if(expected!=null)
                Assert.Equal(expected.Before.OrderBy(x=>x.Key,StringComparer.Ordinal),
                    PortableLoadFixture.Snapshot(seed.GameSessionPath).OrderBy(x=>x.Key,StringComparer.Ordinal));
            else
            {
                Assert.Equal(new byte[]{0xEF,0xBB,0xBF,0xFF},File.ReadAllBytes(target));
                Assert.False(File.Exists(Path.Combine(root,"create")));
                Assert.Empty(File.ReadAllBytes(Path.Combine(root,"delete")));
            }
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    private static async Task InterruptOriginalPublisher(string root,string version,string generationId)
    {
        var assembly=typeof(GmOrdinaryColdJournalSharingWaitTests).Assembly.Location;
        var start=new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH")??"dotnet")
        {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        const long heap=768L*1024*1024;
        foreach(var arg in new[]{"exec","--runtimeconfig",Path.ChangeExtension(assembly,".runtimeconfig.json"),
            "--depsfile",Path.ChangeExtension(assembly,".deps.json"),typeof(PortableStorageCrashHost.Program).Assembly.Location,
            root,version=="v1"?generationId:heap.ToString(),version=="v1"?"publish":"load-publish",
            version=="v1"?"MemberPublished":"MemberPublished|@first"})start.ArgumentList.Add(arg);
        if(version=="v3")start.Environment["DOTNET_GCHeapHardLimit"]="0x30000000";
        using var process=Process.Start(start)??throw new InvalidOperationException("Owned crash fixture absent.");
        var stderr=process.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(65));
        try
        {
            if(version=="v1")
            {
                var output=process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync(timeout.Token);
                Assert.True(process.ExitCode==73,await output+await stderr);
            }
            else
            {
                var line=await process.StandardOutput.ReadLineAsync().WaitAsync(timeout.Token);
                Assert.False(string.IsNullOrEmpty(line), "Owned Load crash child did not announce an exact cut.");
                using var report=JsonDocument.Parse(line!);
                Assert.Equal("CutReady",report.RootElement.GetProperty("Phase").GetString());
                Assert.Equal("MemberPublished",report.RootElement.GetProperty("Cut").GetString());
                Assert.False(process.HasExited);
                process.Kill(entireProcessTree:true);
                await process.WaitForExitAsync(timeout.Token);
            }
        }
        finally
        {
            if(!process.HasExited){process.Kill(entireProcessTree:true);await process.WaitForExitAsync();}
        }
    }
}
