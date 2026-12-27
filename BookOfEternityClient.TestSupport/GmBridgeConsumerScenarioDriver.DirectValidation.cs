using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    private const string BoundInventoryPath="game_state/inventory/items.json";
    private static void SeedBoundDirectValidationFixture(FileSystemManager files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(files.ResolvePath(BoundInventoryPath))!);
        File.WriteAllText(files.ResolvePath(BoundInventoryPath),"""
        {"items":[{"itemId":"known_sword","name":"Sword","description":"Test item","image_prompt":"Test sword","quality":"Common","contentsPath":null,"price":1,"count":1,"weight":1,"volume":1,"isContainer":false,"isConsumption":false,"requiresTwoHands":false,"equipmentSlot":"MainHand"}],"equippedItems":{"MainHand":"other_item"}}
        """);
    }

    // Same ordinary public response validator as the unbound test, but inside
    // one real participating current remote Main operation. Compare exact rule
    // outcomes before and after a physical independent file hold, not a
    // fabricated exception or an artificial replacement of the validator.
    private static async Task<bool> VerifyBoundDirectValidationWaitAsync(
        FileSystemManager files,GmSessionRunRecord original,Dictionary<string,object?> evidence,CancellationToken token)
    {
        var path=files.ResolvePath(BoundInventoryPath);
        var initial=File.ReadAllBytes(path);
        var beforeMain=GmSessionRunPersistence.Read(files.BasePath)!;
        var validator=new ValidationService(files,NullLogger<ValidationService>.Instance);
        using var doc=JsonDocument.Parse("""
        {"response":"Test","equipmentChanges":[{"action":"equip","itemId":"known_sword","itemName":"Sword","targetSlots":["MainHand"]}],"UpdateInventory":[{"existedId":"known_sword","ownerBondLevelCurrent":1}]}
        """);
        string?[]? baseline=null,during=null;
        bool held=false,waited=false,confirmed=false,remote=false;
        MainOperationClose? close=null;
        await SessionOperationContext.RunParticipatingCurrentSessionAsync(files,async()=>
        {
            baseline=validator.ValidateResponse(doc.RootElement).Select(x=>x.Code).ToArray();
            if(!baseline.SequenceEqual(new[]{"item_bond_level_forbidden_for_non_rare_quality","equipment_change_missing_auto_unequip"}))
                throw new InvalidOperationException("Bound baseline is not the actual two rules: "+string.Join(",",baseline));
            using var holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            try{using var other=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);}
            catch(IOException failure) when(FileSystemManager.IsSupportedConstructorSharingFailure(failure)){held=true;}
            if(!held)throw new IOException("Actual inventory file is not physically held.");
            var released=0;
            var started=Stopwatch.GetTimestamp();
            Task release;
            using(ExecutionContext.SuppressFlow())
                release=Task.Run(async()=>{
                    try{await Task.Delay(TimeSpan.FromSeconds(4));}
                    finally{Interlocked.Exchange(ref released,1);holder.Dispose();}
                });
            try
            {
                during=validator.ValidateResponse(doc.RootElement).Select(x=>x.Code).ToArray();
                waited=Volatile.Read(ref released)==1&&Stopwatch.GetElapsedTime(started)>=TimeSpan.FromSeconds(3.8);
                // Only on failed early result, record the actual suppressed
                // direct reader exception while the same holder still owns
                // the file. This additional diagnostic cannot make the
                // original validator pass.
                if(!waited&&Volatile.Read(ref released)==0)
                {
                    try{evidence["DirectReaderDiagnosticBytes"]=files.ReadDirectCurrentValidationTextSync(BoundInventoryPath)?.Length;}
                    catch(Exception failure){evidence["DirectReaderDiagnosticFailure"]=failure.ToString();}
                }
            }
            finally{await release;}
            return true;
        },observeOriginalClose:(settled,isConfirmed,isRemote)=>{close=settled;confirmed=isConfirmed;remote=isRemote;});
        token.ThrowIfCancellationRequested();
        evidence["BoundDirectValidationBaseline"]=baseline;
        evidence["BoundDirectValidationAfterHold"]=during;
        evidence["ExactInventoryPhysicallyHeld"]=held;
        evidence["BoundDirectValidationWaited"]=waited;
        evidence["BoundDirectValidationOriginalClose"]=close;
        var exactMain=beforeMain.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath));
        var exactFile=initial.AsSpan().SequenceEqual(File.ReadAllBytes(path));
        evidence["OriginalMainBytesUnchanged"]=exactMain;
        evidence["OriginalInventoryBytesUnchanged"]=exactFile;
        var matched=held&&waited&&baseline!=null&&during!=null&&baseline.SequenceEqual(during)&&
            confirmed&&remote&&close!=null&&close.Identity==original.Identity&&
            close.Outcome==MainOperationOutcome.Completed&&!close.ClosingFailed&&exactMain&&exactFile;
        evidence["BoundDirectValidationSameRulesAndOriginalClose"]=matched;
        return matched;
    }

    // Actual second open hook proves the first constructor was occupied;
    // the independent mutator changes the name while the original handle
    // remains open. Do not infer an original refusal from a validator which
    // may intentionally translate read errors to rule codes.
    private sealed class BoundValidationIdentityCut(bool replace)
    {
        internal bool Replace { get; }=replace;
        internal bool Armed { get; set; }
        internal int Attempts;
        internal TaskCompletionSource Retry { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Changed { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task ObserveAsync(string relative)
        {
            if(!Armed||relative!=BoundInventoryPath)return Task.CompletedTask;
            if(Interlocked.Increment(ref Attempts)!=2)return Task.CompletedTask;
            Retry.TrySetResult();
            return Changed.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }
    }

    private static async Task<bool> VerifyBoundDirectValidationIdentityAsync(FileSystemManager files,
        GmSessionRunRecord original,BoundValidationIdentityCut cut,Dictionary<string,object?> evidence,CancellationToken token)
    {
        var path=files.ResolvePath(BoundInventoryPath);
        var displaced=path+".held-original";
        var bytes=File.ReadAllBytes(path);
        var beforeMain=GmSessionRunPersistence.Read(files.BasePath)!;
        string? observed=null;Exception? refusal=null;
        bool held=false,changed=false,heldBytesUnchanged=false,confirmed=false,remote=false;
        MainOperationClose? close=null;
        await SessionOperationContext.RunParticipatingCurrentSessionAsync(files,async()=>
        {
            if(files.ReadDirectCurrentValidationTextSync(BoundInventoryPath)==null)
                throw new IOException("Initial exact inventory unreadable.");
            using var holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            try{using var other=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);}
            catch(IOException error) when(FileSystemManager.IsSupportedConstructorSharingFailure(error)){held=true;}
            if(!held)throw new IOException("Exact inventory was not physically held.");
            Task mutate;
            cut.Armed=true;
            using(ExecutionContext.SuppressFlow())mutate=Task.Run(async()=>{
                try
                {
                    await cut.Retry.Task.WaitAsync(TimeSpan.FromSeconds(7),token);
                    File.Move(path,displaced);
                    if(cut.Replace)File.WriteAllBytes(path,bytes);
                    changed=true;
                }
                finally{cut.Changed.TrySetResult();}
            });
            try{observed=files.ReadDirectCurrentValidationTextSync(BoundInventoryPath);}
            catch(Exception error){refusal=error;}
            finally{cut.Armed=false;await mutate;}
            // The original was not released to make the read succeed.
            holder.Position=0;var exact=new byte[bytes.Length];holder.ReadExactly(exact);
            heldBytesUnchanged=exact.AsSpan().SequenceEqual(bytes)&&holder.ReadByte()==-1;
            return true;
        },observeOriginalClose:(settled,isConfirmed,isRemote)=>{close=settled;confirmed=isConfirmed;remote=isRemote;});
        token.ThrowIfCancellationRequested();
        var exactMain=beforeMain.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath));
        var exactCurrent=cut.Replace?File.Exists(path)&&bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)):!File.Exists(path);
        var exactDisplaced=File.Exists(displaced)&&bytes.AsSpan().SequenceEqual(File.ReadAllBytes(displaced));
        var identityRefusal=refusal is InvalidDataException&&refusal.Message=="The occupied original file identity changed while waiting.";
        evidence["DirectOriginalReadCausalCut"]=new{held,changed,cut.Attempts,cut.Replace,heldBytesUnchanged,
            exactCurrent,exactDisplaced,exactMain,ObservedNull=observed==null,ObservedLength=observed?.Length,
            Refusal=refusal?.ToString(),identityRefusal,confirmed,remote,close};
        return held&&changed&&cut.Attempts==2&&heldBytesUnchanged&&exactCurrent&&exactDisplaced&&exactMain&&
            identityRefusal&&confirmed&&remote&&close!=null&&close.Identity==original.Identity&&
            close.Outcome==MainOperationOutcome.Completed&&!close.ClosingFailed;
    }
}
