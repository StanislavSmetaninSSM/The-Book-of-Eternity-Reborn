using System.Text.Json;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.WebUi;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class OwnedTerminalScenarioDriver
{
    private static async Task RunActiveRelaySettingsAsync(string folder,Func<object,Task<JsonElement>> rpc,Dictionary<string,object?> result)
    {
        void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        var files=new FileSystemManager(Path.Combine(folder,"root"),NullLogger<FileSystemManager>.Instance);
        var settings=new GameSettings();
        var state=new StateManager(files,settings,NullLogger<StateManager>.Instance);
        var mods=new SystemModService(files,settings,NullLogger<SystemModService>.Instance);
        async Task<GmSessionRunRecord> ReadOwner()=>GmSessionRunRecordCodec.Decode(await GmSessionRunPersistence.ReadBeforeSendAsync(files.BasePath,CancellationToken.None)
            ??throw new InvalidDataException("Original Main missing."));
        var original=await ReadOwner();
        Require(original.Disposition==GmSessionRunDisposition.Running,"Original Main not running.");
        var session=await ConsoleSettingsSession.OpenAsync(files,state,mods);
        Require(session.Draft.GmBridgeBackend=="OwnedTerminal"&&session.Draft.GmMainOwnerBackend=="NativeLineage",
            "Console draft silently replaced the actual running Linux profile.");
        var originalCommand=session.Draft.GmCliLaunchCommand;
        var originalInputProfile=session.Draft.GmCliInputProfile.PromptPrefix;
        _=await session.ReadModsAsync();
        Require(!session.Draft.MortalIndependentReviewerEnabled,"Reviewer initially enabled.");
        session.Draft.MortalIndependentReviewerEnabled=true;
        var saved=await session.SaveAsync();
        Require(saved.Disposition==BrowserPreparedWriteDisposition.Committed&&!saved.NeedsFollowUp,"Enable was not committed: "+saved.Message);
        await session.ReloadAsync();
        Require(session.Draft.MortalIndependentReviewerEnabled && settings.MortalIndependentReviewerEnabled,"Enabled setting not restored.");
        Require(await session.TryAcceptSynchronizedSettingsAsync(),"Synchronized draft refused.");
        session.Draft.MortalIndependentReviewerEnabled=false;
        saved=await session.SaveAsync();
        Require(saved.Disposition==BrowserPreparedWriteDisposition.Committed&&!saved.NeedsFollowUp,"Disable was not committed: "+saved.Message);
        var fresh=await ConsoleSettingsSession.OpenAsync(files,state,mods);
        Require(!fresh.Draft.MortalIndependentReviewerEnabled && !settings.MortalIndependentReviewerEnabled,"Disabled setting not restored.");
        Require(fresh.Draft.GmBridgeBackend=="OwnedTerminal"&&fresh.Draft.GmMainOwnerBackend=="NativeLineage"
            &&fresh.Draft.GmCliLaunchCommand==originalCommand&&fresh.Draft.GmCliInputProfile.PromptPrefix==originalInputProfile,
            "Saving an unrelated choice changed the retained Linux profile.");
        var current=await ReadOwner();
        Require(current.Identity==original.Identity&&current.Disposition==GmSessionRunDisposition.Running,"Original Main changed during settings.");
        var queue=Path.Combine(folder,"queue");
        Require(Directory.GetDirectories(queue,"request-*").Length==0 && Directory.GetDirectories(queue,"review-*").Length==0,"Settings submitted a role command.");
        var stopped=await rpc(new {command="shutdown",rootKey=original.Identity.RootKey,expectedMainIdentity=original.Identity});
        Require(stopped.GetProperty("ok").GetBoolean(),"Original terminal stop refused.");
        current=await ReadOwner();
        Require(current.Identity==original.Identity&&current.Disposition==GmSessionRunDisposition.Stopped,"Original owner not retired.");
        result["ActiveRelaySettings"]=true;
        result["ScopedStopViaPipe"]=true;
    }
}
