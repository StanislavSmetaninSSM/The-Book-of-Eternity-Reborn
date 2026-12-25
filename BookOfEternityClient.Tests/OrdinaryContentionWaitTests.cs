using System.Diagnostics;
using BookOfEternityClient.Core;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class OrdinaryContentionWaitTests
{
    [Fact]
    public void ScheduleIncreasesAndSaturatesPerOriginalWait()
    {
        var wait=new OrdinaryContentionWait();
        var expected=new[]{1000,2000,4000,8000,16000,32000,60000,60000};
        Assert.Equal(expected,expected.Select(_=>(int)wait.NextDelay().TotalMilliseconds));
        Assert.Equal(TimeSpan.FromSeconds(1),new OrdinaryContentionWait().NextDelay());
    }

    [Fact]
    public async Task ExactHeldFileWaitsPastOldBudgetAndReadsOnlyOnceWithoutReplay()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var folder=Directory.CreateTempSubdirectory("boe-common-contention-");
        try
        {
            var path=Path.Combine(folder.FullName,"owned.txt");
            const string source="неизменные данные";
            File.WriteAllText(path,source);
            using var holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            var conflict=Assert.ThrowsAny<IOException>(()=>{using var other=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);});
            Assert.True(OrdinaryContentionWait.IsSharingFailure(conflict));
            // Real constructor provenance, not merely a numerically identical
            // exception from a later body, plus independently qualified rollback.
            var tagged=Assert.ThrowsAny<IOException>(()=>{using var other=OrdinaryContentionWait.OpenPublicationFile(path,FileMode.Open,FileAccess.Read,FileShare.Read);});
            Assert.True(OrdinaryContentionWait.IsPublicationConstructorSharing(tagged));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,conflict),0,20));
            Assert.True(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,tagged),100,20));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.Committed,null,tagged),0,20));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.Uncertain,null,tagged),0,20));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,new UnauthorizedAccessException()),100,20));
            var attempts=0;var retries=0;var reads=0;var pulses=0;
            var wait=new OrdinaryContentionWait();
            var started=Stopwatch.StartNew();
            var pending=wait.OpenFileAsync(
                ()=>{Interlocked.Increment(ref attempts);return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);},
                ()=>{Interlocked.Increment(ref retries);return Task.CompletedTask;},
                keepAlive:()=>{Interlocked.Increment(ref pulses);return Task.CompletedTask;});
            await Task.Delay(TimeSpan.FromSeconds(3.2));
            Assert.False(pending.IsCompleted);
            holder.Dispose();
            using var opened=await pending.WaitAsync(TimeSpan.FromSeconds(8));
            using var reader=new StreamReader(opened);
            Interlocked.Increment(ref reads);
            Assert.Equal(source,await reader.ReadToEndAsync());
            Assert.Equal(1,reads);
            Assert.Equal(attempts-1,retries);
            Assert.InRange(attempts,2,5);
            Assert.True(pulses>=1,"Original progress should continue during multi-second wait without another constructor.");
            Assert.True(started.Elapsed>=TimeSpan.FromSeconds(3));
        }
        finally{folder.Delete(true);}
    }

    [Fact]
    public async Task PermanentFailureAndCancellationDoNotIssueFurtherAttempts()
    {
        var wait=new OrdinaryContentionWait();
        var attempts=0;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>wait.OpenFileAsync(
            ()=>{attempts++;throw new UnauthorizedAccessException("independent permanent access refusal");}));
        Assert.Equal(1,attempts);
        using var cts=new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>wait.OpenFileAsync(
            ()=>{attempts++;throw new InvalidOperationException("No access attempt after cancellation");},token:cts.Token));
        Assert.Equal(1,attempts);
        Assert.False(OrdinaryContentionWait.IsSharingFailure(new IOException("not a sharing error")));
    }

    [Fact]
    public async Task CancellationDuringExactRealHoldStopsWithoutOpeningAfterRelease()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var folder=Directory.CreateTempSubdirectory("boe-common-cancel-");
        try
        {
            var path=Path.Combine(folder.FullName,"owned.txt");File.WriteAllText(path,"current");
            using var holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            using var cts=new CancellationTokenSource();
            var attempted=0;var firstBusy=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var wait=new OrdinaryContentionWait();
            var pending=wait.OpenFileAsync(()=>{Interlocked.Increment(ref attempted);return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);},
                ()=>{firstBusy.TrySetResult();return Task.CompletedTask;},token:cts.Token);
            await firstBusy.Task.WaitAsync(TimeSpan.FromSeconds(2));
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending);
            var settled=Volatile.Read(ref attempted);
            holder.Dispose();
            Assert.Equal(settled,Volatile.Read(ref attempted));
            Assert.Equal("current",File.ReadAllText(path));
        }
        finally{folder.Delete(true);}
    }
}
