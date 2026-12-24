using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class ValidationPhaseSelectionTests : IDisposable
{
    private readonly string _rootPath;
    private readonly FileSystemManager _fileSystem;
    private readonly ValidationService _validator;

    public ValidationPhaseSelectionTests()
    {
        _rootPath = Path.Combine(
            Path.GetTempPath(),
            "boe-validation-phase-selection-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootPath);

        _fileSystem = new FileSystemManager(
            _rootPath,
            NullLogger<FileSystemManager>.Instance);
        _fileSystem.EnsureDirectoryStructure();
        _validator = new ValidationService(
            _fileSystem,
            NullLogger<ValidationService>.Instance);
    }

    [Fact]
    public async Task ValidateGameStateAsync_EmptyPhaseSelection_FailsClosed()
    {
        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _validator.ValidateGameStateAsync(GameStateValidationPhase.None));

        Assert.Equal("phases", exception.ParamName);
    }

    [Fact]
    public async Task ValidateGameStateAsync_UnknownPhaseSelection_FailsClosed()
    {
        var unknownPhase = (GameStateValidationPhase)(1UL << 63);

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _validator.ValidateGameStateAsync(unknownPhase));

        Assert.Equal("phases", exception.ParamName);
    }

    [Fact]
    public async Task ValidateGameStateAsync_SinglePhase_DoesNotRunUnselectedPhase()
    {
        await _fileSystem.WriteFileAtomicAsync(
            "game_state/misc/phase_selection_invalid.json",
            "{");

        var jsonIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.JsonIntegrity);
        var requiredFileIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.RequiredFiles);

        Assert.Contains(jsonIssues, issue => issue.Code == "invalid_json_file");
        Assert.DoesNotContain(requiredFileIssues, issue => issue.Code == "invalid_json_file");
    }

    [Theory]
    [InlineData("game_state/misc/integrity-held.json")]
    [InlineData("lore/integrity-held.json")]
    public async Task ValidateGameStateAsync_JsonIntegrityWaitsForActualOccupiedFile(string path)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        await _fileSystem.WriteFileAtomicAsync(path, "{");
        var full=_fileSystem.ResolvePath(path);
        var original=File.ReadAllBytes(full);
        var before=await _validator.ValidateGameStateAsync(GameStateValidationPhase.JsonIntegrity);
        Assert.Single(before, issue=>issue.Code=="invalid_json_file"&&issue.FilePath==path);
        Task<List<ValidationIssue>> pending;
        using(var holder=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            var sharing=Assert.ThrowsAny<IOException>(()=>{
                using var other=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read);
            });
            Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
            pending=_validator.ValidateGameStateAsync(GameStateValidationPhase.JsonIntegrity);
            await Task.Delay(TimeSpan.FromSeconds(3.6));
            Assert.False(pending.IsCompleted,"JSON integrity treated a real occupied file as a completed/failed scan.");
            holder.Position=0;var same=new byte[original.Length];holder.ReadExactly(same);
            Assert.Equal(original,same);Assert.Equal(-1,holder.ReadByte());
        }
        var after=await pending.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(before.Select(i=>(i.FilePath,i.Code)),after.Select(i=>(i.FilePath,i.Code)));
        Assert.Equal(original,File.ReadAllBytes(full));
    }

    [Fact]
    public async Task ValidateGameStateAsync_CombinedSelection_PreservesCanonicalOrder()
    {
        await _fileSystem.WriteFileAtomicAsync(
            "game_state/misc/phase_selection_invalid.json",
            "{");

        var jsonIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.JsonIntegrity);
        var requiredFileIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.RequiredFiles);

        var combinedIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.RequiredFiles |
            GameStateValidationPhase.JsonIntegrity);

        Assert.Equal(
            Snapshot(jsonIssues.Concat(requiredFileIssues)),
            Snapshot(combinedIssues));
    }

    [Fact]
    public async Task ValidateGameStateAsync_CombinedCrossReferenceSelection_DoesNotDuplicateRivalResidentIssues()
    {
        await _fileSystem.WriteFileAtomicAsync(
            "game_state/world/rival_soul_arcs.json",
            "{");

        var issues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.CrossReferences |
            GameStateValidationPhase.RivalAndResidentCrossReferences);

        Assert.Single(
            issues,
            issue => issue.Code == "rival_arc_invalid_current_state");
    }

    [Fact]
    public async Task ValidateGameStateAsync_ConsecutiveSelections_DoNotLeakPhaseState()
    {
        const string path = "game_state/misc/phase_selection_invalid.json";
        await _fileSystem.WriteFileAtomicAsync(path, "{");

        var firstIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.JsonIntegrity);

        await _fileSystem.WriteFileAtomicAsync(path, "{}");
        var secondIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.RequiredFiles);

        Assert.Contains(firstIssues, issue => issue.Code == "invalid_json_file");
        Assert.DoesNotContain(secondIssues, issue => issue.Code == "invalid_json_file");
    }

    [Fact]
    public async Task ValidateGameStateAsync_StateFileSelection_SkipsUnselectedFiles()
    {
        const string selectedPath = "game_state/meta/guardians.json";
        const string unselectedPath = "game_state/meta/soul_state.json";
        await _fileSystem.WriteFileAtomicAsync(selectedPath, "\"invalid root\"");
        await _fileSystem.WriteFileAtomicAsync(unselectedPath, "\"invalid root\"");

        var selection = new GameStateValidationSelection(
            GameStateValidationPhase.MetaMiscStateFiles,
            new[] { selectedPath });

        var issues = await _validator.ValidateGameStateAsync(selection);

        Assert.Contains(issues, issue =>
            issue.FilePath == selectedPath &&
            issue.Code == "flexible_state_invalid_root");
        Assert.DoesNotContain(issues, issue => issue.FilePath == unselectedPath);
    }

    [Fact]
    public async Task ValidateGameStateAsync_GuardianProjectTargetedSelection_RunsProjectRulesWithoutMetaMiscDuplication()
    {
        await _fileSystem.WriteFileAtomicAsync(
            GuardianProjectState.TrackerPath,
            "{\"startGuardianProjects\":{}}");

        var targetedIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.GuardianProjectStateFiles);
        var combinedIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.MetaMiscStateFiles |
            GameStateValidationPhase.GuardianProjectStateFiles);

        Assert.Contains(targetedIssues, issue =>
            issue.FilePath == GuardianProjectState.TrackerPath);
        Assert.Equal(
            combinedIssues.Count(issue => issue.FilePath == GuardianProjectState.TrackerPath),
            combinedIssues
                .Where(issue => issue.FilePath == GuardianProjectState.TrackerPath)
                .DistinctBy(issue => (issue.Code, issue.Message, issue.Expected, issue.Actual))
                .Count());
    }

    [Fact]
    public void FactionMaterializationPhase_IsIncludedInAllAndSelectable()
    {
        Assert.True(
            GameStateValidationPhase.All.HasFlag(
                GameStateValidationPhase.AcceptedTurnFactionMaterializationCompleteness));
        Assert.True(
            GameStateValidationPhase.Selectable.HasFlag(
                GameStateValidationPhase.AcceptedTurnFactionMaterializationCompleteness));
    }

    [Fact]
    public void ItemMaterializationPhase_IsIncludedInAllAndSelectable()
    {
        Assert.True(
            GameStateValidationPhase.All.HasFlag(
                GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness));
        Assert.True(
            GameStateValidationPhase.Selectable.HasFlag(
                GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness));
    }

    [Fact]
    public void LocationMaterializationPhase_IsIncludedInAllAndSelectable()
    {
        Assert.True(
            GameStateValidationPhase.All.HasFlag(
                GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness));
        Assert.True(
            GameStateValidationPhase.Selectable.HasFlag(
                GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness));
    }

    [Fact]
    public void WoundMaterializationPhase_IsIncludedInAllAndSelectable()
    {
        Assert.True(
            GameStateValidationPhase.All.HasFlag(
                GameStateValidationPhase.AcceptedTurnWoundMaterializationCompleteness));
        Assert.True(
            GameStateValidationPhase.Selectable.HasFlag(
                GameStateValidationPhase.AcceptedTurnWoundMaterializationCompleteness));
    }

    [Fact]
    public async Task ValidateGameStateAsync_WoundMaterializationSelection_DoesNotRunJsonIntegrity()
    {
        await _fileSystem.WriteFileAtomicAsync(
            "game_state/misc/phase_selection_invalid.json",
            "{");
        var identity = WoundContractTestData.CreateIdentityIndex();
        identity["gmCanEdit"] = true;
        await _fileSystem.WriteFileAtomicAsync(
            WoundIdentityState.StatePath,
            identity.ToJsonString());
        await _fileSystem.WriteFileAtomicAsync(
            WoundHistoryState.HistoryPath,
            WoundContractTestData.CreateHistory().ToJsonString());

        var issues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.AcceptedTurnWoundMaterializationCompleteness);

        Assert.Contains(issues, issue =>
            issue.Code == "wound_identity_unknown_field");
        Assert.DoesNotContain(issues, issue => issue.Code == "invalid_json_file");
    }

    [Fact]
    public async Task ValidateGameStateAsync_LocationMaterializationSelection_DoesNotRunJsonIntegrity()
    {
        await _fileSystem.WriteFileAtomicAsync(
            "game_state/misc/phase_selection_invalid.json",
            "{");
        var canonical = MortalLocationTestFixture.CreateCanonicalLocation();
        await _fileSystem.WriteFileAtomicAsync(
            MortalLocationMaterializationContract.WorldMapPath,
            MortalLocationTestFixture.CreateWorldMap(
                MortalLocationTestFixture.CreateReceiptlessNegative()).ToJsonString());
        await _fileSystem.WriteFileAtomicAsync(
            MortalLocationIdentityState.StatePath,
            MortalLocationTestFixture.CreateIdentityIndex(canonical).ToJsonString());

        var issues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness);

        Assert.Contains(issues, issue =>
            issue.Code == "mortal_location_materialization_receipt_required");
        Assert.DoesNotContain(issues, issue => issue.Code == "invalid_json_file");
    }

    [Fact]
    public void ValidateResponse_CompleteRawMortalLocationCreation_DoesNotRunLegacyLocationContract()
    {
        var response = new JsonObject
        {
            ["response"] = "Герой выходит к Чёрному броду.",
            ["currentLocationData"] = MortalLocationTestFixture.CreateRawLocation(
                "current_scene_creation")
        };
        using var document = JsonDocument.Parse(response.ToJsonString());

        var issues = _validator.ValidateResponse(document.RootElement);

        Assert.DoesNotContain(issues, issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void ValidateResponse_CompleteRawMortalWorldMapCreations_DoNotRunLegacyLocationContract()
    {
        var response = new JsonObject
        {
            ["response"] = "За рекой открывается башня и ведущая к ней тропа.",
            ["worldMapUpdates"] = new JsonObject
            {
                ["newLocations"] = new JsonArray(
                    MortalLocationTestFixture.CreateRawLocation("world_map_creation")),
                ["newLinks"] = new JsonArray(
                    MortalLocationTestFixture.CreateRawLink("loc_source", "loc_target"))
            }
        };
        using var document = JsonDocument.Parse(response.ToJsonString());

        var issues = _validator.ValidateResponse(document.RootElement);

        Assert.DoesNotContain(issues, issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void ValidateResponse_ExistingMortalMove_DoesNotRequireLegacyCoordinatesOrFullResend()
    {
        var response = new JsonObject
        {
            ["response"] = "Герой входит в башню.",
            ["currentLocationData"] = new JsonObject
            {
                ["locationId"] = "loc_exact_tower",
                ["lastEventsDescription"] = "Герой вошёл в башню после заката.",
                ["currentWeather"] = new JsonObject { ["summary"] = "Сильный ветер" },
                ["currentInteractions"] = new JsonArray()
            }
        };
        using var document = JsonDocument.Parse(response.ToJsonString());

        var issues = _validator.ValidateResponse(document.RootElement);

        Assert.DoesNotContain(issues, issue =>
            issue.Code is "current_location_missing_coordinates" or
                "current_location_last_events_timestamp_invalid" or
                "current_location_known_location_resends_full_object");
    }

    [Fact]
    public void ValidateResponse_CurrentLocationAndLinkLifecycle_DoesNotRunLegacyCoordinateContracts()
    {
        var response = new JsonObject
        {
            ["response"] = "Башня изменилась, а проход теперь запечатан.",
            ["worldMapUpdates"] = new JsonObject
            {
                ["locationUpdates"] = new JsonArray(new JsonObject
                {
                    ["locationId"] = "loc_exact_tower",
                    ["displayName"] = "Башня под грозой",
                    ["description"] = "Молнии освещают старые зубцы."
                }),
                ["linkUpdates"] = new JsonArray(new JsonObject
                {
                    ["linkId"] = "mlink_exact_passage",
                    ["access"] = new JsonObject
                    {
                        ["state"] = "sealed",
                        ["reason"] = "Проход завален.",
                        ["requirements"] = new JsonArray()
                    }
                }),
                ["linkRemovals"] = new JsonArray()
            }
        };
        using var document = JsonDocument.Parse(response.ToJsonString());

        var issues = _validator.ValidateResponse(document.RootElement);

        Assert.DoesNotContain(issues, issue =>
            issue.Code?.StartsWith("location_update_", StringComparison.Ordinal) == true ||
            issue.Code?.StartsWith("world_map_link_update_", StringComparison.Ordinal) == true ||
            issue.Code == "world_map_link_missing_target_coordinates");
    }

    [Fact]
    public async Task ValidateGameStateAsync_CanonicalMortalLocationRoots_DoNotRunLegacyAliasContract()
    {
        var canonical = MortalLocationTestFixture.CreateCanonicalLocation();
        await _fileSystem.WriteFileAtomicAsync(
            MortalLocationMaterializationContract.WorldMapPath,
            MortalLocationTestFixture.CreateWorldMap(canonical).ToJsonString());
        await _fileSystem.WriteFileAtomicAsync(
            MortalLocationMaterializationContract.CurrentLocationPath,
            MortalLocationTestFixture.CreateCurrentProjection(canonical).ToJsonString());
        await _fileSystem.WriteFileAtomicAsync(
            MortalLocationIdentityState.StatePath,
            MortalLocationTestFixture.CreateIdentityIndex(canonical).ToJsonString());
        // This fixture has an explicit empty storage list. The accepted
        // client-owned access projection is consequently an empty root,
        // not an absent file (the #1515 contract is independent of aliases).
        Assert.Empty(canonical["locationStorages"]!.AsArray());
        await _fileSystem.WriteFileAtomicAsync(MortalStorageAccessProjection.StatePath,
            """{"schemaVersion":1,"entries":[]}""");
        var selection = new GameStateValidationSelection(
            GameStateValidationPhase.WorldQuestCombatFactionStateFiles |
            GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness,
            new[]
            {
                MortalLocationMaterializationContract.WorldMapPath,
                MortalLocationMaterializationContract.CurrentLocationPath,
                MortalLocationIdentityState.StatePath
            });

        var issues = await _validator.ValidateGameStateAsync(selection);

        Assert.DoesNotContain(issues, issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public async Task ValidateGameStateAsync_CanonicalPlayerWoundRoot_DoesNotRunLegacyAliasContract()
    {
        await _fileSystem.WriteFileAtomicAsync(
            WoundCarrierCatalog.PlayerPath,
            WoundContractTestData.CreatePlayerCarrier(
                WoundContractTestData.CreateActiveWound()).ToJsonString());
        var selection = new GameStateValidationSelection(
            GameStateValidationPhase.PlayerStateFiles,
            new[] { WoundCarrierCatalog.PlayerPath });

        var issues = await _validator.ValidateGameStateAsync(selection);

        Assert.DoesNotContain(
            issues,
            issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public async Task ValidateGameStateAsync_LocationIdentityIndexIssue_IsClientOwnedSurface()
    {
        var invalidIndex = MortalLocationIdentityState.CreateEmptyRoot();
        invalidIndex["gmCanEdit"] = true;
        await _fileSystem.WriteFileAtomicAsync(
            MortalLocationMaterializationContract.WorldMapPath,
            new JsonObject
            {
                ["schemaVersion"] = 1,
                ["realm"] = "mortal_world",
                ["locations"] = new JsonArray(),
                ["links"] = new JsonArray()
            }.ToJsonString());
        await _fileSystem.WriteFileAtomicAsync(
            MortalLocationIdentityState.StatePath,
            invalidIndex.ToJsonString());

        var issues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness);

        var issue = Assert.Single(issues, candidate =>
            candidate.FilePath == MortalLocationIdentityState.StatePath + ".gmCanEdit" &&
            candidate.Code == "mortal_location_identity_unknown_field");
        Assert.Equal(IssueCategory.ClientOwnedSurface, issue.Category);
    }

    [Fact]
    public void ValidateResponse_ClientOwnedLocationIndexRoot_IsRejected()
    {
        var response = new JsonObject
        {
            ["response"] = "Герой осматривает дорогу.",
            ["locationIdentityIndex"] = MortalLocationIdentityState.CreateEmptyRoot()
        };
        using var document = JsonDocument.Parse(response.ToJsonString());

        var issues = _validator.ValidateResponse(document.RootElement);

        Assert.Contains(issues, issue =>
            issue.FilePath == "response.locationIdentityIndex" &&
            issue.Code == "mortal_location_materialization_client_owned_surface_forbidden" &&
            issue.Category == IssueCategory.ClientOwnedSurface);
    }

    [Fact]
    public void ExactCanonicalMortalLocationReader_UsesDirectLocationsAndOrdinalIdentity()
    {
        var map = MortalLocationTestFixture.CreateWorldMap(
            MortalLocationTestFixture.CreateCanonicalLocation(),
            new JsonObject { ["LocationId"] = "loc_case_alias" },
            new JsonObject { ["locationId"] = " loc_whitespace_alias " });
        using var document = JsonDocument.Parse(map.ToJsonString());

        var ids = ValidationService.ReadExactCanonicalWorldMapLocationIds(
            document.RootElement);

        Assert.Equal(new[] { MortalLocationTestFixture.LocationId }, ids);
        Assert.DoesNotContain(MortalLocationTestFixture.LocationId.ToUpperInvariant(), ids);
    }

    [Fact]
    public void ExactCanonicalMortalLocationReader_RejectsWrapperAndRecursiveAliases()
    {
        using var document = JsonDocument.Parse("""
        {
          "worldMapUpdates": {
            "newLocations": [ { "locationId": "loc_raw_wrapper" } ]
          },
          "currentLocationData": { "locationId": "loc_recursive_current" },
          "locations": [ { "locationId": "loc_partial_canonical" } ]
        }
        """);

        var ids = ValidationService.ReadExactCanonicalWorldMapLocationIds(
            document.RootElement);

        Assert.Empty(ids);
    }

    [Fact]
    public void ExactCanonicalMortalLocationReader_RejectsReceiptlessLocation()
    {
        var map = MortalLocationTestFixture.CreateWorldMap(
            MortalLocationTestFixture.CreateReceiptlessNegative());
        using var document = JsonDocument.Parse(map.ToJsonString());

        var ids = ValidationService.ReadExactCanonicalWorldMapLocationIds(
            document.RootElement);

        Assert.Empty(ids);
    }

    [Fact]
    public async Task ValidateGameStateAsync_ItemMaterializationSelection_DoesNotRunJsonIntegrity()
    {
        await _fileSystem.WriteFileAtomicAsync(
            "game_state/misc/phase_selection_invalid.json",
            "{");
        await _fileSystem.WriteFileAtomicAsync(
            InventoryEquipmentService.ItemsPath,
            new JsonObject
            {
                ["items"] = new JsonArray(MortalItemTestFixture.CreateReceiptlessNegative())
            }.ToJsonString());
        await _fileSystem.WriteFileAtomicAsync(
            MortalItemIdentityState.StatePath,
            MortalItemIdentityState.CreateEmptyRoot().ToJsonString());

        var issues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness);

        Assert.Contains(issues, issue =>
            issue.Code == "mortal_item_materialization_receiptless_current_item");
        Assert.DoesNotContain(issues, issue => issue.Code == "invalid_json_file");
    }

    [Fact]
    public async Task ValidateGameStateAsync_CombinedItemSelection_PreservesCanonicalOrder()
    {
        await _fileSystem.WriteFileAtomicAsync(
            "game_state/misc/phase_selection_invalid.json",
            "{");
        await _fileSystem.WriteFileAtomicAsync(
            InventoryEquipmentService.ItemsPath,
            new JsonObject
            {
                ["items"] = new JsonArray(MortalItemTestFixture.CreateReceiptlessNegative())
            }.ToJsonString());
        await _fileSystem.WriteFileAtomicAsync(
            MortalItemIdentityState.StatePath,
            MortalItemIdentityState.CreateEmptyRoot().ToJsonString());

        var jsonIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.JsonIntegrity);
        var itemIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness);
        var combinedIssues = await _validator.ValidateGameStateAsync(
            GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness |
            GameStateValidationPhase.JsonIntegrity);

        Assert.Equal(
            Snapshot(jsonIssues.Concat(itemIssues)),
            Snapshot(combinedIssues));
    }

    [Fact]
    public void ValidateResponse_RawMortalLocationIssue_AttachesExactStructuredRepairContext()
    {
        var rawLocation = MortalLocationTestFixture.CreateRawLocation("current_scene_creation");
        rawLocation.Remove("customStates");
        var response = new JsonObject
        {
            ["response"] = "Переход к Чёрному броду.",
            ["currentLocationData"] = rawLocation
        };
        using var document = JsonDocument.Parse(response.ToJsonString());

        var issues = _validator.ValidateResponse(document.RootElement);

        var issue = Assert.Single(issues, candidate =>
            candidate.FilePath == "response.currentLocationData.customStates" &&
            candidate.Code == "mortal_location_materialization_governed_field_missing");
        var repair = Assert.IsType<MortalLocationRepairContext>(issue.MortalLocationRepairContext);
        Assert.Equal("currentLocationData", repair.CarrierPath);
        Assert.Equal("mortal_location", repair.EntityKind);
        Assert.Equal(MortalLocationTestFixture.LocationInitialId, repair.InitialId);
        Assert.Equal(MortalLocationTestFixture.LocationMaterializationId, repair.MaterializationId);
        Assert.Equal(new[] { "customStates" }, repair.RepairableFields);
    }

    [Fact]
    public void ValidateResponse_RawMortalLinkIssue_AttachesExactStructuredRepairContext()
    {
        var rawLink = MortalLocationTestFixture.CreateRawLink("loc_source", "loc_target");
        rawLink.Remove("description");
        var response = new JsonObject
        {
            ["response"] = "Открыта тропа.",
            ["worldMapUpdates"] = new JsonObject
            {
                ["newLocations"] = new JsonArray(),
                ["newLinks"] = new JsonArray(rawLink)
            }
        };
        using var document = JsonDocument.Parse(response.ToJsonString());

        var issues = _validator.ValidateResponse(document.RootElement);

        var issue = Assert.Single(issues, candidate =>
            candidate.FilePath == "response.worldMapUpdates.newLinks[0].description" &&
            candidate.Code == "mortal_location_materialization_governed_field_missing");
        var repair = Assert.IsType<MortalLocationRepairContext>(issue.MortalLocationRepairContext);
        Assert.Equal("worldMapUpdates.newLinks[0]", repair.CarrierPath);
        Assert.Equal("mortal_location_link", repair.EntityKind);
        Assert.Equal(MortalLocationTestFixture.LinkInitialId, repair.InitialId);
        Assert.Equal(MortalLocationTestFixture.LinkMaterializationId, repair.MaterializationId);
        Assert.Equal(new[] { "description" }, repair.RepairableFields);
    }

    [Fact]
    public void ValidateResponse_CurrentCreationWithClientOwnedPermanentId_IsRejected()
    {
        var rawLocation = MortalLocationTestFixture.CreateRawLocation("current_scene_creation");
        rawLocation["locationId"] = "loc_forged_by_gm";
        var response = new JsonObject
        {
            ["response"] = "Переход к Чёрному броду.",
            ["currentLocationData"] = rawLocation
        };
        using var document = JsonDocument.Parse(response.ToJsonString());

        var issues = _validator.ValidateResponse(document.RootElement);

        Assert.Contains(issues, issue =>
            issue.FilePath == "response.currentLocationData.locationId" &&
            issue.Code == "mortal_location_materialization_identity_conflict");
    }

    [Fact]
    public void AcceptedTurnReasoningSelection_RequiresCoreAndRejectsUnknownScopes()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AcceptedTurnReasoningValidationSelection(
            AcceptedTurnReasoningValidationScope.GuardianMusing));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AcceptedTurnReasoningValidationSelection(
            (AcceptedTurnReasoningValidationScope)(1 << 7) |
            AcceptedTurnReasoningValidationScope.Core));
    }

    [Theory]
    [InlineData("game_state/player/skills_active.json")]
    [InlineData("game_state/player/skills_passive.json")]
    public async Task ValidateGameStateAsync_SelectedPlayerSkillRoot_ReadsTheSiblingAsACrossCatalogDependency(
        string selectedPath)
    {
        const string activePath = "game_state/player/skills_active.json";
        const string passivePath = "game_state/player/skills_passive.json";
        await _fileSystem.WriteFileAtomicAsync(activePath, new JsonObject
        {
            ["activeSkillChanges"] = new JsonArray(new JsonObject
            {
                ["skillId"] = "skill_field_medicine_01",
                ["mortalWoundTreatmentCapabilities"] = new JsonArray(CreateWoundTreatmentCapability())
            })
        }.ToJsonString());
        await _fileSystem.WriteFileAtomicAsync(passivePath, new JsonObject
        {
            ["passiveSkillChanges"] = new JsonArray(new JsonObject
            {
                ["skillId"] = "skill_field_medicine_01",
                ["mortalWoundTreatmentCapabilities"] = new JsonArray(CreateWoundTreatmentCapability())
            })
        }.ToJsonString());

        var issues = await _validator.ValidateGameStateAsync(new GameStateValidationSelection(
            GameStateValidationPhase.PlayerStateFiles,
            new[] { selectedPath }));
        var siblingPath = string.Equals(selectedPath, activePath, StringComparison.Ordinal)
            ? passivePath
            : activePath;

        Assert.Contains(issues, issue =>
            issue.Code == "mortal_wound_treatment_capability_skill_id_confusable");
        Assert.DoesNotContain(issues, issue =>
            issue.FilePath == siblingPath &&
            issue.Code is not "mortal_wound_treatment_capability_skill_id_confusable" and
                not "mortal_wound_treatment_capability_ref_confusable");
    }

    private static JsonObject CreateWoundTreatmentCapability() => new()
    {
        ["schemaVersion"] = 1,
        ["capabilityRef"] = "field_medicine_guaranteed_care",
        ["woundDomain"] = "physical",
        ["minimumSeverityRank"] = 1,
        ["maximumSeverityRank"] = 1,
        ["operationLimits"] = new JsonObject
        {
            ["mayStabilize"] = true,
            ["maximumRecoveryPoints"] = 0,
            ["maximumSeverityReductionSteps"] = 0,
            ["removableComplicationKinds"] = new JsonArray(),
            ["mayHealAtSeverityI"] = false,
            ["maximumCosmeticHealLegacies"] = 0,
            ["maximumMechanicalEffectHealLegacies"] = 0
        }
    };

    public void Dispose()
    {
        if (Directory.Exists(_rootPath))
            Directory.Delete(_rootPath, recursive: true);
    }

    private static IReadOnlyList<ValidationIssueSnapshot> Snapshot(
        IEnumerable<ValidationIssue> issues)
    {
        return issues
            .Select(issue => new ValidationIssueSnapshot(
                issue.FilePath,
                issue.Severity,
                issue.Message,
                issue.Category,
                issue.Code,
                issue.Actor,
                issue.Section,
                issue.Expected,
                issue.Actual,
                issue.RepairHint))
            .ToArray();
    }

    private sealed record ValidationIssueSnapshot(
        string FilePath,
        IssueSeverity Severity,
        string Message,
        IssueCategory Category,
        string? Code,
        string? Actor,
        string? Section,
        string? Expected,
        string? Actual,
        string? RepairHint);
}
