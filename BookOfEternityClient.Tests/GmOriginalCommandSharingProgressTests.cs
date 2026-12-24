using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOriginalCommandSharingProgressTests
{
    private const string Member="game_state/control/held_command.txt";
    private static string Helper=>Path.Combine(AppContext.BaseDirectory,"Launcher","gm_main_operation.ps1");
    private static Process Start(string executable,params string[] args)
    {
        var info=new ProcessStartInfo(executable){UseShellExecute=false,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return Process.Start(info)!;
    }
    private static async Task WaitMarker(string path,Process process)
    {
        var elapsed=Stopwatch.StartNew();
        while(!File.Exists(path))
        {
            Assert.False(process.HasExited,"Original process ended before Ready.");
            Assert.True(elapsed.Elapsed<TimeSpan.FromSeconds(25),"Original Ready was not reached.");
            await Task.Delay(40);
        }
    }
    private static void ProveSharing(string path)
    {
        var failure=Assert.ThrowsAny<IOException>(()=>{using var independent=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);});
        Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(failure));
    }
    [Theory]
    [InlineData("target")]
    [InlineData("canonical")]
    [InlineData("close")]
    [InlineData("main-record")]
    [InlineData("main-record-close")]
    [InlineData("main-record-replaced")]
    [InlineData("snapshot-target")]
    [InlineData("snapshot-canonical")]
    public async Task PowerShellOriginalAppendWaitsBeyondQuietBudgetAfterReady(string phase)
    {
        var snapshot=phase.StartsWith("snapshot-",StringComparison.Ordinal);
        var canonicalLock=phase is not ("target" or "snapshot-target");
        var closeHold=phase is "close" or "main-record-close";
        var mainRecordHold=phase.StartsWith("main-record",StringComparison.Ordinal);
        var substitute=phase=="main-record-replaced";
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Directory.CreateTempSubdirectory("boe-command-sharing-");
        try
        {
            var files=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance);files.EnsureDirectoryStructure();
            await files.WriteFileAtomicBytesAsync(Member,Encoding.UTF8.GetBytes("first\n"));
            var target=files.ResolvePath(Member);
            var record=Path.Combine(root.FullName,".boe_runtime","gm-runs","main.json");
            byte[]? originalRecord=null,foreignRecord=null;
            if(mainRecordHold)
            {
                string generation;
                await using(var initial=await files.AcquireCanonicalWriteLeaseAsync())
                    generation=files.GetOrCreateSessionGeneration(initial);
                var backend=OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor;
                var identity=new GmSessionRunIdentity(files.BasePath,Guid.NewGuid().ToString("N"),generation,1,
                    backend,Guid.NewGuid().ToString("N"),"fixture-boot");
                var foreign=identity with{RunId=Guid.NewGuid().ToString("N"),Epoch=2};
                originalRecord=GmSessionRunRecordCodec.Encode(new(1,identity,GmSessionRunDisposition.Stopped,
                    new(identity,GmSessionRunStopKind.OwnedScopeEmpty,identity.BootId)));
                foreignRecord=GmSessionRunRecordCodec.Encode(new(1,foreign,GmSessionRunDisposition.Stopped,
                    new(foreign,GmSessionRunStopKind.OwnedScopeEmpty,foreign.BootId)));
                Directory.CreateDirectory(Path.GetDirectoryName(record)!);
                File.WriteAllBytes(record,originalRecord);
            }
            var ready=Path.Combine(root.FullName,"ready.marker");
            var marker=Path.Combine(root.FullName,"holder.marker");
            var script=Path.Combine(root.FullName,"command.ps1");
            await File.WriteAllTextAsync(script,"""
                param([string]$Helper,[string]$Session,[string]$Ready,[string]$Marker,[string]$Target,[string]$Phase)
                $ErrorActionPreference='Stop'
                . $Helper
                $script:count=0
                $script:ctx=$null
                Invoke-GmParticipatingConsumer $Session {
                    $script:ctx=$global:BoeMainOperationContext
                    $script:count++
                    if($Phase -cin @('close','main-record-close')){Write-GmCanonicalText $Session $Target 'second' -Append}
                    [IO.File]::WriteAllText($Ready,'ready')
                    $w=[Diagnostics.Stopwatch]::StartNew()
                    while(!(Test-Path -LiteralPath $Marker)){
                        if($w.Elapsed.TotalSeconds -ge 25){throw 'holder not reached'}
                        Start-Sleep -Milliseconds 30
                    }
                    if($Phase.StartsWith('snapshot-')){
                        $r=Invoke-GmDaemonStorageRequest @{action='snapshot';paths=@('game_state/control/held_command.txt');digestPaths=@();trees=@();expected=@{};generation=$null}
                        if(!$r.matches -or $r.files.Count -ne 1 -or $r.files[0].path -cne 'game_state/control/held_command.txt' -or
                            [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($r.files[0].bytes)) -cne "first`n"){throw 'Original snapshot changed'}
                    }elseif($Phase -cnotin @('close','main-record-close')){Write-GmCanonicalText $Session $Target 'second' -Append}
                } | Out-Null
                @{bodyCount=$script:count;sequence=$script:ctx.sequence;lost=$script:ctx.lost;
                    localScopeCompleted=$script:ctx.localScopeCompleted}|ConvertTo-Json -Compress
                """);
            using var process=Start(OperatingSystem.IsWindows()?"pwsh.exe":"pwsh","-NoProfile","-File",script,Helper,files.GameSessionPath,ready,marker,target,phase);
            var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
            try
            {
                await WaitMarker(ready,process);
                var heldPath=mainRecordHold?record:canonicalLock?files.CanonicalWriteLockPath:target;
                using(var holder=new FileStream(heldPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    ProveSharing(heldPath);
                    await File.WriteAllTextAsync(marker,"held");
                    await Task.Delay(TimeSpan.FromSeconds(substitute?3:13));
                    Assert.False(process.HasExited);
                    if(canonicalLock)Assert.Equal(closeHold?"first\nsecond"+Environment.NewLine:"first\n",await File.ReadAllTextAsync(target));
                    else {holder.Position=0;var bytes=new byte[6];holder.ReadExactly(bytes);Assert.Equal("first\n",Encoding.UTF8.GetString(bytes));Assert.Equal(-1,holder.ReadByte());}
                    if(mainRecordHold)
                    {
                        holder.Position=0;var actual=new byte[originalRecord!.Length];holder.ReadExactly(actual);
                        Assert.Equal(originalRecord,actual);Assert.Equal(-1,holder.ReadByte());
                        if(substitute){holder.Position=0;holder.SetLength(0);holder.Write(foreignRecord!);holder.Flush(true);}
                    }
                }
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
                if(substitute)
                {
                    Assert.NotEqual(0,process.ExitCode);
                    Assert.Equal("first\n",await File.ReadAllTextAsync(target));
                    Assert.Equal(foreignRecord,File.ReadAllBytes(record));
                    return;
                }
                Assert.True(process.ExitCode==0,await stderr);
                using var receipt=JsonDocument.Parse((await stdout).Trim());
                Assert.Equal(1,receipt.RootElement.GetProperty("bodyCount").GetInt32());
                Assert.Equal(snapshot?5:2,receipt.RootElement.GetProperty("sequence").GetInt64());
                Assert.False(receipt.RootElement.GetProperty("lost").GetBoolean());
                Assert.True(receipt.RootElement.GetProperty("localScopeCompleted").GetBoolean());
                Assert.Equal(snapshot?"first\n":"first\nsecond"+Environment.NewLine,await File.ReadAllTextAsync(target));
                if(mainRecordHold)Assert.Equal(originalRecord,File.ReadAllBytes(record));
            }
            finally
            {
                if(!process.HasExited){try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));}
                    catch(TimeoutException){process.Kill(entireProcessTree:true);await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}}
                await Task.WhenAll(stdout,stderr).WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        finally{root.Delete(true);}
    }

    [Theory]
    [InlineData("init-canonical")]
    [InlineData("init-config")]
    [InlineData("init-generation")]
    [InlineData("read-target")]
    [InlineData("write-target")]
    public async Task DedicatedHelperOriginalAdmissionAndCommandWaitBeyondQuietBudget(string phase)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Directory.CreateTempSubdirectory("boe-dedicated-sharing-");
        try
        {
            var files=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance);files.EnsureDirectoryStructure();
            string generation;
            const string target="output/dedicated-sharing.json";
            var original=Encoding.UTF8.GetBytes("{\"value\":\"original\"}");
            await using(var initial=await files.AcquireCanonicalWriteLeaseAsync())
            {
                files.BootstrapLocalStorage(initial,null,JsonSerializer.SerializeToUtf8Bytes(new BookOfEternityClient.Configuration.GameSettings()));
                generation=files.GetOrCreateSessionGeneration(initial);
                await files.WriteFileAtomicBytesAsync(initial,target,original);
            }
            var config=File.ReadAllBytes(files.ResolvePath("config.json"));
            var ready=Path.Combine(root.FullName,"ready.marker");
            var marker=Path.Combine(root.FullName,"held.marker");
            var script=Path.Combine(root.FullName,"command.ps1");
            await File.WriteAllTextAsync(script,"""
                param([string]$Helper,[string]$Session,[string]$Ready,[string]$Marker,[string]$Phase)
                $ErrorActionPreference='Stop'
                . $Helper
                $script:count=0
                function Await-Holder {
                    [IO.File]::WriteAllText($Ready,'ready')
                    $w=[Diagnostics.Stopwatch]::StartNew()
                    while(!(Test-Path -LiteralPath $Marker)){
                        if($w.Elapsed.TotalSeconds -ge 25){throw 'holder not reached'}
                        Start-Sleep -Milliseconds 30
                    }
                }
                if($Phase.StartsWith('init-')){Await-Holder}
                Initialize-BoeGmTurnHelper $Session
                $mode=if($Phase -ceq 'write-target'){'write'}else{'read'}
                Invoke-BoeHelperScope -Mode $mode -Body {
                    $script:count++
                    if($Phase -ceq 'read-target'){Await-Holder}
                    $value=Read-BoeJson 'output/dedicated-sharing.json'
                    if($value.value -cne 'original'){throw 'Original dedicated read changed'}
                    if($Phase -ceq 'write-target'){
                        Await-Holder
                        Write-BoeJson 'output/dedicated-sharing.json' ([ordered]@{value='changed'})
                    }
                } | Out-Null
                @{bodyCount=$script:count;generation=$script:BoeHelperGeneration;failed=($null -ne $script:BoeHelperFailure)}|ConvertTo-Json -Compress
                """);
            var helper=Path.Combine(AppContext.BaseDirectory,"Launcher","GM_Turn_Helper.ps1");
            using var process=Start(OperatingSystem.IsWindows()?"pwsh.exe":"pwsh","-NoProfile","-File",script,helper,files.GameSessionPath,ready,marker,phase);
            var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
            try
            {
                await WaitMarker(ready,process);
                var heldPath=phase=="init-canonical"?files.CanonicalWriteLockPath:
                    phase=="init-config"?files.ResolvePath("config.json"):
                    phase=="init-generation"?files.SessionGenerationPath:files.ResolvePath(target);
                using(var holder=new FileStream(heldPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    ProveSharing(heldPath);
                    await File.WriteAllTextAsync(marker,"held");
                    await Task.Delay(TimeSpan.FromSeconds(13));
                    Assert.False(process.HasExited,"Original dedicated operation quit while holder was active.");
                    if(phase.StartsWith("init-",StringComparison.Ordinal))Assert.Equal(original,File.ReadAllBytes(files.ResolvePath(target)));
                    else
                    {
                        holder.Position=0;var during=new byte[original.Length];holder.ReadExactly(during);
                        Assert.Equal(original,during);Assert.Equal(-1,holder.ReadByte());
                    }
                }
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
                Assert.True(process.ExitCode==0,await stderr);
                using var receipt=JsonDocument.Parse((await stdout).Trim());
                Assert.Equal(1,receipt.RootElement.GetProperty("bodyCount").GetInt32());
                Assert.Equal(generation,receipt.RootElement.GetProperty("generation").GetString());
                Assert.False(receipt.RootElement.GetProperty("failed").GetBoolean());
                if(phase=="write-target")
                {
                    using var written=JsonDocument.Parse(File.ReadAllBytes(files.ResolvePath(target)));
                    Assert.Equal("changed",written.RootElement.GetProperty("value").GetString());
                }
                else Assert.Equal(original,File.ReadAllBytes(files.ResolvePath(target)));
                Assert.Equal(config,File.ReadAllBytes(files.ResolvePath("config.json")));
            }
            finally
            {
                if(!process.HasExited){try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));}
                    catch(TimeoutException){process.Kill(entireProcessTree:true);await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}}
                await Task.WhenAll(stdout,stderr).WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        finally{root.Delete(true);}
    }

    [Fact]
    public async Task OriginalCallerEofStopsHeldCommandWithoutApplyingIt()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Directory.CreateTempSubdirectory("boe-command-sharing-eof-");
        try
        {
            var files=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance);files.EnsureDirectoryStructure();
            await files.WriteFileAtomicBytesAsync(Member,Encoding.UTF8.GetBytes("original"));
            var target=files.ResolvePath(Member);
            using var process=Start("dotnet",Path.Combine(AppContext.BaseDirectory,"BookOfEternityClient.dll"),"--gm-main-operation","--root",root.FullName,"--ready-wait");
            var stderr=process.StandardError.ReadToEndAsync();
            try
            {
                var ready=await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25));
                Assert.NotNull(ready);
                using(var doc=JsonDocument.Parse(ready!))Assert.Equal("active",doc.RootElement.GetProperty("state").GetString());
                using(var holder=new FileStream(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    ProveSharing(target);
                    await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new {
                        sequence=1,action="append",path=Member,bytes=Convert.ToBase64String(Encoding.UTF8.GetBytes(" forbidden")),contentionProgress=true}));
                    await process.StandardInput.FlushAsync();
                    var pulse=await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
                    Assert.NotNull(pulse);
                    using(var doc=JsonDocument.Parse(pulse!))
                    {
                        Assert.Equal("command-sharing-wait",doc.RootElement.GetProperty("state").GetString());
                        Assert.Equal(1,doc.RootElement.GetProperty("sequence").GetInt32());
                        Assert.Equal("append",doc.RootElement.GetProperty("action").GetString());
                    }
                    process.StandardInput.Close();
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                    Assert.NotEqual(0,process.ExitCode);
                    holder.Position=0;var bytes=new byte[8];holder.ReadExactly(bytes);Assert.Equal("original",Encoding.UTF8.GetString(bytes));Assert.Equal(-1,holder.ReadByte());
                }
                Assert.Equal("original",await File.ReadAllTextAsync(target));
            }
            finally
            {
                if(!process.HasExited){process.StandardInput.Close();try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));}
                    catch(TimeoutException){process.Kill();await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}}
                await stderr.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        finally{root.Delete(true);}
    }
    [Fact]
    public async Task OriginalTransportAbortAfterIntentDoesNotRepeatRolledBackPublication()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Directory.CreateTempSubdirectory("boe-command-sharing-late-abort-");
        FileStream? holder=null;
        try
        {
            var seed=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(Member,"original");
            var target=seed.ResolvePath(Member);
            var original=File.ReadAllBytes(target);
            int intents=0,members=0,commits=0,observed=0;
            var files=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    LocalPublicationObserver=(phase,_)=>{
                        if(phase==TrustedLocalPublicationPhase.IntentPublished)
                        {
                            intents++;
                            if(intents==1)holder=new FileStream(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        }
                        if(phase==TrustedLocalPublicationPhase.MemberPublished)members++;
                        if(phase==TrustedLocalPublicationPhase.Committed)commits++;
                    }
                });
            await using(var lease=await files.AcquireCanonicalWriteLeaseAsync())
            {
                lease.OriginalCommandSharingWait=()=>{
                    Assert.NotNull(holder);
                    ProveSharing(target);
                    observed++;
                    // The peer abort is observed during the original held
                    // compare; release so strict rollback can succeed.
                    holder!.Dispose();holder=null;
                    throw new InvalidDataException("Original command progress transport failed.");
                };
                var outcome=await files.AppendOrdinaryFileWithOutcomeAsync(lease,Member," forbidden");
                Assert.Equal(TrustedLocalPublicationDisposition.RolledBack,outcome.Disposition);
                Assert.IsType<InvalidDataException>(outcome.Failure);
            }
            Assert.Equal(1,observed);Assert.Equal(1,intents);Assert.Equal(0,members);Assert.Equal(0,commits);
            Assert.Equal(original,File.ReadAllBytes(target));
            Assert.False(File.Exists(Path.Combine(root.FullName,".boe_runtime","trusted-local-publication-v1","active.json")));
        }
        finally{holder?.Dispose();root.Delete(true);}
    }

    [Fact]
    public async Task ActualActiveOriginalMainRecordWaitsAfterReadyWithoutNewGrant()
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-held-active-main-record",value=>folder=value);
        Assert.NotNull(folder);
        using var proof=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        Assert.True(proof.RootElement.GetProperty("OriginalLateStatusMutationBoundaryReached").GetBoolean());
        Assert.True(proof.RootElement.GetProperty("OriginalActiveRecordHeldAfterReady").GetBoolean());
        Assert.True(proof.RootElement.GetProperty("OneOriginalActiveRecordAppendAndClose").GetBoolean());
        Assert.True(proof.RootElement.GetProperty("OriginalStoppedAndEndpointRemoved").GetBoolean());
    }

    [Fact]
    public async Task IndependentHelperFlowsCannotReplaceOrClearOriginalRecordObserver()
    {
        var root=Directory.CreateTempSubdirectory("boe-original-record-observer-");
        try
        {
            var files=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance);
            using var first=files.BeginParticipatingRecordWaitScope();
            var original=new FileSystemManager.ParticipatingRecordWait(()=>{},()=>{});
            first.Current=original;
            Assert.Throws<InvalidOperationException>(()=>files.BeginParticipatingRecordWaitScope());
            var secondEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task other;
            using(ExecutionContext.SuppressFlow())other=Task.Run(async()=>{
                using var second=files.BeginParticipatingRecordWaitScope();
                var distinct=new FileSystemManager.ParticipatingRecordWait(()=>{},()=>{});
                second.Current=distinct;
                secondEntered.TrySetResult();
                await release.Task;
                Assert.Same(distinct,second.Current);
            });
            try
            {
                await secondEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Same(original,first.Current);Assert.True(first.Active);
            }
            finally{release.TrySetResult();await other.WaitAsync(TimeSpan.FromSeconds(5));}
            Assert.True(first.Active);Assert.Same(original,first.Current);
        }
        finally{root.Delete(true);}
    }

}
