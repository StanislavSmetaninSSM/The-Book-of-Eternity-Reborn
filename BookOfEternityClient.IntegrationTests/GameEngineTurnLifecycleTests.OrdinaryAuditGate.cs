using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using BookOfEternityClient.WebUi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task OrdinaryAuditGate_BrowserOriginalWithSettledOffscreenActorsReachesReviewerAndAccepts()
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        int gmCalls = 0, reviewerCalls = 0;
        MortalTurnAuditPacket? observedPacket = null;
        const string locationPath = MortalLocationMaterializationContract.CurrentLocationPath;
        const string narrative = "В покоях тихо. Прошло пять минут.";
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            gmCalls++;
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, narrative,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
        }, seed: MortalLiveSeedBuilder.SeedOffscreenActorsAsync, reviewAudit: packet =>
        {
            reviewerCalls++;
            observedPacket = packet;
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = "pass",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings = Array.Empty<object>()
            }));
        });
        var originalLocation = await _fs.ReadFileAsync(locationPath);
        Assert.False(string.IsNullOrWhiteSpace(originalLocation));
        var actorsPath = _fs.ResolvePath("game_state/npcs/npc_core.json");
        var originalActors = File.ReadAllBytes(actorsPath);
        var binding = await QueueBrowserInputAsync(_fs);
        await runtime.Engine.ProcessPlayerTurn(binding.Action, browserAction: binding);
        Assert.True(gmCalls == 1, $"GM calls={gmCalls}; {_journeyLogger.Describe()}");
        Assert.Equal(1, reviewerCalls);
        Assert.Equal(42, runtime.GameLoop.TurnNumber);
        Assert.NotNull(observedPacket);
        Assert.Equal(originalLocation, Assert.Single(observedPacket.Documents, d => d.Id == "original.current-location").Text);
        Assert.Equal(await _fs.ReadFileAsync(locationPath),
            Assert.Single(observedPacket.Documents, d => d.Id == "readback.current-location").Text);
        Assert.False(_fs.FileExists(PendingPlayerActionService.PendingPath));
        Assert.Equal(originalActors, File.ReadAllBytes(actorsPath));
        Assert.Contains(narrative, (await _fs.ReadFileAsync("stories/mortal_life_2.jsonl"))!);
    }

    [Theory]
    [InlineData("terminalProcessing")]
    [InlineData("accepted")]
    public async Task OrdinaryAuditGate_ActualBrowserReceiptCutColdClassificationPreservesReviewedWorld(string cutPhase)
    {
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrative = "В покоях тихо. Прошло пять минут.";
        const string actorsPath = "game_state/npcs/npc_core.json";
        var root = Path.Combine(Path.GetTempPath(), "boe-reviewed-browser-cut-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owned = new CleanupOwnedFixture(root, line => _directGachaOutput?.WriteLine(line));
        int cutHits = 0, gmCalls = 0, reviewerCalls = 0;
        var readyForCut = false;
        byte[]? pendingAtCut = null, storyAtCut = null;
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                BeforeCanonicalMutationBoundaryAsync = path =>
                {
                    if (!readyForCut || path != PendingPlayerActionService.PendingPath) return Task.CompletedTask;
                    var pendingPath = Path.Combine(root, "game_session", path);
                    var current = File.ReadAllBytes(pendingPath);
                    var phase = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(current))!["status"]!.GetValue<string>();
                    if (phase != cutPhase ||
                        !File.Exists(Path.Combine(root, "game_session", storyPath)) ||
                        File.Exists(Path.Combine(root, "game_session", "input/turn_request.json")) ||
                        File.Exists(Path.Combine(root, "game_session", "ready/turn_complete.json")) ||
                        File.Exists(Path.Combine(root, "game_session", LiveTurnPreparationService.PendingTurnSnapshotManifestPath)))
                        return Task.CompletedTask;
                    pendingAtCut = current;
                    storyAtCut = File.ReadAllBytes(Path.Combine(root, "game_session", storyPath));
                    readyForCut = false;
                    cutHits++;
                    // At the actual pending slot mutation, after a real story and
                    // cleanup, but before the accepted receipt or its retirement.
                    throw new InvalidDataException("Controlled reviewed browser receipt boundary: " + cutPhase);
                }
            });
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            gmCalls++;
            var time = JsonNode.Parse((await files.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await files.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, narrative,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true, filesOverride: files);
        }, seed: MortalLiveSeedBuilder.SeedOffscreenActorsAsync, reviewAudit: packet =>
        {
            reviewerCalls++;
            Assert.Equal(narrative, Assert.Single(packet.Documents,
                doc => doc.Role == "narrative" && doc.Path == "output/narrative_response.json#/response").Text);
            readyForCut = true;
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = "pass",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings = Array.Empty<object>()
            }));
        }, filesOverride: files);
        try
        {
            var priorStory = File.Exists(files.ResolvePath(storyPath)) ? File.ReadAllBytes(files.ResolvePath(storyPath)) : null;
            var priorActors = File.ReadAllBytes(files.ResolvePath(actorsPath));
            var binding = await QueueBrowserInputAsync(files);
            var generation = File.ReadAllBytes(files.SessionGenerationPath);
            var parentFailure = await Record.ExceptionAsync(() =>
                runtime.Engine.ProcessPlayerTurn(binding.Action, browserAction: binding));
            WritePhysicalInjuryDiagnostic("reviewed_browser_receipt_cut", new
            {
                cutPhase, cutHits, gmCalls, reviewerCalls, Turn = runtime.GameLoop.TurnNumber,
                Failure = parentFailure?.ToString(), Diagnostics = _journeyLogger.Describe()
            });
            Assert.NotNull(parentFailure);
            Assert.Equal(1, cutHits);
            Assert.Equal(1, gmCalls);
            Assert.Equal(1, reviewerCalls);
            Assert.Equal(42, runtime.GameLoop.TurnNumber);
            Assert.Equal(generation, File.ReadAllBytes(files.SessionGenerationPath));
            Assert.Equal(priorActors, File.ReadAllBytes(files.ResolvePath(actorsPath)));
            var time = ParseJsonObjectBytes(File.ReadAllBytes(files.ResolvePath(MortalLivingWorldSource.WorldTimePath)));
            Assert.Equal(485L, time["currentTimeInMinutes"]!.GetValue<long>());
            var story = Assert.IsType<byte[]>(storyAtCut);
            Assert.Equal(story, File.ReadAllBytes(files.ResolvePath(storyPath)));
            var prefix = priorStory ?? System.Text.Encoding.UTF8.GetPreamble();
            Assert.True(story.AsSpan().StartsWith(prefix));
            var suffix = CanonicalJsonUtf8.DecodeOneOptionalBom(story.AsSpan(prefix.Length).ToArray());
            var row = JsonNode.Parse(Assert.Single(suffix.Split('\n', StringSplitOptions.RemoveEmptyEntries)))!.AsObject();
            Assert.Equal(42, row["turn"]!.GetValue<int>());
            Assert.Equal(binding.ActionId, row["requestId"]!.GetValue<string>());
            Assert.Equal(binding.Generation, row["sessionGeneration"]!.GetValue<string>());
            Assert.Equal(binding.Action, row["player"]!.GetValue<string>());
            Assert.Equal(narrative, row["narrative"]!.GetValue<string>());
            var pending = Assert.IsType<byte[]>(pendingAtCut);
            Assert.Equal(pending, File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath)));
            var state = PendingPlayerActionService.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(pending), binding.Generation);
            Assert.Equal(cutPhase, state.Phase);
            Assert.Equal(binding.ActionId, state.Binding.ActionId);
            Assert.Equal(binding.Generation, state.Binding.Generation);
            Assert.Equal(binding.Action, state.Binding.Action);
            Assert.Equal(binding.Source, state.Binding.Source);
            var manifest = GameEngine.ValidateDetachedBrowserBinding(PendingPlayerActionService.ReadStaged(state));
            Assert.Equal(binding.ActionId, manifest.RequestId);
            Assert.Equal(42, manifest.TurnNumber);
            foreach (var path in manifest.Files.Values.Concat(manifest.RollbackBackups.Values).Concat(new[]
                     {
                         LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
                         "input/turn_request.json", "ready/turn_complete.json", "ready/turn_error.json"
                     }).Distinct(StringComparer.Ordinal))
                Assert.False(File.Exists(files.ResolvePath(path)), path);

            var before = Snapshot();
            var evidence = Path.Combine(Path.GetTempPath(), "boe-review-browser-cold-" + Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(evidence);
            _directGachaOutput?.WriteLine("Owned reviewed browser cold evidence: " + evidence);
            var package = Path.Combine(evidence, "package");
            await RunBrowserColdChildAsync("pwsh", ["-NoLogo", "-NoProfile", "-File",
                Path.Combine(TestRepoPaths.RepoRoot, "scripts/build-linux-supervisor.ps1"),
                "-OutputDirectory", package, "-IncludeHostGuardian"], Path.Combine(evidence, "native.log"), 25);
            var probePath = Path.Combine(evidence, "cold.json");
            var guardianPath = Path.Combine(evidence, "guardian.json");
            var dotnet = Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT") ??
                throw new InvalidOperationException("DOTNET_ROOT required"), "dotnet");
            var integration = typeof(GameEngineTurnLifecycleTests).Assembly.Location;
            var support = Path.Combine(Path.GetDirectoryName(integration)!, "BookOfEternityClient.TestSupport.dll");
            await RunBrowserColdChildAsync(Path.Combine(package, "host-guardian"), ["--live-turn", guardianPath,
                "15000", dotnet, support, "engine-browser-recovery-cold", integration, root, probePath],
                Path.Combine(evidence, "cold.log"), 20);
            using var guardian = JsonDocument.Parse(File.ReadAllBytes(guardianPath));
            Assert.True(guardian.RootElement.GetProperty("echild").GetBoolean());
            Assert.Equal(0, guardian.RootElement.GetProperty("driverExitCode").GetInt32());
            Assert.Equal(0, guardian.RootElement.GetProperty("failures").GetInt32());
            Assert.Equal(0, guardian.RootElement.GetProperty("emergencySignals").GetInt32());
            Assert.False(guardian.RootElement.GetProperty("deadline").GetBoolean());
            using var probe = JsonDocument.Parse(File.ReadAllBytes(probePath));
            Assert.NotEqual(Environment.ProcessId, probe.RootElement.GetProperty("ProcessId").GetInt32());
            var expectedHold = cutPhase == "terminalProcessing";
            Assert.Equal(expectedHold, probe.RootElement.GetProperty("Blocked").GetBoolean());
            Assert.Equal(expectedHold, probe.RootElement.GetProperty("OriginalBrowserPhaseRefusal").GetBoolean());
            Assert.Null(probe.RootElement.GetProperty("ClassifiedPhase").GetString());
            if (!expectedHold) Assert.Null(probe.RootElement.GetProperty("ErrorType").GetString());
            var after = Snapshot();
            var pendingKey = Path.GetRelativePath(root, files.ResolvePath(PendingPlayerActionService.PendingPath)).Replace(Path.DirectorySeparatorChar, '/');
            var expected = new Dictionary<string, byte[]?>(before, StringComparer.Ordinal);
            if (!expectedHold) Assert.True(expected.Remove(pendingKey));
            var changed = CompareColdImages(expected, after);
            WritePhysicalInjuryDiagnostic("reviewed_browser_receipt_cold", new
            {
                cutPhase, binding.ActionId, Child = probe.RootElement.GetProperty("ProcessId").GetInt32(),
                expectedHold, RemainingPending = after.ContainsKey(pendingKey), Changed = changed,
                OriginalFiles = before.Count, RetainedFiles = after.Count,
                GenerationUnchanged = generation.AsSpan().SequenceEqual(File.ReadAllBytes(files.SessionGenerationPath)),
                StoryUnchanged = story.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath(storyPath))),
                Guardian = guardian.RootElement.Clone()
            });
            Assert.Empty(changed);
            Assert.Equal(generation, File.ReadAllBytes(files.SessionGenerationPath));
            Assert.Equal(story, File.ReadAllBytes(files.ResolvePath(storyPath)));
            Assert.Equal(expectedHold, File.Exists(files.ResolvePath(PendingPlayerActionService.PendingPath)));
        }
        finally { await runtime.AudioService.DisposeAsync(); }

        Dictionary<string, byte[]?> Snapshot()
        {
            var result = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Where(path => !Path.GetRelativePath(root, path).StartsWith(".boe_runtime", StringComparison.Ordinal))
                .ToDictionary(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'),
                    path => (byte[]?)File.ReadAllBytes(path), StringComparer.Ordinal);
            result.Add("$sessionGeneration", File.ReadAllBytes(files.SessionGenerationPath));
            return result;
        }
    }

    [Theory]
    [InlineData("queued")]
    [InlineData("foreign-pending")]
    [InlineData("repair")]
    [InlineData("orphan-directory")]
    public async Task OrdinaryAuditGate_BrowserPreparingReadRefusesOtherOriginals(string control)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        var runtime = await CreateMortalLivingWorldJourneyAsync(static _ => Task.CompletedTask);
        var binding = await QueueBrowserInputAsync(_fs);
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, binding.Generation, async () =>
        {
            using var original = _fs.BeginBrowserOriginalOperation(binding);
            if (control == "queued")
            {
                Assert.Throws<InvalidDataException>(_fs.RequireBrowserPreparingCanonicalState);
                Assert.Equal(binding.Json, File.ReadAllText(_fs.ResolvePath(PendingPlayerActionService.PendingPath)));
                return true;
            }
            await InvokePrivateTaskAsync(runtime.Engine, "ClaimBrowserPreparationAsync", binding);
            _fs.RequireBrowserPreparingCanonicalState();
            var pending = _fs.ResolvePath(PendingPlayerActionService.PendingPath);
            var pendingBytes = File.ReadAllBytes(pending);
            var repair = _fs.ResolvePath("game_state/control/validation_repair_ready.json");
            var orphan = _fs.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory);
            try
            {
                if (control == "foreign-pending")
                    File.WriteAllText(pending, "{}");
                else if (control == "repair")
                    File.WriteAllText(repair, "{}");
                else
                    Directory.CreateDirectory(orphan);
                Assert.Throws<InvalidDataException>(_fs.RequireBrowserPreparingCanonicalState);
                if (control == "foreign-pending") Assert.Equal("{}", File.ReadAllText(pending));
                else
                {
                    Assert.Equal(pendingBytes, File.ReadAllBytes(pending));
                    if (control == "repair") Assert.Equal("{}", File.ReadAllText(repair));
                    else Assert.True(Directory.Exists(orphan));
                }
            }
            finally
            {
                // Restore only this test-owned injected fault before closing the original owner.
                if (control == "foreign-pending") File.WriteAllBytes(pending, pendingBytes);
                else if (control == "repair") File.Delete(repair);
                else Directory.Delete(orphan);
            }
            _fs.RequireBrowserPreparingCanonicalState();
            return true;
        });
        Assert.False(_fs.FileExists("input/turn_request.json"));
        Assert.Equal(41, runtime.GameLoop.TurnNumber);
    }

    [Fact]
    public async Task OrdinaryAuditGate_BrowserPollDuringStagedTurnWithholdsDraftPresentation()
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string previous = "На мосту по-прежнему горит фонарь.";
        const string draft = "Мост разрушен.";
        const string draftOption = "Искать обломки.";
        var runtime = await CreateMortalLivingWorldJourneyAsync(static _ => Task.CompletedTask);
        await WriteJsonAsync("output/narrative_response.json", new { response = previous });
        await using var app = LocalWebUiHost.Build(
            Array.Empty<string>(), new LocalWebUiHostOptions(_rootPath, "http://127.0.0.1:18787"));
        var browser = app.Services.GetRequiredService<BrowserGameScreenService>();
        Assert.Equal(previous, (await browser.BuildAsync()).Narrative.Text);

        var binding = await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
            var queue = PendingPlayerActionService.PrepareQueued(_fs, lease,
                "Осмотреть мост.", "browser-composer", DateTime.UtcNow.ToString("O"));
            var json = queue.ToJsonString();
            await _fs.WriteFileAtomicAsync(lease, PendingPlayerActionService.PendingPath, json);
            return PendingPlayerActionService.Parse(json, _fs.GetOrCreateSessionGeneration(lease)).Binding;
        });
        var staged = await runtime.Engine.StageBrowserOriginalForValidationAsync(binding, new TurnRequest
        {
            SessionId = runtime.GameLoop.SessionId, RequestId = binding.ActionId, TurnNumber = 42,
            PlayerAction = binding.Action, Timestamp = DateTime.UtcNow.ToString("O"), PreGeneratedDices1d20 = [3, 17],
            ProgressionControl = new ProgressionControl { CurrentRealm = "Mortal World" }
        }, withRollback: true);
        Assert.Equal("staged", PendingPlayerActionService.Parse(staged.Json, binding.Generation).Phase);

        // This is a synthetic GM output in the test-owned directory. No client
        // ownership/acceptance is advanced before the independent browser read.
        File.WriteAllText(_fs.ResolvePath("output/narrative_response.json"),
            JsonSerializer.Serialize(new { response = draft }));
        File.WriteAllText(_fs.ResolvePath("output/interface_updates.json"), JsonSerializer.Serialize(new
        {
            dialogueOptions = new[] { new { text = draftOption, inputValue = draftOption } },
            image_prompt = "destroyed bridge"
        }));
        File.WriteAllText(_fs.ResolvePath("game_state/combat/combat_log.json"),
            JsonSerializer.Serialize(new { combatLogMarkdown = "Свежая запись боя у моста." }));
        var offer = BuildPhysicalInjuryOffer(declared: false, maximum: 2);
        File.WriteAllText(_fs.ResolvePath(QteSceneService.QteOfferPath), offer.ToJsonString());
        var panel = await browser.BuildAsync();
        var web = app.Services.GetRequiredService<QteWebInteractionService>();
        var standalone = await web.BuildStateAsync();
        Assert.False(panel.TurnState.CanStartBrowserWrite);
        Assert.DoesNotContain(draft, panel.Narrative.Text);
        Assert.DoesNotContain(panel.Narrative.DialogueOptions, item => item.Text == draftOption);
        Assert.DoesNotContain("destroyed bridge", panel.Narrative.ImagePrompt);
        Assert.DoesNotContain("Свежая запись боя у моста.", panel.Narrative.CombatLog);
        var paired = await app.Services.GetRequiredService<BrowserStartupPresentationService>().BuildAsync(CancellationToken.None);
        var pairedGame = Assert.IsType<BrowserGameScreenDto>(paired.Game);
        var pairedMenu = Assert.IsType<BrowserMainMenuDto>(paired.Menu);
        Assert.False(paired.NoActiveSession);
        Assert.False(pairedGame.TurnState.CanStartBrowserWrite);
        Assert.False(pairedMenu.Session.CanStartBrowserWrite);
        Assert.DoesNotContain(draft, pairedGame.Narrative.Text);
        Assert.DoesNotContain(pairedGame.Narrative.DialogueOptions, item => item.Text == draftOption);
        Assert.DoesNotContain("destroyed bridge", pairedGame.Narrative.ImagePrompt);
        Assert.DoesNotContain("Свежая запись боя у моста.", pairedGame.Narrative.CombatLog);
        Assert.False(_fs.FileExists("stories/mortal_life_2.jsonl"));
        // The incoming offer can contain an apparent source number. It is still
        // only a draft unless the client has actually accepted that source.
        offer["sourceTurnNumber"] = 42;
        File.WriteAllText(_fs.ResolvePath(QteSceneService.QteOfferPath), offer.ToJsonString());
        var stampedPanel = await browser.BuildAsync();
        var stampedStandalone = await web.BuildStateAsync();
        foreach (var qte in new[] { panel.Qte, standalone, stampedPanel.Qte, stampedStandalone })
        {
            Assert.Equal("NoScene", qte.State);
            Assert.Null(qte.Offer);
            Assert.Null(qte.InteractionToken);
            Assert.Empty(qte.AvailableOperations);
        }
        Assert.True(_fs.FileExists(QteSceneService.QteOfferPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinaryAuditGate_BrowserWithholdsDraftPresentationUntilAcceptance(bool approve)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string freshScene = "Переправа цела. На берегу тихо.";
        const string freshOption = "Осмотреть берег.";
        const string freshImage = "quiet crossing at dawn";
        BrowserGameScreenDto? duringReview = null;
        string? browserFailure = null;
        await using var app = LocalWebUiHost.Build(
            Array.Empty<string>(), new LocalWebUiHostOptions(_rootPath, "http://127.0.0.1:18787"));
        var browser = app.Services.GetRequiredService<BrowserGameScreenService>();
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, freshScene,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
            await WriteJsonAsync("output/interface_updates.json", new
            {
                dialogueOptions = new[] { new { text = freshOption, inputValue = freshOption } },
                image_prompt = freshImage,
                timestamp = DateTime.UtcNow.ToString("o")
            });
        }, reviewAudit: async packet =>
        {
            try { duringReview = await browser.BuildAsync().WaitAsync(TimeSpan.FromSeconds(12)); }
            catch (Exception error) { browserFailure = error.ToString(); }
            if (!approve) return null;
            return JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = "pass",
                reviewedDocuments = packet.Documents.Select(x => x.Id), findings = Array.Empty<object>()
            });
        });

        var before = await browser.BuildAsync();
        Assert.Equal("Игровое время: 480 мин.", before.World.WorldTime);

        await runtime.Engine.ProcessPlayerTurn("Оглядеться.");

        Assert.True(duringReview is not null, browserFailure ?? _journeyLogger.Describe());
        Assert.Equal(approve ? 42 : 41, runtime.GameLoop.TurnNumber);
        var after = await browser.BuildAsync();
        if (approve)
        {
            Assert.Equal(freshScene, after.Narrative.Text);
            Assert.Contains(after.Narrative.DialogueOptions, item => item.Text == freshOption);
            Assert.Equal(freshImage, after.Narrative.ImagePrompt);
            Assert.Equal("Игровое время: 485 мин.", after.World.WorldTime);
        }
        else
        {
            Assert.Equal(before.World.WorldTime, after.World.WorldTime);
            Assert.DoesNotContain(freshScene, after.Narrative.Text);
            Assert.False(_fs.FileExists("stories/mortal_life_2.jsonl"));
        }
        Assert.True(string.IsNullOrEmpty(duringReview.World.WorldTime) ||
            string.Equals(before.World.WorldTime, duringReview.World.WorldTime, StringComparison.Ordinal),
            "The browser exposed the unreviewed clock: " + duringReview.World.WorldTime);
        Assert.False(duringReview.TurnState.CanStartBrowserWrite);
        Assert.DoesNotContain(freshScene, duringReview.Narrative.Text);
        Assert.DoesNotContain(duringReview.Narrative.DialogueOptions, item => item.Text == freshOption);
        Assert.DoesNotContain(freshImage, duringReview.Narrative.ImagePrompt);
    }

    [Fact]
    public async Task OrdinaryAuditGate_DoesNotPublishProseSubstitutedAfterSuccessfulReview()
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string verifiedProse = "Переправа цела. Вы ждёте пять минут.";
        const string replacementProse = "Переправа разрушена.";
        var reviewed = new List<string>();
        var cut = false;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, verifiedProse,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
        }, reviewAudit: packet =>
        {
            Assert.False(_fs.FileExists(storyPath));
            var prose = Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response");
            reviewed.Add(prose.Text);
            var consistent = prose.Text == verifiedProse;
            var findings = consistent ? Array.Empty<object>() : new object[]
            {
                new { direction = "narrativeToState", quoteDocumentId = prose.Id,
                    quote = replacementProse, assessment = "missing", reason = "The bridge remained intact.",
                    evidence = Array.Empty<object>() }
            };
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = consistent ? "pass" : "fail",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings
            }));
        }, beforeAcceptedMaterialization: async () =>
        {
            if (cut) return;
            Assert.Equal(verifiedProse, Assert.Single(reviewed));
            Assert.False(_fs.FileExists(storyPath));
            var output = JsonNode.Parse((await _fs.ReadFileAsync(narrativePath))!)!.AsObject();
            Assert.Equal(verifiedProse, output["response"]!.GetValue<string>());
            output["response"] = replacementProse;
            await _fs.WriteFileAtomicAsync(narrativePath, output.ToJsonString());
            cut = true;
        });
        var clock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);

        await runtime.Engine.ProcessPlayerTurn("Подождать пять минут.");

        Assert.True(cut, _journeyLogger.Describe());
        var story = await _fs.ReadFileAsync(storyPath);
        Assert.DoesNotContain(replacementProse, story ?? string.Empty);
        Assert.DoesNotContain(replacementProse, await _fs.ReadFileAsync(narrativePath) ?? string.Empty);
        if (runtime.GameLoop.TurnNumber == 42)
            Assert.Contains(verifiedProse, Assert.Single(story!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        else
        {
            Assert.Equal(41, runtime.GameLoop.TurnNumber);
            Assert.Null(story);
            Assert.Equal(clock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinaryAuditGate_LateReadyPublishesOnlyItsReviewedResponse(bool replaceAfterReview)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string readyPath = "ready/turn_complete.json";
        const string verifiedProse = "Переправа цела. Вы ждёте пять минут.";
        const string replacementProse = "Переправа разрушена.";
        var reviewed = new List<MortalTurnAuditPacket>();
        var interrupted = new OperationCanceledException("Pause after writing Ready to exercise the real late handler.");
        var reachedLateCut = false;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, verifiedProse,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
            throw interrupted;
        }, reviewAudit: packet =>
        {
            Assert.False(_fs.FileExists(storyPath));
            var prose = Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response");
            reviewed.Add(packet);
            var consistent = prose.Text == verifiedProse;
            var findings = consistent ? Array.Empty<object>() : new object[]
            {
                new { direction = "narrativeToState", quoteDocumentId = prose.Id,
                    quote = replacementProse, assessment = "missing", reason = "The bridge remained intact.",
                    evidence = Array.Empty<object>() }
            };
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = consistent ? "pass" : "fail",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings
            }));
        }, beforeAcceptedMaterialization: () => Task.FromException(
            new InvalidOperationException("The normal accepted finalizer must not run.")),
        beforeLateAcceptedMaterialization: async () =>
        {
            Assert.False(reachedLateCut);
            Assert.False(_fs.FileExists(storyPath));
            var packet = Assert.Single(reviewed);
            Assert.Equal(verifiedProse, Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response").Text);
            reachedLateCut = true;
            if (!replaceAfterReview) return;

            var output = JsonNode.Parse((await _fs.ReadFileAsync(narrativePath))!)!.AsObject();
            Assert.Equal(verifiedProse, output["response"]!.GetValue<string>());
            output["response"] = replacementProse;
            await _fs.WriteFileAtomicAsync(narrativePath, output.ToJsonString());
        });
        var clock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);

        var failure = await Record.ExceptionAsync(() => runtime.Engine.ProcessPlayerTurn("Подождать пять минут."));
        Assert.Same(interrupted, failure);
        Assert.Empty(reviewed);
        Assert.True(_fs.FileExists(readyPath));
        Assert.True(_fs.FileExists(LiveTurnPreparationService.PendingTurnSnapshotManifestPath));
        Assert.False(_fs.FileExists(storyPath));
        Assert.Equal(41, runtime.GameLoop.TurnNumber);

        await runtime.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();

        Assert.True(reachedLateCut, _journeyLogger.Describe());
        var story = await _fs.ReadFileAsync(storyPath);
        if (replaceAfterReview)
        {
            Assert.DoesNotContain(replacementProse, story ?? string.Empty);
            Assert.DoesNotContain(replacementProse, await _fs.ReadFileAsync(narrativePath) ?? string.Empty);
            Assert.Null(story);
            Assert.Equal(41, runtime.GameLoop.TurnNumber);
            Assert.Equal(clock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
        }
        else
        {
            Assert.Single(reviewed);
            Assert.Equal(42, runtime.GameLoop.TurnNumber);
            Assert.Contains(verifiedProse, Assert.Single(story!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        }
        Assert.False(_fs.FileExists(readyPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinaryAuditGate_RecoveredWaitPublishesOnlyItsReviewedResponse(bool replaceAfterReview)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string readyPath = "ready/turn_complete.json";
        const string verifiedProse = "Переправа цела. Вы ждёте пять минут.";
        const string replacementProse = "Переправа разрушена.";
        var reviewed = new List<MortalTurnAuditPacket>();
        var interrupted = new OperationCanceledException("Pause after writing Ready to exercise the real recovered wait.");
        var reachedRecoveredCut = false;
        var staged = false;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            if (staged) return; // WaitForGmResponse must consume the original Ready, not get a second author.
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, verifiedProse,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
            staged = true;
            throw interrupted;
        }, reviewAudit: packet =>
        {
            Assert.False(_fs.FileExists(storyPath));
            var prose = Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response");
            reviewed.Add(packet);
            var consistent = prose.Text == verifiedProse;
            var findings = consistent ? Array.Empty<object>() : new object[]
            {
                new { direction = "narrativeToState", quoteDocumentId = prose.Id,
                    quote = replacementProse, assessment = "missing", reason = "The bridge remained intact.",
                    evidence = Array.Empty<object>() }
            };
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = consistent ? "pass" : "fail",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings
            }));
        }, beforeAcceptedMaterialization: async () =>
        {
            Assert.False(reachedRecoveredCut);
            Assert.False(_fs.FileExists(storyPath));
            var packet = Assert.Single(reviewed);
            Assert.Equal(verifiedProse, Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response").Text);
            reachedRecoveredCut = true;
            if (!replaceAfterReview) return;

            var output = JsonNode.Parse((await _fs.ReadFileAsync(narrativePath))!)!.AsObject();
            Assert.Equal(verifiedProse, output["response"]!.GetValue<string>());
            output["response"] = replacementProse;
            await _fs.WriteFileAtomicAsync(narrativePath, output.ToJsonString());
        });
        var clock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);

        var failure = await Record.ExceptionAsync(() => runtime.Engine.ProcessPlayerTurn("Подождать пять минут."));
        Assert.Same(interrupted, failure);
        Assert.Empty(reviewed);
        Assert.True(_fs.FileExists(readyPath));
        Assert.True(_fs.FileExists(LiveTurnPreparationService.PendingTurnSnapshotManifestPath));
        Assert.False(_fs.FileExists(storyPath));
        Assert.Equal(41, runtime.GameLoop.TurnNumber);

        var accepted = await runtime.Engine.WaitForGmResponse();

        Assert.True(reachedRecoveredCut, _journeyLogger.Describe());
        var story = await _fs.ReadFileAsync(storyPath);
        if (replaceAfterReview)
        {
            Assert.DoesNotContain(replacementProse, story ?? string.Empty);
            Assert.False(accepted);
            Assert.DoesNotContain(replacementProse, await _fs.ReadFileAsync(narrativePath) ?? string.Empty);
            Assert.Null(story);
            Assert.Equal(41, runtime.GameLoop.TurnNumber);
            Assert.Equal(clock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
        }
        else
        {
            Assert.True(accepted, _journeyLogger.Describe());
            Assert.Single(reviewed);
            Assert.Equal(42, runtime.GameLoop.TurnNumber);
            Assert.Contains(verifiedProse, Assert.Single(story!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        }
        Assert.False(_fs.FileExists(readyPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinaryAuditGate_ReachedPostAcceptedRepairInvalidatesTheEarlierReview(bool approveRepaired)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string readyPath = "game_state/control/validation_repair_ready.json";
        const string ledgerPath = "game_state/control/gm_trajectory_ledger.jsonl";
        const string verifiedProse = "Переправа цела. Вы ждёте пять минут.";
        const string repairedProse = "Переправа цела. Вы ждёте шесть минут.";
        const string issue = "world_time_direct_state_negative_minutes";
        TurnRequest? request = null;
        JsonObject? validClock = null;
        string? lastRepair = null;
        var reviews = new List<MortalTurnAuditPacket>();
        var reachedPostValidation = false;
        var repairCount = 0;

        var input = new LivingWorldRepairInput(() => _fs.FileExists(repairPath), () =>
        {
            var repairJson = File.ReadAllText(_fs.ResolvePath(repairPath));
            if (repairJson == lastRepair) return;
            lastRepair = repairJson;
            Assert.True(reachedPostValidation);
            Assert.Equal(1, ++repairCount);
            Assert.NotNull(request);
            Assert.NotNull(validClock);
            var repair = JsonNode.Parse(repairJson)!;
            Assert.Equal(request.RequestId, repair["requestId"]!.GetValue<string>());
            Assert.Equal(request.SessionId, repair["sessionId"]!.GetValue<string>());
            Assert.Equal(request.TurnNumber, repair["turnNumber"]!.GetValue<int>());
            Assert.Contains(repair["errors"]!.AsArray(), entry => entry?["code"]?.GetValue<string>() == issue);
            Assert.False(_fs.FileExists(storyPath));

            // Author only real reply and Ready in the owned test root. Do
            // not mock validator success or mutate the authenticated original.
            var corrected = validClock.DeepClone().AsObject();
            corrected["currentTimeInMinutes"] = corrected["currentTimeInMinutes"]!.GetValue<long>() + 1;
            corrected["timeOfDay"] = "08:06";
            _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, corrected.ToJsonString()).GetAwaiter().GetResult();
            WriteMortalLivingWorldJourneyOutputAsync(request, repairedProse, [MortalLivingWorldSource.WorldTimePath],
                omitNoDueProgressionReport: true, repair: true).GetAwaiter().GetResult();
            File.WriteAllText(_fs.ResolvePath(readyPath), JsonSerializer.Serialize(new
            {
                sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                updatedAtUtc = DateTime.UtcNow.ToString("O"), status = "success"
            }));
        });

        var runtime = await CreateMortalLivingWorldJourneyAsync(async original =>
        {
            request = original;
            var clock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            clock["currentTimeInMinutes"] = clock["currentTimeInMinutes"]!.GetValue<long>() + 5;
            clock["timeOfDay"] = "08:05";
            validClock = clock;
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, clock.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(original, verifiedProse,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
        }, inputOverride: input, reviewAudit: packet =>
        {
            reviews.Add(packet);
            Assert.InRange(reviews.Count, 1, 2);
            var narrative = Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response");
            Assert.Equal(reviews.Count == 1 ? verifiedProse : repairedProse, narrative.Text);
            var accepted = reviews.Count == 1 || approveRepaired;
            var findings = accepted ? Array.Empty<object>() : new object[] { new
            {
                direction = "narrativeToState", quoteDocumentId = narrative.Id, quote = repairedProse,
                assessment = "missing", reason = "Directed independent refusal of the replacement.",
                evidence = Array.Empty<object>()
            }};
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = accepted ? "pass" : "fail",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings
            }));
        }, beforePostAcceptedValidation: async () =>
        {
            Assert.Single(reviews);
            Assert.False(reachedPostValidation);
            Assert.NotNull(validClock);
            reachedPostValidation = true;
            var invalid = validClock.DeepClone().AsObject();
            invalid["currentTimeInMinutes"] = -1;
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, invalid.ToJsonString());
        });
        var originalClock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);

        await runtime.Engine.ProcessPlayerTurn("Подождать пять минут.");

        Assert.True(reachedPostValidation, _journeyLogger.Describe());
        Assert.Equal(1, repairCount);
        var ledger = await _fs.ReadFileAsync(ledgerPath);
        Assert.False(string.IsNullOrWhiteSpace(ledger), _journeyLogger.Describe());
        Assert.Contains(ledger!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)),
            entry => entry?["validation"]?["fullCanonicalStateAccepted"]?.GetValue<bool>() == true &&
                entry["validation"]!["source"]?.GetValue<string>() == "пост-материализации принятого хода" &&
                entry["validation"]!["issueKinds"]?.AsArray().Any(node => node?.GetValue<string>() == issue) == true);
        Assert.Equal(2, reviews.Count);
        Assert.NotEqual(reviews[0].Digest, reviews[1].Digest);
        var reviewRoots = reviews.Select(packet => JsonNode.Parse(packet.InputJson)!).ToArray();
        Assert.Equal(1, reviewRoots[0]["attempt"]!.GetValue<int>());
        Assert.Equal(2, reviewRoots[1]["attempt"]!.GetValue<int>());
        foreach (var field in new[] { "session", "request", "turn", "generation" })
            Assert.True(JsonNode.DeepEquals(reviewRoots[0][field], reviewRoots[1][field]));
        var approvedMinute = JsonNode.Parse(Assert.Single(reviews[1].Documents, doc => doc.Id == "readback.clock").Text)!["currentTimeInMinutes"]!.GetValue<long>();
        Assert.Equal(validClock!["currentTimeInMinutes"]!.GetValue<long>() + 1, approvedMinute);
        Assert.Equal(approveRepaired ? 42 : 41, runtime.GameLoop.TurnNumber);
        if (approveRepaired)
        {
            var story = Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains(repairedProse, story);
            Assert.DoesNotContain(verifiedProse, story);
            Assert.Equal(approvedMinute, JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!["currentTimeInMinutes"]!.GetValue<long>());
            var schedule = JsonNode.Parse((await _fs.ReadFileAsync(ProgressionScheduleService.SchedulePath))!)!;
            Assert.Equal(approvedMinute, schedule["currentWorldTimeInMinutes"]!.GetValue<long>());
            Assert.Equal(0, schedule["pendingWorldCycles"]!.GetValue<int>());
            Assert.Equal(0, schedule["pendingFactionCycles"]!.GetValue<int>());
            await runtime.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();
            Assert.Equal(2, reviews.Count);
            Assert.Contains(repairedProse, Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        }
        else
        {
            Assert.False(_fs.FileExists(storyPath));
            Assert.Equal(originalClock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
        }
    }

    [Theory]
    [InlineData("recovered", true)]
    [InlineData("recovered", false)]
    [InlineData("idle", true)]
    [InlineData("idle", false)]
    public async Task OrdinaryAuditGate_ResumedCallerReauditsAReachedPostAcceptedRepair(string caller, bool approveRepaired)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string readyPath = "game_state/control/validation_repair_ready.json";
        const string ledgerPath = "game_state/control/gm_trajectory_ledger.jsonl";
        const string verifiedProse = "Переправа цела. Вы ждёте пять минут.";
        const string repairedProse = "Переправа цела. Вы ждёте шесть минут.";
        const string issue = "world_time_direct_state_negative_minutes";
        TurnRequest? request = null;
        JsonObject? validClock = null;
        string? lastRepair = null;
        var reviews = new List<MortalTurnAuditPacket>();
        var reachedPostValidation = false;
        var repairCount = 0;
        var staged = false;
        var interrupted = new OperationCanceledException("Stop only after correlated Ready has been authored.");

        var input = new LivingWorldRepairInput(() => _fs.FileExists(repairPath), () =>
        {
            var repairJson = File.ReadAllText(_fs.ResolvePath(repairPath));
            if (repairJson == lastRepair) return;
            lastRepair = repairJson;
            Assert.True(reachedPostValidation);
            Assert.Equal(1, ++repairCount);
            Assert.NotNull(request);
            Assert.NotNull(validClock);
            var repair = JsonNode.Parse(repairJson)!;
            Assert.Equal(request.RequestId, repair["requestId"]!.GetValue<string>());
            Assert.Equal(request.SessionId, repair["sessionId"]!.GetValue<string>());
            Assert.Equal(request.TurnNumber, repair["turnNumber"]!.GetValue<int>());
            Assert.Contains(repair["errors"]!.AsArray(), entry => entry?["code"]?.GetValue<string>() == issue);
            Assert.False(_fs.FileExists(storyPath));

            // Author only real reply and Ready in the owned test root. Do
            // not mock validator success or mutate the authenticated original.
            var corrected = validClock.DeepClone().AsObject();
            corrected["currentTimeInMinutes"] = corrected["currentTimeInMinutes"]!.GetValue<long>() + 1;
            corrected["timeOfDay"] = "08:06";
            _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, corrected.ToJsonString()).GetAwaiter().GetResult();
            WriteMortalLivingWorldJourneyOutputAsync(request, repairedProse, [MortalLivingWorldSource.WorldTimePath],
                omitNoDueProgressionReport: true, repair: true).GetAwaiter().GetResult();
            File.WriteAllText(_fs.ResolvePath(readyPath), JsonSerializer.Serialize(new
            {
                sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                updatedAtUtc = DateTime.UtcNow.ToString("O"), status = "success"
            }));
        });

        var runtime = await CreateMortalLivingWorldJourneyAsync(async original =>
        {
            if (staged) return;
            request = original;
            var clock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            clock["currentTimeInMinutes"] = clock["currentTimeInMinutes"]!.GetValue<long>() + 5;
            clock["timeOfDay"] = "08:05";
            validClock = clock;
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, clock.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(original, verifiedProse,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
            staged = true;
            throw interrupted;
        }, inputOverride: input, reviewAudit: packet =>
        {
            reviews.Add(packet);
            Assert.InRange(reviews.Count, 1, 2);
            var narrative = Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response");
            Assert.Equal(reviews.Count == 1 ? verifiedProse : repairedProse, narrative.Text);
            var accepted = reviews.Count == 1 || approveRepaired;
            var findings = accepted ? Array.Empty<object>() : new object[] { new
            {
                direction = "narrativeToState", quoteDocumentId = narrative.Id, quote = repairedProse,
                assessment = "missing", reason = "Directed independent refusal of the replacement.",
                evidence = Array.Empty<object>()
            }};
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = accepted ? "pass" : "fail",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings
            }));
        }, beforePostAcceptedValidation: async () =>
        {
            Assert.Single(reviews);
            Assert.False(reachedPostValidation);
            Assert.NotNull(validClock);
            reachedPostValidation = true;
            var invalid = validClock.DeepClone().AsObject();
            invalid["currentTimeInMinutes"] = -1;
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, invalid.ToJsonString());
        });
        var originalClock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);

        Assert.Same(interrupted,
            await Record.ExceptionAsync(() => runtime.Engine.ProcessPlayerTurn("Подождать пять минут.")));
        Assert.Empty(reviews);
        Assert.Equal(41, runtime.GameLoop.TurnNumber);
        Assert.False(_fs.FileExists(storyPath));
        if (caller == "recovered")
            await runtime.Engine.WaitForGmResponse();
        else
        {
            Assert.Equal("idle", caller);
            await runtime.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();
        }

        Assert.True(reachedPostValidation, _journeyLogger.Describe());
        Assert.Equal(1, repairCount);
        var ledger = await _fs.ReadFileAsync(ledgerPath);
        Assert.False(string.IsNullOrWhiteSpace(ledger), _journeyLogger.Describe());
        Assert.Contains(ledger!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)),
            entry => entry?["validation"]?["fullCanonicalStateAccepted"]?.GetValue<bool>() == true &&
                entry["validation"]!["source"]?.GetValue<string>() == "пост-материализации принятого хода" &&
                entry["validation"]!["issueKinds"]?.AsArray().Any(node => node?.GetValue<string>() == issue) == true);
        Assert.Equal(2, reviews.Count);
        Assert.NotEqual(reviews[0].Digest, reviews[1].Digest);
        var reviewRoots = reviews.Select(packet => JsonNode.Parse(packet.InputJson)!).ToArray();
        Assert.Equal(1, reviewRoots[0]["attempt"]!.GetValue<int>());
        Assert.Equal(2, reviewRoots[1]["attempt"]!.GetValue<int>());
        foreach (var field in new[] { "session", "request", "turn", "generation" })
            Assert.True(JsonNode.DeepEquals(reviewRoots[0][field], reviewRoots[1][field]));
        var approvedMinute = JsonNode.Parse(Assert.Single(reviews[1].Documents, doc => doc.Id == "readback.clock").Text)!["currentTimeInMinutes"]!.GetValue<long>();
        Assert.Equal(validClock!["currentTimeInMinutes"]!.GetValue<long>() + 1, approvedMinute);
        Assert.Equal(approveRepaired ? 42 : 41, runtime.GameLoop.TurnNumber);
        if (approveRepaired)
        {
            var story = Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains(repairedProse, story);
            Assert.DoesNotContain(verifiedProse, story);
            Assert.Equal(approvedMinute, JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!["currentTimeInMinutes"]!.GetValue<long>());
            var schedule = JsonNode.Parse((await _fs.ReadFileAsync(ProgressionScheduleService.SchedulePath))!)!;
            Assert.Equal(approvedMinute, schedule["currentWorldTimeInMinutes"]!.GetValue<long>());
            Assert.Equal(0, schedule["pendingWorldCycles"]!.GetValue<int>());
            Assert.Equal(0, schedule["pendingFactionCycles"]!.GetValue<int>());
            await runtime.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();
            Assert.Equal(2, reviews.Count);
            Assert.Contains(repairedProse, Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        }
        else
        {
            Assert.False(_fs.FileExists(storyPath));
            Assert.Equal(originalClock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinaryAuditGate_ReportBearingRepairRetainsBothConsumedReports(bool approveRepaired)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string readyPath = "game_state/control/validation_repair_ready.json";
        const string ledgerPath = "game_state/control/gm_trajectory_ledger.jsonl";
        const string verifiedProse = "За четыре часа у переправы ничего не изменилось.";
        const string repairedProse = "Вы прождали четыре часа. Переправа по-прежнему цела.";
        const string issue = "world_time_direct_state_negative_minutes";
        TurnRequest? request = null;
        JsonObject? validClock = null;
        string? lastRepair = null;
        string? submittedLiving = null, submittedProgression = null;
        byte[]? settledSchedule = null, settledHistory = null;
        var reviews = new List<MortalTurnAuditPacket>();
        var reachedPostValidation = false;
        var repairCount = 0;

        var input = new LivingWorldRepairInput(() => _fs.FileExists(repairPath), () =>
        {
            var repairJson = File.ReadAllText(_fs.ResolvePath(repairPath));
            if (repairJson == lastRepair) return;
            lastRepair = repairJson;
            Assert.True(reachedPostValidation);
            Assert.Equal(1, ++repairCount);
            Assert.NotNull(request);
            Assert.NotNull(validClock);
            var repair = JsonNode.Parse(repairJson)!;
            Assert.Equal(request.RequestId, repair["requestId"]!.GetValue<string>());
            Assert.Equal(request.SessionId, repair["sessionId"]!.GetValue<string>());
            Assert.Equal(request.TurnNumber, repair["turnNumber"]!.GetValue<int>());
            Assert.Contains(repair["errors"]!.AsArray(), entry => entry?["code"]?.GetValue<string>() == issue);
            Assert.False(_fs.FileExists(storyPath));

            // Author only real reply and Ready in the owned test root. Do
            // not mock validator success or mutate the authenticated original.
            var corrected = validClock.DeepClone().AsObject();

            _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, corrected.ToJsonString()).GetAwaiter().GetResult();
            Assert.False(_fs.FileExists(MortalLivingWorldSource.ReportPath));
            Assert.False(_fs.FileExists(ProgressionScheduleService.ReportPath));
            var now = DateTime.UtcNow.ToString("O");
            WriteJsonAsync(narrativePath, new { response = repairedProse, timestamp = now }).GetAwaiter().GetResult();
            var ui = JsonNode.Parse(File.ReadAllText(_fs.ResolvePath("output/interface_updates.json")))!.AsObject();
            ui["timestamp"] = now;
            _fs.WriteFileAtomicAsync("output/interface_updates.json", ui.ToJsonString()).GetAwaiter().GetResult();
            File.WriteAllText(_fs.ResolvePath(readyPath), JsonSerializer.Serialize(new
            {
                sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                updatedAtUtc = DateTime.UtcNow.ToString("O"), status = "success"
            }));
        });

        var runtime = await CreateMortalLivingWorldJourneyAsync(async original =>
        {
            request = original;
            var clock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            var start = clock["currentTimeInMinutes"]!.GetValue<long>();
            var end = start + 240;
            clock["currentTimeInMinutes"] = end;
            clock["timeOfDay"] = "12:00";
            validClock = clock;
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, clock.ToJsonString());
            var control = original.ProgressionControl!;
            var from = start;
            if (end - control.LastWorldSimulationTimeInMinutes >= control.WorldCycleMinutes)
                from = Math.Min(from, control.LastWorldSimulationTimeInMinutes);
            if (end - control.LastFactionSimulationTimeInMinutes >= control.FactionCycleMinutes)
                from = Math.Min(from, control.LastFactionSimulationTimeInMinutes);
            var report = new
            {
                events = Array.Empty<object>(), schemaVersion = 1, sessionId = original.SessionId,
                requestId = original.RequestId, turn = original.TurnNumber, fromMinute = from, toMinute = end,
                resolution = "noSignificantChange",
                audit = new[] { "npcs", "factions", "locations", "projects", "world" }
                    .Select(scope => new { scope, reason = "Значимых изменений нет." })
            };
            // The receipt normalizes JSON; these valid wire layouts cannot be reconstructed from it.
            submittedLiving = "  " + JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n  ";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.ReportPath, submittedLiving);
            await WriteMortalLivingWorldJourneyOutputAsync(original, verifiedProse,
                [MortalLivingWorldSource.WorldTimePath, MortalLivingWorldSource.ReportPath], omitNoDueProgressionReport: false);
            submittedProgression = "  " + (await _fs.ReadFileAsync(ProgressionScheduleService.ReportPath))!.Trim() + "\n  ";
            await _fs.WriteFileAtomicAsync(ProgressionScheduleService.ReportPath, submittedProgression);
        }, inputOverride: input, reviewAudit: packet =>
        {
            reviews.Add(packet);
            Assert.InRange(reviews.Count, 1, 2);
            var narrative = Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response");
            Assert.Equal(reviews.Count == 1 ? verifiedProse : repairedProse, narrative.Text);
            Assert.Equal(submittedLiving, Assert.Single(packet.Documents, doc => doc.Id == "submitted.living-report").Text);
            Assert.Equal(submittedProgression, Assert.Single(packet.Documents, doc => doc.Id == "submitted.progression-report").Text);
            if (reviews.Count == 2)
            {
                Assert.False(_fs.FileExists(MortalLivingWorldSource.ReportPath));
                Assert.False(_fs.FileExists(ProgressionScheduleService.ReportPath));
                Assert.Equal(settledSchedule, File.ReadAllBytes(_fs.ResolvePath(ProgressionScheduleService.SchedulePath)));
                Assert.Equal(settledHistory, File.ReadAllBytes(_fs.ResolvePath(MortalLivingWorldSource.HistoryPath)));
                var inventory = JsonNode.Parse(Assert.Single(packet.Documents, doc => doc.Id == "living-world.presence").Text);
                Assert.False(inventory!["files"]!["readback.progression-report"]!["present"]!.GetValue<bool>());
                Assert.Equal(CanonicalJsonUtf8.DecodeOneOptionalBom(settledSchedule!),
                    Assert.Single(packet.Documents, doc => doc.Id == "readback.progression-schedule").Text);
            }
            var accepted = reviews.Count == 1 || approveRepaired;
            var findings = accepted ? Array.Empty<object>() : new object[] { new
            {
                direction = "narrativeToState", quoteDocumentId = narrative.Id, quote = repairedProse,
                assessment = "missing", reason = "Directed independent refusal of the replacement.",
                evidence = Array.Empty<object>()
            }};
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = accepted ? "pass" : "fail",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings
            }));
        }, beforePostAcceptedValidation: async () =>
        {
            Assert.Single(reviews);
            Assert.False(reachedPostValidation);
            Assert.NotNull(validClock);
            reachedPostValidation = true;
            Assert.False(_fs.FileExists(MortalLivingWorldSource.ReportPath));
            Assert.False(_fs.FileExists(ProgressionScheduleService.ReportPath));
            settledSchedule = await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath);
            settledHistory = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath);
            Assert.NotNull(settledSchedule);
            Assert.NotNull(settledHistory);
            var history = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(settledHistory!))!;
            var receipt = Assert.Single(history["entries"]!.AsArray())!;
            Assert.Equal(request!.RequestId, receipt["requestId"]!.GetValue<string>());
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(submittedLiving!), receipt["report"]));
            var invalid = validClock.DeepClone().AsObject();
            invalid["currentTimeInMinutes"] = -1;
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, invalid.ToJsonString());
        });
        var originalClock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);

        var originalHistory = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath);
        await runtime.Engine.ProcessPlayerTurn("Подождать четыре часа.");

        Assert.True(reachedPostValidation, _journeyLogger.Describe());
        Assert.Equal(1, repairCount);
        var ledger = await _fs.ReadFileAsync(ledgerPath);
        Assert.False(string.IsNullOrWhiteSpace(ledger), _journeyLogger.Describe());
        Assert.Contains(ledger!.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)),
            entry => entry?["validation"]?["fullCanonicalStateAccepted"]?.GetValue<bool>() == true &&
                entry["validation"]!["source"]?.GetValue<string>() == "пост-материализации принятого хода" &&
                entry["validation"]!["issueKinds"]?.AsArray().Any(node => node?.GetValue<string>() == issue) == true);
        Assert.Equal(2, reviews.Count);
        Assert.NotEqual(reviews[0].Digest, reviews[1].Digest);
        var reviewRoots = reviews.Select(packet => JsonNode.Parse(packet.InputJson)!).ToArray();
        Assert.Equal(1, reviewRoots[0]["attempt"]!.GetValue<int>());
        Assert.Equal(2, reviewRoots[1]["attempt"]!.GetValue<int>());
        foreach (var field in new[] { "session", "request", "turn", "generation" })
            Assert.True(JsonNode.DeepEquals(reviewRoots[0][field], reviewRoots[1][field]));
        var approvedMinute = JsonNode.Parse(Assert.Single(reviews[1].Documents, doc => doc.Id == "readback.clock").Text)!["currentTimeInMinutes"]!.GetValue<long>();
        Assert.Equal(validClock!["currentTimeInMinutes"]!.GetValue<long>(), approvedMinute);
        Assert.Equal(approveRepaired ? 42 : 41, runtime.GameLoop.TurnNumber);
        if (approveRepaired)
        {
            var story = Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains(repairedProse, story);
            Assert.DoesNotContain(verifiedProse, story);
            Assert.Equal(approvedMinute, JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!["currentTimeInMinutes"]!.GetValue<long>());
            var schedule = JsonNode.Parse((await _fs.ReadFileAsync(ProgressionScheduleService.SchedulePath))!)!;
            Assert.Equal(approvedMinute, schedule["currentWorldTimeInMinutes"]!.GetValue<long>());
            Assert.Equal(settledSchedule, await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath));
            Assert.Equal(settledHistory, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath));
            await runtime.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();
            Assert.Equal(2, reviews.Count);
            Assert.Equal(settledSchedule, await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath));
            Assert.Equal(settledHistory, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath));
            Assert.Contains(repairedProse, Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        }
        else
        {
            Assert.False(_fs.FileExists(storyPath));
            Assert.Equal(originalHistory, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath));
            Assert.Equal(originalClock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
        }
    }

    [Fact]
    public async Task OrdinaryAuditGate_ReauditsReplacementOnSameRequest()
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string readyPath = "game_state/control/validation_repair_ready.json";
        const string falseProse = "Переправа разрушена.";
        const string correctedProse = "Переправа цела. Вы ждёте пять минут.";
        TurnRequest? original = null;
        byte[]? requestBytes = null, manifestBytes = null, authorityBytes = null, initialClock = null, preparedSchedule = null;
        bool responded = false;
        int repairs = 0;
        string? priorRepair = null;
        var observed = new List<MortalTurnAuditPacket>();
        var input = new LivingWorldRepairInput(() => _fs.FileExists(repairPath), () =>
        {
            var current = File.ReadAllText(_fs.ResolvePath(repairPath));
            if (priorRepair == current) return;
            priorRepair = current;
            repairs++;
            var repair = JsonNode.Parse(current)!;
            Assert.NotNull(original);
            Assert.Equal(original.SessionId, repair["sessionId"]!.GetValue<string>());
            Assert.Equal(original.RequestId, repair["requestId"]!.GetValue<string>());
            Assert.Equal(original.TurnNumber, repair["turnNumber"]!.GetValue<int>());
            Assert.True(repair["fullTurnResubmissionRequired"]!.GetValue<bool>(), $"Repair #{repairs}: {current}");
            Assert.Empty(repair["requiredResubmissionPaths"]!.AsArray());
            var codes = repair["errors"]!.AsArray().Select(x => x!["code"]!.GetValue<string>()).ToArray();
            Assert.Contains("mortal_living_world_audit_disagreement", codes);
            Assert.Equal(requestBytes, File.ReadAllBytes(_fs.ResolvePath("input/turn_request.json")));
            Assert.Equal(manifestBytes, File.ReadAllBytes(_fs.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotManifestPath)));
            Assert.Equal(authorityBytes, File.ReadAllBytes(_fs.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath)));
            Assert.Equal(initialClock, File.ReadAllBytes(_fs.ResolvePath(MortalLivingWorldSource.WorldTimePath)));
            Assert.Equal(preparedSchedule, File.ReadAllBytes(_fs.ResolvePath(ProgressionScheduleService.SchedulePath)));
            Assert.False(_fs.FileExists(storyPath));
            Assert.False(_fs.FileExists(narrativePath));
            if (repairs == 2)
            {
                Assert.Contains("mismatched_repair_ready_context", codes);
                AuthorAsync(original, correctedProse, repair: true).GetAwaiter().GetResult();
                responded = true;
            }
            else Assert.Equal(1, repairs);
            File.WriteAllText(_fs.ResolvePath(readyPath), JsonSerializer.Serialize(new
            {
                sessionId = original.SessionId, requestId = repairs == 1 ? "obsolete" : original.RequestId,
                turnNumber = original.TurnNumber, updatedAtUtc = DateTime.UtcNow.ToString("O"), status = "success"
            }));
        });
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            original = request;
            requestBytes = await _fs.ReadFileBytesAsync("input/turn_request.json");
            manifestBytes = await _fs.ReadFileBytesAsync(LiveTurnPreparationService.PendingTurnSnapshotManifestPath);
            authorityBytes = await _fs.ReadFileBytesAsync(PendingTurnSnapshotAuthority.AuthorityPath);
            initialClock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);
            preparedSchedule = await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath);
            await AuthorAsync(request, falseProse, repair: false);
        }, inputOverride: input, reviewAudit: packet =>
        {
            observed.Add(packet);
            var narrative = Assert.Single(packet.Documents, row => row.Path == narrativePath + "#/response");
            Assert.Equal(responded ? correctedProse : falseProse, narrative.Text);
            Assert.False(_fs.FileExists(storyPath));
            var reply = new JsonObject
            {
                ["schemaVersion"] = 1, ["packetDigest"] = packet.Digest, ["verdict"] = responded ? "pass" : "fail",
                ["reviewedDocuments"] = new JsonArray(packet.Documents.Select(x => (JsonNode?)JsonValue.Create(x.Id)).ToArray()),
                ["findings"] = responded ? new JsonArray() : new JsonArray(new JsonObject
                {
                    ["direction"] = "narrativeToState", ["quoteDocumentId"] = narrative.Id,
                    ["quote"] = falseProse, ["assessment"] = "missing",
                    ["reason"] = "The crossing was not changed.", ["evidence"] = new JsonArray()
                })
            };
            return Task.FromResult<string?>(reply.ToJsonString());
        });

        await runtime.Engine.ProcessPlayerTurn("Подождать пять минут.");

        Assert.True(runtime.GameLoop.TurnNumber == 42, _journeyLogger.Describe());
        Assert.Equal(2, repairs);
        Assert.Equal(2, observed.Count);
        Assert.NotEqual(observed[0].Digest, observed[1].Digest);
        using var first = JsonDocument.Parse(observed[0].InputJson);
        using var second = JsonDocument.Parse(observed[1].InputJson);
        foreach (var key in new[] { "session", "generation", "request", "turn" })
            Assert.Equal(first.RootElement.GetProperty(key).GetRawText(), second.RootElement.GetProperty(key).GetRawText());
        Assert.Equal(1, first.RootElement.GetProperty("attempt").GetInt32());
        Assert.Equal(2, second.RootElement.GetProperty("attempt").GetInt32());
        var story = Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(correctedProse, story);
        Assert.DoesNotContain(falseProse, story);
        var settledClock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!);
        var originalClock = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(initialClock!));
        Assert.Equal(originalClock!["currentTimeInMinutes"]!.GetValue<long>() + 5,
            settledClock!["currentTimeInMinutes"]!.GetValue<long>());
        Assert.False(_fs.FileExists(repairPath));
        Assert.False(_fs.FileExists(readyPath));
        Assert.False(_fs.FileExists(MortalLivingWorldSource.ReportPath));

        async Task AuthorAsync(TurnRequest request, string prose, bool repair)
        {
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, prose,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true, repair: repair);
        }
    }

    [Theory]
    [InlineData("fail", false, false)]
    [InlineData("pass", true, true)]
    [InlineData("pass", false, true)]
    [InlineData("pass", false, false)]
    public async Task OrdinaryAuditGate_BlocksDisagreementOrStaleReplyBeforeSettlement(
        string verdict, bool reportsMissingCrossing, bool changesNarrativeAfterReview)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string mapPath = MortalLocationMaterializationContract.WorldMapPath;
        var prose = reportsMissingCrossing ? "Переправа разрушена." : "Слух о разрушении переправы не подтверждён.";
        int reviewCalls = 0;
        byte[]? beforeProgression = null;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            beforeProgression = await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath);
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, prose,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
        }, reviewAudit: async packet =>
        {
            reviewCalls++;
            Assert.False(_fs.FileExists(storyPath));
            Assert.Equal(beforeProgression, await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath));
            Assert.False(_fs.FileExists(repairPath));
            var narrative = Assert.Single(packet.Documents, row => row.Path == narrativePath + "#/response");
            Assert.Equal(prose, narrative.Text);
            var findings = reportsMissingCrossing
                ? new JsonArray(new JsonObject
                {
                    ["direction"] = "narrativeToState", ["quoteDocumentId"] = narrative.Id,
                    ["quote"] = prose, ["assessment"] = "missing",
                    ["reason"] = "The crossing was not changed.", ["evidence"] = new JsonArray()
                }) : new JsonArray();
            var reply = new JsonObject
            {
                ["schemaVersion"] = 1, ["packetDigest"] = packet.Digest, ["verdict"] = verdict,
                ["reviewedDocuments"] = new JsonArray(packet.Documents.Select(x => (JsonNode?)JsonValue.Create(x.Id)).ToArray()),
                ["findings"] = findings
            };
            if (changesNarrativeAfterReview)
                await WriteJsonAsync(narrativePath, new { response = "Сцена изменена после проверки." });
            return reply.ToJsonString();
        });
        var clock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);
        var map = await _fs.ReadFileBytesAsync(mapPath);
        var history = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath);

        await runtime.Engine.ProcessPlayerTurn("Подождать пять минут.");

        Assert.True(reviewCalls == 1, $"Review calls: {reviewCalls}; turn: {runtime.GameLoop.TurnNumber}. {_journeyLogger.Describe()}");
        var accepts = verdict == "pass" && !reportsMissingCrossing && !changesNarrativeAfterReview;
        Assert.Equal(accepts ? 42 : 41, runtime.GameLoop.TurnNumber);
        Assert.Equal(map, await _fs.ReadFileBytesAsync(mapPath));
        Assert.Equal(history, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath));
        Assert.False(_fs.FileExists(repairPath));
        if (accepts)
            Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        else
        {
            Assert.False(_fs.FileExists(storyPath));
            Assert.Equal(clock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
            // The client can initialize the schedule during pre-send and refresh
            // its housekeeping timestamp during rollback. No cycle or clock advances.
            var expectedSchedule = ScheduleWithoutTimestamp(Assert.IsType<byte[]>(beforeProgression));
            var actualSchedule = ScheduleWithoutTimestamp(Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath)));
            Assert.True(JsonNode.DeepEquals(expectedSchedule, actualSchedule),
                $"Progression changed after refused turn: expected {expectedSchedule}, actual {actualSchedule}.");
        }

        static JsonObject ScheduleWithoutTimestamp(byte[] bytes)
        {
            var node = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(bytes))!.AsObject();
            Assert.True(node.Remove("lastUpdatedUtc"));
            return node;
        }
    }
}
