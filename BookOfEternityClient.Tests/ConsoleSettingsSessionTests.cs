using System.Reflection;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.WebUi;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class ConsoleSettingsSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-console-draft-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly GameSettings _live = new() { MusicEnabled = false, SoundEnabled = false };
    private readonly StateManager _state;
    private readonly SystemModService _mods;
    private Action<TrustedLocalPublicationPhase, int>? _observe;
    private Action? _closing;
    private Action<string>? _read;
    private bool _settingsPublication;
    private const string Projection = LocalSettingsPreparation.ProjectionPath;

    public ConsoleSettingsSessionTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                BeforeCanonicalMutationBoundaryAsync = path =>
                {
                    if (path.Replace('\\', '/') == "config.json") _settingsPublication = true;
                    return Task.CompletedTask;
                },
                LocalPublicationObserver = (phase, index) => { if (_settingsPublication) _observe?.Invoke(phase, index); },
                BeforeCanonicalReadOpenAsync = path => { _read?.Invoke(path.Replace('\\', '/')); return Task.CompletedTask; },
                SessionOperationClosingAsync = () => { _closing?.Invoke(); return Task.CompletedTask; }
            });
        _state = new StateManager(_files, _live, NullLogger<StateManager>.Instance);
        _mods = new SystemModService(_files, _live, NullLogger<SystemModService>.Instance);
    }

    private async Task<ConsoleSettingsSession> Open()
    {
        await _state.BootstrapLocalStorageAsync();
        _settingsPublication = false;
        return await ConsoleSettingsSession.OpenAsync(_files, _state, _mods);
    }

    [Fact]
    public async Task CurrentPascalCaseBridgeProfileSurvivesAnUnrelatedReviewerChoice()
    {
        await _state.BootstrapLocalStorageAsync();
        var profile = new GameSettings {
            GmBridgeBackend = "OwnedTerminal", GmMainOwnerBackend = "NativeLineage",
            GmCliLaunchCommand = "test-local-command", GmBridgeShellWorkingDirectory = "local-work",
            MusicEnabled = false, SoundEnabled = false, GmTimeoutSeconds = 600,
            GmCliInputProfile = new() { IdleMarker = "NEUTRAL READY", PromptPrefix = "RELAY> " }
        };
        File.WriteAllText(_files.ResolvePath("config.json"), System.Text.Json.JsonSerializer.Serialize(profile));
        var draft = await ConsoleSettingsSession.OpenAsync(_files, _state, _mods);
        Assert.Equal("OwnedTerminal", draft.Draft.GmBridgeBackend);
        Assert.Equal("NativeLineage", draft.Draft.GmMainOwnerBackend);
        Assert.Equal("RELAY> ", draft.Draft.GmCliInputProfile.PromptPrefix);
        draft.Draft.MortalIndependentReviewerEnabled = true;
        Assert.Equal(BrowserPreparedWriteDisposition.Committed, (await draft.SaveAsync()).Disposition);
        var fresh = await ConsoleSettingsSession.OpenAsync(_files, _state, _mods);
        Assert.True(fresh.Draft.MortalIndependentReviewerEnabled);
        Assert.Equal("OwnedTerminal", fresh.Draft.GmBridgeBackend);
        Assert.Equal("NativeLineage", fresh.Draft.GmMainOwnerBackend);
        Assert.Equal("test-local-command", fresh.Draft.GmCliLaunchCommand);
        Assert.Equal("local-work", fresh.Draft.GmBridgeShellWorkingDirectory);
        Assert.Equal("RELAY> ", fresh.Draft.GmCliInputProfile.PromptPrefix);
        Assert.Equal(600, fresh.Draft.GmTimeoutSeconds);
        Assert.False(fresh.Draft.MusicEnabled); Assert.False(fresh.Draft.SoundEnabled);
    }

    [Fact]
    public async Task ConflictingCaseVariantSettingsDoNotSilentlySelectOne()
    {
        await _state.BootstrapLocalStorageAsync();
        var path = _files.ResolvePath("config.json");
        const string ambiguous = "{\"gmBridgeBackend\":\"OwnedTerminal\",\"GmBridgeBackend\":\"ConPTYBridge\"}";
        File.WriteAllText(path, ambiguous);
        await Assert.ThrowsAnyAsync<InvalidDataException>(() => ConsoleSettingsSession.OpenAsync(_files, _state, _mods));
        Assert.Equal(ambiguous, File.ReadAllText(path));
    }

    [Fact]
    public async Task OpenDoesNotCreateAMissingGeneration()
    {
        await _state.BootstrapLocalStorageAsync();
        File.Delete(_files.SessionGenerationPath);
        await Assert.ThrowsAnyAsync<InvalidDataException>(() => ConsoleSettingsSession.OpenAsync(_files, _state, _mods));
        Assert.False(File.Exists(_files.SessionGenerationPath));
    }

    [Fact]
    public async Task DraftIsDetachedAndDoesNotKeepTheCanonicalLeaseAcrossMenuInput()
    {
        var session = await Open();
        session.Draft.Language = "en";
        Assert.Equal("ru", _live.Language); Assert.NotSame(_live, session.Draft);
        var acquisition = _files.AcquireCanonicalWriteLeaseAsync();
        await using var lease = await acquisition.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(session.RequiresReload);
    }

    [Fact]
    public async Task CommitUsesConsoleOwnerAndKeepsLiveSettingsReferenceThenAdvancesBaseline()
    {
        var session = await Open(); var draft = session.Draft; var ownerSeen = false;
        session.Draft.Language = "en";
        var result = await session.SaveAsync(() =>
        {
            using var reader = new StreamReader(_files.ResolvePath(LocalUiSessionLockService.LockPath));
            var owner = JsonNode.Parse(reader.ReadToEnd())!;
            Assert.Equal("console", owner["ownerKind"]!.GetValue<string>());
            Assert.StartsWith("console:", owner["ownerId"]!.GetValue<string>());
            Assert.Equal("en", _live.Language); Assert.Same(_live, _state.Settings);
            Assert.True(File.Exists(_files.ResolvePath(Projection)));
            Assert.True(File.Exists(_files.ResolvePath(SystemModService.ManifestPath)));
            ownerSeen = true; return Task.CompletedTask;
        });
        Assert.True(ownerSeen); Assert.Equal(BrowserPreparedWriteDisposition.Committed, result.Disposition);
        Assert.False(result.NeedsFollowUp); Assert.Same(draft, session.Draft);
        session.Draft.Language = "ru";
        Assert.Equal(BrowserPreparedWriteDisposition.Committed, (await session.SaveAsync()).Disposition);
        Assert.Equal("ru", _live.Language); Assert.False(session.RequiresReload);
    }

    [Theory]
    [InlineData("rollback")]
    [InlineData("uncertain")]
    [InlineData("committed-cleanup")]
    public async Task PublicationOutcomePreservesDraftAndOnlyAcceptsCommittedRuntime(string cut)
    {
        var session = await Open(); var before = File.ReadAllBytes(_files.ResolvePath("config.json"));
        session.Draft.Language = "en"; var injected = false;
        _observe = (phase, _) =>
        {
            var wanted = cut == "committed-cleanup" ? TrustedLocalPublicationPhase.Committed : TrustedLocalPublicationPhase.MemberPublished;
            if (injected || phase != wanted) return;
            injected = true;
            if (cut == "uncertain") File.WriteAllBytes(_files.ResolvePath(Projection), [99]);
            throw new InvalidOperationException("Injected console settings interruption.");
        };
        var result = await session.SaveAsync();
        Assert.True(injected); Assert.Equal("en", session.Draft.Language);
        if (cut == "rollback")
        {
            Assert.Equal(BrowserPreparedWriteDisposition.RolledBack, result.Disposition);
            Assert.Equal(before, File.ReadAllBytes(_files.ResolvePath("config.json")));
            Assert.Equal("ru", _live.Language); Assert.False(session.RequiresReload);
        }
        else if (cut == "uncertain")
        {
            Assert.Equal(BrowserPreparedWriteDisposition.Uncertain, result.Disposition);
            Assert.Equal("ru", _live.Language); Assert.True(session.RequiresReload);
            _observe = null;
            Assert.Equal(BrowserPreparedWriteDisposition.Blocked, (await session.SaveAsync()).Disposition);
            Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(_files.ResolvePath(Projection)));
        }
        else
        {
            Assert.Equal(BrowserPreparedWriteDisposition.Committed, result.Disposition);
            Assert.True(result.NeedsFollowUp); Assert.Equal("en", _live.Language);
            Assert.True(session.RequiresReload);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RuntimeOrClosingFailureCannotRelabelCommittedFiles(bool closing)
    {
        var session = await Open(); session.Draft.Language = "en";
        if (closing) _closing = () => throw new IOException("Injected outer close failure.");
        var result = await session.SaveAsync(() => closing ? Task.CompletedTask : throw new IOException("Runtime refresh failed."));
        Assert.Equal(BrowserPreparedWriteDisposition.Committed, result.Disposition);
        Assert.True(result.NeedsFollowUp); Assert.True(session.RequiresReload);
        Assert.Equal("en", _live.Language);
        using var reader = new StreamReader(_files.ResolvePath("config.json"));
        Assert.Equal("en", JsonNode.Parse(reader.ReadToEnd())!["language"]!.GetValue<string>());
    }

    [Fact]
    public async Task AudioPreviewUsesDraftThenRestoresAcceptedSettingsWhenDisposed()
    {
        var music = Path.Combine(_files.BasePath, "Music"); Directory.CreateDirectory(music);
        File.WriteAllText(Path.Combine(music, "Main Theme.mp3"), "synthetic controlled decoder-free asset");
        var backend = new ControlledAudioBackend();
        await using var audio = new AudioService(_files, new GameSettings { MusicEnabled = true, MusicVolume = 50 },
            NullLogger<AudioService>.Instance, backend);
        await audio.PlayMainMenuMusicAsync();
        var original = backend.Sessions.First();
        var draft = new GameSettings { MusicEnabled = false, MusicVolume = 50 };
        var preview = audio.BeginSettingsPreview(draft);
        await audio.ApplySettingsAsync(); Assert.True(original.Disposed);
        preview.Dispose(); preview.Dispose();
        await audio.PlayMainMenuMusicAsync();
        var accepted = backend.Sessions.Last();
        await audio.ApplySettingsAsync(); Assert.False(accepted.Disposed);
        await audio.StopAllAsync(); Assert.True(accepted.Disposed);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("owner")]
    public async Task PendingTurnOrOtherOwnerBlocksTheDraftWithoutRuntimeAcceptance(string blocker)
    {
        var session = await Open(); session.Draft.Language = "en";
        var before = File.ReadAllBytes(_files.ResolvePath("config.json"));
        if (blocker == "pending") await _files.WriteFileAtomicAsync("input/turn_request.json", "{}");
        else await new LocalUiSessionLockService(_files).AcquireOrRefreshAsync(
            new("other", "browser", "Other UI", TimeSpan.FromSeconds(120)), "Other operation");
        var result = await session.SaveAsync();
        Assert.Equal(BrowserPreparedWriteDisposition.Blocked, result.Disposition);
        Assert.Equal(before, File.ReadAllBytes(_files.ResolvePath("config.json")));
        Assert.Equal("ru", _live.Language); Assert.Equal("en", session.Draft.Language);
        Assert.DoesNotContain("Browser-write", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleConfigRequiresReloadBeforeAnotherSave()
    {
        var session = await Open(); session.Draft.Language = "en";
        var changed = _state.EncodeLocalSettings(new GameSettings { Language = "ru", Difficulty = "hard" });
        File.WriteAllBytes(_files.ResolvePath("config.json"), changed);
        var result = await session.SaveAsync();
        Assert.Equal(BrowserPreparedWriteDisposition.Blocked, result.Disposition);
        Assert.True(session.RequiresReload); Assert.Equal("en", session.Draft.Language);
        Assert.Equal(changed, File.ReadAllBytes(_files.ResolvePath("config.json")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedOrMissingGenerationCannotBeAdoptedOrBootstrappedBySave(bool absent)
    {
        var session = await Open(); session.Draft.Language = "en";
        var before = File.ReadAllBytes(_files.ResolvePath("config.json"));
        if (absent) File.Delete(_files.SessionGenerationPath);
        else File.WriteAllText(_files.SessionGenerationPath,
            "{\"SchemaVersion\":1,\"GenerationId\":\"11111111111111111111111111111111\"}");
        var result = await session.SaveAsync();
        Assert.Equal(BrowserPreparedWriteDisposition.Blocked, result.Disposition);
        Assert.True(session.RequiresReload); Assert.Equal("ru", _live.Language);
        Assert.Equal(before, File.ReadAllBytes(_files.ResolvePath("config.json")));
        if (absent) Assert.False(File.Exists(_files.SessionGenerationPath));
    }

    [Fact]
    public async Task ExplicitReloadDiscardsDraftAndAcceptsConfirmedConfigWithoutChangingReferences()
    {
        var session = await Open(); var draft = session.Draft; draft.Language = "en";
        File.WriteAllBytes(_files.ResolvePath("config.json"), _state.EncodeLocalSettings(new GameSettings { Difficulty = "hard" }));
        await session.SaveAsync(); var refreshed = false;
        await session.ReloadAsync(() => { refreshed = true; Assert.Equal("hard", _live.Difficulty); return Task.CompletedTask; });
        Assert.True(refreshed); Assert.Same(draft, session.Draft); Assert.Same(_live, _state.Settings);
        Assert.Equal("ru", draft.Language); Assert.Equal("hard", draft.Difficulty); Assert.False(session.RequiresReload);
        draft.Language = "en";
        Assert.Equal(BrowserPreparedWriteDisposition.Committed, (await session.SaveAsync()).Disposition);
    }

    [Fact]
    public async Task ReloadRejectsAReplacedSessionAndRetainsTheUnacceptedDraft()
    {
        var session = await Open(); session.Draft.Language = "en";
        File.WriteAllText(_files.SessionGenerationPath,
            "{\"SchemaVersion\":1,\"GenerationId\":\"11111111111111111111111111111111\"}");
        await Assert.ThrowsAsync<SessionReplacedException>(() => session.ReloadAsync());
        Assert.True(session.RequiresReload); Assert.Equal("en", session.Draft.Language); Assert.Equal("ru", _live.Language);
    }

    [Fact]
    public async Task ReloadCannotClaimUnknownPublicationEvidenceWasDiscarded()
    {
        var session = await Open(); session.Draft.Language = "en"; var injected = false;
        _observe = (phase, _) =>
        {
            if (injected || phase != TrustedLocalPublicationPhase.MemberPublished) return;
            injected = true; File.WriteAllBytes(_files.ResolvePath(Projection), [99]);
            throw new InvalidOperationException("Unknown content after console publication.");
        };
        Assert.Equal(BrowserPreparedWriteDisposition.Uncertain, (await session.SaveAsync()).Disposition);
        _observe = null;
        await Assert.ThrowsAnyAsync<InvalidDataException>(() => session.ReloadAsync());
        Assert.True(session.RequiresReload); Assert.Equal("en", session.Draft.Language); Assert.Equal("ru", _live.Language);
        Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(_files.ResolvePath(Projection)));
    }

    [Fact]
    public async Task ModListingUsesDraftSelectionAndPortableInputValidationWithoutPublication()
    {
        var session = await Open();
        File.WriteAllText(_files.ResolvePath("mods/weather.json"), "{\"modId\":\"weather\"}");
        session.Draft.EnabledSystemMods = ["weather.json"];
        var before = File.ReadAllBytes(_files.ResolvePath("config.json"));
        var mods = await session.ReadModsAsync();
        Assert.True(Assert.Single(mods).Enabled); Assert.Empty(_live.EnabledSystemMods);
        Assert.Equal(before, File.ReadAllBytes(_files.ResolvePath("config.json")));
        File.Delete(_files.ResolvePath("mods/weather.json"));
        File.CreateSymbolicLink(_files.ResolvePath("mods/weather.json"), _files.ResolvePath("config.json"));
        await Assert.ThrowsAnyAsync<InvalidDataException>(() => session.ReadModsAsync());
    }

    [Fact]
    public async Task OneShotPreparationReadFailureKeepsUnchangedDraftRetryable()
    {
        var session = await Open(); session.Draft.Language = "en";
        var before = File.ReadAllBytes(_files.ResolvePath("config.json")); var injected = false;
        _read = path =>
        {
            if (path != "config.json" || injected) return;
            injected = true; throw new IOException("One-shot settings read interruption.");
        };
        var failed = await session.SaveAsync();
        Assert.True(injected); Assert.Equal(BrowserPreparedWriteDisposition.Blocked, failed.Disposition);
        Assert.Equal(before, File.ReadAllBytes(_files.ResolvePath("config.json")));
        Assert.Equal("ru", _live.Language); Assert.Equal("en", session.Draft.Language);
        Assert.False(session.RequiresReload);
        _read = null;
        Assert.Equal(BrowserPreparedWriteDisposition.Committed, (await session.SaveAsync()).Disposition);
        Assert.Equal("en", _live.Language);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("owner")]
    public async Task SynchronizedEntryIsReadOnlyEvenWhileAnotherWriterBlocksPublication(string blocker)
    {
        var session = await Open(); Assert.Equal(BrowserPreparedWriteDisposition.Committed, (await session.SaveAsync()).Disposition);
        // Encoding/whitespace alone must not manufacture an entrypoint write.
        var text = File.ReadAllText(_files.ResolvePath("config.json"));
        var encoded = System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes(" \n" + text + "\n")).ToArray();
        File.WriteAllBytes(_files.ResolvePath("config.json"), encoded);
        session = await ConsoleSettingsSession.OpenAsync(_files, _state, _mods);
        if (blocker == "pending") await _files.WriteFileAtomicAsync("input/turn_request.json", "{}");
        else await new LocalUiSessionLockService(_files).AcquireOrRefreshAsync(
            new("other", "browser", "Other UI", TimeSpan.FromSeconds(120)), "Other operation");
        var published = false; _observe = (_, _) => published = true;
        _live.Language = "en"; // A prior runtime snapshot; the complete confirmed set is ru.
        Assert.True(await session.TryAcceptSynchronizedSettingsAsync());
        Assert.Equal("ru", _live.Language);
        Assert.False(published); Assert.Equal(encoded, File.ReadAllBytes(_files.ResolvePath("config.json")));
    }

    [Fact]
    public async Task EntryWithChangedMembersReportsPublicationNeededAndRetainsPendingAdmission()
    {
        var session = await Open();
        await _files.WriteFileAtomicAsync("input/turn_request.json", "{}");
        var before = File.ReadAllBytes(_files.ResolvePath("config.json"));
        session.Draft.Language = "en";
        Assert.False(await session.TryAcceptSynchronizedSettingsAsync());
        Assert.Equal("ru", _live.Language); Assert.Equal("en", session.Draft.Language);
        Assert.Equal(BrowserPreparedWriteDisposition.Blocked, (await session.SaveAsync()).Disposition);
        Assert.False(File.Exists(_files.ResolvePath(Projection)));
        Assert.Equal(before, File.ReadAllBytes(_files.ResolvePath("config.json")));
    }

    [Fact]
    public async Task SynchronizedEntryCannotAcceptAStaleGeneration()
    {
        var session = await Open(); await session.SaveAsync();
        File.WriteAllText(_files.SessionGenerationPath,
            "{\"SchemaVersion\":1,\"GenerationId\":\"11111111111111111111111111111111\"}");
        await Assert.ThrowsAsync<SessionReplacedException>(() => session.TryAcceptSynchronizedSettingsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviewUnwindRestoresLanguageFontAndAudioAfterExceptionOrRejectedReload(bool rejectedReload)
    {
        var session = await Open(); var acceptedFont = _live.ConsoleFontSize;
        session.Draft.Language = "en"; session.Draft.ConsoleFontSize = 30;
        session.Draft.MusicEnabled = true; session.Draft.MusicVolume = 50;
        var loc = new BookOfEternityClient.UI.LocalizationManager { CurrentLanguage = "ru" };
        var music = Path.Combine(_files.BasePath, "Music"); Directory.CreateDirectory(music);
        File.WriteAllText(Path.Combine(music, "Main Theme.mp3"), "synthetic controlled decoder-free asset");
        var backend = new ControlledAudioBackend();
        await using var audio = new AudioService(_files, _live, NullLogger<AudioService>.Instance, backend);
        var appearance = new ConsoleAppearanceService(_live, NullLogger<ConsoleAppearanceService>.Instance);
        var restoredPlayback = false;
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var preview = new ConsoleSettingsPreview(_live, session.Draft, loc, audio, appearance, settings =>
            {
                if (ReferenceEquals(settings, _live)) restoredPlayback = true;
                return settings.MusicEnabled ? audio.PlayMainMenuMusicAsync() : audio.StopMusicAsync();
            });
            await preview.ApplyAsync();
            Assert.Equal("en", loc.CurrentLanguage); Assert.Equal("ru", _live.Language);
            Assert.Equal(acceptedFont, _live.ConsoleFontSize); Assert.False(backend.Sessions.Last().Disposed);
            if (rejectedReload)
            {
                File.Delete(_files.SessionGenerationPath);
                await session.ReloadAsync();
            }
            else throw new ApplicationException("Scripted input exhausted during preview.");
        });
        if (rejectedReload) Assert.IsType<SessionReplacedException>(failure);
        else Assert.IsType<ApplicationException>(failure);
        Assert.Equal("ru", loc.CurrentLanguage); Assert.Equal(acceptedFont, _live.ConsoleFontSize);
        Assert.True(backend.Sessions.All(s => s.Disposed)); Assert.True(restoredPlayback);
    }

    [Fact]
    public async Task UncertainImmediateMenuSaveReachesRecoveryBeforeAnotherModRead()
    {
        await Open();
        var script = Path.Combine(_root, "menu-input.json"); var artifacts = Path.Combine(_root, "menu-artifacts");
        // QTE follows difficulty, history, GM thoughts, independent reviewer
        // and auto-discard. Retain the same immediate-publication route.
        var keys = new[] { "Down", "Down", "Down", "Down", "Down", "Enter", "Enter" };
        File.WriteAllText(script, System.Text.Json.JsonSerializer.Serialize(new { steps = keys.Select(key => new { kind = "key", key }) }));
        var input = ConsoleE2EScriptedInputSource.FromFile(script, artifacts);
        var engine = CreateConsoleSettingsEngine(input);
        var injected = false;
        _observe = (phase, _) =>
        {
            if (injected || phase != TrustedLocalPublicationPhase.MemberPublished) return;
            injected = true; File.WriteAllBytes(_files.ResolvePath(Projection), [99]);
            throw new InvalidOperationException("Unknown member after immediate QTE publication.");
        };
        var method = typeof(GameEngine).GetMethod("OptionsMenu", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await Assert.ThrowsAsync<ConsoleE2EScriptInputException>(() => (Task)method.Invoke(engine, null)!);
        Assert.True(injected); Assert.True(_live.EnableQteEvents);
        Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(_files.ResolvePath(Projection)));
        Assert.True(File.Exists(Path.Combine(_files.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
        var screens = Directory.GetFiles(Path.Combine(artifacts, "screens"), "*.json");
        Assert.Equal(2, screens.Count(path => JsonNode.Parse(File.ReadAllText(path))!["screenTitle"]!.GetValue<string>() == "Настройки требуют проверки")); // Initial recovery, then still-open recovery after rejected reload.
    }

    [Fact]
    public async Task LastAcceptedEffectsCanBeRestoredWithoutDiscardingOrCertifyingTheDraft()
    {
        var session = await Open(); var font = _live.ConsoleFontSize;
        session.Draft.Language = "en"; session.Draft.ConsoleFontSize = 30;
        session.Draft.MusicEnabled = true; session.Draft.MusicVolume = 50;
        var loc = new BookOfEternityClient.UI.LocalizationManager();
        var music = Path.Combine(_files.BasePath, "Music"); Directory.CreateDirectory(music);
        File.WriteAllText(Path.Combine(music, "Main Theme.mp3"), "synthetic controlled decoder-free asset");
        var backend = new ControlledAudioBackend();
        await using var audio = new AudioService(_files, _live, NullLogger<AudioService>.Instance, backend);
        var appearance = new ConsoleAppearanceService(_live, NullLogger<ConsoleAppearanceService>.Instance);
        ControlledAudioBackend.Session? second = null;
        await using (var preview = new ConsoleSettingsPreview(_live, session.Draft, loc, audio, appearance,
            settings => settings.MusicEnabled ? audio.PlayMainMenuMusicAsync() : audio.StopMusicAsync()))
        {
            await preview.ApplyAsync(); var first = backend.Sessions.Last();
            Assert.Equal("en", loc.CurrentLanguage); Assert.False(first.Disposed);
            await preview.RestoreLastAcceptedEffectsAsync();
            Assert.Equal("ru", loc.CurrentLanguage); Assert.True(first.Disposed);
            Assert.Equal(font, _live.ConsoleFontSize); Assert.Equal("en", session.Draft.Language);
            Assert.True(session.Draft.MusicEnabled); // Restoration is not draft discard or a disk-state proof.
            await preview.ApplyAsync(); second = backend.Sessions.Last();
            Assert.Equal("en", loc.CurrentLanguage); Assert.False(second.Disposed);
        }
        Assert.Equal("ru", loc.CurrentLanguage); Assert.True(second!.Disposed);
    }

    [Theory]
    [InlineData("committed")]
    [InlineData("blocked")]
    [InlineData("rollback")]
    [InlineData("committed-follow-up")]
    [InlineData("uncertain")]
    public async Task InitialSettingsFailureEscapesBoundInitializerBeforeRequestOrGmWait(string failure)
    {
        await Open(); var engine = CreateConsoleSettingsEngine();
        var before = File.ReadAllBytes(_files.ResolvePath("config.json"));
        string generation;
        await using (var lease = await _files.AcquireCanonicalWriteLeaseAsync()) generation = _files.ReadExistingSessionGeneration(lease)!;
        var injected = false; var ownerReads = 0;
        if (failure == "blocked")
        {
            await new LocalUiSessionLockService(_files).AcquireOrRefreshAsync(
                new("other", "browser", "Другой интерфейс", TimeSpan.FromSeconds(120)), "Other operation");
            _read = path => { if (path == LocalUiSessionLockService.LockPath) ownerReads++; };
        }
        else if (failure != "committed") _observe = (phase, _) =>
        {
            var cut = failure == "committed-follow-up" ? TrustedLocalPublicationPhase.Committed : TrustedLocalPublicationPhase.MemberPublished;
            if (injected || phase != cut) return;
            injected = true;
            if (failure == "uncertain") File.WriteAllBytes(_files.ResolvePath(Projection), [99]);
            throw new InvalidOperationException("Injected initial settings publication failure.");
        };
        var requestCreated = false; var gmWaitEntered = false;
        var boundary = typeof(GameEngine).GetMethod("RequireInitialSettingsReadyAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var error = await Record.ExceptionAsync(async () =>
        {
            await SessionOperationContext.RunBoundAsync(_files, generation, async () =>
            {
                await (Task)boundary.Invoke(engine, null)!;
                requestCreated = true;
                await _files.WriteFileAtomicAsync("input/turn_request.json", "{}");
            });
            gmWaitEntered = true; // Observation only; this fixture cannot start a real GM wait/provider.
        });
        if (failure == "committed")
        {
            Assert.Null(error); Assert.True(requestCreated); Assert.True(gmWaitEntered);
            Assert.True(File.Exists(_files.ResolvePath("input/turn_request.json")));
            Assert.True(File.Exists(_files.ResolvePath(Projection)));
            Assert.True(File.Exists(_files.ResolvePath(SystemModService.ManifestPath)));
            return;
        }
        Assert.IsType<InvalidDataException>(error);
        Assert.False(requestCreated); Assert.False(gmWaitEntered);
        Assert.False(File.Exists(_files.ResolvePath("input/turn_request.json")));
        if (failure != "blocked") Assert.True(injected);
        else Assert.True(ownerReads > 0, "The real owner admission must have inspected the blocking lease.");
        if (failure == "committed-follow-up")
        {
            Assert.True(File.Exists(_files.ResolvePath(Projection)));
            Assert.True(File.Exists(_files.ResolvePath(SystemModService.ManifestPath)));
        }
        else if (failure == "uncertain")
        {
            Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(_files.ResolvePath(Projection)));
            Assert.True(File.Exists(Path.Combine(_files.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
        }
        else
        {
            Assert.Equal(before, File.ReadAllBytes(_files.ResolvePath("config.json")));
            Assert.False(File.Exists(_files.ResolvePath(Projection)));
        }
    }

    [Fact]
    public void RealInitializerRequiresSettingsInsideItsGenerationBindingBeforeCreatingTheRequest()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        const string relative = "BookOfEternityClient/Core/GameEngine/GameEngine.MainMenu.cs";
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        Assert.NotNull(dir);
        var source = File.ReadAllText(Path.Combine(dir!.FullName, relative));
        var start = source.IndexOf("private async Task<string> InitializeChaosSea(", StringComparison.Ordinal);
        var end = source.IndexOf("private async Task WriteInitialGuardianProjectTrackerStateAsync", start, StringComparison.Ordinal);
        var initializer = source[start..end];
        var binding = initializer.IndexOf("SessionOperationContext.RunBoundAsync(_fs, sessionGeneration", StringComparison.Ordinal);
        var boundary = initializer.IndexOf("await RequireInitialSettingsReadyAsync();", StringComparison.Ordinal);
        var request = initializer.IndexOf("var request = new TurnRequest", StringComparison.Ordinal);
        Assert.True(binding >= 0 && boundary > binding && request > boundary,
            "The executed settings failure boundary must guard the real bound initializer before request creation.");
        Assert.DoesNotContain("if (!await WriteGameSettingsForGm()) return;", initializer, StringComparison.Ordinal);
    }

    private GameEngine CreateConsoleSettingsEngine(IConsoleInputSource? input = null)
    {
        var loc = new BookOfEternityClient.UI.LocalizationManager();
        var audio = new AudioService(_files, _live, NullLogger<AudioService>.Instance);
        // Only settings/menu services participate; no gameplay or GM provider is supplied.
        return new GameEngine(fs: _files, stateManager: _state, gameLoop: null!, normalizer: null!,
            progressionSchedule: null!, ui: null!, explorer: null!, loc: loc, saveLoad: null!, imageService: null!,
            validator: null!, charService: null!, storyService: null!, actorMemoryService: null!, audioService: audio,
            consoleAppearance: new ConsoleAppearanceService(_live, NullLogger<ConsoleAppearanceService>.Instance),
            systemModService: _mods, systemGuardianLibraryService: null!, criticalStateHealth: null!, worldDirectiveService: null!,
            scenarioCoreService: null!, afterlifeArchiveCandidateService: null!, afterlifeReturnGuardService: null!,
            rivalSoulArcService: null!, guardianCorrectionService: null!, pendingTurnState: null!, qteSceneService: null!,
            clipboardService: null!, logger: NullLogger<GameEngine>.Instance, inputSource: input);
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
}
