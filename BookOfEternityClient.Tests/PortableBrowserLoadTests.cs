using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.WebUi;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BookOfEternityClient.Tests;

/// <summary>Exercises the actual browser load caller with independently owned state and real publication cuts.</summary>
public sealed class PortableBrowserLoadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-browser-load-" + Guid.NewGuid().ToString("N"));

    /// <summary>Preserves decisions, identity and late admission through the real browser service.</summary>
    /// <param name="scenario">Selects the actual publication, admission or required menu boundary.</param>
    [Theory]
    [InlineData("committed")]
    [InlineData("rollback")]
    [InlineData("uncertain")]
    [InlineData("service-refresh")]
    [InlineData("menu-refresh")]
    [InlineData("newer-generation")]
    [InlineData("late-pending")]
    [InlineData("late-token")]
    [InlineData("missing-source")]
    [InlineData("absent-generation")]
    [InlineData("late-absent-generation")]
    public async Task BrowserLoadRetainsTypedDecisionAndAdmission(string scenario)
    {
        var armed = false; var loading = false; var replacing = false; var published = false; var cuts = 0; var unsafeReads = 0;
        FileSystemManager? files = null;
        const string marker = "lore/browser-load.bin";
        files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                LocalPublicationObserver = (phase, _) =>
                {
                    if (!armed || !loading) return;
                    if (phase == TrustedLocalPublicationPhase.IntentPublished)
                    {
                        using var journal = File.OpenRead(Path.Combine(files!.RuntimeRootPath, "trusted-local-publication-v1/active.json"));
                        Span<byte> magic = stackalloc byte[8]; journal.ReadExactly(magic);
                        replacing = magic.SequenceEqual("BOELP3\r\n"u8);
                    }
                    if (!replacing) return;
                    if (phase == TrustedLocalPublicationPhase.CommitStaged && scenario is "rollback" or "uncertain")
                    {
                        cuts++;
                        if (scenario == "uncertain") File.WriteAllBytes(files!.ResolvePath(marker), [90, 91]);
                        throw new InvalidOperationException("browser load publication cut");
                    }
                    if (phase == TrustedLocalPublicationPhase.Committed) published = true;
                },
                BeforeCanonicalWriteLockOpenAsync = () =>
                {
                    if (published && scenario == "menu-refresh") { cuts++; throw new IOException("private menu refresh detail"); }
                    return Task.CompletedTask;
                },
                BeforeCanonicalReadOpenAsync = path =>
                {
                    if (cuts > 0 && scenario == "uncertain") unsafeReads++;
                    return Task.CompletedTask;
                }
            });
        var state = PortableSaveFixture.Seed(files);
        await files.WriteFileAtomicBytesAsync(marker, [1, 2]);
        var producer = new SaveLoadService(files, state, NullLogger<SaveLoadService>.Instance);
        Assert.True(await producer.SaveGameAsync("browser-load", "typed browser test"));
        var path = Assert.Single(Directory.GetFiles(files.ResolvePath("saves/manual_saves"), "*.zip"));
        var archiveBytes = File.ReadAllBytes(path);
        await files.WriteFileAtomicBytesAsync(marker, [3, 4]);
        var generationBytes = File.ReadAllBytes(files.SessionGenerationPath);
        var oldGeneration = JsonNode.Parse(generationBytes)!["generationId"]!.GetValue<string>();
        var newer = Guid.NewGuid().ToString("N");
        byte[]? replacementLockBytes = null;
        var save = new SaveLoadService(files, state, NullLogger<SaveLoadService>.Instance, new SaveLoadServiceHooks
        {
            BeforeLoadLeaseAcquisitionAsync = async () =>
            {
                loading = true;
                if (scenario == "late-absent-generation") File.Delete(files.SessionGenerationPath);
                if (scenario == "late-pending") await files.WriteFileAtomicAsync("input/turn_request.json", "{}");
                if (scenario == "late-token")
                {
                    var node = JsonNode.Parse(File.ReadAllText(files.ResolvePath(LocalUiSessionLockService.LockPath)))!.AsObject();
                    node["leaseToken"] = Guid.NewGuid().ToString("N");
                    replacementLockBytes = JsonSerializer.SerializeToUtf8Bytes(node);
                    File.WriteAllBytes(files.ResolvePath(LocalUiSessionLockService.LockPath), replacementLockBytes);
                }
            },
            AfterLoadPublicationValidatedAsync = () =>
            {
                if (scenario == "service-refresh") { cuts++; throw new IOException("private refresh detail"); }
                if (scenario == "newer-generation")
                    File.WriteAllBytes(files.SessionGenerationPath, JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, generationId = newer }));
                return Task.CompletedTask;
            }
        });
        var coordinator = new BrowserLocalWriteCoordinator(files, new LocalUiSessionLockService(files));
        var session = new LocalWebUiSessionStatusService(files, coordinator);
        var lifecycle = new BrowserLifecycleDashboardService(files, session, new ValidationService(files, NullLogger<ValidationService>.Instance));
        var menu = new LocalWebUiMainMenuService(files, lifecycle, save, state, coordinator);
        var saveId = "manual:" + Path.GetFileName(path);
        if (scenario == "absent-generation") File.Delete(files.SessionGenerationPath);
        armed = true;
        var result = await menu.LoadSaveAsync(new BrowserLoadSaveRequest(scenario == "missing-source" ? "missing" : saveId));
        using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        await using var body = new MemoryStream(); context.Response.Body = body;
        await LocalWebUiHost.LoadSaveResponse(result).ExecuteAsync(context);
        body.Position = 0;
        var json = await JsonNode.ParseAsync(body);
        Assert.NotNull(json);
        Assert.Equal(result.ContinuationBlocked ? 409 : result.Success ? 200 : 400, context.Response.StatusCode);
        var expected = scenario is "late-pending" or "late-token" or "missing-source" or "absent-generation" or "late-absent-generation" ? "NotLoaded"
            : scenario == "rollback" ? "RolledBack" : scenario == "uncertain" ? "Uncertain" : "Committed";
        Assert.Equal(expected, json["disposition"]?.GetValue<string>());
        Assert.Equal(expected == "Committed", result.Success);
        Assert.Equal(expected == "Committed" ? saveId : string.Empty, result.LoadedSaveId);
        var blocked = scenario is "uncertain" or "service-refresh" or "menu-refresh" or "newer-generation";
        Assert.Equal(blocked, json["continuationBlocked"]!.GetValue<bool>());
        Assert.DoesNotContain("private", result.Error);
        Assert.Equal(archiveBytes, File.ReadAllBytes(path));
        if (expected == "Committed")
        {
            Assert.NotNull(json["establishedGeneration"]);
            Assert.NotEqual(oldGeneration, json["establishedGeneration"]!.GetValue<string>());
            Assert.NotEqual(newer, json["establishedGeneration"]!.GetValue<string>());
            Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(files.ResolvePath(marker)));
        }
        else if (expected == "Uncertain")
        {
            Assert.Null(json["establishedGeneration"]); Assert.True(json["needsFollowUp"]!.GetValue<bool>());
            Assert.Equal(0, unsafeReads);
            Assert.Equal(new byte[] { 90, 91 }, File.ReadAllBytes(files.ResolvePath(marker)));
        }
        else
        {
            if (scenario is "absent-generation" or "late-absent-generation") Assert.False(File.Exists(files.SessionGenerationPath));
            else Assert.Equal(generationBytes, File.ReadAllBytes(files.SessionGenerationPath));
            Assert.Equal(new byte[] { 3, 4 }, File.ReadAllBytes(files.ResolvePath(marker)));
            if (expected == "RolledBack") Assert.Equal(oldGeneration, json["establishedGeneration"]!.GetValue<string>());
        }
        if (blocked) Assert.Null(result.Menu);
        if (scenario == "late-token") Assert.Equal(replacementLockBytes, File.ReadAllBytes(files.ResolvePath(LocalUiSessionLockService.LockPath)));
        if (scenario is "rollback" or "uncertain" or "service-refresh" or "menu-refresh") Assert.True(cuts > 0);
    }

    [Theory]
    [InlineData(true,false,false,false)]
    [InlineData(false,true,true,false)]
    [InlineData(true,true,false,false)]
    [InlineData(true,false,false,true)]
    [InlineData(false,true,true,true)]
    public async Task IndependentMortalReviewerPreferenceSurvivesConflictingArchive(bool archived,bool current,bool utf16,bool pascalCase)
    {
        var files=new FileSystemManager(_root,NullLogger<FileSystemManager>.Instance);
        var state=PortableSaveFixture.Seed(files);
        var encoding=utf16?System.Text.Encoding.Unicode:new System.Text.UTF8Encoding(true);
        byte[] Bytes(string value)=>encoding.GetPreamble().Concat(encoding.GetBytes(value)).ToArray();
        var key=pascalCase?"MortalIndependentReviewerEnabled":"mortalIndependentReviewerEnabled";
        string Config(bool enabled,string language)=>"{\r\n  \"language\": \""+language+"\", \"unrelated\": { \"keep\": 42 },\r\n  \""+key+"\": "+(enabled?"true":"false")+"\r\n}\r\n";
        var archiveConfig=Bytes(Config(archived,"en"));
        File.WriteAllBytes(files.ResolvePath("config.json"),archiveConfig);
        state.Settings.ApplyLoadedValues(StateManager.PrepareLocalLoadSettings(archiveConfig));
        var saves=new SaveLoadService(files,state,NullLogger<SaveLoadService>.Instance);
        Assert.True(await saves.SaveGameAsync("reviewer-archive","reviewer preference"));
        var path=Assert.Single(Directory.GetFiles(files.ResolvePath("saves/manual_saves"),"*.zip"));
        var exactArchive=File.ReadAllBytes(path);
        // A separately committed current local choice, not an in-memory draft.
        state.Settings.Language="ru";
        state.Settings.MortalIndependentReviewerEnabled=current;
        await state.SaveSettingsAsync();
        var coordinator=new BrowserLocalWriteCoordinator(files,new LocalUiSessionLockService(files));
        var session=new LocalWebUiSessionStatusService(files,coordinator);
        var lifecycle=new BrowserLifecycleDashboardService(files,session,new ValidationService(files,NullLogger<ValidationService>.Instance));
        var menu=new LocalWebUiMainMenuService(files,lifecycle,saves,state,coordinator);
        var loaded=await menu.LoadSaveAsync(new BrowserLoadSaveRequest("manual:"+Path.GetFileName(path)));
        Assert.True(loaded.Success,loaded.Error);
        Assert.Equal(current,state.Settings.MortalIndependentReviewerEnabled);
        Assert.Equal("en",state.Settings.Language); // unrelated archived setting still wins
        Assert.Equal(Bytes(Config(current,"en")),File.ReadAllBytes(files.ResolvePath("config.json")));
        Assert.Equal(exactArchive,File.ReadAllBytes(path));
    }

    /// <summary>Removes only this case's owned temporary root.</summary>
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
