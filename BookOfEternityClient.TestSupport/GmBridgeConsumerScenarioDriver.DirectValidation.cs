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
}
