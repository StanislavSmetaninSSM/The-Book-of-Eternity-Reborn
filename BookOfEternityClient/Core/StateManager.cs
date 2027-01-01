using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Models.GameState;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Core;

internal sealed class StateManagerHooks
{
    internal Func<Task>? AfterPlayerSoulProfileInputsReadAsync { get; init; }
}

/// <summary>
/// Central game state manager. Loads aggregated state from files,
/// manages settings, and coordinates between subsystems.
/// </summary>
public partial class StateManager
{
    private readonly FileSystemManager _fs;
    private readonly ILogger<StateManager> _logger;
    private readonly StateManagerHooks? _hooks;

    private static readonly JsonSerializerOptions JsonOpts = SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed;

    public AggregatedGameState CurrentState { get; private set; } = new();
    public GameSettings Settings { get; }

    public StateManager(FileSystemManager fs, GameSettings settings, ILogger<StateManager> logger)
        : this(fs, settings, logger, hooks: null)
    {
    }

    internal StateManager(
        FileSystemManager fs,
        GameSettings settings,
        ILogger<StateManager> logger,
        StateManagerHooks? hooks)
    {
        _fs = fs;
        Settings = settings;
        _logger = logger;
        _hooks = hooks;
    }

    /// <summary>Admits current local storage and atomically ensures config plus session generation.</summary>
    public Task<string> BootstrapLocalStorageAsync()=>SessionOperationContext.RunParticipatingBootstrapAsync(_fs,BootstrapLocalStorageCoreAsync);
    private async Task<string> BootstrapLocalStorageCoreAsync()
    {
        using var timing = _fs.MeasureOperation("ConsoleStartup.BootstrapBody");
        var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        CoordinatedStatePublicationUncertainException? uncertainty = null;
        try
        {
            _fs.EnsureDirectoryStructure(lease);
            var before = await _fs.ReadLocalFileBytesAsync(lease, "config.json");
            var loaded = before == null ? null : DecodeLocalSettings(before);
            var desired = before ?? EncodeLocalSettings(Settings);
            var generation = _fs.BootstrapLocalStorage(lease, before, desired);
            if (loaded != null) Settings.ApplyLoadedValues(loaded);
            return generation;
        }
        catch (CoordinatedStatePublicationUncertainException failure)
        {
            uncertainty = failure;
            throw;
        }
        finally
        {
            await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(_fs, lease, false, uncertainty);
        }
    }

    public async Task LoadSettingsAsync()
    {
        var json = await _fs.ReadFileAsync("config.json");
        LoadSettingsJson(json);
    }

    internal async Task LoadSettingsAsync(FileSystemManager.CanonicalWriteLease writeLease)
    {
        var json = await _fs.ReadFileAsync(writeLease, "config.json");
        LoadSettingsJson(json);
    }

    private void LoadSettingsJson(string? json)
    {
        if (json == null)
            return;

        try
        {
            var loaded = StrictJsonAuthority.Deserialize<GameSettings>(json, SettingsReadJsonOpts, "config.json");
            if (loaded != null)
            {
                Settings.ApplyLoadedValues(loaded);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Не удалось загрузить config.json. Сохраняются текущие defaults.");
        }
    }

    public async Task EnsureSettingsFileExistsAsync()
    {
        if (_fs.FileExists("config.json"))
            return;

        await SaveSettingsAsync();
    }

    public async Task SaveSettingsAsync()
    {
        var json = JsonSerializer.Serialize(Settings, JsonOpts);
        await _fs.WriteFileAtomicAsync("config.json", json);
    }

    internal async Task SaveSettingsAsync(FileSystemManager.CanonicalWriteLease writeLease)
    {
        var json = JsonSerializer.Serialize(Settings, JsonOpts);
        await _fs.WriteFileAtomicAsync(writeLease, "config.json", json);
    }

    /// <summary>
    /// Repairs client-owned profile mirrors and loads aggregated game state for UI display on one owned lease.
    /// </summary>
    /// <returns>
    /// Completion after aggregation, with uncertain publication or session replacement propagated to the caller.
    /// </returns>
    public async Task RefreshGameStateAsync()
    {
        var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        CoordinatedStatePublicationUncertainException? uncertainty = null;
        try
        {
            await RefreshWithBestEffortProfileRepairAsync(writeLease,
                waitForOrdinaryStorySharing:writeLease.WorkerPurpose==null&&writeLease.BrowserLocalAccess==null&&!_fs.HasBrowserOriginalOperation);
        }
        catch (CoordinatedStatePublicationUncertainException failure)
        {
            uncertainty = failure;
            throw;
        }
        finally
        {
            await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(_fs, writeLease, false, uncertainty);
        }
    }

    // Browser presentation captures the pending marker and the view under
    // this same lease without changing the ordinary refresh failure policy.
    internal async Task RefreshWithBestEffortProfileRepairAsync(FileSystemManager.CanonicalWriteLease writeLease,bool waitForOrdinaryStorySharing=false)
    {
        try
        {
            await RepairClientOwnedProfileMirrorsAsync(writeLease);
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException && ex is not SessionReplacedException)
        {
            _logger.LogDebug(ex, "Не удалось синхронизировать клиентские зеркала профилей перед refresh.");
        }
        await RefreshGameStateCoreAsync(writeLease,waitForOrdinaryStorySharing);
    }

    /// <summary>
    /// Refreshes runtime state after repairing client-owned profile mirrors on the caller's existing lease.
    /// </summary>
    /// <param name="writeLease">
    /// The active canonical lease held across repair and aggregation; this method never acquires another lease.
    /// </param>
    /// <returns>
    /// Completion after aggregation, with uncertain publication or session replacement propagated to the caller.
    /// </returns>
    internal async Task RefreshGameStateAsync(FileSystemManager.CanonicalWriteLease writeLease)
    {
        ArgumentNullException.ThrowIfNull(writeLease);
        await RepairClientOwnedProfileMirrorsAsync(writeLease);
        await RefreshGameStateCoreAsync(writeLease);
    }

    internal async Task RefreshLoadedGameStateAsync(FileSystemManager.CanonicalWriteLease writeLease)
    {
        ArgumentNullException.ThrowIfNull(writeLease);
        await RepairClientOwnedProfileMirrorsAsync(writeLease, useStreamedSoulProjection: true);
        await RefreshGameStateCoreAsync(writeLease, useStreamedSoulProjection: true,
            useStreamedResourceHistory: true);
    }

    internal async Task RefreshGameStateAfterExactRollbackAsync()
    {
        await using var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        await RefreshGameStateCoreAsync(writeLease);
    }

    internal Task RefreshGameStateReadOnlyAsync(FileSystemManager.CanonicalWriteLease writeLease)
    {
        _fs.VerifyCurrentSessionOperation(writeLease);
        return RefreshGameStateCoreAsync(writeLease);
    }

    private async Task RefreshGameStateCoreAsync(
        FileSystemManager.CanonicalWriteLease writeLease,bool waitForOrdinaryStorySharing=false,
        bool useStreamedSoulProjection=false, bool useStreamedResourceHistory=false)
    {
        var state = new AggregatedGameState();

        // Core: Player status
        await TryLoadJson(writeLease, "game_state/core/player_status.json", (doc) =>
        {
            var root = doc.RootElement;
            state.PlayerStatus = new PlayerStatusState
            {
                CurrentCondition = GetString(root, "currentCondition", "Здоров"),
                CurrentConditionDescription = GetString(root, "currentConditionDescription", ""),
                ActiveConditions = GetStringArray(root, "activeConditions")
            };
            state.CharacterName = GetString(root, "characterName", state.CharacterName);
            state.CharacterClass = GetString(root, "characterClass", state.CharacterClass);
            state.CharacterRace = GetString(root, "characterRace", state.CharacterRace);
        });

        await LoadMortalPlayerResourceProjectionAsync(writeLease, state,
            streamLoadedHistory: useStreamedResourceHistory);

        // Core: Narrative
        await TryLoadJson(writeLease, "output/narrative_response.json", (doc) =>
        {
            state.Narrative = PlayerFacingTextNormalizer.NormalizeEscapedLineBreakArtifacts(
                GetString(doc.RootElement, "response", "")) ?? "";
        });

        MortalBirthConfirmation.Claim[] birthClaims = [];
        // Core: GM Debug
        await TryLoadJson(writeLease, "output/debug_logs.json", (doc) =>
        {
            state.GmDebug = GetString(doc.RootElement, "gm_thoughts_markdown", "");
            if (doc.RootElement.TryGetProperty(MortalBirthConfirmation.Property, out _))
                birthClaims = MortalBirthConfirmation.ReadClaims(doc.RootElement);
        });

        // World: Location
        await TryLoadJson(writeLease, "game_state/world/current_location.json", (doc) =>
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("currentLocationData", out var locationData) &&
                locationData.ValueKind == JsonValueKind.Object)
                root = locationData;

            state.CurrentLocation = GetString(root, "name", "Неизвестно");
        });

        // World: Time
        await TryLoadJson(writeLease, "game_state/world/world_time.json", (doc) =>
        {
            state.WorldTime = FormatWorldTime(doc.RootElement);
        });

        // Player: Transformation (name, class, race)
        await TryLoadJson(writeLease, "game_state/player/transformation.json", (doc) =>
        {
            var root = doc.RootElement;
            state.CharacterName = GetString(root, "playerCharacterNameChange", state.CharacterName);
            state.CharacterClass = GetString(root, "playerClassChange", state.CharacterClass);
            state.CharacterRace = GetString(root, "playerRaceChange", state.CharacterRace);
        });

        // Meta: Soul state
        void ApplySoulSummary(JsonDocument doc)
        {
            var root = doc.RootElement;
            state.SoulName = GetString(root, "soulName", "");
            state.SoulFormDescription = GetString(root, "soulFormDescription", "");
            state.CurrentRealm = GetString(root, "currentRealm", "");
            if (root.TryGetProperty("currentIncarnation", out var inc))
                state.Incarnation = inc.GetInt32();
            if (root.TryGetProperty("inkFeathers", out var feathers))
            {
                if (feathers.ValueKind == JsonValueKind.Number &&
                    feathers.TryGetInt32(out var flatFeathers))
                {
                    state.InkFeathers = flatFeathers;
                }
                else if (feathers.ValueKind == JsonValueKind.Object &&
                         feathers.TryGetProperty("current", out var current) &&
                         current.ValueKind == JsonValueKind.Number &&
                         current.TryGetInt32(out var currentFeathers))
                {
                    state.InkFeathers = currentFeathers;
                }
            }
            if (root.TryGetProperty("enlightenment", out var enl) &&
                enl.TryGetProperty("currentTier", out var tier))
                state.EnlightenmentTier = tier.GetString() ?? "Новичок";
        }
        if (useStreamedSoulProjection && _fs.UsesTrustedLocalWriter(writeLease, SoulStateStreamProjection.Path))
        {
            var projection = await SoulStateStreamProjection.ReadOrdinaryAsync(_fs, writeLease);
            if (projection != null)
            {
                try
                {
                    using var doc = JsonDocument.Parse(projection.Root.ToJsonString());
                    ApplySoulSummary(doc);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Ошибка чтения {Path}", SoulStateStreamProjection.Path);
                }
            }
        }
        else
            await TryLoadJson(writeLease, SoulStateStreamProjection.Path, ApplySoulSummary);

        await TryLoadMortalIncarnationIdentityFallbackAsync(
            writeLease,
            state);

        // Meta: Shining Abode lifecycle handoff
        await TryLoadJson(writeLease, "game_state/meta/shining_abode_state.json", (doc) =>
        {
            var root = doc.RootElement;
            state.ShiningAbodeAvailability = GetString(root, "availability", "");
            if (root.TryGetProperty("radiance", out var radiance) &&
                radiance.ValueKind == JsonValueKind.Object)
            {
                if (radiance.TryGetProperty("experience", out var experience) &&
                    experience.ValueKind == JsonValueKind.Number &&
                    experience.TryGetInt32(out var parsedExperience))
                {
                    state.ShiningRadianceExperience = parsedExperience;
                }

                if (radiance.TryGetProperty("tier", out var tier) &&
                    tier.ValueKind == JsonValueKind.Number &&
                    tier.TryGetInt32(out var parsedTier))
                {
                    state.ShiningRadianceTier = parsedTier;
                }
            }

            if (root.TryGetProperty("lightSparks", out var lightSparks) &&
                lightSparks.ValueKind == JsonValueKind.Number &&
                lightSparks.TryGetInt32(out var parsedLightSparks))
            {
                state.ShiningLightSparks = parsedLightSparks;
            }

            if (root.TryGetProperty("halls", out var halls) && halls.ValueKind == JsonValueKind.Array)
                state.ShiningHallCount = halls.GetArrayLength();
            if (root.TryGetProperty("factions", out var factions) && factions.ValueKind == JsonValueKind.Array)
                state.ShiningFactionCount = factions.GetArrayLength();
            if (root.TryGetProperty("gates", out var gates) && gates.ValueKind == JsonValueKind.Object)
            {
                if (gates.TryGetProperty("hasOpenDraft", out var hasOpenDraft) &&
                    (hasOpenDraft.ValueKind == JsonValueKind.True || hasOpenDraft.ValueKind == JsonValueKind.False))
                {
                    state.HasOpenShiningGatesDraft = hasOpenDraft.GetBoolean();
                }

                if (gates.TryGetProperty("isStale", out var isStale) &&
                    (isStale.ValueKind == JsonValueKind.True || isStale.ValueKind == JsonValueKind.False))
                {
                    state.IsShiningGatesDraftStale = isStale.GetBoolean();
                }
            }

            if (root.TryGetProperty("preparedIncarnationPackage", out var pkg))
            {
                var packageMode = ShiningAbodeState.PreparedIncarnationPackageMode.Absent;
                if (pkg.ValueKind == JsonValueKind.Object &&
                    JsonNode.Parse(root.GetRawText()) is JsonObject shiningRoot)
                {
                    packageMode = ShiningAbodeState.GetPreparedIncarnationPackageMode(shiningRoot);
                }
                else if (pkg.ValueKind != JsonValueKind.Null)
                {
                    packageMode = ShiningAbodeState.PreparedIncarnationPackageMode.InvalidFault;
                }

                state.HasPendingShiningAbodeBootstrapPackage = packageMode == ShiningAbodeState.PreparedIncarnationPackageMode.ValidHandoff;
                state.HasInvalidShiningAbodeBootstrapPackage = packageMode == ShiningAbodeState.PreparedIncarnationPackageMode.InvalidFault;
            }
        });

        // Control: Post-life guard for the first ordinary afterlife turn.
        // A malformed or semantically invalid guard still blocks re-entry until runtime normalization clears it.
        var rawReturnGuard = await _fs.ReadFileAsync(
            writeLease,
            AfterlifeReturnGuardService.GuardPath);
        var guardSemanticState = AfterlifeReturnGuardService.Classify(rawReturnGuard, out _);
        state.HasBlockingAfterlifeReturnGuard =
            guardSemanticState is AfterlifeReturnGuardSemanticState.ActiveValid or
            AfterlifeReturnGuardSemanticState.BlockingInvalid;

        // Meta: Guardians (active guardian name)
        await TryLoadJson(writeLease, "game_state/meta/guardians.json", (doc) =>
        {
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("activeGuardian", out var ag) &&
                    ag.ValueKind == JsonValueKind.Object)
                    state.ActiveGuardianName = GuardianManifestation.GetDisplayName(ag);
            }
        });

        // History: Chat log for turn number
        await TryLoadJson(writeLease, "game_state/history/chat_log.json", (doc) =>
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("sessionId", out var sid))
                state.SessionId = sid.GetString() ?? "";
        });

        var birthStoryPath = birthClaims.Length != 0 && RealmSemantics.IsMortalRealm(state.CurrentRealm)
            ? _fs.ResolvePath(StoryService.GetStoryPath(state.CurrentRealm, state.Incarnation)) : null;
        var storyView = await DetectCurrentSessionTurnNumberAsync(writeLease,waitForOrdinaryStorySharing,birthStoryPath);
        state.TurnNumber = storyView.Turn;
        if (storyView.LatestMortalTurn is { } accepted)
            state.AcceptedMortalBirthNarrative = MortalBirthConfirmation.ReadCaptionedAcceptedStory(
                state.Narrative, birthClaims, state.CurrentRealm, state.TurnNumber, accepted);

        state.LastUpdated = DateTime.UtcNow;
        if(waitForOrdinaryStorySharing)_fs.VerifyCurrentSessionOperation(writeLease);
        CurrentState = state;
    }

    /// <summary>
    /// Load a raw JSON file from game_state for explorer mode display.
    /// </summary>
    public async Task<JsonDocument?> LoadGameStateFileAsync(string relativePath)
    {
        var json = await _fs.ReadFileAsync(relativePath);
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonDocument.Parse(json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось разобрать {Path}", relativePath);
            return null;
        }
    }

    private async Task<(int Turn, JsonObject? LatestMortalTurn)> DetectCurrentSessionTurnNumberAsync(FileSystemManager.CanonicalWriteLease writeLease,bool waitForOrdinaryStorySharing,string? birthStoryPath)
    {
        var storiesPath = _fs.ResolvePath("stories");
        if (!Directory.Exists(storiesPath))
            return (0, null);

        var maxTurn = 0;
        JsonObject? latestMortalTurn = null;
        foreach (var file in Directory.EnumerateFiles(storiesPath, "*.*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(file);
            if (!string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".jsonl", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var relativePath=Path.GetRelativePath(_fs.GameSessionPath,file).Replace('\\','/');
                var jsonLines=string.Equals(extension,".jsonl",StringComparison.OrdinalIgnoreCase);
                var captureMortal=jsonLines&&string.Equals(file,birthStoryPath,StringComparison.Ordinal);
                if(captureMortal)new TrustedLocalFileScope([_fs.GameSessionPath]).ValidateFile(file);
                using var capture=captureMortal?new LatestMortalStoryCapture():null;
                if(waitForOrdinaryStorySharing&&_fs.UsesTrustedLocalWriter(writeLease,relativePath))
                {
                    // Existing original refresh lease, one read-only ordinary
                    // stream; actual constructor sharing waits rather than
                    // turning the highest chapter into a false missing turn.
                    await using var opened=await _fs.OpenReadOnlyOrdinaryFileAsync(writeLease,relativePath);
                    if(opened==null)continue;
                    try
                    {
                        using var reader=new StreamReader(opened.Stream,Encoding.UTF8,
                            detectEncodingFromByteOrderMarks:true,bufferSize:1024,leaveOpen:true);
                        var fileTurn=jsonLines?await ReadMaxTurnFromJsonLinesStoryAsync(reader,capture)
                            :await ReadMaxTurnFromJsonStoryAsync(reader);
                        opened.Complete();
                        maxTurn=Math.Max(maxTurn,fileTurn);
                        if(capture!=null)latestMortalTurn=capture.ReadLatest();
                    }
                    catch
                    {
                        opened.Abandon();
                        throw;
                    }
                }
                else
                {
                    // Original caller-retained browser/worker/read-only or
                    // legacy recovery routes retain their existing reader;
                    // only the public owned ordinary refresh opted in.
                    using var reader=new StreamReader(file,Encoding.UTF8,detectEncodingFromByteOrderMarks:true);
                    maxTurn=Math.Max(maxTurn,jsonLines?await ReadMaxTurnFromJsonLinesStoryAsync(reader,capture)
                        :await ReadMaxTurnFromJsonStoryAsync(reader));
                    if(capture!=null)latestMortalTurn=capture.ReadLatest();
                }
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Не удалось разобрать story history файл {Path}", file);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Не удалось прочитать story history файл {Path}", file);
            }
        }

        return (maxTurn, latestMortalTurn);
    }

    private static async Task<int> ReadMaxTurnFromJsonStoryAsync(StreamReader reader)
    {
        var json = await reader.ReadToEndAsync();
        var root = JsonNode.Parse(json);
        var maxTurn = 0;
        if (root is JsonArray array)
        {
            foreach (var item in array.OfType<JsonObject>())
                maxTurn = Math.Max(maxTurn, GetJsonObjectInt(item, "turn", "turnNumber") ?? 0);
        }
        else if (root is JsonObject obj)
        {
            maxTurn = Math.Max(maxTurn, GetJsonObjectInt(obj, "turn", "turnNumber") ?? 0);
        }

        return maxTurn;
    }

    private static int? GetJsonObjectInt(JsonObject root, params string[] names)
    {
        foreach (var name in names)
        {
            if (root.TryGetPropertyValue(name, out var node) && node is JsonValue value)
            {
                try
                {
                    return value.GetValue<int>();
                }
                catch (InvalidOperationException)
                {
                }
            }
        }

        return null;
    }

    private async Task LoadMortalPlayerResourceProjectionAsync(
        FileSystemManager.CanonicalWriteLease writeLease,
        AggregatedGameState state, bool streamLoadedHistory = false)
    {
        var scopes = new[]
        {
            new ResourceProjectionOwnerScope(
                new ResourceOwnerKey("mortal_world", ResourceOwnerKind.Player, "player_current"),
                "герой", IsOwningPlayer: true)
        };
        bool streamHistory = streamLoadedHistory &&
            _fs.UsesTrustedLocalWriter(writeLease, ResourceMaterializationContract.HistoryPath);
        ResourceProjectionResult projection;
        if (streamHistory &&
            _fs.UsesTrustedLocalWriter(writeLease, ResourceMaterializationContract.DefinitionsPath) &&
            _fs.UsesTrustedLocalWriter(writeLease, ResourceMaterializationContract.StatePath))
        {
            projection = await ResourceProjectionService.ProjectCanonicalStreamRootsAsync(_fs, writeLease,
                scopes, ResourceProjectionAudience.Player);
        }
        else
        {
            var definitionsJson = await _fs.ReadFileAsync(writeLease, ResourceMaterializationContract.DefinitionsPath);
            var stateJson = await _fs.ReadFileAsync(writeLease, ResourceMaterializationContract.StatePath);
            projection = streamHistory
                ? await ResourceProjectionService.ProjectCanonicalStreamHistoryAsync(definitionsJson, stateJson,
                    _fs, writeLease, scopes, ResourceProjectionAudience.Player)
                : ResourceProjectionService.ProjectCanonical(definitionsJson, stateJson,
                    await _fs.ReadFileAsync(writeLease, ResourceMaterializationContract.HistoryPath),
                    scopes, ResourceProjectionAudience.Player);
        }
        if (!projection.IsAvailable)
            return;

        var health = projection.Rows.SingleOrDefault(static row =>
            string.Equals(row.ResourceKey, "health", StringComparison.Ordinal));
        var energy = projection.Rows.SingleOrDefault(static row =>
            string.Equals(row.ResourceKey, "energy", StringComparison.Ordinal));
        var poise = projection.Rows.SingleOrDefault(static row =>
            string.Equals(row.ResourceKey, "poise", StringComparison.Ordinal));
        if (health is not { Percentage: not null, State: ResourceLifecycleState.Active } ||
            energy is not { Percentage: not null, State: ResourceLifecycleState.Active } ||
            poise is not { Percentage: not null, State: ResourceLifecycleState.Active })
        {
            return;
        }

        state.PlayerStatus.HealthPercentage = FormatPercentage(health.Percentage.Value);
        state.PlayerStatus.EnergyPercentage = FormatPercentage(energy.Percentage.Value);
        state.PlayerStatus.PoisePercentage = FormatPercentage(poise.Percentage.Value);
        state.PlayerStatus.ResourceProjectionAvailable = true;
        state.PlayerStatus.ResourceUnavailableMessage = string.Empty;
        state.PlayerStatus.Resources = projection.Rows;
    }

    private static string FormatPercentage(decimal value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private async Task TryLoadJson(
        FileSystemManager.CanonicalWriteLease writeLease,
        string path,
        Action<JsonDocument> handler)
    {
        var json = await _fs.ReadFileAsync(writeLease, path);
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            handler(doc);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ошибка чтения {Path}", path);
        }
    }

    private async Task TryLoadMortalIncarnationIdentityFallbackAsync(
        FileSystemManager.CanonicalWriteLease writeLease,
        AggregatedGameState state)
    {
        if (state.IsInAfterlifeRealm || !string.IsNullOrWhiteSpace(state.CharacterName))
            return;

        await TryLoadJson(
            writeLease,
            "game_state/control/next_life_scenario_core.json",
            doc =>
        {
            if (!doc.RootElement.TryGetProperty("scenarioCoreAssertions", out var assertions) ||
                assertions.ValueKind != JsonValueKind.Array)
                return;

            foreach (var assertion in assertions.EnumerateArray())
            {
                if (assertion.ValueKind != JsonValueKind.Object)
                    continue;

                var category = GetString(assertion, "category", "");
                if (!string.Equals(category, "identity_anchor", StringComparison.OrdinalIgnoreCase))
                    continue;

                var value = GetString(assertion, "value", "");
                var identityName = ExtractMortalIdentityName(value);
                if (string.IsNullOrWhiteSpace(identityName))
                    continue;

                state.CharacterName = identityName;
                return;
            }
        });
    }

    private static string ExtractMortalIdentityName(string value)
    {
        value = value.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var boundary = value.IndexOfAny([',', ':', ';', '.', '\r', '\n']);
        var candidate = boundary > 0 ? value[..boundary] : value;
        candidate = candidate.Trim(' ', '—', '-', '–');
        if (candidate.Length <= 80)
            return candidate;

        var words = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 4 ? candidate : string.Join(' ', words.Take(4));
    }

    /// <summary>
    /// Repairs the ordinary player profile mirror while preserving original transaction dispatch where required.
    /// </summary>
    /// <param name="writeLease">
    /// The caller's active canonical lease for all repair reads and publication.
    /// </param>
    /// <returns>
    /// Completion after the mirror is current and its retained publication debt has been resolved.
    /// </returns>
    private Task RepairClientOwnedProfileMirrorsAsync(FileSystemManager.CanonicalWriteLease writeLease,
        bool useStreamedSoulProjection = false) =>
        AfterlifeEntityProfileState.ApplyPlayerSoulProfileClientAuthorityForRefreshAsync(
            _fs,
            writeLease,
            _hooks?.AfterPlayerSoulProfileInputsReadAsync, useStreamedSoulProjection);

    internal RuntimeSnapshot CaptureRuntimeSnapshot()
    {
        var settingsJson = JsonSerializer.Serialize(Settings, JsonOpts);
        var settingsCopy = JsonSerializer.Deserialize<GameSettings>(settingsJson, JsonOpts) ?? new GameSettings();
        return new RuntimeSnapshot(CurrentState, settingsCopy);
    }

    internal void RestoreRuntimeSnapshot(RuntimeSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        CurrentState = snapshot.State;
        Settings.ApplyLoadedValues(snapshot.Settings);
    }

    internal sealed record RuntimeSnapshot(AggregatedGameState State, GameSettings Settings);

    private static string GetString(JsonElement el, string prop, string def)
    {
        if (el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String)
            return val.GetString() ?? def;
        return def;
    }

    private static string[] GetStringArray(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>();
            foreach (var item in val.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String)
                    list.Add(item.GetString() ?? "");
            return list.ToArray();
        }
        return Array.Empty<string>();
    }

    /// <summary>Formats current world-time DATA without inferring a calendar epoch from its cumulative counter.</summary>
    /// <param name="root">Already parsed canonical or supported command-shaped time DATA.</param>
    /// <returns>Current readable time, elapsed-time fallback, or an empty string.</returns>
    internal static string FormatWorldTime(JsonElement root)
    {
        if (WorldTimeDisplay.TryReadMinutes(root, out var minutes)) return WorldTimeDisplay.Format(minutes);
        if (TryFormatAbsoluteWorldTime(root, out var absolute))
            return absolute;

        if (root.TryGetProperty("setWorldTime", out var setWorldTime) &&
            (WorldTimeDisplay.TryReadMinutes(setWorldTime, out minutes) || TryFormatAbsoluteWorldTime(setWorldTime, out absolute)))
            return WorldTimeDisplay.TryReadMinutes(setWorldTime, out minutes) ? WorldTimeDisplay.Format(minutes) : absolute;

        if (TryGetIntLike(root, "timeChange", out var deltaMinutes) && deltaMinutes != 0)
            return $"Прошло {deltaMinutes} мин. за ход";

        return "";
    }

    private static bool TryFormatAbsoluteWorldTime(JsonElement source, out string formatted)
    {
        formatted = "";
        if (source.ValueKind != JsonValueKind.Object)
            return false;

        var year = GetString(source, "year", "");
        var month = GetString(source, "monthName", "");
        var day = GetString(source, "dayOfMonth", "");
        var tod = GetString(source, "timeOfDay", "");

        if (string.IsNullOrWhiteSpace(year) &&
            string.IsNullOrWhiteSpace(month) &&
            string.IsNullOrWhiteSpace(day) &&
            string.IsNullOrWhiteSpace(tod))
            return false;

        var datePart = string.Join(" ", new[] { day, month, year }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        if (!string.IsNullOrWhiteSpace(datePart) && !string.IsNullOrWhiteSpace(tod))
            formatted = $"{datePart}, {tod}";
        else
            formatted = !string.IsNullOrWhiteSpace(datePart) ? datePart : tod;

        return !string.IsNullOrWhiteSpace(formatted);
    }

    private static bool TryGetIntLike(JsonElement root, string prop, out int value)
    {
        value = 0;
        if (!root.TryGetProperty(prop, out var field))
            return false;

        if (field.ValueKind == JsonValueKind.Number)
            return field.TryGetInt32(out value);

        return field.ValueKind == JsonValueKind.String &&
               int.TryParse(field.GetString(), out value);
    }
}
