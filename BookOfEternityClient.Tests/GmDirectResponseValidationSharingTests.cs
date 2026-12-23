using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmDirectResponseValidationSharingTests
{
    [Theory]
    [InlineData("npc")]
    [InlineData("inventory")]
    public async Task ActualResponseValidationKeepsCanonicalReferenceAndRulesWhenOriginalFileIsBusy(string kind)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Directory.CreateTempSubdirectory("boe-direct-validation-sharing-");
        Task<List<ValidationIssue>>? pending=null;
        try
        {
            var path=kind=="npc"?"game_state/npcs/npc_core.json":"game_state/inventory/items.json";
            var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var armed=false;
            var files=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{
                    BeforeCanonicalReadOpenAsync=relative=>{
                        if(armed&&relative==path)entered.TrySetResult();
                        return Task.CompletedTask;
                    }
                });
            files.EnsureDirectoryStructure();
            var validator=new ValidationService(files,NullLogger<ValidationService>.Instance);
            var source=kind=="npc"?
                """{"UpdateNPCs":[{"npcId":"npc_known","name":"Known NPC"}]}""":
                """
                {"items":[{"itemId":"known_sword","name":"Sword","description":"Test item","image_prompt":"Test sword","quality":"Common","contentsPath":null,"price":1,"count":1,"weight":1,"volume":1,"isContainer":false,"isConsumption":false,"requiresTwoHands":false,"equipmentSlot":"MainHand"}],"equippedItems":{"MainHand":"other_item"}}
                """;
            var response=kind=="npc"?
                """{"response":"Test","NPCsRenameData":[{"oldName":"Unknown NPC","newName":"New"}]}""":
                """
                {"response":"Test","equipmentChanges":[{"action":"equip","itemId":"known_sword","itemName":"Sword","targetSlots":["MainHand"]}],"UpdateInventory":[{"existedId":"known_sword","ownerBondLevelCurrent":1}]}
                """;
            await files.WriteFileAtomicBytesAsync(path,Encoding.UTF8.GetBytes(source));
            var full=files.ResolvePath(path);var original=File.ReadAllBytes(full);
            using var doc=JsonDocument.Parse(response);
            var before=validator.ValidateResponse(doc.RootElement).Select(issue=>issue.Code).ToArray();
            if(kind=="npc")Assert.Equal(new[]{"npc_rename_unknown_old_name"},before);
            else Assert.Equal(new[]{"item_bond_level_forbidden_for_non_rare_quality","equipment_change_missing_auto_unequip"},before);
            using(var holder=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                var conflict=Assert.ThrowsAny<IOException>(()=>{using var other=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
                armed=true;
                using(ExecutionContext.SuppressFlow())pending=Task.Run(()=>validator.ValidateResponse(doc.RootElement));
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                // The original reader must wait well beyond its actual old
                // silent refusal, not report a false missing NPC or item.
                await Task.Delay(TimeSpan.FromSeconds(4));
                Assert.False(pending.IsCompleted);
                holder.Position=0;var bytes=new byte[original.Length];holder.ReadExactly(bytes);
                Assert.Equal(original,bytes);Assert.Equal(-1,holder.ReadByte());
            }
            Assert.NotNull(pending);
            var after=await pending!.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(before,after.Select(issue=>issue.Code).ToArray());
            Assert.Equal(original,File.ReadAllBytes(full));
        }
        finally
        {
            if(pending!=null&&!pending.IsCompleted)
                await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(15)));
            root.Delete(true);
        }
    }
}
